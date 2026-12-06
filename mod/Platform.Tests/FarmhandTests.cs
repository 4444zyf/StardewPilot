using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using StardewPilot.Farmhands;

internal static class FarmhandTests
{
    public static IEnumerable<(string name, Action run)> All()
    {
        yield return ("farmhand guest command isolates Steam, bridge and audio settings", () =>
        {
            var environment = new Dictionary<string, string?>
            {
                ["PATH"] = "/bin",
                ["DISPLAY"] = ":23",
                ["SteamAppId"] = "413150",
                ["SteamGameId"] = "413150",
                ["STEAM_RUNTIME"] = "1",
                ["LD_PRELOAD"] = "steam-overlay.so",
                ["XDG_CONFIG_HOME"] = "/old-profile",
                ["STARDEWPILOT_URL"] = "ws://127.0.0.1:45781/",
                ["STARDEWPILOT_TOKEN"] = "test-value",
            };
            string game = Path.Combine(Path.GetTempPath(), "My guest game");
            string profile = Path.Combine(Path.GetTempPath(), "My guest profile");
            var session = Guid.NewGuid();
            var info = GuestCommand.Build(game, profile, ":8", session, 1234, environment);
            Check(info.FileName == Path.Combine(game, "StardewModdingAPI") && info.WorkingDirectory == game
                && !info.UseShellExecute && info.ArgumentList.Count == 0, "launch the executable directly, including spaces");
            Check(info.Environment["PATH"] == "/bin" && info.Environment["XDG_CONFIG_HOME"] == profile
                && info.Environment["DISPLAY"] == ":8", "preserve PATH and override the profile and display");
            foreach (string name in new[] { "SteamAppId", "SteamGameId", "STEAM_RUNTIME", "LD_PRELOAD", "STARDEWPILOT_URL", "STARDEWPILOT_TOKEN" })
                Check(!info.Environment.ContainsKey(name), "guest must not inherit " + name);
            Check(info.Environment["SDL_AUDIODRIVER"] == "dummy" && info.Environment["ALSOFT_DRIVERS"] == "null", "disable sound output");
            Check(info.Environment[GuestCommand.ParentVariable] == "1234"
                && info.Environment[GuestCommand.SessionVariable] == session.ToString("D"), "pass the host identity for the guest handshake");
            Check(GuestCommand.Build(game, profile, "", session, 1234, environment).Environment["DISPLAY"] == ":23",
                "default to the host display");
        });

        yield return ("farmhand slots prefer a named match, then an unbound farmer, then a new slot", () =>
        {
            FarmhandSlot[] slots =
            {
                new("Busy", Customized: true, Locked: true, Claimed: false),
                new("Owned", Customized: true, Locked: false, Claimed: true),
                new("", Customized: false, Locked: false, Claimed: false),
                new("Guesty", Customized: true, Locked: false, Claimed: false),
            };
            Check(FarmhandSlots.Choose(slots, " oWnEd ") == 1, "host can explicitly select an available farmer");
            Check(FarmhandSlots.Choose(slots, "Busy") == 3, "respect a locked slot and pick the existing unbound farmer");
            Check(FarmhandSlots.Choose(slots[..3], "Missing") == 2, "otherwise create a farmer");
            Check(FarmhandSlots.Choose(slots[..2], "") == -1, "never silently select a bound or locked farmhand");
            Check(FarmhandSlots.Choose(Array.Empty<FarmhandSlot>(), "") == -1, "no cabin");
        });

        yield return ("farmhand claims prevent concurrent work and distinguish maps and animals", () =>
        {
            var claims = new ClaimTable();
            DateTime now = DateTime.UnixEpoch;
            var first = new ClaimOwner(1, Guid.NewGuid());
            var second = new ClaimOwner(2, Guid.NewGuid());
            var tile = WorkTarget.Tile("Farm", 5, 7);
            Check(claims.Claim(tile, first, now) == null, "first farmer gets the tile");
            Check(claims.Claim(tile, second, now) == first.Farmer, "second farmer sees the owner");
            Check(claims.Claim(tile, first, now) == null, "the same job can revisit its tile");
            Check(claims.Claim(WorkTarget.Tile("Cabin", 5, 7), second, now) == null, "same coordinates in another map are independent");
            Check(claims.Claim(WorkTarget.Animal(5), second, now) == null, "a moving animal has its own stable identity");
            claims.Release(first);
            Check(claims.Claim(tile, second, now) == null, "next job can work the tile after release");
            claims.Release(first);
            Check(claims.Claim(tile, first, now) == second.Farmer, "late release cannot remove the new owner's claim");
            claims.ReleaseFarmer(second.Farmer);
            Check(claims.Claim(tile, first, now) == null, "disconnect releases claims");
        });

        yield return ("farmhand claims expire and only a current job can renew its own leases", () =>
        {
            DateTime now = DateTime.UnixEpoch;
            var claims = new ClaimTable();
            var first = new ClaimOwner(1, Guid.NewGuid());
            var otherJob = new ClaimOwner(1, Guid.NewGuid());
            var second = new ClaimOwner(2, Guid.NewGuid());
            var tile = WorkTarget.Tile("Farm", 5, 7);
            var soon = now.AddSeconds(20);
            claims.Claim(tile, first, now);
            claims.Renew(otherJob, soon);
            Check(claims.Claim(tile, second, now + ClaimTable.Lease) == null, "unrelated job cannot keep the lease alive");
            claims.Renew(second, now.AddSeconds(40));
            Check(claims.Claim(tile, first, now.AddSeconds(60)) == second.Farmer, "renewal extends a live lease");
            claims.Expire(now.AddSeconds(70));
            claims.Renew(second, now.AddSeconds(80));
            Check(claims.Claim(tile, first, now.AddSeconds(80)) == null, "late renewal cannot revive an expired claim");
        });

        yield return ("farmhand permissions come from host standing allowances or FullSelfPlay", () =>
        {
            Check(FarmhandPermissions.FromHost(false, false, false, false) == FarmhandPermissions.Deny, "deny by default");
            Check(FarmhandPermissions.FromHost(false, true, false, true) == new FarmhandPermissions(true, false, true),
                "preserve per-action host decisions");
            Check(FarmhandPermissions.FromHost(true, false, false, false) == new FarmhandPermissions(true, true, true),
                "the host's FullSelfPlay overrides individual settings");
        });

        yield return ("farmhand goals round-trip and reject invalid permissions or goal text", () =>
        {
            var goal = new FarmhandGoal(" Tend the animals, then go to the mines. ", new(true, false, true));
            Check(FarmhandGoal.Parse(JsonSerializer.Serialize(goal)) == goal with { Goal = goal.Goal.Trim() }, "goal and permissions round-trip");
            foreach (string? invalid in new[] { null, "", "{", "null", "[]", "{\"Goal\":\"Feed cows\"}",
                "{\"Goal\":\"Feed cows\",\"Permissions\":{\"Ship\":true,\"Spend\":\"true\",\"Gift\":false}}" })
                Check(FarmhandGoal.Parse(invalid) == null, "reject invalid messages");
            Check(FarmhandGoal.Parse(JsonSerializer.Serialize(goal with { Goal = "   " })) == null, "reject a blank goal");
            Check(FarmhandGoal.Parse(JsonSerializer.Serialize(goal with { Goal = new string('x', 2001) })) == null, "bound goal size");
        });
    }

    private static void Check(bool condition, string detail)
    {
        if (!condition)
            throw new Exception(detail);
    }
}
