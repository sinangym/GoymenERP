using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// Q-19 küçük paket (a): the opening cutoff definition of the active company. Every write is one transaction and one
/// <c>SaveChanges</c>: the row, the ADR-011 command attempt and the audit event. Writes run SERIALIZABLE and a change of an
/// approved date reads the company's posted opening journals inside it: an opening journal approval (which reads this row
/// inside its own serializable transaction) and a change of the approved date cannot both commit; the loser gets 1205 and
/// answers <see cref="AccountingStoreCodes.ConcurrentChange"/>.
/// </summary>
public sealed partial class AccountingOpeningCutoffStoreV1(
    AccountingDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider) : IAccountingOpeningCutoffStoreV1
{
    private const string EntityType = "Accounting.OpeningCutoffDate";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<AccountingOpeningCutoffRecordV1?> ReadAsync(CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        var row = await dbContext.OpeningCutoffDates.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.CompanyId == company, cancellationToken);
        return row is null ? null : Restore(row);
    }

    public async Task<AccountingOpeningCutoffRecordV1> ProposeAsync(
        DateOnly cutoffDate,
        long expectedVersion,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        if (cutoffDate == default || expectedVersion < 0 || actor == Guid.Empty || now == default || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("A cutoff date, expected version and server provenance are required.", nameof(cutoffDate));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await dbContext.OpeningCutoffDates
                .SingleOrDefaultAsync(candidate => candidate.CompanyId == company, cancellationToken);
            if ((row?.Version ?? 0) != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, row?.Version ?? 0);
            }

            var current = row is null ? null : Restore(row);
            if (AccountingOpeningCutoffRulesV1.IsUnchanged(current, cutoffDate))
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.Unchanged, "cutoffDate");
            }

            if (AccountingOpeningCutoffRulesV1.ChangesApprovedDate(current, cutoffDate))
            {
                await RequireNoOpeningJournalAsync(company, cancellationToken);
            }

            string before;
            long? versionBefore;
            if (row is null)
            {
                before = "{}";
                versionBefore = null;
                row = new AccountingOpeningCutoffDateRow
                {
                    CompanyId = company,
                    Version = 1,
                    CreatedByUserId = actor,
                    CreatedAtUtc = now,
                };
                dbContext.OpeningCutoffDates.Add(row);
            }
            else
            {
                before = AuditJson(current!);
                versionBefore = row.Version;
                row.Version = checked(row.Version + 1);
            }

            row.Status = AccountingOpeningCutoffStatusesV1.Proposed;
            row.ProposedCutoffDate = cutoffDate;
            row.ProposedByUserId = actor;
            row.ProposedAtUtc = now;
            row.UpdatedByUserId = actor;
            row.UpdatedAtUtc = now;
            await freshAuthorityFence(cancellationToken);
            var record = Restore(row);
            Audit(metadata, row, "accounting.opening-cutoff.proposed.v1", "Propose", versionBefore, row.Version, before,
                AuditJson(record), "Açılış kesim tarihi önerildi; başka bir kişinin onayını bekliyor");
            Complete(metadata, record);
            await SaveAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return record;
        }
        catch
        {
            await RollbackAsync(transaction);
            throw;
        }
    }

    public async Task<AccountingOpeningCutoffRecordV1> ApproveAsync(
        long expectedVersion,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        var company = RequireCompany();
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        if (expectedVersion <= 0 || actor == Guid.Empty || now == default || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Expected version and server provenance are required.", nameof(expectedVersion));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            // Parça 3 (YOL-D259): the activating transition holds finance.opening-cutoff:{company} Exclusive until it ends.
            await HoldActivationLockAsync(company, cancellationToken);
            var row = await dbContext.OpeningCutoffDates
                .SingleOrDefaultAsync(candidate => candidate.CompanyId == company, cancellationToken)
                ?? throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.NoPendingProposal);
            if (row.Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, row.Version);
            }

            if (row.Status != AccountingOpeningCutoffStatusesV1.Proposed)
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.NoPendingProposal);
            }

            if (row.ProposedByUserId == actor)
            {
                throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.SelfApproval);
            }

            var current = Restore(row);
            if (AccountingOpeningCutoffRulesV1.ChangesApprovedDate(current, row.ProposedCutoffDate))
            {
                // Read under SERIALIZABLE: the range stays locked until this approval commits, so an opening journal
                // cannot be posted between this check and the new date.
                await RequireNoOpeningJournalAsync(company, cancellationToken);
            }

            var before = AuditJson(current);
            var versionBefore = row.Version;
            var change = row.CutoffDate is not null;
            row.CutoffDate = row.ProposedCutoffDate;
            row.Status = AccountingOpeningCutoffStatusesV1.Approved;
            row.ApprovedByUserId = actor;
            row.ApprovedAtUtc = now;
            row.ApprovedProposedByUserId = row.ProposedByUserId;
            row.Version = checked(row.Version + 1);
            row.UpdatedByUserId = actor;
            row.UpdatedAtUtc = now;
            await freshAuthorityFence(cancellationToken);
            var record = Restore(row);
            Audit(metadata, row, change ? "accounting.opening-cutoff.changed.v1" : "accounting.opening-cutoff.approved.v1",
                change ? "ApproveChange" : "Approve", versionBefore, row.Version, before, AuditJson(record),
                change
                    ? "Açılış kesim tarihinin değişikliği onaylandı ve etkinleşti"
                    : "Açılış kesim tarihi onaylandı ve etkinleşti");
            Complete(metadata, record);
            await SaveAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return record;
        }
        catch
        {
            await RollbackAsync(transaction);
            throw;
        }
    }

    /// <summary>An approved opening journal of the company in any currency (its reversal is closed, OPEN-ACF-1).</summary>
    private async Task RequireNoOpeningJournalAsync(Guid company, CancellationToken cancellationToken)
    {
        if (await dbContext.Journals.AsNoTracking().AnyAsync(row => row.CompanyId == company
                && row.Kind == (int)JournalKind.Original && row.PostingPurpose == AccountingOpeningJournalV1.PostingPurpose,
                cancellationToken))
        {
            throw new AccountingOpeningCutoffRefusalException(AccountingOpeningCutoffCodesV1.OpeningJournalPosted);
        }
    }

    internal static AccountingOpeningCutoffRecordV1 Restore(AccountingOpeningCutoffDateRow row) =>
        new(row.CompanyId, row.CutoffDate, row.Status, row.ProposedCutoffDate, row.ProposedByUserId, row.ProposedAtUtc,
            row.ApprovedByUserId, row.ApprovedAtUtc, row.ApprovedProposedByUserId, row.Version, row.CreatedByUserId,
            row.CreatedAtUtc, row.UpdatedByUserId, row.UpdatedAtUtc);

    private async Task RollbackAsync(IDbContextTransaction transaction)
    {
        try
        {
            // A 1205 victim's transaction is already gone on the server; the rollback then has nothing to undo.
            if (transaction.GetDbTransaction() is not SqlTransaction { Connection: null })
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }
        }
        finally
        {
            dbContext.ChangeTracker.Clear();
        }
    }

    private void Complete(AccountingCommandMetadata metadata, AccountingOpeningCutoffRecordV1 record)
    {
        var completion = metadata.Completion?.Invoke(record)
            ?? throw new InvalidOperationException("Opening cutoff writes require an atomic command completion.");
        dbContext.Commands.Add(new AccountingCommandRow
        {
            CompanyId = companyContext.CompanyId,
            CommandName = completion.CommandName,
            IdempotencyKeyHash = completion.IdempotencyKeyHash,
            ActorId = completion.ActorId,
            PayloadHash = completion.RequestHash,
            ResultJson = completion.ResultJson,
            CorrelationId = completion.OriginalCorrelationId,
            RecordedAtUtc = timeProvider.GetUtcNow(),
        });
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "Another write changed the opening cutoff definition first; nothing was stored.", exception);
        }
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception)
            || exception is DbUpdateException && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The opening cutoff definition or the command key was won by another write; nothing was stored.", exception);
        }
        catch (DbUpdateException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable,
                "The opening cutoff write provider failed; no terminal command answer was stored.", exception);
        }
    }

    private void Audit(
        AccountingCommandMetadata metadata,
        AccountingOpeningCutoffDateRow row,
        string eventType,
        string operation,
        long? versionBefore,
        long versionAfter,
        string before,
        string after,
        string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            row.CompanyId,
            eventType,
            EntityType,
            row.CompanyId.ToString("D"),
            operation,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            metadata.ActorId,
            metadata.PermissionCode,
            metadata.RoleCodes,
            before,
            after,
            reason,
            null,
            AuditAiInvolvement.None,
            null,
            metadata.SourceChannel,
            metadata.ClientIpAddress,
            metadata.UserAgent,
            metadata.CorrelationId,
            metadata.CausationId,
            metadata.IdempotencyKey));

    private Guid RequireCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch,
                "The opening cutoff definition requires the active company context.");
        }

        return companyContext.CompanyId;
    }

    private static void RequireMetadata(AccountingCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(metadata.ActorId) || string.IsNullOrWhiteSpace(metadata.PermissionCode)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel) || metadata.RoleCodes is null)
        {
            throw new ArgumentException("Opening cutoff writes require actor, permission, correlation and idempotency metadata.",
                nameof(metadata));
        }
    }

    private static string AuditJson(AccountingOpeningCutoffRecordV1 record) =>
        JsonSerializer.Serialize(new
        {
            cutoffDate = record.CutoffDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            record.Status,
            proposedCutoffDate = record.ProposedCutoffDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            record.ProposedByUserId,
            record.ApprovedByUserId,
            record.ApprovedProposedByUserId,
            version = record.Version.ToString(CultureInfo.InvariantCulture),
        }, Json);
}
