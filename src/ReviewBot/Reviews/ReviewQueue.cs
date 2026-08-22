using System.Collections.Concurrent;
using System.Threading.Channels;

namespace ReviewBot.Reviews;

/// <summary>
/// In-process queue between the webhook endpoint (which must answer GitHub within 10s)
/// and the background worker that does the slow work. De-duplicates by PR + head SHA,
/// so redeliveries and duplicate events don't produce duplicate reviews.
/// </summary>
public sealed class ReviewQueue
{
    private readonly Channel<ReviewJob> _channel = Channel.CreateBounded<ReviewJob>(
        new BoundedChannelOptions(500) { FullMode = BoundedChannelFullMode.DropWrite, SingleReader = false });

    private readonly ConcurrentDictionary<string, DateTimeOffset> _seen = new();
    private static readonly TimeSpan SeenTtl = TimeSpan.FromHours(6);

    public ChannelReader<ReviewJob> Reader => _channel.Reader;

    /// <returns>false if this PR/commit was already queued recently or the queue is full.</returns>
    public bool TryEnqueue(ReviewJob job)
    {
        Prune();
        if (!_seen.TryAdd(job.Key, DateTimeOffset.UtcNow)) return false;
        if (_channel.Writer.TryWrite(job)) return true;
        _seen.TryRemove(job.Key, out _);
        return false;
    }

    /// <summary>Allows a job to be retried later (e.g. after a failure).</summary>
    public void Forget(ReviewJob job) => _seen.TryRemove(job.Key, out _);

    private void Prune()
    {
        var cutoff = DateTimeOffset.UtcNow - SeenTtl;
        foreach (var (key, at) in _seen)
            if (at < cutoff) _seen.TryRemove(key, out _);
    }
}
