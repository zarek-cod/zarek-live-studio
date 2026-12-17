namespace Zarek.Live.Core;

public record Counters(long Received = 0, long Processed = 0, long Duplicate = 0, long Invalid = 0,
    long Overflow = 0, long Comments = 0, long Gifts = 0, long Joins = 0, long Follows = 0,
    long Shares = 0, long Likes = 0, long? Viewers = null)
{
    public long Discarded => Duplicate + Invalid + Overflow;
}

public sealed class EventBuffer(int capacity = 2048)
{
    private readonly object gate = new();
    private readonly Queue<LiveEvent> pending = new();
    private readonly Dictionary<string, StreakProgress> streaks = new(StringComparer.Ordinal);
    private readonly Queue<string> streakOrder = new();
    private readonly HashSet<string> ids = new(StringComparer.Ordinal);
    private readonly Queue<string> idOrder = new();
    private const int RetainedKeys = 8192;
    private Counters counters = new();

    private record StreakProgress(long Quantity, bool Final);

    public Counters Snapshot
    {
        get { lock (gate) return counters; }
    }

    public void Reset()
    {
        lock (gate)
        {
            pending.Clear();
            streaks.Clear();
            streakOrder.Clear();
            ids.Clear();
            idOrder.Clear();
            counters = new();
        }
    }

    public void Invalid()
    {
        lock (gate)
            counters = counters with { Received = counters.Received + 1, Invalid = counters.Invalid + 1 };
    }

    public void Add(LiveEvent liveEvent, bool local = false)
    {
        lock (gate)
        {
            if (!local)
            {
                counters = counters with { Received = counters.Received + 1 };
                if (!TrackId(liveEvent.Id) || !AcceptStreak(liveEvent.Payload))
                {
                    counters = counters with { Duplicate = counters.Duplicate + 1 };
                    return;
                }
                Count(liveEvent.Payload, liveEvent.Type);
            }
            if (pending.Count == capacity)
            {
                pending.Dequeue();
                counters = counters with { Overflow = counters.Overflow + 1 };
            }
            pending.Enqueue(liveEvent);
        }
    }

    private bool TrackId(string id)
    {
        if (!ids.Add(id))
            return false;
        idOrder.Enqueue(id);
        if (idOrder.Count > RetainedKeys)
            ids.Remove(idOrder.Dequeue());
        return true;
    }

    private bool AcceptStreak(EventPayload payload)
    {
        if (payload is not GiftPayload { StreakId: { } id } gift)
            return true;
        if (streaks.TryGetValue(id, out var prior))
        {
            if (prior.Final || (!gift.Final && prior.Quantity >= gift.Quantity))
                return false;
        }
        else
        {
            streakOrder.Enqueue(id);
            if (streakOrder.Count > RetainedKeys)
                streaks.Remove(streakOrder.Dequeue());
        }
        streaks[id] = new(gift.Quantity, gift.Final);
        return true;
    }

    private void Count(EventPayload payload, EventType type)
    {
        counters = counters with { Processed = counters.Processed + 1 };
        counters = type switch
        {
            EventType.Comment => counters with { Comments = counters.Comments + 1 },
            EventType.Gift when payload is GiftPayload { Final: true } gift =>
                counters with { Gifts = SaturatingAdd(counters.Gifts, gift.Quantity) },
            EventType.Join => counters with { Joins = counters.Joins + 1 },
            EventType.Follow => counters with { Follows = counters.Follows + 1 },
            EventType.Share => counters with { Shares = counters.Shares + 1 },
            EventType.Like when payload is LikePayload like =>
                counters with { Likes = SaturatingAdd(counters.Likes, like.Count) },
            EventType.Viewers when payload is ViewersPayload viewers => counters with { Viewers = viewers.Count },
            _ => counters
        };
    }

    private static long SaturatingAdd(long first, long second) => first + Math.Min(second, long.MaxValue - first);

    public List<LiveEvent> Take(int max)
    {
        lock (gate)
        {
            var result = new List<LiveEvent>(Math.Min(max, pending.Count));
            while (result.Count < max && pending.TryDequeue(out var item))
                result.Add(item);
            return result;
        }
    }
}
