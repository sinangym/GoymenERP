using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Work.Infrastructure.Outbox;

/// <summary>
/// Background loop around <see cref="WorkOutboxDispatcher"/>; only registered when the flag is on. AG-064: while a declared event has
/// no registered consumer it does not start at all (no cursor moves, no event is lost); the rest of the application runs.
/// </summary>
internal sealed class WorkOutboxDispatcherHostedService(
    WorkOutboxDispatcher dispatcher,
    WorkOutboxRegistry registry,
    TimeProvider time,
    ILogger<WorkOutboxDispatcherHostedService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (registry.EventsWithoutConsumer() is { Count: > 0 } missing)
        {
            logger.LogError("Outbox dispatcher is not started: no consumer is registered for {Events}.",
                string.Join(", ", missing.Select(item => $"{item.SourceName}/{item.EventType} v{item.SchemaVersion}")));
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var summary = await dispatcher.RunOnceAsync(stoppingToken);
                if (summary.Delivered + summary.Retrying + summary.Poisoned > 0)
                {
                    logger.LogInformation(
                        "Outbox dispatch cycle: delivered {Delivered}, retrying {Retrying}, poisoned {Poisoned}.",
                        summary.Delivered, summary.Retrying, summary.Poisoned);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Outbox dispatch cycle failed; it will be retried.");
            }

            try
            {
                await Task.Delay(dispatcher.PollInterval, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
