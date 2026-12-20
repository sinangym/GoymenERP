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
/// Accounting's own journals, vouchers, posting account mapping and account plan; the Cari codes come through
/// <see cref="IAccountingMikroPartyCodeSourceV1"/> and a non-invoice journal's source Cari through
/// <see cref="IAccountingMikroSourcePartyReaderV1"/> (İP-17 K1b). It writes no journal and no other module's table.
/// </summary>
public sealed class AccountingMikroExportStoreV1(
    AccountingDbContext db,
    ICompanyContext company,
    IActiveAccountPlanReaderV1 plans,
    IAccountingMikroPartyCodeSourceV1 partyCodes,
    IAuditEventCollector audit,
    TimeProvider clock,
    IAccountingMikroSourcePartyReaderV1? sourcePartyReader = null,
    IApprovedNormalJournalSourceKindCatalogV1? sourceKinds = null) : IAccountingMikroExportStoreV1
{
    private static readonly IAccountingMikroSourcePartyReaderV1 Unrecognized = new UnrecognizedAccountingMikroSourcePartyReaderV1();

    private const int PageSize = 50;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Open rows re-evaluated per preparation step (a test lowers it to prove the cursor).</summary>
    internal int ReevaluationLimit { get; init; } = AccountingMikroExportRulesV1.ReevaluationWindow;

    /// <summary>Parties per Cari code read (a test lowers it to prove the parts).</summary>
    internal int PartyReadLimit { get; init; } = AccountingMikroExportRulesV1.MaximumPartyCodeRead;

    // ---- reads ---------------------------------------------------------------------------------------------------------

    public async Task<AccountingMikroExportOwnerListV1> ListOwnersAsync(Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        Company();
        var rows = await db.MikroExportOwners.AsNoTracking().OrderBy(x => x.SourceKind).ToListAsync(token);
        var observed = await db.MikroExportRows.AsNoTracking().Where(x => x.SourceKind != null).Select(x => x.SourceKind!)
            .Distinct().ToListAsync(token);
        var history = await db.MikroExportOwnerHistory.AsNoTracking().ToListAsync(token);
        await fence(token);
        return new([.. rows.OrderBy(x => x.SourceKind, StringComparer.Ordinal).Select(OwnerView)],
            [.. observed.Order(StringComparer.Ordinal)],
            [.. history.OrderBy(x => x.SourceKind, StringComparer.Ordinal).ThenBy(x => x.Version).Select(HistoryView)]);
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

    // İP-17 K1c: a page of rows with what is missing. The facts are read as the evaluation reads them (the journal's own lines,
    // its recorded rule, the approved mapping in force when it was recorded, the active Mikro plan); the Cari codes are not
    // read and nothing is evaluated or written. Without includeParty the source owner is not asked (no party is shown); a
    // denied or unavailable source read only hides the party of that row.
    public async Task<AccountingMikroExportRowDetailPageV1> ListRowDetailsAsync(AccountingMikroExportRowStatusV1? status, Guid? journalId,
        int offset, bool includeParty, bool includeAccounts, Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        Company();
        var query = db.MikroExportRows.AsNoTracking();
        if (journalId is { } wantedJournal) query = query.Where(x => x.JournalId == wantedJournal);
        if (status is { } wanted) query = query.Where(x => x.Status == (int)wanted);
        var rows = await query.OrderBy(x => x.AccountingDate).ThenBy(x => x.JournalId).Skip(offset).Take(PageSize + 1).ToListAsync(token);
        var page = rows.Take(PageSize).ToArray();
        if (page.Length == 0)
        {
            await fence(token);
            return new AccountingMikroExportRowDetailPageV1([], null);
        }

        var context = await EvaluationContextAsync([.. page.Select(x => x.JournalId)], null, token,
            readCodes: false, readSources: includeParty, tolerant: true);
        // İP-17 K1d (Sinan S7): the package's kind of each non-invoice row's source. A kind the source read already resolved is
        // reused; the rest is resolved once per distinct source of the page (Accounting's own catalog, no other owner read).
        // K1d review P3: only a row whose own source is its root source is named (see SourceKindOf), so no other is resolved.
        var kinds = new Dictionary<Guid, string?>();
        foreach (var source in context.Origins.Values.Select(RootSourceOfOwn).OfType<Guid>().Distinct())
        {
            kinds[source] = context.Read.SourceParties.TryGetValue(source, out var read) && read.Kind is not null
                ? read.Kind
                : sourceKinds is null ? null : await sourceKinds.ResolveKindAsync(Company(), source, token);
        }

        await fence(token);
        return new AccountingMikroExportRowDetailPageV1([.. page.Select(row => Detail(row, context, kinds, includeParty, includeAccounts))],
            rows.Count > PageSize ? offset + PageSize : null);
    }

    private static AccountingMikroExportRowDetailV1 Detail(AccountingMikroExportRow row, EvaluationContext context,
        IReadOnlyDictionary<Guid, string?> kinds, bool includeParty, bool includeAccounts)
    {
        var facts = context.Facts[row.JournalId];
        var origin = context.Origins[row.JournalId];
        var queued = row.Status == (int)AccountingMikroExportRowStatusV1.Queued;
        var reason = queued ? row.QueueReason : null;
        IReadOnlyList<AccountingMikroExportAccountRefV1> accounts = [];
        if (includeAccounts)
        {
            AccountingMikroExportAccountRefV1 Ref(Guid id) => context.Account?.Invoke(id) is { } plan
                ? new AccountingMikroExportAccountRefV1(id, plan.Code, plan.Name)
                : new AccountingMikroExportAccountRefV1(id, null, null);
            accounts = reason switch
            {
                AccountingMikroExportQueueReasonsV1.AccountUnmapped => [.. facts.Lines
                    .Where(line => string.IsNullOrWhiteSpace(context.AccountCode?.Invoke(line.AccountId)))
                    .Select(line => line.AccountId).Distinct().Select(Ref)],
                AccountingMikroExportQueueReasonsV1.CounterpartyCodeMissing or AccountingMikroExportQueueReasonsV1.CounterpartyUnresolved =>
                    [.. facts.Lines.Where(line => line.IsCounterpartyLine).Select(line => line.AccountId).Distinct().Select(Ref)],
                _ => [],
            };
        }

        var partyVisible = includeParty && (origin.IsInvoice || !context.UnreadSources.Contains(row.JournalId));
        var party = partyVisible && facts.PartyId is { } partyId ? new AccountingMikroExportPartyRefV1(partyId, facts.PartyRole) : null;
        return new AccountingMikroExportRowDetailV1(RowView(row), AccountingMikroExportResolutionsV1.Of(reason),
            new AccountingMikroExportSourceRefV1(origin.Journal.PostingPurpose, origin.Journal.SourceId, origin.DocumentKind, facts.SourceDocumentNo,
                RootSourceOfOwn(origin) is { } root ? kinds.GetValueOrDefault(root) : null),
            partyVisible, party, includeAccounts, accounts);
    }

    // K1d review P3: the kind is the root source's, the screen's link is the row's own SourceId. A row whose own source is
    // not its root source (a reversal or correction recorded under another source) names no kind, so the screen never
    // opens one document under another's kind (fail-closed). An invoice journal never names one (its document is the voucher's).
    private static Guid? RootSourceOfOwn(Origin origin) =>
        !origin.IsInvoice && origin.RootSource is { } root && root == origin.Journal.SourceId ? root : null;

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
            // İP-17 K1b: every owner version is kept; the evaluation reads the owner in force on each journal's date.
            db.MikroExportOwnerHistory.Add(new AccountingMikroExportOwnerHistoryRow
            {
                CompanyId = row.CompanyId, SourceKind = row.SourceKind, Version = row.Version, Owner = row.Owner,
                EffectiveFrom = row.EffectiveFrom, UpdatedBy = row.UpdatedBy, UpdatedAtUtc = row.UpdatedAtUtc, Reason = row.Reason,
            });
            var view = OwnerView(row);
            Audit(metadata, "accounting.mikro-export.owner.set.v1", "Accounting.MikroExportOwner", row.SourceKind, "SetOwner",
                before is null ? null : current, row.Version, before, view, row.Reason);
            return view;
        }, token);

    public async Task<AccountingApiResult<AccountingMikroExportPrepareResultV1>> PrepareAsync(Guid? afterJournalId,
        string payloadJson, AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default)
    {
        // The window (new journals + the next open rows after the cursor) and the Cari codes are read before the
        // serializable transaction, fenced; inside it only these keys are read again, so no long range lock is held on the
        // journals while the Cari owner answers. A replayed key skips the pre-read and the skeleton answers it.
        Company();
        RequireMetadata(metadata);
        RequireClean();
        PrepareWindow? window = null;
        PreRead? parties = null;
        if (await StoredAsync(AccountingMikroExportCommandNamesV1.Prepare, metadata, token) is null)
        {
            window = await PrepareWindowAsync(afterJournalId, token);
            parties = (await EvaluationContextAsync([.. window.Fresh, .. window.Open], null, token)).Read;
            await fence(token);
        }

        return await Run(AccountingMikroExportCommandNamesV1.Prepare, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var keys = window ?? await PrepareWindowAsync(afterJournalId, token);
            var freshIds = keys.Fresh;
            var openIds = keys.Open;
            var taken = await db.MikroExportRows.AsNoTracking().Where(row => freshIds.Contains(row.JournalId))
                .Select(row => row.JournalId).ToListAsync(token);
            var fresh = freshIds.Except(taken).ToArray();
            var open = await db.MikroExportRows
                .Where(row => openIds.Contains(row.JournalId)
                    && (row.Status == (int)AccountingMikroExportRowStatusV1.Ready || row.Status == (int)AccountingMikroExportRowStatusV1.Queued))
                .ToListAsync(token);
            open = [.. open.OrderBy(row => openIds.IndexOf(row.JournalId))];
            var context = await EvaluationContextAsync([.. fresh, .. open.Select(row => row.JournalId)], parties, token);
            await fence(token);
            int created = 0, ready = 0, queued = 0, reevaluated = 0;
            foreach (var journalId in fresh)
            {
                var facts = context.Facts[journalId];
                var evaluation = context.Evaluate(facts);
                var row = new AccountingMikroExportRow
                {
                    CompanyId = Company(), JournalId = journalId, SourceKind = facts.SourceKind, JournalKind = facts.JournalKind,
                    LinkedJournalId = facts.LinkedJournalId, AccountingDate = facts.AccountingDate,
                    AccountingYear = AccountingMikroExportRulesV1.MikroVoucherYear(facts.AccountingDate), Status = (int)evaluation.Status,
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

            return new AccountingMikroExportPrepareResultV1(created, ready, queued, reevaluated,
                keys.FreshHasMore || keys.NextAfterJournalId is not null, keys.NextAfterJournalId);
        }, token);
    }

    private sealed record PrepareWindow(List<Guid> Fresh, bool FreshHasMore, List<Guid> Open, Guid? NextAfterJournalId);

    // New journals (no export row yet) in accounting-date order, and the open (Ready/Queued) rows after the cursor in
    // journal id order. Both orders are the database's; the cursor compares in the same engine, so it only moves forward.
    private async Task<PrepareWindow> PrepareWindowAsync(Guid? afterJournalId, CancellationToken token)
    {
        var batchSize = AccountingMikroExportRulesV1.PrepareBatchSize;
        var fresh = await db.Journals.AsNoTracking()
            .Where(journal => !db.MikroExportRows.Any(row => row.JournalId == journal.Id))
            .OrderBy(journal => journal.AccountingDate).ThenBy(journal => journal.Id)
            .Select(journal => journal.Id).Take(batchSize + 1).ToListAsync(token);
        var openQuery = db.MikroExportRows.AsNoTracking()
            .Where(row => row.Status == (int)AccountingMikroExportRowStatusV1.Ready || row.Status == (int)AccountingMikroExportRowStatusV1.Queued);
        if (afterJournalId is { } cursor) openQuery = openQuery.Where(row => row.JournalId > cursor);
        var open = await openQuery.OrderBy(row => row.JournalId).Select(row => row.JournalId).Take(ReevaluationLimit + 1).ToListAsync(token);
        var full = open.Count > ReevaluationLimit;
        open = [.. open.Take(ReevaluationLimit)];
        return new([.. fresh.Take(batchSize)], fresh.Count > batchSize, open, full ? open[^1] : null);
    }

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

            var context = await EvaluationContextAsync(ids, null, token);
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
            // İP-17 K1b (item 4): a number is unique per company and accounting-date year; another year may use it again.
            var years = rows.Values.Select(x => x.AccountingYear).Distinct().ToArray();
            var holders = await db.MikroExportRows.AsNoTracking()
                .Where(x => x.MikroVoucherNo != null && years.Contains(x.AccountingYear) && numbers.Contains(x.MikroVoucherNo))
                .Select(x => new { x.JournalId, x.AccountingYear, x.MikroVoucherNo }).ToListAsync(token);
            var claimed = new HashSet<(int Year, string Number)>();
            var result = new List<AccountingMikroExportRowViewV1>(request.Items.Count);
            for (var index = 0; index < request.Items.Count; index++)
            {
                var item = request.Items[index];
                if (!rows.TryGetValue(item.JournalId, out var row))
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportStoreCodesV1.NotFound, $"items[{index}].journalId");
                RequireVersion(row, item.ExpectedVersion);
                if (row.Status != (int)AccountingMikroExportRowStatusV1.InFile)
                    throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, $"items[{index}].journalId");
                if (holders.Any(x => string.Equals(x.MikroVoucherNo, item.MikroVoucherNo, StringComparison.Ordinal)
                        && x.AccountingYear == row.AccountingYear && x.JournalId != row.JournalId)
                    || !claimed.Add((row.AccountingYear, item.MikroVoucherNo)))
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
            if (await db.MikroExportRows.AnyAsync(x => x.MikroVoucherNo == request.MikroVoucherNo && x.AccountingYear == row.AccountingYear
                    && x.JournalId != journalId, token))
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
            var context = await EvaluationContextAsync([journalId], null, token);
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

    // İP-17 K1c: the return from the source. One open row (Ready/Queued) is evaluated with its current facts, the way a
    // preparation step evaluates the open rows; a Rejected row goes back only by re-prepare, InFile/InMikro never.
    public Task<AccountingApiResult<AccountingMikroExportRowViewV1>> ReevaluateAsync(Guid journalId,
        ReevaluateAccountingMikroExportRowRequestV1 request, string payloadJson, AccountingCommandMetadata metadata,
        Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(AccountingMikroExportCommandNamesV1.Reevaluate, payloadJson, metadata, fence, AccountingApiStatus.Ok, async (actor, now) =>
        {
            var row = await RowAsync(journalId, token);
            RequireVersion(row, request.ExpectedVersion);
            if (row.Status != (int)AccountingMikroExportRowStatusV1.Ready && row.Status != (int)AccountingMikroExportRowStatusV1.Queued)
                throw new AccountingMikroExportRefusalException(AccountingMikroExportCodesV1.StateConflict, "journalId");
            var context = await EvaluationContextAsync([journalId], null, token);
            var facts = context.Facts[journalId];
            var evaluation = context.Evaluate(facts);
            await fence(token);
            if ((int)evaluation.Status == row.Status && evaluation.QueueReason == row.QueueReason
                && (row.SourceKind is not null || facts.SourceKind is null)) return RowView(row);
            var before = RowView(row);
            row.SourceKind ??= facts.SourceKind;
            Move(row, evaluation.Status, actor, now);
            row.QueueReason = evaluation.QueueReason;
            var after = RowView(row);
            Audit(metadata, "accounting.mikro-export.row.reevaluated.v1", "Accounting.MikroExportRow", journalId.ToString("D"),
                "Reevaluate", row.Version - 1, row.Version, before, after, evaluation.QueueReason ?? "Hazır");
            return after;
        }, token);

    public async Task<AccountingMikroExportStoredAnswerV1?> FindStoredAsync(string commandName, AccountingCommandMetadata metadata,
        CancellationToken token = default)
    {
        Company();
        RequireMetadata(metadata);
        db.ChangeTracker.Clear();
        return await StoredAsync(commandName, metadata, token);
    }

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

    /// <summary>What the preparation read from other owners before its transaction: Cari codes and source parties.</summary>
    private sealed record PreRead(IReadOnlyDictionary<Guid, AccountingMikroPartyCodeV1> Parties,
        IReadOnlyDictionary<Guid, AccountingMikroSourcePartyV1> SourceParties);

    private sealed record Origin(JournalRow Journal, bool IsInvoice, string? DocumentKind, Guid? RootSource = null);

    private sealed class EvaluationContext(
        Dictionary<Guid, AccountingMikroExportJournalFactsV1> facts,
        Dictionary<string, AccountingMikroExportOwnerVersionFactV1[]> owners,
        Func<Guid, AccountPlanMirrorRowV1?>? account,
        Dictionary<Guid, AccountingMikroPartyCodeV1> parties,
        Dictionary<Guid, AccountingMikroSourcePartyV1> sourceParties,
        Dictionary<Guid, Origin> origins,
        HashSet<Guid> unreadSources)
    {
        public Dictionary<Guid, AccountingMikroExportJournalFactsV1> Facts { get; } = facts;
        public PreRead Read { get; } = new PreRead(parties, sourceParties);
        public Func<Guid, AccountPlanMirrorRowV1?>? Account { get; } = account;
        public Func<Guid, string?>? AccountCode { get; } = account is null ? null : id => account(id)?.Code;

        /// <summary>The journal row and, for an invoice, its frozen voucher's document kind (K1c details).</summary>
        public Dictionary<Guid, Origin> Origins { get; } = origins;

        /// <summary>Journals whose source party was not read (K1c read without the party, or a tolerant read that failed).</summary>
        public HashSet<Guid> UnreadSources { get; } = unreadSources;

        public string? CounterpartyCode(AccountingMikroExportJournalFactsV1 journal) =>
            journal.PartyId is { } party && parties.TryGetValue(party, out var codes)
                ? journal.PartyRole == AccountingMikroExportRulesV1.SalesPartyRole ? codes.SalesCode
                : journal.PartyRole == AccountingMikroExportRulesV1.PurchasePartyRole ? codes.PurchaseCode : null
                : null;

        public AccountingMikroExportEvaluationV1 Evaluate(AccountingMikroExportJournalFactsV1 journal) =>
            AccountingMikroExportRulesV1.Evaluate(journal,
                journal.SourceKind is not null && owners.TryGetValue(journal.SourceKind, out var versions)
                    ? AccountingMikroExportRulesV1.OwnerOn(versions, journal.AccountingDate) : null,
                AccountCode, CounterpartyCode(journal));
    }

    // Cari codes and source parties already read for this command (the preparation's pre-read) are reused; only the rest is
    // read.
    // K1c reads pass readCodes: false (no Cari code read), readSources: false (no source owner read) and tolerant: true (a
    // denied/unavailable source read hides the party instead of refusing the read). Commands keep the fail-closed defaults.
    private async Task<EvaluationContext> EvaluationContextAsync(IReadOnlyCollection<Guid> journalIds, PreRead? known,
        CancellationToken token, bool readCodes = true, bool readSources = true, bool tolerant = false)
    {
        var companyId = Company();
        var ids = journalIds.Distinct().ToArray();
        var journals = await db.Journals.AsNoTracking().Where(x => ids.Contains(x.Id)).ToListAsync(token);
        if (journals.Count != ids.Length) throw Conflict();
        var lines = await db.JournalLines.AsNoTracking().Where(x => ids.Contains(x.JournalId)).ToListAsync(token);
        var chains = await RootsAsync(journals, token);
        var invoiceKeys = journals.Where(IsInvoice).Select(x => chains.Roots.GetValueOrDefault(x.Id)).Where(x => x != Guid.Empty)
            .Distinct().ToArray();
        var drafts = await db.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(x => x.JournalId != null && invoiceKeys.Contains(x.JournalId.Value)).ToListAsync(token);
        var draftIds = drafts.Select(x => x.Id).ToArray();
        var partyKeys = new[] { AccountingPostingAccountMappingKeysV1.Receivable, AccountingPostingAccountMappingKeysV1.Payable };
        var partyLines = await db.SourceDocumentVoucherDraftLines.AsNoTracking()
            .Where(x => draftIds.Contains(x.DraftId) && partyKeys.Contains(x.MappingKey))
            .Select(x => new { x.DraftId, x.AccountId }).ToListAsync(token);

        // İP-17 K1b (item 3): in a non-invoice journal the Cari (120/320) line is told by the journal's own approved posting
        // rule: the original's normal-journal draft (posted from the source's approved binding) names each line's mapping key,
        // and the receivable (sales code) / payable (purchase code) keys are the Cari role. As a fail-closed net, a line on an
        // account the invoice posting account mapping maps as receivable/payable is a Cari line too, but only in the approved
        // version that was in force when the original journal was recorded: the last version activated (by another person;
        // Active or Superseded, never a Prepared draft) at or before the original's RecordedAtUtc. A later activation never
        // changes an earlier journal. No account-code prefix is read.
        var approvedMappingVersions = await db.PostingAccountMappingVersions.AsNoTracking()
            .Where(x => (x.Status == (int)AccountingPostingAccountMappingStatusV1.Active
                || x.Status == (int)AccountingPostingAccountMappingStatusV1.Superseded) && x.ActivatedAtUtc != null)
            .Select(x => new { x.MappingVersion, ActivatedAtUtc = x.ActivatedAtUtc!.Value }).ToListAsync(token);
        var approvedIds = approvedMappingVersions.Select(x => x.MappingVersion).ToArray();
        var mappingRoleByVersion = (await db.PostingAccountMappingRows.AsNoTracking()
                .Where(x => approvedIds.Contains(x.MappingVersion) && partyKeys.Contains(x.MappingKey))
                .Select(x => new { x.MappingVersion, x.AccountId, x.MappingKey }).ToListAsync(token))
            .GroupBy(x => x.MappingVersion)
            .ToDictionary(x => x.Key, x => Roles(x.Select(y => (y.AccountId, y.MappingKey))));
        Dictionary<Guid, string?> MappingRoleAt(DateTimeOffset recordedAtUtc)
        {
            var inForce = approvedMappingVersions.Where(x => x.ActivatedAtUtc <= recordedAtUtc)
                .OrderByDescending(x => x.ActivatedAtUtc).ThenByDescending(x => x.MappingVersion).FirstOrDefault();
            return inForce is not null && mappingRoleByVersion.TryGetValue(inForce.MappingVersion, out var roles)
                ? roles : new Dictionary<Guid, string?>();
        }
        var normalRoots = journals.Where(x => !IsInvoice(x)).Select(x => chains.Roots.GetValueOrDefault(x.Id)).Where(x => x != Guid.Empty)
            .Distinct().ToArray();
        var normalDrafts = await db.NormalJournalDrafts.AsNoTracking()
            .Where(x => x.PostedJournalId != null && normalRoots.Contains(x.PostedJournalId.Value))
            .Select(x => new { x.Id, PostedJournalId = x.PostedJournalId!.Value }).ToListAsync(token);
        var normalDraftIds = normalDrafts.Select(x => x.Id).ToArray();
        var normalCariLines = await db.NormalJournalDraftLines.AsNoTracking()
            .Where(x => normalDraftIds.Contains(x.DraftId) && partyKeys.Contains(x.MappingKey))
            .Select(x => new { x.DraftId, x.AccountId, x.MappingKey }).ToListAsync(token);

        // İP-17 K1b (item 2): whether the journal each reversal/correction is linked to is InMikro.
        var linkedIds = journals.Where(x => x.LinkedJournalId is not null).Select(x => x.LinkedJournalId!.Value).Distinct().ToArray();
        var inMikro = (await db.MikroExportRows.AsNoTracking()
            .Where(x => linkedIds.Contains(x.JournalId) && x.Status == (int)AccountingMikroExportRowStatusV1.InMikro)
            .Select(x => x.JournalId).ToListAsync(token)).ToHashSet();

        var facts = new Dictionary<Guid, AccountingMikroExportJournalFactsV1>(journals.Count);
        var origins = new Dictionary<Guid, Origin>(journals.Count);
        var sourceWanted = new Dictionary<Guid, Guid>();
        foreach (var journal in journals)
        {
            var journalLines = lines.Where(x => x.JournalId == journal.Id).OrderBy(x => x.LineNumber).ToArray();
            var linkedInMikro = journal.LinkedJournalId is not { } linked || inMikro.Contains(linked);
            if (!IsInvoice(journal))
            {
                var hasRoot = chains.Roots.TryGetValue(journal.Id, out var root);
                var ruleDrafts = hasRoot ? normalDrafts.Where(x => x.PostedJournalId == root).Select(x => x.Id).ToArray() : [];
                var mappingRole = hasRoot && chains.Recorded.TryGetValue(root, out var recordedAtUtc)
                    ? MappingRoleAt(recordedAtUtc) : new Dictionary<Guid, string?>();
                var ruleRole = ruleDrafts.Length == 1
                    ? Roles(normalCariLines.Where(x => x.DraftId == ruleDrafts[0]).Select(x => (x.AccountId, x.MappingKey)))
                    : new Dictionary<Guid, string?>();
                string? RoleOf(Guid account) => ruleRole.TryGetValue(account, out var byRule) ? byRule : mappingRole.GetValueOrDefault(account);
                bool IsCari(Guid account) => ruleRole.ContainsKey(account) || mappingRole.ContainsKey(account);
                var cari = journalLines.Where(x => IsCari(x.AccountId)).ToArray();
                var roles = cari.Select(x => RoleOf(x.AccountId)).Distinct().ToArray();
                var role = roles.Length == 1 ? roles[0] : null;
                // A journal posted from a source's approved rule asks its source for a party even without a Cari line, so a
                // party-bearing source (a receipt) whose rule names no Cari line waits unresolved instead of going out codeless.
                if ((cari.Length > 0 || ruleDrafts.Length > 0) && hasRoot && chains.Sources.TryGetValue(root, out var source))
                    sourceWanted[journal.Id] = source;
                origins[journal.Id] = new Origin(journal, false, null,
                    hasRoot && chains.Sources.TryGetValue(root, out var rootSource) ? rootSource : null);
                facts[journal.Id] = new AccountingMikroExportJournalFactsV1(companyId, journal.Id, journal.Kind, journal.LinkedJournalId,
                    AccountingMikroExportSourceKindsV1.Classify(journal.PostingPurpose, null),
                    journal.TransactionDate, journal.AccountingDate, journal.CurrencyId, null, null, null, null, role,
                    [.. journalLines.Select(x => new AccountingMikroExportJournalLineV1(x.LineNumber, x.AccountId, x.Debit, x.Credit,
                        IsCari(x.AccountId)))], linkedInMikro);
                continue;
            }

            AccountingSourceDocumentVoucherDraftRow? draft = null;
            if (chains.Roots.TryGetValue(journal.Id, out var key))
            {
                var candidates = drafts.Where(x => x.JournalId == key).ToArray();
                draft = candidates.Length == 1 ? candidates[0] : null;
            }

            origins[journal.Id] = new Origin(journal, true, draft?.DocumentKind);
            var partyAccounts = draft is null
                ? []
                : partyLines.Where(x => x.DraftId == draft.Id).Select(x => x.AccountId).ToHashSet();
            var invoiceRole = draft?.DocumentKind switch
            {
                AccountingSourceDocumentKindsV1.SalesInvoice => AccountingMikroExportRulesV1.SalesPartyRole,
                AccountingSourceDocumentKindsV1.PurchaseInvoice => AccountingMikroExportRulesV1.PurchasePartyRole,
                _ => null,
            };
            facts[journal.Id] = new AccountingMikroExportJournalFactsV1(companyId, journal.Id, journal.Kind, journal.LinkedJournalId,
                AccountingMikroExportSourceKindsV1.Classify(journal.PostingPurpose, draft?.DocumentKind),
                journal.TransactionDate, journal.AccountingDate, journal.CurrencyId,
                draft?.CurrencyId, draft?.ExchangeRate, draft?.OfficialInvoiceNo,
                draft is null || invoiceRole is null ? null : draft.PartyId, invoiceRole,
                [.. journalLines.Select(x =>
                    new AccountingMikroExportJournalLineV1(x.LineNumber, x.AccountId, x.Debit, x.Credit, partyAccounts.Contains(x.AccountId)))],
                linkedInMikro);
        }

        // The source documents' Cari, through the source owner's contract (never its tables), in parts.
        var sourceParties = new Dictionary<Guid, AccountingMikroSourcePartyV1>();
        var unreadSources = new List<Guid>();
        var unread = new HashSet<Guid>();
        foreach (var source in sourceWanted.Values.Distinct())
        {
            if (known is not null && known.SourceParties.TryGetValue(source, out var party)) sourceParties[source] = party;
            else unreadSources.Add(source);
        }

        if (!readSources)
        {
            foreach (var source in unreadSources) unread.Add(source);
            unreadSources.Clear();
        }

        foreach (var part in unreadSources.Chunk(Math.Max(1, PartyReadLimit)))
        {
            var answer = await (sourcePartyReader ?? Unrecognized).ReadAsync(companyId, part, token);
            if (Company() != companyId) throw Conflict();
            switch (answer.Outcome)
            {
                case AccountingMikroPartyCodeOutcomeV1.Found:
                    foreach (var source in part)
                    {
                        var items = answer.Items.Where(x => x.SourceId == source).ToArray();
                        // An unanswered or doubly answered source names no party and no kind (fail-closed).
                        sourceParties[source] = items.Length == 1 ? items[0] : new AccountingMikroSourcePartyV1(source, null, KindNamed: false);
                    }

                    break;
                case not AccountingMikroPartyCodeOutcomeV1.Found when tolerant:
                    foreach (var source in part) unread.Add(source);
                    break;
                case AccountingMikroPartyCodeOutcomeV1.Denied:
                    throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Kaynak belgenin carisi okunamadı (yetki).");
                default:
                    throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable, "Kaynak belge cari okuması kullanılamıyor.");
            }
        }

        // An unread source (a K1c read without the party, or a tolerant read that failed) names nothing new: the kind stays
        // "named" there, since such reads evaluate nothing.
        foreach (var (journalId, source) in sourceWanted)
            facts[journalId] = sourceParties.TryGetValue(source, out var read)
                ? facts[journalId] with { PartyId = read.PartyId, SourceKindNamed = read.KindNamed }
                : facts[journalId] with { PartyId = null };
        var unreadJournals = sourceWanted.Where(x => unread.Contains(x.Value)).Select(x => x.Key).ToHashSet();

        var owners = (await db.MikroExportOwnerHistory.AsNoTracking().ToListAsync(token))
            .GroupBy(x => x.SourceKind, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.Select(y => new AccountingMikroExportOwnerVersionFactV1(y.Version,
                (AccountingMikroExportOwnerKindV1)y.Owner, y.EffectiveFrom)).ToArray(), StringComparer.Ordinal);
        var plan = await plans.ReadActiveAsync(token);
        Func<Guid, AccountPlanMirrorRowV1?>? account = plan is null || plan.CompanyId != companyId
            || plan.Status != ApprovedAccountingSourceCatalogStatusV1.Active || plan.Package.Mirror.CompanyId != companyId
            ? null
            : id => plan.Package.Mirror.Lookup(new AccountRef(companyId, id));
        var partyIds = readCodes
            ? facts.Values.Where(x => x.PartyId is not null && x.Lines.Any(line => line.IsCounterpartyLine))
                .Select(x => x.PartyId!.Value).Distinct().ToArray()
            : [];
        var parties = new Dictionary<Guid, AccountingMikroPartyCodeV1>();
        var missing = new List<Guid>(partyIds.Length);
        foreach (var partyId in partyIds)
        {
            if (known is not null && known.Parties.TryGetValue(partyId, out var item)) parties[partyId] = item; else missing.Add(partyId);
        }

        // Read in parts the source carries: a large window is a longer read, never a refusal.
        foreach (var part in missing.Chunk(Math.Max(1, PartyReadLimit)))
        {
            var answer = await partyCodes.ReadAsync(companyId, part, token);
            if (Company() != companyId) throw Conflict();
            switch (answer.Outcome)
            {
                case AccountingMikroPartyCodeOutcomeV1.Found:
                    foreach (var item in answer.Items.Where(x => part.Contains(x.PartyId))) parties[item.PartyId] = item;
                    break;
                case AccountingMikroPartyCodeOutcomeV1.Denied:
                    throw new AccountingStoreException(AccountingStoreCodes.CompanyContextMismatch, "Cari kodu okunamadı (yetki).");
                default:
                    throw new AccountingStoreException(AccountingStoreCodes.ProviderUnavailable, "Cari kodu kaynağı kullanılamıyor.");
            }
        }

        return new EvaluationContext(facts, owners, account, parties, sourceParties, origins, unreadJournals);
    }

    // Account → Cari role (sales for receivable, purchase for payable); an account under both keys has no role (unresolved).
    private static Dictionary<Guid, string?> Roles(IEnumerable<(Guid AccountId, string MappingKey)> rows) => rows
        .GroupBy(x => x.AccountId)
        .ToDictionary(x => x.Key, x => x.Select(y => y.MappingKey).Distinct().ToArray() is [var only]
            ? only == AccountingPostingAccountMappingKeysV1.Receivable ? AccountingMikroExportRulesV1.SalesPartyRole
                : AccountingMikroExportRulesV1.PurchasePartyRole
            : null);

    private static bool IsInvoice(JournalRow journal) => journal.PostingPurpose == AccountingSourceDocumentPostingPurposesV1.InvoiceSource;

    private sealed record Chains(Dictionary<Guid, Guid> Roots, Dictionary<Guid, Guid> Sources, Dictionary<Guid, DateTimeOffset> Recorded);

    // A reversal or correction (of a reversal or correction, ...) walks its links back to the original journal: an invoice
    // journal's frozen voucher and a non-invoice journal's source document belong to the original. A broken or too long
    // chain has no root, so an invoice row is queued as unclassified and a non-invoice Cari line as unresolved, never guessed.
    private async Task<Chains> RootsAsync(IReadOnlyCollection<JournalRow> journals, CancellationToken token)
    {
        var links = journals.ToDictionary(x => x.Id, x => x.LinkedJournalId);
        var sources = journals.ToDictionary(x => x.Id, x => x.SourceId);
        var recorded = journals.ToDictionary(x => x.Id, x => x.RecordedAtUtc);
        var pending = journals.Where(x => x.LinkedJournalId is { } linked && !links.ContainsKey(linked))
            .Select(x => x.LinkedJournalId!.Value).Distinct().ToArray();
        for (var depth = 0; pending.Length > 0 && depth < AccountingMikroExportRulesV1.MaximumLinkDepth; depth++)
        {
            var found = await db.Journals.AsNoTracking().Where(x => pending.Contains(x.Id))
                .Select(x => new { x.Id, x.LinkedJournalId, x.SourceId, x.RecordedAtUtc }).ToListAsync(token);
            foreach (var item in found)
            {
                links[item.Id] = item.LinkedJournalId;
                sources[item.Id] = item.SourceId;
                recorded[item.Id] = item.RecordedAtUtc;
            }

            pending = [.. found.Where(x => x.LinkedJournalId is { } linked && !links.ContainsKey(linked))
                .Select(x => x.LinkedJournalId!.Value).Distinct()];
        }

        var roots = new Dictionary<Guid, Guid>();
        foreach (var journal in journals)
        {
            var current = journal.Id;
            for (var depth = 0; depth <= AccountingMikroExportRulesV1.MaximumLinkDepth; depth++)
            {
                if (!links.TryGetValue(current, out var next)) break;
                if (next is null)
                {
                    roots[journal.Id] = current;
                    break;
                }

                current = next.Value;
            }
        }

        return new Chains(roots, sources, recorded);
    }

    // ---- views ---------------------------------------------------------------------------------------------------------

    private static AccountingMikroExportOwnerViewV1 OwnerView(AccountingMikroExportOwnerRow row) => new(row.SourceKind,
        ((AccountingMikroExportOwnerKindV1)row.Owner).ToString(), row.EffectiveFrom, AccountingMikroExportRulesV1.VersionText(row.Version),
        row.UpdatedBy.ToString("D"), row.UpdatedAtUtc, row.Reason);

    private static AccountingMikroExportOwnerViewV1 HistoryView(AccountingMikroExportOwnerHistoryRow row) => new AccountingMikroExportOwnerViewV1(row.SourceKind,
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
