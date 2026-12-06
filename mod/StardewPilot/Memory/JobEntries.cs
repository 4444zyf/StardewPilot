using System;
using System.Collections.Generic;

namespace StardewPilot.Memory;

internal sealed record JobEntry<TArgs>(int GameTime, DateTime RealTime, DateTime RealEnd, string Job, TArgs Args, string Outcome, string Summary)
{
    public string? Label { get; init; }
}

/// <summary>The day record retains the first 200 jobs; the timeline keeps every event.</summary>
internal sealed class JobEntries<TArgs>
{
    private const int Limit = 200;
    private readonly List<JobEntry<TArgs>> entries = new();

    public IReadOnlyList<JobEntry<TArgs>> Entries => this.entries;
    public int Dropped { get; private set; }

    public void Add(JobEntry<TArgs> entry)
    {
        if (this.entries.Count < Limit)
            this.entries.Add(entry);
        else
            this.Dropped++;
    }

    public void Clear()
    {
        this.entries.Clear();
        this.Dropped = 0;
    }
}
