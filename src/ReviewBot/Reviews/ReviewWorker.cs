namespace ReviewBot.Reviews;

/// <summary>Drains the review queue with a small, fixed degree of parallelism.</summary>
public sealed class ReviewWorker(ReviewQueue queue, IServiceScopeFactory scopes, ILogger<ReviewWorker> logger) : BackgroundService
{
    private const int Concurrency = 3;

    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.WhenAll(Enumerable.Range(0, Concurrency).Select(_ => RunLoopAsync(stoppingToken)));

    private async Task RunLoopAsync(CancellationToken ct)
    {
        await foreach (var job in queue.Reader.ReadAllAsync(ct))
        {
            using var scope = scopes.CreateScope();
            using var _ = logger.BeginScope(new Dictionary<string, object> { ["Delivery"] = job.DeliveryId, ["Pr"] = job.Key });
            try
            {
                await scope.ServiceProvider.GetRequiredService<ReviewService>().RunAsync(job, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                // Let a webhook redelivery (or the next push) retry this commit.
                queue.Forget(job);
                logger.LogError(ex, "Review failed for {Job}", job.Key);
            }
        }
    }
}
