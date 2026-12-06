using System;
using System.Collections;
using StardewModdingAPI;
using StardewModdingAPI.Events;
using StardewPilot.Autopilot;
using StardewValley;

namespace StardewPilot.Farmhands;

internal sealed class ClaimCoordinator(Action<string, object, long> send, Func<long?> guestId, Func<bool> invitedGuest)
{
    private readonly ClaimTable table = new();
    private ClaimOwner? active;
    private Guid request;
    private ClaimReply? reply;

    public IEnumerable Acquire(Guid job, WorkTarget target, Action<long?> done)
    {
        if (!Context.IsMultiplayer || (!Context.IsMainPlayer && !invitedGuest()))
        {
            done(null);
            yield break;
        }

        var owner = new ClaimOwner(Game1.player.UniqueMultiplayerID, job);
        this.active = owner;
        if (Context.IsMainPlayer)
        {
            done(this.table.Claim(target, owner, DateTime.UtcNow));
            yield break;
        }

        this.reply = null;
        this.request = Guid.NewGuid();
        send("claim", new ClaimRequest(job, this.request, target), Game1.MasterPlayer.UniqueMultiplayerID);
        DateTime deadline = DateTime.UtcNow.AddSeconds(3);
        while (this.reply == null && DateTime.UtcNow < deadline)
            yield return null;
        if (this.reply is not { } answer)
            throw JobContext.Fail(I18n.Get("farmhand.claim-timeout"));
        this.request = Guid.Empty;
        this.reply = null;
        done(answer.BlockedBy);
    }

    public void Release(Guid job)
    {
        if (this.active is not { } owner || owner.Job != job)
            return;
        this.active = null;
        this.request = Guid.Empty;
        this.reply = null;
        this.table.Release(owner);
        if (Context.IsWorldReady && Context.IsMultiplayer && !Context.IsMainPlayer && invitedGuest())
            send("release", job, Game1.MasterPlayer.UniqueMultiplayerID);
    }

    public void Tick(DateTime now)
    {
        this.table.Expire(now);
        if (this.active is not { } owner || !Context.IsWorldReady || !Context.IsMultiplayer)
            return;
        if (Context.IsMainPlayer)
            this.table.Renew(owner, now);
        else if (invitedGuest())
            send("renew", owner.Job, Game1.MasterPlayer.UniqueMultiplayerID);
    }

    public void ReleaseFarmer(long id) => this.table.ReleaseFarmer(id);

    public void Clear()
    {
        this.active = null;
        this.request = Guid.Empty;
        this.reply = null;
        this.table.Clear();
    }

    public void ReceiveFromGuest(string type, ModMessageReceivedEventArgs e)
    {
        if (e.FromPlayerID != guestId())
            return;
        switch (type)
        {
            case "claim":
                if (e.ReadAs<ClaimRequest>() is not { } incoming)
                    break;
                var owner = new ClaimOwner(e.FromPlayerID, incoming.Job);
                long? blocker = this.table.Claim(incoming.Target, owner, DateTime.UtcNow);
                send("claim-reply", new ClaimReply(incoming.Request, blocker), e.FromPlayerID);
                break;
            case "release":
                this.table.Release(new(e.FromPlayerID, e.ReadAs<Guid>()));
                break;
            case "renew":
                this.table.Renew(new(e.FromPlayerID, e.ReadAs<Guid>()), DateTime.UtcNow);
                break;
        }
    }

    public void ReceiveFromHost(string type, ModMessageReceivedEventArgs e)
    {
        if (type == "claim-reply" && this.request != Guid.Empty && e.ReadAs<ClaimReply>() is { } incoming
            && incoming.Request == this.request)
            this.reply = incoming;
    }

    private sealed record ClaimRequest(Guid Job, Guid Request, WorkTarget Target);
    private sealed record ClaimReply(Guid Request, long? BlockedBy);
}
