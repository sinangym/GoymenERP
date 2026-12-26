using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Modules.Accounting.Infrastructure;

/// <summary>What one run of the re-read did (summed over companies).</summary>
public sealed record AccountingFinanceRejectionReplaySummaryV1(int Companies, int Completed, int Failed, int Read, int Handled,
    int Refused)
{
    /// <summary>Every walked active company reached the end of the outbox in this run.</summary>
    public bool AllCompleted => Failed == 0 && Completed == Companies;
}

/// <summary>
/// S9b / FNS-D227/D229: the one-time re-read of Finance's outbox. The Work dispatcher keeps one cursor per source and skips
/// an event nobody subscribed to when it passed ("Unrouted"), so rejection events stored before
/// <see cref="AccountingFinanceRejectionReversalInboxV1.ConsumerName"/> subscribed to them would never arrive. Per active
/// company this reads the registered <c>finance.outbox.v1</c> source through its read-only port (<see cref="IOutboxSourceV1"/>,
/// never a Finance table) page by page from the start, hands every rejection event the consumer reads to the same consumer
/// (idempotent by event id, so the dispatcher and this re-read may both deliver one event) and records its progress in
/// Accounting after each page. A page is re-read after a crash or a cancellation; completion is recorded only when a page
/// shorter than the page size (the end) was handled. Later runs continue from the stored position, which also catches a
/// rejection event an older host instance skipped during a rolling deployment. A refusal the consumer marks permanent is
/// recorded (audit + count) as the dispatcher would poison it; any other failure stops the company without moving its
/// position. No permission, role or setting is added: the host runs it only where the dispatcher itself is enabled.
/// </summary>
public sealed class AccountingFinanceRejectionReplayV1(IServiceScopeFactory scopes, ILogger<AccountingFinanceRejectionReplayV1> logger)
{
    public async Task<AccountingFinanceRejectionReplaySummaryV1> RunOnceAsync(int pageSize, CancellationToken cancellationToken)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
        IReadOnlyList<Guid> companyIds;
        await using (var directoryScope = scopes.CreateAsyncScope())
        {
            var directory = directoryScope.ServiceProvider.GetService<IOutboxCompanyDirectoryV1>();
            if (directory is null)
            {
                logger.LogWarning("Finance rejection re-read has no company directory; nothing is read.");
                return new(0, 0, 0, 0, 0, 0);
            }
            companyIds = await directory.ListCompanyIdsAsync(cancellationToken);
        }

        int companies = 0, completed = 0, failed = 0, read = 0, handled = 0, refused = 0;
        foreach (var companyId in companyIds.Distinct())
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (companyId == Guid.Empty) continue;
            try
            {
                var outcome = await RunCompanyAsync(companyId, pageSize, cancellationToken);
                if (outcome is null) continue;
                companies++;
                read += outcome.Value.Read;
                handled += outcome.Value.Handled;
                refused += outcome.Value.Refused;
                completed++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception exception)
            {
                companies++;
                failed++;
                logger.LogError(exception, "Finance rejection re-read failed for company {CompanyId}; retried from its stored position.",
                    companyId);
            }
        }

        return new(companies, completed, failed, read, handled, refused);
    }

    /// <summary>Null when the company is not active (not walked, as the dispatcher delivers no business event to it).</summary>
    private async Task<(int Read, int Handled, int Refused)?> RunCompanyAsync(Guid companyId, int pageSize, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        services.GetRequiredService<ICompanyContext>().Set(companyId);
        var lifecycle = await services.GetRequiredService<ICompanyLifecycleReadPortV1>().ReadAsync(companyId, cancellationToken)
            ?? throw new InvalidOperationException("Company lifecycle unavailable; the re-read waits.");
        if (lifecycle.CompanyId != companyId || lifecycle.Version < 1)
            throw new InvalidOperationException("Company lifecycle contract mismatch; the re-read waits.");
        if (lifecycle.State != CompanyLifecycleStateV1.Active) return null;

        var sources = services.GetServices<IOutboxSourceV1>()
            .Where(x => x.SourceName == AccountingFinanceRejectionReversalInboxV1.SourceName).ToArray();
        if (sources.Length != 1)
            throw new InvalidOperationException("Finance outbox source is not registered exactly once; the re-read waits.");
        var source = sources[0];
        var store = services.GetRequiredService<IAccountingFinanceRejectionReplayStoreV1>();
        var consumer = services.GetRequiredService<AccountingFinanceRejectionReversalInboxConsumerV1>();
        var state = await store.ReadReplayAsync(companyId, cancellationToken);
        var position = state.Position;
        int totalRead = 0, totalHandled = 0, totalRefused = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var page = await source.ReadAfterAsync(position, pageSize, cancellationToken)
                ?? throw new InvalidOperationException("Finance outbox source returned no page.");
            if (page.Count > pageSize)
                throw new InvalidOperationException("Finance outbox source returned more messages than requested.");
            var handled = 0;
            var refusals = new List<AccountingFinanceRejectionReplayRefusalV1>();
            string? last = position;
            foreach (var message in page)
            {
                if (message is null || string.IsNullOrWhiteSpace(message.Position) || message.Position.Length > 256)
                    throw new InvalidOperationException("Finance outbox source returned a message without a usable position.");
                if (message.SourceName == AccountingFinanceRejectionReversalInboxV1.SourceName
                    && AccountingFinanceRejectionReversalInboxV1.ReReads(message.SourceName, message.EventType, message.SchemaVersion))
                {
                    try
                    {
                        await consumer.HandleAsync(new WorkInboxEventV1(message.SourceName, message.MessageId, message.CompanyId,
                            message.EventType, message.SchemaVersion, message.PayloadJson, message.OccurredAtUtc, message.CorrelationId,
                            message.CausationId), cancellationToken);
                        handled++;
                    }
                    catch (OutboxPermanentFailureException refusal)
                    {
                        refusals.Add(new(message.MessageId, message.EventType, refusal.Code));
                        logger.LogError("Finance rejection event {EventId} was refused during the re-read: {Code}.",
                            message.MessageId, refusal.Code);
                    }
                }
                last = message.Position;
            }

            var reachedEnd = page.Count < pageSize;
            await store.AdvanceReplayAsync(companyId, position, last, page.Count, handled, refusals, reachedEnd, cancellationToken);
            totalRead += page.Count;
            totalHandled += handled;
            totalRefused += refusals.Count;
            position = last;
            if (reachedEnd) return (totalRead, totalHandled, totalRefused);
        }
    }
}
