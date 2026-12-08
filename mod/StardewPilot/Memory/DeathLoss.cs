using System;
using System.Collections.Generic;
using System.Linq;

namespace StardewPilot.Memory;

internal sealed record LostItem(string Name, int Count);
internal sealed record DeathLoss(int? Floor, int Gold, LostItem[] Items)
{
    public string Line()
    {
        string items = this.Items.Length == 0 ? I18n.Get("death.no-items") : I18n.List(this.Items.Select(item =>
            I18n.Get("expedition.quantity", new { item = item.Name, count = item.Count })));
        return I18n.Get(this.Floor.HasValue ? "death.mine-loss" : "death.loss",
            new { floor = this.Floor, gold = this.Gold.ToString("N0"), items });
    }
}

internal sealed class DeathTracker<T> where T : class
{
    private (int Gold, int? Floor, T[] Items)? before;
    private bool penaltySeen;
    public bool Recovering => this.before.HasValue;

    public bool Start(int gold, int? floor, IEnumerable<T> previousLost)
    {
        if (this.Recovering)
            return false;
        this.before = (gold, floor, previousLost.ToArray());
        this.penaltySeen = false;
        return true;
    }

    public void SawPenalty() => this.penaltySeen = true;

    public DeathLoss? Finish(int gold, IEnumerable<T> lost, Func<T, LostItem> describe)
    {
        if (this.before is not { } start)
            return null;
        this.Reset();
        T[] items = lost.ToArray();
        return new DeathLoss(start.Floor, Math.Max(0, start.Gold - gold),
            this.penaltySeen || !Enumerable.SequenceEqual<T>(start.Items, items, ReferenceEqualityComparer.Instance)
                ? items.Select(describe).ToArray() : Array.Empty<LostItem>());
    }

    public void Reset() => this.before = null;
}
