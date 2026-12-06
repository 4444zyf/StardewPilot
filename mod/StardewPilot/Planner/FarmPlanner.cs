using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using StardewModdingAPI;
using StardewPilot.Autopilot;
using StardewPilot.Guide;
using StardewPilot.Memory;
using StardewPilot.Tools;
using StardewValley;
using StardewValley.TerrainFeatures;

namespace StardewPilot.Planner;

internal sealed partial class FarmPlanner
{
    private const string ApprovalKey = "StardewPilot/FarmPlanApproval";

    private readonly MemoryStore memory;
    private readonly PlanGhosts ghosts;
    private readonly IModHelper helper;
    private readonly Func<ModConfig> config;
    private readonly Func<bool> unattended;
    private readonly Macros macros;
    private Guid? previewId;

    public FarmPlanner(MemoryStore memory, PlanGhosts ghosts, IModHelper helper, Func<ModConfig> config,
        Func<bool> unattended, Macros macros)
    {
        this.memory = memory;
        this.ghosts = ghosts;
        this.helper = helper;
        this.config = config;
        this.unattended = unattended;
        this.macros = macros;
    }

    public static bool Available => !Context.IsMultiplayer && !Context.IsSplitScreen && Context.IsMainPlayer;

    public static FarmMap Map() => Available ? new(Game1.getFarm()) : throw new ToolError(I18n.Get("planner.single-player"));

    public FarmPlan? Read() => this.memory.ReadFarmPlan();

    public FarmPlan Draft(string? title)
    {
        return FarmPlan.StartOrExtend(this.Read(), PlanTitle) ?? throw new ToolError(I18n.Get("planner.active"));

        string PlanTitle()
        {
            string name = new string((title ?? "").Where(c => !char.IsControl(c)
                && c is not ('^' or '[' or ']' or '%' or '#' or '“' or '”' or '"' or '«' or '»')).ToArray()).Trim();
            name = new string(name.Take(60).ToArray()).TrimEnd();
            return name.Length > 0 ? name : I18n.Get("planner.default-title");
        }
    }

    public void Accept(FarmMap map, FarmPlan plan)
    {
        if (plan.Entries.Count == 0)
            throw new ToolError(I18n.Get("planner.empty-shape"));
        Recheck(map, plan);
        if (plan.Entries.FirstOrDefault(e => e.State == EntryState.Blocked) is { } blocked)
            throw new ToolError(Reason(blocked));
        if (map.Reachability(plan.Entries.Where(e => e.State == EntryState.Waiting)) is { } failure)
            throw new ToolError(failure);
        this.Save(plan);
    }

    public void Discard()
    {
        this.memory.DiscardFarmPlans();
        this.Reset();
    }

    public void Reset()
    {
        this.previewId = null;
        this.ghosts.Clear();
    }

    public void RestoreOnLoad()
    {
        if (!Available || this.memory.ReadFarmPlan(throwOnFailure: false) is not { } plan)
            return;
        var map = Map();
        string approval = plan.Id.ToString("N");
        bool approvalLost = plan.ApprovalId is { } id
            && (!Game1.player.modData.TryGetValue(ApprovalKey, out string? stamp) || stamp != id.ToString("N"));
        if (plan.RestoreOnLoad(Game1.stats.DaysPlayed, StillDone,
            e => map.TreeAt(e.Tile) != null && !map.HasTreeApproval(e.Tile, approval), approvalLost))
            this.Save(plan);

        bool StillDone(PlanEntry entry) => entry.Kind switch
        {
            EntryKind.Place => Actions.HasPlacedItem(map.Farm, entry.Item, FarmMap.Point(entry.Tile)),
            EntryKind.Till => map.Farm.terrainFeatures.TryGetValue(FarmMap.Point(entry.Tile).ToVector2(), out var terrain) && terrain is HoeDirt,
            _ => !map.HasObstacle(entry),
        };
    }

    public void Morning()
    {
        if (!Available || this.memory.ReadFarmPlan(throwOnFailure: false) is not { } plan)
            return;
        if (!Recheck(Map(), plan) || this.memory.WriteFarmPlan(plan))
            this.Preview(plan);
    }

    private void Save(FarmPlan plan)
    {
        if (!this.memory.WriteFarmPlan(plan))
            throw new ToolError(I18n.Get("planner.write-failed"));
        this.Preview(plan);
    }

    private void Preview(FarmPlan plan)
    {
        bool first = this.previewId != plan.Id;
        this.previewId = plan.Id;
        var preview = plan.State == PlanState.Done ? Enumerable.Empty<PlanGhost>() :
            plan.Entries.Where(e => e.State != EntryState.Done).GroupBy(e => e.Tile).Select(tile =>
            {
                PlanEntry? place = tile.FirstOrDefault(e => e.Kind == EntryKind.Place);
                return new PlanGhost(place?.Item ?? "", tile.Key.X, tile.Key.Y, tile.Any(e => e.State == EntryState.Blocked));
            });
        this.ghosts.Replace(Game1.getFarm(), preview, forceVisible: plan.State == PlanState.Draft, resetVisibility: first, allowTileMarkers: true);
    }

    public static string Reason(PlanEntry entry) =>
        I18n.Get(entry.Reason ?? "planner.tile-changed", new { x = entry.Tile.X, y = entry.Tile.Y });

    private static bool Recheck(FarmMap map, FarmPlan plan, PlanTile? at = null)
    {
        bool changed = false;
        string? approval = plan.State == PlanState.Draft ? null : plan.Id.ToString("N");
        foreach (var tile in plan.Entries.Where(e => at == null || e.Tile == at).GroupBy(e => e.Tile))
        {
            PlanEntry? clear = tile.FirstOrDefault(e => e.Kind == EntryKind.Clear);
            FarmCell cell = map.Cell(tile.Key);
            if (cell.Tree && approval != null && !map.HasTreeApproval(tile.Key, approval))
                cell = new(TileKind.Blocked);
            foreach (PlanEntry entry in tile.OrderBy(e => e.Kind))
            {
                var next = FarmPlanRules.Recheck(entry, cell, clear);
                if (next == EntryState.Waiting && !map.CanUse(entry.Tile, cell, entry.Kind, FarmMap.SprinklerRadius(entry.Item) != null, allowTrees: clear is { Tree: true }))
                    next = EntryState.Blocked;
                if (entry.State == next)
                    continue;
                if (next == EntryState.Done)
                    entry.MarkDone(Game1.stats.DaysPlayed);
                else
                    entry.State = next;
                entry.Reason = next == EntryState.Blocked
                    ? cell.Ground == TileKind.Planted ? "planner.tile-planted" : "planner.tile-changed"
                    : null;
                changed = true;
            }
        }
        PlanState state = plan.State;
        plan.FinishIfSettled(Game1.stats.DaysPlayed);
        return changed || state != plan.State;
    }

    public static FarmPlan? PlanNews(MemoryStore memory) =>
        Available && memory.ReadFarmPlan(throwOnFailure: false) is { } plan && plan.HasNews(Game1.stats.DaysPlayed) ? plan : null;

    public static string? SummaryLine(MemoryStore memory)
    {
        if (PlanNews(memory) is not { } plan)
            return null;
        string line = I18n.Get("planner.progress", new
        {
            title = plan.Title,
            placed = plan.Entries.Count(e => e.Kind == EntryKind.Place && e.State == EntryState.Done),
            total = plan.Entries.Count(e => e.Kind == EntryKind.Place),
        });
        string missing = FarmMaterials.For(plan).MissingText();
        if (missing.Length > 0)
            line += " " + I18n.Get("planner.waiting-materials", new { materials = missing });
        int skipped = plan.Entries.Where(e => e.State == EntryState.Blocked).Select(e => e.Tile).Distinct().Count();
        if (skipped > 0)
            line += " " + I18n.Get("planner.skipped", new { count = skipped });
        return line;
    }

    public IEnumerable Approve(JobContext ctx)
    {
        FarmMap map = Map();
        if (this.Read() is not { State: PlanState.Draft } plan)
            throw JobContext.Fail(I18n.Get("planner.need-draft"));
        RequireFarm();
        if (this.unattended() || ctx.NoQuestions)
        {
            ctx.ReportSummary = I18n.Get("planner.wait-for-player");
            ctx.Report["state"] = "draft";
            yield break;
        }

        VerifyDraft();
        var materials = FarmMaterials.For(plan);
        var sources = materials.Sources;
        string missing = materials.MissingText();
        var trees = plan.Entries.Where(e => e.Tree && e.State == EntryState.Waiting)
            .ToDictionary(e => e.Tile, e => map.TreeAt(e.Tile));
        string question = I18n.Get("planner.ask-approve", new
        {
            title = plan.Title,
            place = plan.Entries.Count(e => e.Kind == EntryKind.Place),
            till = plan.Entries.Count(e => e.Kind == EntryKind.Till),
            clear = plan.Entries.Count(e => e.Kind == EntryKind.Clear && e.State == EntryState.Waiting),
            missing = missing.Length > 0 ? missing : I18n.Get("planner.none"),
        });
        if (sources.Length > 0)
            question += " " + I18n.Get("planner.approve-sources", new
            {
                materials = Crafting.DescribeChests(sources.Select(s => s.Source)),
            });

        bool yes = false;
        foreach (object? step in Confirm.Ask(ctx, this.config(), this.helper, Permission.ApprovePlan, question, answer => yes = answer))
            yield return step;
        if (!yes)
            throw JobContext.Fail(I18n.Get("planner.approval-declined"));
        if (trees.Count > 0)
        {
            RequireFarm();
            const int shown = 8;
            string tiles = I18n.List(trees.Keys.Take(shown).Select(t => $"({t.X}, {t.Y})"));
            if (trees.Count > shown)
                tiles = I18n.Get("planner.more-trees", new { tiles, count = trees.Count - shown });
            foreach (object? step in Confirm.Ask(ctx, this.config(), this.helper, Permission.RemovePlanTrees,
                         I18n.Get("planner.ask-trees", new { count = trees.Count, tiles }), answer => yes = answer))
                yield return step;
            if (!yes)
                throw JobContext.Fail(I18n.Get("planner.approval-declined"));
        }

        if (!Available || this.unattended())
            throw JobContext.Fail(I18n.Get("planner.wait-for-player"));
        RequireFarm();
        VerifyDraft();
        if (trees.Any(t => !ReferenceEquals(t.Value, map.TreeAt(t.Key)))
            || !sources.SequenceEqual(FarmMaterials.For(plan).Sources))
            throw JobContext.Fail(I18n.Get("planner.materials-changed"));

        foreach (var tree in trees.Values)
            if (tree != null)
                tree.modData[FarmMap.TreeApprovalKey] = plan.Id.ToString("N");
        foreach (var (output, source) in sources)
            plan.CraftSources.Add(new(output, ChestIds.Stamp(source.Box!), source.Id, source.Quality, source.Count));

        Guid approvalId = Guid.NewGuid();
        plan.ApprovalId = approvalId;
        Game1.player.modData[ApprovalKey] = approvalId.ToString("N");
        plan.State = PlanState.Approved;
        this.Save(plan);
        ctx.Report["state"] = "approved";
        ctx.ReportSummary = I18n.Get("planner.approved", new { title = plan.Title });

        void RequireFarm()
        {
            if (Game1.currentLocation != map.Farm)
                throw JobContext.Fail(I18n.Get("planner.approve-on-farm"));
        }

        void VerifyDraft()
        {
            Recheck(map, plan);
            if (plan.Entries.FirstOrDefault(e => e.State == EntryState.Blocked) is { } blocked)
                throw JobContext.Fail(Reason(blocked));
            if (map.Reachability(plan.Entries.Where(e => e.State == EntryState.Waiting)) is { } failure)
                throw JobContext.Fail(failure);
        }
    }
}
