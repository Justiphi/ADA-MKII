using System.Collections.Concurrent;
using System.Threading.Channels;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Workshop;

/// <summary>
/// The workshops open right now, on any device, and what each is showing.
///
/// Singleton and in memory, like <see cref="Pc.PcHub"/>: a connection does not
/// outlive the process, and the designs themselves are in the database. Every
/// method takes the account, so one user never hears of another's work.
/// </summary>
public sealed class DesignHub(TimeProvider clock)
{
    private readonly ConcurrentDictionary<Guid, DesignWatcher> _watchers = new();

    public DesignWatcher Watch(Guid accountId, Guid? open)
    {
        var watcher = new DesignWatcher(accountId, open, clock.GetUtcNow());
        _watchers[watcher.Id] = watcher;
        return watcher;
    }

    public void Leave(DesignWatcher watcher)
    {
        ArgumentNullException.ThrowIfNull(watcher);
        _watchers.TryRemove(watcher.Id, out _);
    }

    /// <summary>The workshop used most recently, or null when none is open.</summary>
    public DesignWatcher? Current(Guid accountId) =>
        Of(accountId).Where(w => w.Open is not null).MaxBy(w => w.LastUsed);

    public void Publish(Guid accountId, DesignEvent change)
    {
        ArgumentNullException.ThrowIfNull(change);

        foreach (var watcher in Of(accountId))
        {
            watcher.Tell(change, clock.GetUtcNow());
        }
    }

    /// <summary>
    /// Records what is picked out. Kept only by workshops showing that design, so
    /// "this" cannot mean a part of something else.
    /// </summary>
    public void Select(Guid accountId, DesignSelection selection)
    {
        ArgumentNullException.ThrowIfNull(selection);

        foreach (var watcher in Of(accountId).Where(w => w.Open == selection.DesignId))
        {
            watcher.Select(selection.Part, clock.GetUtcNow());
        }
    }

    private IEnumerable<DesignWatcher> Of(Guid accountId) => _watchers.Values.Where(w => w.AccountId == accountId);
}

/// <summary>One open workshop, for as long as its stream is.</summary>
public sealed class DesignWatcher(Guid accountId, Guid? open, DateTimeOffset now)
{
    // Every event carries the whole design, so a slow screen can safely miss some.
    private readonly Channel<DesignEvent> _events = Channel.CreateBounded<DesignEvent>(
        new BoundedChannelOptions(16) { FullMode = BoundedChannelFullMode.DropOldest });

    internal Guid Id { get; } = Guid.NewGuid();

    public Guid AccountId { get; } = accountId;

    /// <summary>The design on screen.</summary>
    public Guid? Open { get; private set; } = open;

    /// <summary>The part picked out, by name.</summary>
    public string? Selected { get; private set; }

    public DateTimeOffset LastUsed { get; private set; } = now;

    public ChannelReader<DesignEvent> Events => _events.Reader;

    internal void Tell(DesignEvent change, DateTimeOffset at)
    {
        if (change.Deleted && change.DesignId == Open)
        {
            Open = null;
            Selected = null;
        }
        else if (change.Follow && change.DesignId != Open)
        {
            Open = change.DesignId;
            Selected = null;
        }

        if (change.DesignId == Open)
        {
            LastUsed = at;
        }

        _events.Writer.TryWrite(change);
    }

    internal void Select(string? part, DateTimeOffset at)
    {
        Selected = part;
        LastUsed = at;
    }
}
