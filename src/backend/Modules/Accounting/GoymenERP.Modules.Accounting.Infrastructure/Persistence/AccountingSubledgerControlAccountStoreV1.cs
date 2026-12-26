using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// İP-08 / M1: the control-account rows of the active company. Every write is one transaction and one
/// <c>SaveChanges</c>: the row, the ADR-011 command attempt and the audit event. Maker-checker (FNS-D140): create and
/// every active/passive request store a waiting change; <see cref="ApproveAsync"/> applies it for anyone but its
/// preparer (also a check constraint). The account must be in the ACTIVE
/// approved account plan, read through the reviewed <see cref="IActiveAccountPlanReaderV1"/> (no bypass). One active
/// row per account is a filtered unique index, so a lost race surfaces as <see cref="AccountingStoreCodes.ConcurrentChange"/>.
/// </summary>
public sealed class AccountingSubledgerControlAccountStoreV1(
    AccountingDbContext dbContext,
    IActiveAccountPlanReaderV1 plans,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider) : IAccountingSubledgerControlAccountStoreV1
{
    private const string EntityType = "Accounting.SubledgerControlAccount";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AccountingSubledgerControlAccountRecordV1>> ListAsync(
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        var rows = await dbContext.SubledgerControlAccounts.AsNoTracking()
            .OrderBy(row => row.AccountCode).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(Restore)];
    }

    public async Task<AccountingSubledgerControlAccountRecordV1> CreateAsync(
        Guid id,
        Guid accountId,
        string subledgerKind,
        Guid? scopeId,
        Guid? currencyId,
        Guid actor,
        DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        RequireCompany();
        RequireMetadata(metadata);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        if (id == Guid.Empty || accountId == Guid.Empty || !AccountingSubledgerKindsV1.IsKnown(subledgerKind)
            || AccountingSubledgerKindsV1.RequiresScope(subledgerKind) != scopeId.HasValue || scopeId == Guid.Empty
            || currencyId == Guid.Empty || actor == Guid.Empty || now == default || now.Offset != TimeSpan.Zero)
        {
            throw new ArgumentException("A validated control-account row and server provenance are required.", nameof(id));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var account = await PlanAccountAsync(accountId, "accountId", cancellationToken);
            await RequireUnmappedAsync(accountId, null, cancellationToken);

            var row = new AccountingSubledgerControlAccountRow
            {
                CompanyId = companyContext.CompanyId,
                Id = id,
                AccountId = accountId,
                AccountCode = account.Code,
                SubledgerKind = subledgerKind,
                ScopeId = scopeId,
                CurrencyId = currencyId,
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
            dbContext.SubledgerControlAccounts.Add(row);
            await freshAuthorityFence(cancellationToken);
            var record = Restore(row);
            Audit(metadata, row, "accounting.subledger-control-account.created.v1", "Create", null, row.Version, "{}",
                AuditJson(record), "Mutabakat için kontrol hesabı alt defter eşlemesi hazırlandı; onay bekliyor");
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

    public async Task<AccountingSubledgerControlAccountRecordV1> SetStateAsync(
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
            var row = await dbContext.SubledgerControlAccounts
                .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
                ?? throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.NotFound);
            if (row.Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, row.Version);
            }

            string reason;
            if (row.PendingIsActive is { } pending)
            {
                if (pending == isActive)
                {
                    throw new AccountingSubledgerControlAccountRefusalException(
                        AccountingSubledgerControlAccountCodesV1.StateUnchanged, "isActive");
                }

                // Asking for the approved state again withdraws the waiting change; nothing becomes effective.
                reason = "Kontrol hesabı alt defter eşlemesinin onay bekleyen değişikliği geri çekildi";
            }
            else if (row.IsActive == isActive)
            {
                throw new AccountingSubledgerControlAccountRefusalException(
                    AccountingSubledgerControlAccountCodesV1.StateUnchanged, "isActive");
            }
            else
            {
                if (isActive)
                {
                    // Reactivation names an account that must still be in the active plan and not mapped meanwhile.
                    await PlanAccountAsync(row.AccountId, "accountId", cancellationToken);
                    await RequireUnmappedAsync(row.AccountId, row.Id, cancellationToken);
                }

                reason = isActive
                    ? "Kontrol hesabı alt defter eşlemesinin yeniden etkinleştirilmesi istendi; onay bekliyor"
                    : "Kontrol hesabı alt defter eşlemesinin pasife alınması istendi; onay bekliyor";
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
                    ? "accounting.subledger-control-account.change-withdrawn.v1"
                    : "accounting.subledger-control-account.change-requested.v1",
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

    public async Task<AccountingSubledgerControlAccountRecordV1> ApproveAsync(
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
            var row = await dbContext.SubledgerControlAccounts
                .SingleOrDefaultAsync(candidate => candidate.Id == id, cancellationToken)
                ?? throw new AccountingSubledgerControlAccountRefusalException(AccountingSubledgerControlAccountCodesV1.NotFound);
            if (row.Version != expectedVersion)
            {
                throw new AccountingVersionConflictException(expectedVersion, row.Version);
            }

            if (row.PendingIsActive is not { } pending || row.RequestedByUserId is not { } preparer)
            {
                throw new AccountingSubledgerControlAccountRefusalException(
                    AccountingSubledgerControlAccountCodesV1.NoPendingChange);
            }

            if (preparer == actor)
            {
                throw new AccountingSubledgerControlAccountRefusalException(
                    AccountingSubledgerControlAccountCodesV1.SelfApproval);
            }

            if (pending)
            {
                await PlanAccountAsync(row.AccountId, "accountId", cancellationToken);
                if (await dbContext.SubledgerControlAccounts.AnyAsync(
                        candidate => candidate.AccountId == row.AccountId && candidate.IsActive && candidate.Id != row.Id,
                        cancellationToken))
                {
                    throw new AccountingSubledgerControlAccountRefusalException(
                        AccountingSubledgerControlAccountCodesV1.AccountAlreadyMapped, "accountId");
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
                    ? "accounting.subledger-control-account.activated.v1"
                    : "accounting.subledger-control-account.deactivated.v1",
                pending ? "ApproveActivate" : "ApproveDeactivate", versionBefore, row.Version, before, AuditJson(record),
                pending
                    ? "Kontrol hesabı alt defter eşlemesi onaylandı ve etkinleşti"
                    : "Kontrol hesabı alt defter eşlemesinin pasife alınması onaylandı");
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

    /// <summary>No other row of the account is active or waiting to become active.</summary>
    private async Task RequireUnmappedAsync(Guid accountId, Guid? exceptRow, CancellationToken cancellationToken)
    {
        if (await dbContext.SubledgerControlAccounts.AnyAsync(
                row => row.AccountId == accountId && (exceptRow == null || row.Id != exceptRow)
                    && (row.IsActive || row.PendingIsActive == true),
                cancellationToken))
        {
            throw new AccountingSubledgerControlAccountRefusalException(
                AccountingSubledgerControlAccountCodesV1.AccountAlreadyMapped, "accountId");
        }
    }

    private async Task<AccountPlanMirrorRowV1> PlanAccountAsync(Guid accountId, string field, CancellationToken cancellationToken)
    {
        var plan = await plans.ReadActiveAsync(cancellationToken);
        var mirror = plan?.Package.Mirror;
        if (mirror is null || mirror.CompanyId != companyContext.CompanyId)
        {
            throw new AccountingSubledgerControlAccountRefusalException(
                AccountingSubledgerControlAccountCodesV1.AccountPlanUnavailable);
        }

        return mirror.Lookup(new AccountRef(companyContext.CompanyId, accountId))
               ?? throw new AccountingSubledgerControlAccountRefusalException(
                   AccountingSubledgerControlAccountCodesV1.AccountUnknown, field);
    }

    private static AccountingSubledgerControlAccountRecordV1 Restore(AccountingSubledgerControlAccountRow row) =>
        new AccountingSubledgerControlAccountRecordV1(row.Id, row.CompanyId, row.AccountId, row.AccountCode, row.SubledgerKind,
            row.ScopeId, row.CurrencyId,
            row.IsActive, row.Version, row.CreatedByUserId, row.CreatedAtUtc, row.UpdatedByUserId, row.UpdatedAtUtc,
            row.PendingIsActive, row.RequestedByUserId, row.RequestedAtUtc, row.ApprovedByUserId, row.ApprovedAtUtc,
            row.ApprovedRequestedByUserId);

    private void Complete(AccountingCommandMetadata metadata, AccountingSubledgerControlAccountRecordV1 record)
    {
        var completion = metadata.Completion?.Invoke(record)
            ?? throw new InvalidOperationException("Control-account writes require an atomic command completion.");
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
                "Another write changed the same control-account row first; nothing was stored.", exception);
        }
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception)
            || exception is DbUpdateException && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The active row of this account or the command key was won by another write; nothing was stored.", exception);
        }
        catch (DbUpdateException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable,
                "The control-account write provider failed; no terminal command answer was stored.", exception);
        }
    }

    private void Audit(
        AccountingCommandMetadata metadata,
        AccountingSubledgerControlAccountRow row,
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
                "Control-account rows require the active company context.");
        }
    }

    private static void RequireMetadata(AccountingCommandMetadata metadata)
    {
        ArgumentNullException.ThrowIfNull(metadata);
        if (string.IsNullOrWhiteSpace(metadata.ActorId) || string.IsNullOrWhiteSpace(metadata.PermissionCode)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || string.IsNullOrWhiteSpace(metadata.SourceChannel) || metadata.RoleCodes is null)
        {
            throw new ArgumentException("Control-account writes require actor, permission, correlation and idempotency metadata.",
                nameof(metadata));
        }
    }

    private static string AuditJson(AccountingSubledgerControlAccountRecordV1 record) =>
        JsonSerializer.Serialize(new
        {
            record.Id,
            record.AccountId,
            record.AccountCode,
            record.SubledgerKind,
            record.ScopeId,
            record.CurrencyId,
            record.IsActive,
            version = record.Version.ToString(CultureInfo.InvariantCulture),
            record.PendingIsActive,
            record.RequestedByUserId,
            record.ApprovedByUserId,
            record.ApprovedRequestedByUserId,
        }, Json);
}
