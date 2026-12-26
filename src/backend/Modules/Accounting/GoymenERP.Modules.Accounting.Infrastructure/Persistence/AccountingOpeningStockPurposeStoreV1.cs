using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// YOL-D151: the chosen purposes of the resolved company (untracked reads; the gate and the screen read them) and their one
/// write: every requested choice in one transaction and one <c>SaveChanges</c> — the rows under their versions, one
/// append-only history row and one audit event per code, and the ADR-011 attempt.
/// </summary>
internal sealed class AccountingOpeningStockPurposeStoreV1(
    AccountingDbContext dbContext,
    ICompanyContext companyContext,
    IAuditEventCollector auditEvents,
    TimeProvider timeProvider) : IAccountingOpeningStockPurposeStoreV1
{
    private const string EntityType = "Accounting.OpeningStockPurpose";
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>> ListAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        Require(companyId);
        var rows = await dbContext.OpeningStockPurposes.AsNoTracking()
            .Where(row => row.CompanyId == companyId)
            .OrderBy(row => row.MikroCode)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(Restore)];
    }

    public async Task<IReadOnlyList<AccountingOpeningStockPurposeChangeRecordV1>> ListHistoryAsync(Guid companyId,
        CancellationToken cancellationToken = default)
    {
        Require(companyId);
        var rows = await dbContext.OpeningStockPurposeChanges.AsNoTracking()
            .Where(row => row.CompanyId == companyId)
            .OrderBy(row => row.ChosenAtUtc).ThenBy(row => row.MikroCode).ThenBy(row => row.Version)
            .ToListAsync(cancellationToken);
        return [.. rows.Select(row => new AccountingOpeningStockPurposeChangeRecordV1(row.Id, row.MikroCode, row.Purpose,
            row.PreviousPurpose, row.Version, row.ChosenByUserId, row.ChosenAtUtc))];
    }

    public async Task<IReadOnlyList<AccountingOpeningStockPurposeRecordV1>> SetAsync(
        IReadOnlyList<AccountingOpeningStockPurposeChoiceV1> choices, Guid actor, DateTimeOffset now,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ArgumentNullException.ThrowIfNull(freshAuthorityFence);
        ArgumentNullException.ThrowIfNull(metadata);
        var company = companyContext.IsResolved ? companyContext.CompanyId : Guid.Empty;
        if (company == Guid.Empty)
        {
            throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch,
                "Opening stock purposes require the active company context.");
        }

        if (choices.Count == 0 || actor == Guid.Empty || now == default || now.Offset != TimeSpan.Zero
            || choices.Any(choice => choice is null || !AccountingOpeningStockPurposesV1.IsKnown(choice.Purpose)
                || string.IsNullOrWhiteSpace(choice.MikroCode) || choice.ExpectedVersion < 0)
            || choices.Select(choice => choice.MikroCode).Distinct(StringComparer.Ordinal).Count() != choices.Count)
        {
            throw new ArgumentException("Validated distinct choices and server provenance are required.", nameof(choices));
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            var codes = choices.Select(choice => choice.MikroCode).ToArray();
            var existing = (await dbContext.OpeningStockPurposes
                    .Where(row => codes.Contains(row.MikroCode)).ToListAsync(cancellationToken))
                .ToDictionary(row => row.MikroCode, StringComparer.Ordinal);
            var records = new List<AccountingOpeningStockPurposeRecordV1>();
            foreach (var choice in choices.OrderBy(choice => choice.MikroCode, StringComparer.Ordinal))
            {
                existing.TryGetValue(choice.MikroCode, out var row);
                var current = row?.Version ?? 0;
                if (current != choice.ExpectedVersion)
                {
                    throw new AccountingVersionConflictException(choice.ExpectedVersion, current);
                }

                if (row is not null && string.Equals(row.Purpose, choice.Purpose, StringComparison.Ordinal))
                {
                    throw new AccountingOpeningStockPurposeRefusalException(AccountingOpeningStockPurposeCodesV1.Unchanged,
                        "purpose");
                }

                var before = row is null ? "{}" : AuditJson(Restore(row));
                var previous = row?.Purpose;
                if (row is null)
                {
                    row = new AccountingOpeningStockPurposeRow { CompanyId = company, MikroCode = choice.MikroCode };
                    dbContext.OpeningStockPurposes.Add(row);
                }

                row.Purpose = choice.Purpose;
                row.Version = checked(current + 1);
                row.ChosenByUserId = actor;
                row.ChosenAtUtc = now;
                dbContext.OpeningStockPurposeChanges.Add(new AccountingOpeningStockPurposeChangeRow
                {
                    CompanyId = company,
                    Id = Guid.NewGuid(),
                    MikroCode = row.MikroCode,
                    Purpose = row.Purpose,
                    PreviousPurpose = previous,
                    Version = row.Version,
                    ChosenByUserId = actor,
                    ChosenAtUtc = now,
                });
                var record = Restore(row);
                records.Add(record);
                Audit(metadata, company, record, previous is null ? "Choose" : "Change", current == 0 ? null : current, before,
                    previous is null ? "Açılış stok amacı seçildi" : "Açılış stok amacı değiştirildi");
            }

            await freshAuthorityFence(cancellationToken);
            var completion = metadata.Completion?.Invoke(records)
                ?? throw new InvalidOperationException("Opening stock purpose writes require an atomic command completion.");
            dbContext.Commands.Add(new AccountingCommandRow
            {
                CompanyId = company,
                CommandName = completion.CommandName,
                IdempotencyKeyHash = completion.IdempotencyKeyHash,
                ActorId = completion.ActorId,
                PayloadHash = completion.RequestHash,
                ResultJson = completion.ResultJson,
                CorrelationId = completion.OriginalCorrelationId,
                RecordedAtUtc = timeProvider.GetUtcNow(),
            });
            await SaveAsync(cancellationToken);
            await freshAuthorityFence(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return records;
        }
        catch
        {
            await transaction.RollbackAsync(cancellationToken);
            throw;
        }
    }

    private void Require(Guid companyId)
    {
        if (companyId == Guid.Empty || !companyContext.IsResolved || companyContext.CompanyId != companyId)
        {
            throw new InvalidOperationException("Açılış stok amacı yalnız çözülmüş şirket için okunur.");
        }
    }

    private static AccountingOpeningStockPurposeRecordV1 Restore(AccountingOpeningStockPurposeRow row) =>
        new AccountingOpeningStockPurposeRecordV1(row.MikroCode, row.Purpose, row.Version, row.ChosenByUserId, row.ChosenAtUtc);

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "Another write changed the same opening stock purpose first; nothing was stored.", exception);
        }
        catch (Exception exception) when (AccountingStore.IsPeriodTransactionDeadlock(exception)
            || exception is DbUpdateException && exception.GetBaseException() is SqlException { Number: 2601 or 2627 })
        {
            throw new AccountingStoreException(AccountingStoreCodes.ConcurrentChange,
                "The code's purpose or the command key was won by another write; nothing was stored.", exception);
        }
        catch (DbUpdateException exception)
        {
            throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable,
                "The opening stock purpose write provider failed; no terminal command answer was stored.", exception);
        }
    }

    private void Audit(AccountingCommandMetadata metadata, Guid company, AccountingOpeningStockPurposeRecordV1 record,
        string operation, long? versionBefore, string before, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            company,
            "accounting.opening-stock-purpose.chosen.v1",
            EntityType,
            record.MikroCode,
            operation,
            versionBefore,
            record.Version,
            AuditActorTypes.User,
            metadata.ActorId,
            metadata.PermissionCode,
            metadata.RoleCodes,
            before,
            AuditJson(record),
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

    private static string AuditJson(AccountingOpeningStockPurposeRecordV1 record) =>
        JsonSerializer.Serialize(new
        {
            record.MikroCode,
            record.Purpose,
            version = record.Version.ToString(CultureInfo.InvariantCulture),
            record.ChosenByUserId,
        }, Json);
}
