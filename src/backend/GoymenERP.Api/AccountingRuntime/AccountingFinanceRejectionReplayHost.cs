using GoymenERP.BuildingBlocks.OpenApi;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Work.Infrastructure.Outbox;

namespace GoymenERP.Api.AccountingRuntime;

/// <summary>
/// S9b / FNS-D227/D229: runs Accounting's one-time re-read of Finance rejection events in the host. It is registered only
/// where the Work outbox dispatcher itself is enabled (<c>Work:OutboxDispatcher:Enabled</c>, the existing human gate) and
/// uses the dispatcher's own batch size and poll interval: no new setting, permission, role or grant. It never runs during
/// OpenAPI document generation. It stops once every active company reached the end of Finance's outbox in one run; a
/// failed company is retried after the poll interval from its stored position.
/// </summary>
internal static class AccountingFinanceRejectionReplayHost
{
    public static IServiceCollection AddAccountingFinanceRejectionReplay(this IServiceCollection services, IConfiguration configuration)
        => services.AddAccountingFinanceRejectionReplay(configuration, OpenApiDocumentGenerationMode.IsActive);

    /// <summary>
    /// Test seam: <paramref name="documentGeneration"/> can only further restrict registration. The real
    /// <see cref="OpenApiDocumentGenerationMode.IsActive"/> gate is still checked inside, so passing <c>false</c> during
    /// document generation registers nothing.
    /// </summary>
    internal static IServiceCollection AddAccountingFinanceRejectionReplay(this IServiceCollection services,
        IConfiguration configuration, bool documentGeneration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);
        var options = new WorkOutboxDispatcherOptions();
        configuration.GetSection(WorkOutboxDispatcherOptions.SectionName).Bind(options);
        if (!options.Enabled) return services;
        if (options.BatchSize is not > 0 || options.PollInterval is not { } poll || poll <= TimeSpan.Zero)
            throw new InvalidOperationException(
                $"{WorkOutboxDispatcherOptions.SectionName} is enabled without a positive BatchSize and PollInterval.");
        // Reviewed OpenAPI build-time shape (PlatformTenantQueryFilterBypassGuardTests): the hosted service and its
        // schedule exist only outside document generation, like the Identity, Work and idempotency hosted services.
        if (documentGeneration) return services;
        if (!OpenApiDocumentGenerationMode.IsActive)
        {
            services.AddHostedService<AccountingFinanceRejectionReplayHostedService>();
            services.AddSingleton(new AccountingFinanceRejectionReplaySchedule(options.BatchSize.Value, poll));
        }

        return services;
    }
}

internal sealed record AccountingFinanceRejectionReplaySchedule(int PageSize, TimeSpan RetryAfter);

internal sealed class AccountingFinanceRejectionReplayHostedService(AccountingFinanceRejectionReplayV1 replay,
    AccountingFinanceRejectionReplaySchedule schedule, TimeProvider time, ILogger<AccountingFinanceRejectionReplayHostedService> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var summary = await replay.RunOnceAsync(schedule.PageSize, stoppingToken);
                logger.LogInformation(
                    "Finance rejection re-read: companies {Companies}, completed {Completed}, failed {Failed}, read {Read}, handled {Handled}, refused {Refused}.",
                    summary.Companies, summary.Completed, summary.Failed, summary.Read, summary.Handled, summary.Refused);
                if (summary.AllCompleted) return;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Finance rejection re-read failed; it will be retried.");
            }

            try
            {
                await Task.Delay(schedule.RetryAfter, time, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }
}
