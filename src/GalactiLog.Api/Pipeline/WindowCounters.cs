namespace GalactiLog.Api.Pipeline;

// Fixed-window counters held in memory, the port of the web application's Redis counters
// (api/v1/deps.py): a bucket starts its window at its first hit and forgets itself when the
// window ends. A burst straddling a window boundary can therefore reach twice the limit, which
// is the web's behaviour too.
//
// One lock for the lot. A request takes it at most three times for a dictionary lookup each,
// against a ceiling of two requests a second per key.
internal sealed class WindowCounters(TimeProvider time, TimeSpan window)
{
    // Past this many buckets a hit first drops the expired ones, so a client cycling source
    // addresses cannot grow the table without bound.
    private const int SweepThreshold = 1024;

    private readonly Lock _gate = new();
    private readonly Dictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);

    /// <summary>Counts one hit. True once the bucket has taken more than
    /// <paramref name="limit"/> hits in its window.</summary>
    public bool Hit(string name, int limit)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            if (_buckets.Count >= SweepThreshold)
            {
                Sweep(now);
            }

            if (!_buckets.TryGetValue(name, out var bucket) || now >= bucket.Expires)
            {
                bucket = new Bucket(now + window, 0);
            }

            bucket = bucket with { Count = bucket.Count + 1 };
            _buckets[name] = bucket;
            return bucket.Count > limit;
        }
    }

    /// <summary>Whether the bucket has taken more than <paramref name="limit"/> hits in its
    /// window, without counting against it.</summary>
    public bool IsSpent(string name, int limit)
    {
        var now = time.GetUtcNow();
        lock (_gate)
        {
            return _buckets.TryGetValue(name, out var bucket) && now < bucket.Expires && bucket.Count > limit;
        }
    }

    internal int BucketCount
    {
        get { lock (_gate) return _buckets.Count; }
    }

    private void Sweep(DateTimeOffset now)
    {
        foreach (var expired in _buckets.Where(pair => now >= pair.Value.Expires).Select(pair => pair.Key).ToList())
        {
            _buckets.Remove(expired);
        }
    }

    private readonly record struct Bucket(DateTimeOffset Expires, int Count);
}
