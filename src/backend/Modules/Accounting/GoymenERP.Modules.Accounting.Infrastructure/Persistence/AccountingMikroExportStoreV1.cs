using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// İP-17 / K1: the Accounting-owned Mikro export store. One serializable transaction per command: the replay lookup,
/// guarded reads, the row/batch/owner change, its command record and audit events, one <c>SaveChanges</c>. It reads only
/// Accounting's own journals, vouchers and account plan; the Cari codes come through
/// <see cref="IAccountingMikroPartyCodeSourceV1"/>. It writes no journal and no other module's table.
/// </summary>
public sealed class AccountingMikroExportStoreV1(
    AccountingDbContext db,
    ICompanyContext company,
    IActiveAccountPlanReaderV1 plans,
    IAccountingMikroPartyCodeSourceV1 partyCodes,
    IAuditEventCollector audit,
    TimeProvider clock) : IAccountingMikroExportStoreV1
{
    private const int PageSize = 50;
    private const int ReevaluationLimit = 1000;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // ---- reads ---------------------------------------------------------------------------------------------------------

    public async Task<AccountingMikroExportOwnerListV1> ListOwnersAsync(Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        Company();
        var rows = await db.MikroExportOwners.AsNoTracking().OrderBy(x => x.SourceKind).ToListAsync(token);
        await fence(token);
        return new([.. rows.Select(OwnerView)]);
    }

    public async Task<AccountingMikroExportRowPageV1> ListRowsAsync(AccountingMikroExportRowStatusV1? status, int offset,
        Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        Company();
        var query = db.MikroExportRows.AsNoTracking();
        if (status is { } wanted) query = query.Where(x => x.Status == (int)wanted);
        var rows = await query.OrderBy(x => x.AccountingDate).ThenBy(x => x.JournalId).Skip(offset).Take(PageSize + 1).ToListAsync(token);
        await fence(token);
        return new([.. rows.Take(PageSize).Select(RowView)], rows.Count > PageSize ? offset + PageSize : null);
    }

    public async Task<AccountingMikroExportBatchViewV1?> ReadBatchAsync(Guid batchId, Func<CancellationToken, Task> fence,
        CancellationToken token = default)
    {
        Company();
        var row = await db.MikroExportBatches.AsNoTracking().SingleOrDefaultAsync(x => x.Id == batchId, token);
        await fence(token);
        return row is null ? null : BatchView(row);
    }

    // ---- commands ------------------------------------------------------------------------------------------------------

    public Task<AccountingApiResult<AccountingMikroExportOwnerViewV1>> SetOwnerAsync(SetAccountingMikroExportOwnerRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.SetOwner, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            _ = AccountingMikroExportRulesV1.TryParseVersion(request.ExpectedVersion, true, out var expected);
            var owner = Enum.Parse<AccountingMikroExportOwnerKindV1>(request.Owner);
            var row = await db.MikroExportOwners.SingleOrDefaultAsync(x => x.SourceKind == request.SourceKind, token);
            var current = row?.Version ?? 0;
            if (current != expected) throw new AccountingVersionConflictException(expected, current);
            var before = row is null ? null : OwnerView(row);
            if (row is null)
            {
                row = new AccountingMikroExportOwnerRow { CompanyId = Company(), SourceKind = request.SourceKind };
                db.MikroExportOwners.Add(row);
            }

            row.Owner = (int)owner;
            row.EffectiveFrom = request.EffectiveFrom;
            row.Version = current + 1;
            row.UpdatedBy = actor;
            row.UpdatedAtUtc = now;
            row.Reason = request.Reason.Trim();
            var view = OwnerView(row);
            Audit(metadata, "accounting.mikro-export.owner.set.v1", "Accounting.MikroExportOwner", row.SourceKind, "SetOwner",
                before is null ? null : current, row.Version, before, view, row.Reason);
            return view;
        }, token);

    public Task<AccountingApiResult<AccountingMikroExportPrepareResultV1>> PrepareAsync(string payloadJson,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.Prepare, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var batchSize = AccountingMikroExportRulesV1.PrepareBatchSize;
            var fresh = await db.Journals.AsNoTracking()
                .Where(journal => !db.MikroExportRows.Any(row => row.JournalId == journal.Id))
                .OrderBy(journal => journal.AccountingDate).ThenBy(journal => journal.Id)
                .Select(journal => journal.Id).Take(batchSize + 1).ToListAsync(token);
            var open = await db.MikroExportRows
                .Where(row => row.Status == (int)AccountingMikroExportRowStatusV1.Ready || row.Status == (int)AccountingMikroExportRowStatusV1.Queued)
                .OrderBy(row => row.JournalId).Take(ReevaluationLimit + 1).ToListAsync(token);
            var hasMore = fresh.Count > batchSize || open.Count > ReevaluationLimit;
            fresh = [.. fresh.Take(batchSize)];
            open = [.. open.Take(ReevaluationLimit)];
            var context = await EvaluationContextAsync([.. fresh, .. open.Select(row => row.JournalId)], token);
            await fence(token);
            int created = 0, ready = 0, queued = 0, reevaluated = 0;
            foreach (var journalId in fresh)
            {
                var facts = context.Facts[journalId];
                var evaluation = context.Evaluate(facts);
                var row = new AccountingMikroExportRow
                {
                    CompanyId = Company(), JournalId = journalId, SourceKind = facts.SourceKind, JournalKind = facts.JournalKind,
                    LinkedJournalId = facts.LinkedJournalId, AccountingDate = facts.AccountingDate, Status = (int)evaluation.Status,
                    QueueReason = evaluation.QueueReason, Version = 1, UpdatedBy = actor, CreatedAtUtc = now, UpdatedAtUtc = now,
                };
                db.MikroExportRows.Add(row);
                created++;
                if (evaluation.Status == AccountingMikroExportRowStatusV1.Ready) ready++; else queued++;
                Audit(metadata, "accounting.mikro-export.row.prepared.v1", "Accounting.MikroExportRow", journalId.ToString("D"),
                    "Prepare", null, 1, null, RowView(row), evaluation.QueueReason ?? "Hazır");
            }

            foreach (var row in open)
            {
                var facts = context.Facts[row.JournalId];
                var evaluation = context.Evaluate(facts);
                if ((int)evaluation.Status == row.Status && evaluation.QueueReason == row.QueueReason
                    && (row.SourceKind is not null || facts.SourceKind is null)) continue;
                var before = RowView(row);
                row.SourceKind ??= facts.SourceKind;
                Move(row, evaluation.Status, actor, now);
                row.QueueReason = evaluation.QueueReason;
                reevaluated++;
                Audit(metadata, "accounting.mikro-export.row.reevaluated.v1", "Accounting.MikroExportRow", row.JournalId.ToString("D"),
                    "Prepare", row.Version - 1, row.Version, before, RowView(row), evaluation.QueueReason ?? "Hazır");
            }

            return new AccountingMikroExportPrepareResultV1(created, ready, queued, reevaluated, hasMore);
        }, token);

    public Task<AccountingApiResult<AccountingMikroExportBatchViewV1>> CreateBatchAsync(CreateAccountingMikroExportBatchRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.CreateBatch, payloadJson, metadata, fence, AccountingApiStatus.Created, async (actor, now) =>
        {
            if (await db.MikroExportBatches.AnyAsync(x => x.Id == request.BatchId, token))
                throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.BatchExists, "batchId");
            var ids = request.Rows.Select(x => x.JournalId).ToArray();
            var rows = await db.MikroExportRows.Where(x => ids.Contains(x.JournalId)).ToDictionaryAsync(x => x.JournalId, token);
            for (var index = 0; index < request.Rows.Count; index++)
            {
                var selected = request.Rows[index];
                if (!rows.TryGetValue(selected.JournalId, out var row))
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportStoreCodesV1.NotFound, $"rows[{index}].journalId");
                RequireVersion(row, selected.ExpectedVersion);
                if (row.Status != (int)AccountingMikroExportRowStatusV1.Ready)
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, $"rows[{index}].journalId");
            }

            var context = await EvaluationContextAsync(ids, token);
            var entries = new List<AccountingMikroExportCanonicalEntryV1>(ids.Length);
            for (var index = 0; index < request.Rows.Count; index++)
            {
                var facts = context.Facts[request.Rows[index].JournalId];
                if (context.Evaluate(facts).Status != AccountingMikroExportRowStatusV1.Ready)
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.RowNotReady, $"rows[{index}].journalId");
                entries.Add(AccountingMikroExportRulesV1.Entry(facts, context.AccountCode!, context.CounterpartyCode(facts)));
            }

            await fence(token);
            var document = AccountingMikroExportRulesV1.Document(Company(), request.BatchId, entries);
            var json = AccountingMikroExportRulesV1.CanonicalJson(document);
            var batch = new AccountingMikroExportBatchRow
            {
                CompanyId = Company(), Id = request.BatchId, ContractVersion = document.ContractVersion, CanonicalJson = json,
                CanonicalSha256 = AccountingMikroExportRulesV1.Sha256(json), EntryCount = entries.Count, CreatedBy = actor,
                CreatedAtUtc = now, CorrelationId = metadata.CorrelationId,
            };
            db.MikroExportBatches.Add(batch);
            foreach (var row in ids.Select(id => rows[id]))
            {
                var before = RowView(row);
                Move(row, AccountingMikroExportRowStatusV1.InFile, actor, now);
                row.BatchId = batch.Id;
                Audit(metadata, "accounting.mikro-export.row.in-file.v1", "Accounting.MikroExportRow", row.JournalId.ToString("D"),
                    "CreateBatch", row.Version - 1, row.Version, before, RowView(row), "Aktarım partisi " + batch.Id.ToString("D"));
            }

            var view = BatchView(batch);
            Audit(metadata, "accounting.mikro-export.batch.created.v1", "Accounting.MikroExportBatch", batch.Id.ToString("D"),
                "CreateBatch", null, 1, null, new { batch.Id, batch.CanonicalSha256, batch.EntryCount, batch.ContractVersion },
                "Aktarım partisi oluşturuldu");
            return view;
        }, token);

    public Task<AccountingApiResult<AccountingMikroExportRowListV1>> RecordNumbersAsync(RecordAccountingMikroExportNumbersRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.RecordNumbers, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var ids = request.Items.Select(x => x.JournalId).ToArray();
            var numbers = request.Items.Select(x => x.MikroVoucherNo).ToArray();
            var rows = await db.MikroExportRows.Where(x => ids.Contains(x.JournalId)).ToDictionaryAsync(x => x.JournalId, token);
            var holders = await db.MikroExportRows.AsNoTracking().Where(x => x.MikroVoucherNo != null && numbers.Contains(x.MikroVoucherNo))
                .Select(x => new { x.JournalId, x.MikroVoucherNo }).ToListAsync(token);
            var result = new List<AccountingMikroExportRowViewV1>(request.Items.Count);
            for (var index = 0; index < request.Items.Count; index++)
            {
                var item = request.Items[index];
                if (!rows.TryGetValue(item.JournalId, out var row))
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportStoreCodesV1.NotFound, $"items[{index}].journalId");
                RequireVersion(row, item.ExpectedVersion);
                if (row.Status != (int)AccountingMikroExportRowStatusV1.InFile)
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, $"items[{index}].journalId");
                if (holders.Any(x => string.Equals(x.MikroVoucherNo, item.MikroVoucherNo, StringComparison.Ordinal) && x.JournalId != row.JournalId))
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.NumberTaken, $"items[{index}].mikroVoucherNo");
                var before = RowView(row);
                Move(row, AccountingMikroExportRowStatusV1.InMikro, actor, now);
                row.MikroVoucherNo = item.MikroVoucherNo;
                var after = RowView(row);
                result.Add(after);
                Audit(metadata, "accounting.mikro-export.row.in-mikro.v1", "Accounting.MikroExportRow", row.JournalId.ToString("D"),
                    "RecordMikroNumber", row.Version - 1, row.Version, before, after, "Mikro fiş no " + item.MikroVoucherNo);
            }

            await fence(token);
            return new AccountingMikroExportRowListV1(result);
        }, token);

    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> CorrectNumberAsync(Guid journalId,
        CorrectAccountingMikroExportNumberRequestV1 request, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.CorrectNumber, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var row = await RowAsync(journalId, token);
            RequireVersion(row, request.ExpectedVersion);
            if (row.Status != (int)AccountingMikroExportRowStatusV1.InMikro
                || string.Equals(row.MikroVoucherNo, request.MikroVoucherNo, StringComparison.Ordinal))
                throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, "mikroVoucherNo");
            if (await db.MikroExportRows.AnyAsync(x => x.MikroVoucherNo == request.MikroVoucherNo && x.JournalId != journalId, token))
                throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.NumberTaken, "mikroVoucherNo");
            await fence(token);
            var before = RowView(row);
            Move(row, AccountingMikroExportRowStatusV1.InMikro, actor, now);
            row.MikroVoucherNo = request.MikroVoucherNo;
            var after = RowView(row);
            Audit(metadata, "accounting.mikro-export.row.number-corrected.v1", "Accounting.MikroExportRow", journalId.ToString("D"),
                "CorrectMikroNumber", row.Version - 1, row.Version, before, after, request.Reason.Trim());
            return after;
        }, token);

    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> RejectAsync(Guid journalId, RejectAccountingMikroExportRowRequestV1 request,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.Reject, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var row = await RowAsync(journalId, token);
            RequireVersion(row, request.ExpectedVersion);
            if (row.Status != (int)AccountingMikroExportRowStatusV1.InFile)
                throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, "journalId");
            await fence(token);
            var before = RowView(row);
            Move(row, AccountingMikroExportRowStatusV1.Rejected, actor, now);
            row.RejectionReason = request.Reason.Trim();
            var after = RowView(row);
            Audit(metadata, "accounting.mikro-export.row.rejected.v1", "Accounting.MikroExportRow", journalId.ToString("D"),
                "Reject", row.Version - 1, row.Version, before, after, row.RejectionReason);
            return after;
        }, token);

    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> ReprepareAsync(Guid journalId,
        ReprepareAccountingMikroExportRowRequestV1 request, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.Reprepare, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var row = await RowAsync(journalId, token);
            RequireVersion(row, request.ExpectedVersion);
            if (row.Status != (int)AccountingMikroExportRowStatusV1.Rejected)
                throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, "journalId");
            var context = await EvaluationContextAsync([journalId], token);
            var evaluation = context.Evaluate(context.Facts[journalId]);
            await fence(token);
            var before = RowView(row);
            Move(row, evaluation.Status, actor, now);
            row.QueueReason = evaluation.QueueReason;
            row.BatchId = null;
            row.RejectionReason = null;
            var after = RowView(row);
            Audit(metadata, "accounting.mikro-export.row.reprepared.v1", "Accounting.MikroExportRow", journalId.ToString("D"),
                "Reprepare", row.Version - 1, row.Version, before, after, evaluation.QueueReason ?? "Hazır");
            return after;
        }, token);

    public async Task<AccountingMikroExportStoredAnswerV1?> RecordRefusalAsync(string commandName, string payloadJson, string resultJson,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        var captured = Company();
        RequireClean();
        await fence(token);
        await using var transaction = await BeginAsync(token);
        try
        {
            var stored = await StoredAsync(commandName, metadata, token);
            if (stored is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return stored;
            }

            Retain(commandName, payloadJson, resultJson, metadata);
            await fence(token);
            if (Company() != captured) throw Conflict();
            await db.SaveChangesAsync(token);
            await transaction.CommitAsync(token);
            return null;
        }
        catch (Exception error)
        {
            await SafeRollbackAsync(transaction);
            if (IsRace(error)) throw Conflict();
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    // ---- skeleton ------------------------------------------------------------------------------------------------------

    private async Task<AccountingApiResult<T>> Run<T>(string commandName, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, AccountingApiStatus successStatus, Func<Guid, DateTimeOffset, Task<T>> action,
        CancellationToken token) where T : class
    {
        var captured = Company();
        RequireMetadata(metadata);
        RequireClean();
        await fence(token);
        if (Company() != captured) throw Conflict();
        await using var transaction = await BeginAsync(token);
        try
        {
            var stored = await StoredAsync(commandName, metadata, token);
            if (stored is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
                return AccountingMikroExportServiceV1.Answer<T>(stored, metadata.ActorId, payloadJson);
            }

            var value = await action(Guid.Parse(metadata.ActorId), clock.GetUtcNow());
            var result = new AccountingApiResult<T>(successStatus, value, false, null);
            Retain(commandName, payloadJson, JsonSerializer.Serialize(result, Json), metadata);
            await fence(token);
            if (Company() != captured) throw Conflict();
            await db.SaveChangesAsync(token);
            await fence(token);
            await transaction.CommitAsync(token);
            return result;
        }
        catch (Exception error)
        {
            await SafeRollbackAsync(transaction);
            if (IsRace(error)) throw Conflict();
            throw;
        }
        finally
        {
            db.ChangeTracker.Clear();
        }
    }

    private Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginAsync(CancellationToken token) =>
        db.Database.IsRelational()
            ? db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token)
            : db.Database.BeginTransactionAsync(token);

    private static async Task SafeRollbackAsync(Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction transaction)
    {
        try
        {
            await transaction.RollbackAsync(CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            // The connection is gone (deadlock victim) or the transaction already ended: nothing was committed.
        }
    }

    // The four reviewed 1205 shapes (raw, save-wrapped, and both inside the non-retrying strategy's wrapper), plus the
    // unique-index loser (2601/2627) and a lost row-version race: each is a concurrent change, never a business refusal.
    internal static bool IsRace(Exception error) => error is DbUpdateConcurrencyException
        || error is SqlException { Number: 1205 }
        || error is DbUpdateException { InnerException: SqlException { Number: 1205 or 2601 or 2627 } }
        || error is InvalidOperationException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } };

    private void RequireClean()
    {
        if (db.ChangeTracker.HasChanges() || db.Database.CurrentTransaction is not null) throw Conflict();
    }

    private Guid Company() => company.IsResolved && company.CompanyId != Guid.Empty
        ? company.CompanyId
        : throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Şirket bağlamı yok.");

    private static AccountingStoreException Conflict() =>
        new(AccountingStoreCodes.ConcurrentChange, "Mikro aktarım kaydı aynı anda değişti.");

    private static void RequireMetadata(AccountingCommandMetadata metadata)
    {
        if (!Guid.TryParse(metadata.ActorId, out var actor) || actor == Guid.Empty || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || string.IsNullOrWhiteSpace(metadata.PermissionCode))
            throw new ArgumentException("Command metadata is required.", nameof(metadata));
    }

    private async Task<AccountingMikroExportStoredAnswerV1?> StoredAsync(string commandName, AccountingCommandMetadata metadata,
        CancellationToken token)
    {
        var keyHash = AccountingMikroExportRulesV1.Sha256(metadata.IdempotencyKey);
        var row = await db.Commands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == commandName && x.IdempotencyKeyHash == keyHash, token);
        return row is null ? null : new(row.ActorId, row.PayloadHash, row.ResultJson, row.CorrelationId);
    }

    private void Retain(string commandName, string payloadJson, string resultJson, AccountingCommandMetadata metadata) =>
        db.Commands.Add(new AccountingCommandRow
        {
            CompanyId = Company(), CommandName = commandName,
            IdempotencyKeyHash = AccountingMikroExportRulesV1.Sha256(metadata.IdempotencyKey), ActorId = metadata.ActorId,
            PayloadHash = AccountingMikroExportRulesV1.Sha256(payloadJson), ResultJson = resultJson,
            CorrelationId = metadata.CorrelationId, RecordedAtUtc = clock.GetUtcNow(),
        });

    private void Audit(AccountingCommandMetadata metadata, string eventType, string entityType, string entityId, string operation,
        long? versionBefore, long? versionAfter, object? before, object after, string reason) =>
        audit.Enqueue(new AuditEventDraft(Company(), eventType, entityType, entityId, operation, versionBefore, versionAfter,
            AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
            before is null ? "{}" : JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(after, Json), reason, null,
            AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));

    private async Task<AccountingMikroExportRow> RowAsync(Guid journalId, CancellationToken token) =>
        await db.MikroExportRows.SingleOrDefaultAsync(x => x.JournalId == journalId, token)
        ?? throw new AccountingMikroExportRefusalException(AccountingMikroExportStoreCodesV1.NotFound, "journalId");

    private static void RequireVersion(AccountingMikroExportRow row, string expectedText)
    {
        if (!AccountingMikroExportRulesV1.TryParseVersion(expectedText, false, out var expected))
            throw new ArgumentException("Expected version is invalid.", nameof(expectedText));
        if (row.Version != expected) throw new AccountingVersionConflictException(expected, row.Version);
    }

    private static void Move(AccountingMikroExportRow row, AccountingMikroExportRowStatusV1 to, Guid actor, DateTimeOffset now)
    {
        if (!AccountingMikroExportRulesV1.CanMove((AccountingMikroExportRowStatusV1)row.Status, to))
            throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, "journalId");
        row.Status = (int)to;
        row.Version = checked(row.Version + 1);
        row.UpdatedBy = actor;
        row.UpdatedAtUtc = now;
    }

    // ---- evaluation facts ----------------------------------------------------------------------------------------------

    private sealed class EvaluationContext(
        Dictionary<Guid, AccountingMikroExportJournalFactsV1> facts,
        Dictionary<string, AccountingMikroExportOwnerFactV1> owners,
        Func<Guid, string?>? accountCode,
        Dictionary<Guid, AccountingMikroPartyCodeV1> parties)
    {
        public Dictionary<Guid, AccountingMikroExportJournalFactsV1> Facts { get; } = facts;
        public Func<Guid, string?>? AccountCode { get; } = accountCode;

        public string? CounterpartyCode(AccountingMikroExportJournalFactsV1 journal) =>
            journal.PartyId is { } party && parties.TryGetValue(party, out var codes)
                ? journal.PartyRole == AccountingMikroExportRulesV1.SalesPartyRole ? codes.SalesCode
                : journal.PartyRole == AccountingMikroExportRulesV1.PurchasePartyRole ? codes.PurchaseCode : null
                : null;

        public AccountingMikroExportEvaluationV1 Evaluate(AccountingMikroExportJournalFactsV1 journal) =>
            AccountingMikroExportRulesV1.Evaluate(journal,
                journal.SourceKind is not null && owners.TryGetValue(journal.SourceKind, out var owner) ? owner : null,
                AccountCode, CounterpartyCode(journal));
    }

    private async Task<EvaluationContext> EvaluationContextAsync(IReadOnlyCollection<Guid> journalIds, CancellationToken token)
    {
        var companyId = Company();
        var ids = journalIds.Distinct().ToArray();
        var journals = await db.Journals.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(token);
        if (journals.Count != ids.Length) throw Conflict();
        var lines = await db.JournalLines.AsNoTracking().Where(x => ids.Contains(x.JournalId)).ToListAsync(token);
        var invoiceKeys = journals.Where(x => x.PostingPurpose == AccountingSourceDocumentPostingPurposesV1.InvoiceSource)
            .Select(x => x.LinkedJournalId ?? x.Id).Distinct().ToArray();
        var drafts = await db.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(x => x.JournalId != null && invoiceKeys.Contains(x.JournalId.Value)).ToListAsync(token);
        var draftIds = drafts.Select(x => x.Id).ToArray();
        var partyKeys = new[] { AccountingPostingAccountMappingKeysV1.Receivable, AccountingPostingAccountMappingKeysV1.Payable };
        var partyLines = await db.SourceDocumentVoucherDraftLines.AsNoTracking()
            .Where(x => draftIds.Contains(x.DraftId) && partyKeys.Contains(x.MappingKey))
            .Select(x => new { x.DraftId, x.AccountId }).ToListAsync(token);
        var facts = new Dictionary<Guid, AccountingMikroExportJournalFactsV1>(journals.Count);
        foreach (var journal in journals)
        {
            AccountingSourceDocumentVoucherDraftRow? draft = null;
            if (journal.PostingPurpose == AccountingSourceDocumentPostingPurposesV1.InvoiceSource)
            {
                var key = journal.LinkedJournalId ?? journal.Id;
                var candidates = drafts.Where(x => x.JournalId == key).ToArray();
                draft = candidates.Length == 1 ? candidates[0] : null;
            }

            var partyAccounts = draft is null
                ? []
                : partyLines.Where(x => x.DraftId == draft.Id).Select(x => x.AccountId).ToHashSet();
            var role = draft?.DocumentKind switch
            {
                AccountingSourceDocumentKindsV1.SalesInvoice => AccountingMikroExportRulesV1.SalesPartyRole,
                AccountingSourceDocumentKindsV1.PurchaseInvoice => AccountingMikroExportRulesV1.PurchasePartyRole,
                _ => null,
            };
            facts[journal.Id] = new AccountingMikroExportJournalFactsV1(companyId, journal.Id, journal.Kind, journal.LinkedJournalId,
                AccountingMikroExportSourceKindsV1.Classify(journal.PostingPurpose, draft?.DocumentKind),
                journal.TransactionDate, journal.AccountingDate, journal.CurrencyId,
                draft?.CurrencyId, draft?.ExchangeRate, draft?.OfficialInvoiceNo,
                draft is null || role is null ? null : draft.PartyId, role,
                [.. lines.Where(x => x.JournalId == journal.Id).OrderBy(x => x.LineNumber).Select(x =>
                    new AccountingMikroExportJournalLineV1(x.LineNumber, x.AccountId, x.Debit, x.Credit, partyAccounts.Contains(x.AccountId)))]);
        }

        var owners = await db.MikroExportOwners.AsNoTracking().ToDictionaryAsync(x => x.SourceKind,
            x => new AccountingMikroExportOwnerFactV1((AccountingMikroExportOwnerKindV1)x.Owner, x.EffectiveFrom), StringComparer.Ordinal, token);
        var plan = await plans.ReadActiveAsync(token);
        Func<Guid, string?>? accountCode = plan is null || plan.CompanyId != companyId
            || plan.Status != ApprovedAccountingSourceCatalogStatusV1.Active || plan.Package.Mirror.CompanyId != companyId
            ? null
            : id => plan.Package.Mirror.Lookup(new AccountRef(companyId, id))?.Code;
        var partyIds = facts.Values.Where(x => x.PartyId is not null && x.Lines.Any(line => line.IsCounterpartyLine))
            .Select(x => x.PartyId!.Value).Distinct().ToArray();
        var parties = new Dictionary<Guid, AccountingMikroPartyCodeV1>();
        if (partyIds.Length > 0)
        {
            var answer = await partyCodes.ReadAsync(companyId, partyIds, token);
            if (Company() != companyId) throw Conflict();
            switch (answer.Outcome)
            {
                case AccountingMikroPartyCodeOutcomeV1.Found:
                    foreach (var item in answer.Items.Where(x => partyIds.Contains(x.PartyId))) parties[item.PartyId] = item;
                    break;
                case AccountingMikroPartyCodeOutcomeV1.Denied:
                    throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Cari kodu okunamadı (yetki).");
                default:
                    throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable, "Cari kodu kaynağı kullanılamıyor.");
            }
        }

        return new EvaluationContext(facts, owners, accountCode, parties);
    }

    // ---- views ---------------------------------------------------------------------------------------------------------

    private static AccountingMikroExportOwnerViewV1 OwnerView(AccountingMikroExportOwnerRow row) => new(row.SourceKind,
        ((AccountingMikroExportOwnerKindV1)row.Owner).ToString(), row.EffectiveFrom, AccountingMikroExportRulesV1.VersionText(row.Version),
        row.UpdatedBy.ToString("D"), row.UpdatedAtUtc, row.Reason);

    private static AccountingMikroExportRowViewV1 RowView(AccountingMikroExportRow row) => new(row.JournalId,
        row.SourceKind ?? string.Empty, AccountingMikroExportRulesV1.JournalKindName(row.JournalKind), row.LinkedJournalId,
        row.AccountingDate, ((AccountingMikroExportRowStatusV1)row.Status).ToString(), row.QueueReason, row.BatchId,
        row.MikroVoucherNo, row.RejectionReason, AccountingMikroExportRulesV1.VersionText(row.Version), row.UpdatedAtUtc);

    private static AccountingMikroExportBatchViewV1 BatchView(AccountingMikroExportBatchRow row)
    {
        if (AccountingMikroExportRulesV1.Sha256(row.CanonicalJson) != row.CanonicalSha256) throw Conflict();
        var document = JsonSerializer.Deserialize<AccountingMikroExportCanonicalDocumentV1>(row.CanonicalJson, Json) ?? throw Conflict();
        return new(row.Id, row.ContractVersion, row.CanonicalSha256, row.EntryCount, row.CreatedBy.ToString("D"), row.CreatedAtUtc,
            document);
    }
}
