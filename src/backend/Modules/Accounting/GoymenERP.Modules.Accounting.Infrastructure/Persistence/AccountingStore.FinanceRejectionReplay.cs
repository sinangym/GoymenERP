using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// S9b / FNS-D227/D229: the durable progress of the one-time re-read of Finance's outbox. One row per company; the position
/// moves only from the position the caller read (optimistic, serializable), so two instances never both advance past
/// the same page and a crash before the move re-reads that page (its events are handled idempotently by event id).
/// </summary>
public sealed partial class AccountingStore : IAccountingFinanceRejectionReplayStoreV1
{
    private const string FinanceRejectionReplayEntityType = "Accounting.FinanceRejectionReplay";
    private const string FinanceRejectionReplayActor = "inbox." + AccountingFinanceRejectionReversalInboxV1.ConsumerName + ".replay";

    public async Task<AccountingFinanceRejectionReplayStateV1> ReadReplayAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        RequireCompany(companyId);
        var row = await dbContext.FinanceRejectionReplays.AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        RequireCompany(companyId);
        return row is null ? new(null, false) : new(row.Position, row.CompletedAtUtc is not null);
    }

    public async Task AdvanceReplayAsync(Guid companyId, string? expectedPosition, string? nextPosition, int read, int handled,
        IReadOnlyList<AccountingFinanceRejectionReplayRefusalV1> refused, bool reachedEnd, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(refused);
        RequireCompany(companyId);
        if (read < 0 || handled < 0 || handled + refused.Count > read || nextPosition is { Length: 0 or > 256 })
            throw new ArgumentException("Yeniden okuma sayaçları veya konumu geçersiz.");
        if (dbContext.ChangeTracker.HasChanges() || dbContext.Database.CurrentTransaction is not null || ownedNormalApproval is not null)
            throw new InvalidOperationException("Finans ret yeniden okuması başka bir bekleyen yazıyla birleştirilemez.");

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await dbContext.FinanceRejectionReplays.SingleOrDefaultAsync(cancellationToken);
            RequireCompany(companyId);
            if (row?.Position != expectedPosition)
                throw new AccountingFinanceRejectionReplayRaceException("Finans ret yeniden okumasını başka bir örnek ilerletti.");
            var now = timeProvider.GetUtcNow();
            var firstCompletion = false;
            if (row is null)
            {
                row = new AccountingFinanceRejectionReplayRow { CompanyId = companyId, StartedAtUtc = now };
                dbContext.FinanceRejectionReplays.Add(row);
            }
            row.Position = nextPosition ?? expectedPosition;
            row.ReadCount = checked(row.ReadCount + read);
            row.HandledCount = checked(row.HandledCount + handled);
            row.RefusedCount = checked(row.RefusedCount + refused.Count);
            if (reachedEnd && row.CompletedAtUtc is null)
            {
                row.CompletedAtUtc = now;
                firstCompletion = true;
            }
            row.UpdatedAtUtc = now;
            foreach (var refusal in refused)
                auditEvents.Enqueue(ReplayAudit(companyId, refusal.EventId.ToString("D"), "accounting.finance-rejection-replay.refused.v1",
                    "Refuse", JsonSerializer.Serialize(new { refusal.EventId, refusal.EventType, refusal.Code }, Json),
                    "Yeniden okunan Finans ret olayı kalıcı olarak reddedildi (dağıtıcının zehirli kaydıyla aynı karar)."));
            if (firstCompletion)
                auditEvents.Enqueue(ReplayAudit(companyId, companyId.ToString("D"), "accounting.finance-rejection-replay.completed.v1",
                    "Complete", JsonSerializer.Serialize(new { row.Position, row.ReadCount, row.HandledCount, row.RefusedCount }, Json),
                    "Canlı öncesi Finans ret olayları tek seferlik yeniden okundu (FNS-D227/D229)."));
            await SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is AccountingStoreException { Code: AccountingStoreCodes.ConcurrentChange }
            || exception is DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } }
            || IsPeriodTransactionDeadlock(exception))
        {
            await RollbackQuietlyAsync(transaction);
            throw new AccountingFinanceRejectionReplayRaceException("Finans ret yeniden okuması başka bir yazmayla çakıştı.");
        }
        catch
        {
            await RollbackQuietlyAsync(transaction);
            throw;
        }
    }

    private static AuditEventDraft ReplayAudit(Guid companyId, string entityId, string eventType, string operation, string afterJson,
        string reason) =>
        new(companyId, eventType, FinanceRejectionReplayEntityType, entityId, operation, null, null, AuditActorTypes.System,
            FinanceRejectionReplayActor, FinanceRejectionReplayActor, [], "{}", afterJson, reason, null, AuditAiInvolvement.None, null,
            SourceChannels.System, null, null, "replay-" + companyId.ToString("N"), null, "replay-" + entityId);
}
