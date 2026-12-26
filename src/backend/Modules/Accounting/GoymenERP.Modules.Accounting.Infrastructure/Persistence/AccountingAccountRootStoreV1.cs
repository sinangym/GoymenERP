using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// YOL-D151 / kural: the account-root rows of the active company, the control-account store's pattern
/// (<see cref="AccountingSubledgerControlAccountStoreV1"/>): one transaction and one <c>SaveChanges</c> per write (row,
/// ADR-011 attempt, audit); create and every active/passive request store a waiting change that only another person
/// approves (also a check constraint). One active row per root code is a filtered unique index.
/// </summary>
public sealed class AccountingAccountRootStoreV1(
    AccountingDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider) : IAccountingAccountRootStoreV1
{
    private const string EntityType = "Accounting.AccountRoot";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AccountingAccountRootRecordV1>> ListAsync(CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var rows = await dbContext.AccountRoots.AsNoTracking()
            .OrderBy(row => row.RootCode).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(Restore)];
    }

    public async Task<AccountingAccountRootRecordV1> CreateAsync(
        Guid id,
        string rootCode,
        string rootClass,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        if (id == Guid.Empty || !AccountingAccountRootClassesV1.IsValidRootCode(rootCode)
            || !AccountingAccountRootClassesV1.IsKnown(rootClass) || actor == Guid.Empty || now == default
            || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("A validated root row and server provenance are required.", nameof(id));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            await RequireUndefinedAsync(rootCode, null, cancellationToken);
            var row = new AccountingAccountRootRow
            {
                CompanyId = companyContext.CompanyId,
                Id = id,
                RootCode = rootCode,
                RootClass = rootClass,
                IsActive = false,
                Version = 1,
                CreatedByUserId = actor,
                CreatedAtUtc = now,
                UpdatedByUserId = actor,
                UpdatedAtUtc = now,
                PendingIsActive = true,
                RequestedByUserId = actor,
                RequestedAtUtc = now,
            };
            dbContext.AccountRoots.Add(row);
            await freshAuthorityFence(cancellationToken);
            var record = Restore(row);
            Audit(metadata, row, "accounting.account-root.created.v1", "Create", null, row.Version, "{}",
                AuditJson(record), "Hesap kökü sınıfı hazırlandı; onay bekliyor");
            Complete(metadata, record);
            await SaveAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return record;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<AccountingAccountRootRecordV1> SetStateAsync(
        Guid id,
        long expectedVersion,
        bool isActive,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        if (id == Guid.Empty || expectedVersion <= 0 || actor == Guid.Empty || now == default || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Row, expected version and server provenance are required.", nameof(id));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.AccountRoots
                .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
                ?? throw new AccountingAccountRootRefusalException(AccountingAccountRootCodesV1.NotFound);
            if (row.Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, row.Version);
            }

            string reason;
            if (row.PendingIsActive is { } pending)
            {
                if (pending == isActive)
                {
                    throw new AccountingAccountRootRefusalException(
                        AccountingAccountRootCodesV1.StateUnchanged, "isActive");
                }

                // Asking for the approved state again withdraws the waiting change; nothing becomes effective.
                reason = "Hesap kökü sınıfının onay bekleyen değişikliği geri çekildi";
            }
            else if (row.IsActive == isActive)
            {
                throw new AccountingAccountRootRefusalException(
                    AccountingAccountRootCodesV1.StateUnchanged, "isActive");
            }
            else
            {
                if (isActive)
                {
                    // Reactivation names a root code that no other row defined meanwhile.
                    await RequireUndefinedAsync(row.RootCode, row.Id, cancellationToken);
                }

                reason = isActive
                    ? "Hesap kökü sınıfının yeniden etkinleştirilmesi istendi; onay bekliyor"
                    : "Hesap kökü sınıfının pasife alınması istendi; onay bekliyor";
            }

            var before = AuditJson(Restore(row));
            var versionBefore = row.Version;
            var withdraw = row.PendingIsActive is not null;
            row.PendingIsActive = withdraw ? null : isActive;
            row.RequestedByUserId = withdraw ? null : actor;
            row.RequestedAtUtc = withdraw ? null : now;
            row.Version = checked(row.Version + 1);
            row.UpdatedByUserId = actor;
            row.UpdatedAtUtc = now;
            await freshAuthorityFence(cancellationToken);
            var record = Restore(row);
            Audit(metadata, row, withdraw
                    ? "accounting.account-root.change-withdrawn.v1"
                    : "accounting.account-root.change-requested.v1",
                withdraw ? "Withdraw" : isActive ? "RequestActivate" : "RequestDeactivate", versionBefore, row.Version, before,
                AuditJson(record), reason);
            Complete(metadata, record);
            await SaveAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return record;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    public async Task<AccountingAccountRootRecordV1> ApproveAsync(
        Guid id,
        long expectedVersion,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        if (id == Guid.Empty || expectedVersion <= 0 || actor == Guid.Empty || now == default || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("Row, expected version and server provenance are required.", nameof(id));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var row = await dbContext.AccountRoots
                .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
                ?? throw new AccountingAccountRootRefusalException(AccountingAccountRootCodesV1.NotFound);
            if (row.Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, row.Version);
            }

            if (row.PendingIsActive is not { } pending || row.RequestedByUserId is not { } preparer)
            {
                throw new AccountingAccountRootRefusalException(
                    AccountingAccountRootCodesV1.NoPendingChange);
            }

            if (preparer == actor)
            {
                throw new AccountingAccountRootRefusalException(
                    AccountingAccountRootCodesV1.SelfApproval);
            }

            if (pending)
            {
                if (await dbContext.AccountRoots.AnyAsync(
                        candidate => candidate.RootCode == row.RootCode && candidate.IsActive && candidate.Id != row.Id,
                        cancellationToken))
                {
                    throw new AccountingAccountRootRefusalException(AccountingAccountRootCodesV1.AlreadyDefined, "rootCode");
                }
            }

            var before = AuditJson(Restore(row));
            var versionBefore = row.Version;
            row.IsActive = pending;
            row.PendingIsActive = null;
            row.RequestedByUserId = null;
            row.RequestedAtUtc = null;
            row.ApprovedByUserId = actor;
            row.ApprovedAtUtc = now;
            row.ApprovedRequestedByUserId = preparer;
            row.Version = checked(row.Version + 1);
            row.UpdatedByUserId = actor;
            row.UpdatedAtUtc = now;
            await freshAuthorityFence(cancellationToken);
            var record = Restore(row);
            Audit(metadata, row, pending
                    ? "accounting.account-root.activated.v1"
                    : "accounting.account-root.deactivated.v1",
                pending ? "ApproveActivate" : "ApproveDeactivate", versionBefore, row.Version, before, AuditJson(record),
                pending
                    ? "Hesap kökü sınıfı onaylandı ve etkinleşti"
                    : "Hesap kökü sınıfının pasife alınması onaylandı");
            Complete(metadata, record);
            await SaveAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return record;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    /// <summary>No other row of the root code is active or waiting to become active.</summary>
    private async Task RequireUndefinedAsync(string rootCode, Guid? exceptRow, CancellationToken cancellationToken)
    {
        if (await dbContext.AccountRoots.AnyAsync(
                row => row.RootCode == rootCode && (exceptRow == null || row.Id != exceptRow)
                    && (row.IsActive || row.PendingIsActive == true),
                cancellationToken))
        {
            throw new AccountingAccountRootRefusalException(AccountingAccountRootCodesV1.AlreadyDefined, "rootCode");
        }
    }

    private static AccountingAccountRootRecordV1 Restore(AccountingAccountRootRow row) =>
        new AccountingAccountRootRecordV1(row.Id, row.CompanyId, row.RootCode, row.RootClass, row.IsActive, row.Version, row.CreatedByUserId,
            row.CreatedAtUtc, row.UpdatedByUserId, row.UpdatedAtUtc, row.PendingIsActive, row.RequestedByUserId,
            row.RequestedAtUtc, row.ApprovedByUserId, row.ApprovedAtUtc, row.ApprovedRequestedByUserId);

    private void Complete(AccountingCommandMetadata metadata, AccountingAccountRootRecordV1 record)
    {
        var completion = metadata.Completion?.Invoke(record)
            ?? throw new InvalidOperationException("Account-root writes require an atomic command completion.");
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
                "Another write changed the same account-root row first; nothing was stored.", exception);
        }
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception)
            || exception is DbUpdateException && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The active row of this root code or the command key was won by another write; nothing was stored.", exception);
        }
        catch (DbUpdateException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable,
                "The account-root write provider failed; no terminal command answer was stored.", exception);
        }
    }

    private void Audit(
        AccountingCommandMetadata metadata,
        AccountingAccountRootRow row,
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
            row.Id.ToString("D"),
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

    private void RequireCompany()
    {
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch,
                "Account-root rows require the active company context.");
        }
    }

    private static void RequireMetadata(AccountingCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(metadata.ActorId) || string.IsNullOrWhiteSpace(metadata.PermissionCode)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel) || metadata.RoleCodes is null)
        {
            throw new ArgumentException("Account-root writes require actor, permission, correlation and idempotency metadata.",
                nameof(metadata));
        }
    }

    private static string AuditJson(AccountingAccountRootRecordV1 record) =>
        JsonSerializer.Serialize(new
        {
            record.Id,
            record.RootCode,
            record.RootClass,
            record.IsActive,
            version = record.Version.ToString(CultureInfo.InvariantCulture),
            record.PendingIsActive,
            record.RequestedByUserId,
            record.ApprovedByUserId,
            record.ApprovedRequestedByUserId,
        }, Json);
}
