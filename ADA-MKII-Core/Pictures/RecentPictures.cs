using System.Collections.Concurrent;
using ADA_MKII_Core.Contracts;

namespace ADA_MKII_Core.Pictures;

/// <summary>
/// The last picture each account showed ADA, for a few minutes, so that a
/// follow-up question can go back to it.
///
/// Memory only: pictures are never written to the database or to disk. One per
/// account, so this cannot grow with use.
/// </summary>
public sealed class RecentPictures(TimeProvider clock)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ConcurrentDictionary<Guid, Entry> _pictures = new();

    public void Keep(Guid accountId, Guid conversationId, Picture picture)
    {
        var entry = new Entry(conversationId, picture);
        _pictures[accountId] = entry;

        // Really removed when its time is up, not just ignored if asked for.
        entry.Expiry = clock.CreateTimer(
            _ =>
            {
                _pictures.TryRemove(new KeyValuePair<Guid, Entry>(accountId, entry));
                entry.Expiry?.Dispose();
            },
            state: null,
            Lifetime,
            Timeout.InfiniteTimeSpan);
    }

    public Picture? Find(Guid accountId, Guid conversationId) =>
        _pictures.TryGetValue(accountId, out var entry) && entry.ConversationId == conversationId ? entry.Picture : null;

    private sealed class Entry(Guid conversationId, Picture picture)
    {
        public Guid ConversationId { get; } = conversationId;

        public Picture Picture { get; } = picture;

        public ITimer? Expiry { get; set; }
    }
}
