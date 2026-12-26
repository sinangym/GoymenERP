using System.Data;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingSourceVoucherStoreV1
{
    /// <summary>
    /// AG-078: the approver sends the open voucher of an expense claim back. The voucher closes with the reason and keeps its lines; its
    /// document waits for a new separation. Both, the audit event and the command record commit together; nothing reaches the ledger.
    /// </summary>
    public async Task<AccountingSourceVoucherViewV1> ReturnAsync(Guid id, long expectedVersion, string reason, Guid actorId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        if (actorId == Guid.Empty || !Guid.TryParse(metadata.ActorId, out var auditActor) || actorId != auditActor)
            throw Refuse("source_voucher_approval_refused");
        await freshAuthorityFence(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            // Voucher before admission: the order in which a rejected source closes its draft.
            var row = await db.SourceDocumentVoucherDrafts.SingleOrDefaultAsync(x => x.CompanyId == companyId && x.Id == id, cancellationToken)
                ?? throw Refuse("source_voucher_not_found");
            if (expectedVersion < 1 || row.Version != expectedVersion) throw new AccountingVersionConflictException(expectedVersion, row.Version);
            AccountingSourceVoucherReturnRulesV1.RequireReturnable(row.Status, row.DocumentKind);
            AccountingSourceVoucherRulesV1.RequireApproval(row.Status, row.SourceActorId, actorId, sourceCancelled: false);
            var splitKey = AccountingExpenseVatSplitRulesV1.PreparerKey(row.Id);
            AccountingExpenseVatSplitRulesV1.RequireOtherApprover(await db.Commands.AsNoTracking()
                .Where(x => x.CompanyId == companyId && x.CommandName == AccountingExpenseVatSplitRulesV1.PreparerCommand && x.IdempotencyKeyHash == splitKey)
                .Select(x => x.ActorId).SingleOrDefaultAsync(cancellationToken), actorId);
            var admission = await db.SourceDocumentAdmissions.SingleOrDefaultAsync(x => x.CompanyId == companyId
                && x.SourceDocumentId == row.SourceDocumentId, cancellationToken);
            // Without its stored content the document could never be separated again, so the voucher stays open.
            if (admission is not { RequestJson: not null } || admission.VoucherDraftId != row.Id) throw Refuse(AccountingSourceVoucherReturnRulesV1.NotReturnable);
            var lines = await db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(x => x.CompanyId == companyId && x.DraftId == id)
                .OrderBy(x => x.LineNumber).ToListAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            RequireCompany(companyId);

            var now = clock.GetUtcNow();
            var before = View(row, lines, null);
            var version = row.Version;
            row.Status = AccountingSourceVoucherDraftStatusV1.Closed;
            row.ReturnReason = reason;
            row.Version = checked(version + 1);
            row.UpdatedAtUtc = now;
            admission.Status = (int)AccountingSourceDocumentAdmissionStatusV1.Waiting;
            admission.ReasonCode = AccountingSourceDocumentAdmissionReasonsV1.ExpenseVatPending;
            admission.VoucherDraftId = null;
            admission.CorrelationId = metadata.CorrelationId;
            admission.Version = checked(admission.Version + 1);
            admission.UpdatedAtUtc = now;
            var result = View(row, lines, null);
            audit.Enqueue(new AuditEventDraft(companyId, "accounting.source-voucher.returned.v1", "Accounting.SourceVoucher",
                id.ToString("D"), "Return", version, row.Version, AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode,
                metadata.RoleCodes, JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(result, Json), reason, null,
                AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
                metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            if (metadata.Completion?.Invoke(result) is { } command)
                db.Commands.Add(new AccountingCommandRow { CompanyId = companyId, CommandName = command.CommandName,
                    IdempotencyKeyHash = command.IdempotencyKeyHash, ActorId = command.ActorId, PayloadHash = command.RequestHash,
                    ResultJson = command.ResultJson, CorrelationId = command.OriginalCorrelationId, RecordedAtUtc = now });
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return result;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw Refuse(AccountingStoreCodes.ConcurrentChange);
        }
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception))
        {
            db.ChangeTracker.Clear();
            throw Refuse(AccountingStoreCodes.ConcurrentChange);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            db.ChangeTracker.Clear();
            throw;
        }
    }
}
