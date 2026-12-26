using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Periods;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

public sealed partial class AccountingSourceVoucherStoreV1(AccountingDbContext db, AccountingStore posting,
    ICompanyContext company, IActiveAccountPlanReaderV1 accountPlans, ISettingsMoneyCandidateReader currencies,
    IAuditEventCollector audit, TimeProvider clock, IAuditTransactionWriterV1? approvalAuditWriter = null,
    AccountingAmountScaleVerifier? fiscalMoney = null, IAccountingVoucherOwnerReadPortV1? voucherOwners = null) : IAccountingSourceVoucherStoreV1
{
    private static readonly JsonSerializerOptions Json = new JsonSerializerOptions(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<AccountingSourceVoucherViewV1>> ListAsync(CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        var rows = await db.SourceDocumentVoucherDrafts.AsNoTracking().OrderByDescending(x => x.DocumentDate)
            .ThenBy(x => x.Id).ToListAsync(cancellationToken);
        var lines = await db.SourceDocumentVoucherDraftLines.AsNoTracking().OrderBy(x => x.LineNumber).ToListAsync(cancellationToken);
        var cancellations = await db.SourceInvoiceCancellations.AsNoTracking().ToListAsync(cancellationToken);
        var reversals = await db.JournalReversalProposals.AsNoTracking().ToListAsync(cancellationToken);
        var plan = await accountPlans.ReadActiveAsync(cancellationToken);
        // FNS-D264 A2 (safe hold): a closed-then-reopened period is not offered; its vouchers stay PeriodWaiting.
        var periods = await db.Periods.AsNoTracking().Where(x => x.Status == 1
            && !db.PeriodReopenings.Any(r => r.PeriodId == x.Id && r.ApprovedBy != null)).ToListAsync(cancellationToken);
        var closed = await db.Periods.AsNoTracking().Where(x => x.Status == (int)AccountingPeriodStatus.Closed)
            .Select(x => new { x.StartsOn, x.EndsOn }).ToListAsync(cancellationToken);
        RequireCompany(companyId);
        var claims = rows.Where(x => AccountingSourceDocumentKindsV1.IsExpenseClaim(x.DocumentKind))
            .Select(x => AccountingExpenseVatSplitRulesV1.PreparerKey(x.Id)).ToArray();
        // Only the claims of this list are asked: the command log also holds every other command of the company.
        var preparers = claims.Length == 0 ? [] : await db.Commands.AsNoTracking()
            .Where(x => x.CommandName == AccountingExpenseVatSplitRulesV1.PreparerCommand && claims.Contains(x.IdempotencyKeyHash))
            .Select(x => new { x.IdempotencyKeyHash, x.ActorId }).ToDictionaryAsync(x => x.IdempotencyKeyHash, x => x.ActorId, cancellationToken);
        var holds = new Dictionary<(string Kind, DateOnly Date), string>();
        foreach (var (kind, date) in rows.Where(x => x.Status == 1).Select(x => (x.DocumentKind, x.DocumentDate)).Distinct())
        {
            if (await AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, companyId, kind, date, cancellationToken) is { } reason) holds.Add((kind, date), reason);
        }

        var result = new List<AccountingSourceVoucherViewV1>();
        foreach (var row in rows)
        {
            var effective = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, row,
                lines.Where(line => line.DraftId == row.Id).ToArray(), cancellationToken);
            RequireCompany(companyId);
            var cancellation = cancellations.SingleOrDefault(x => x.SourceDocumentId == row.SourceDocumentId);
            var hold = row.Status == 1 ? holds.GetValueOrDefault((row.DocumentKind, row.DocumentDate)) : null;
            var view = WithCancellation(View(row, effective.Lines, cancellation?.Reason),
                cancellation, reversals.Where(x => x.SourceJournalId == row.JournalId));
            result.Add(view with
            {
                Status = row.Status == 1 ? periods.Any(x => x.StartsOn <= row.DocumentDate && x.EndsOn >= row.DocumentDate)
                    ? "AwaitingApproval" : "PeriodWaiting" : view.Status,
                PreparedBy = AccountingSourceDocumentKindsV1.IsExpenseClaim(row.DocumentKind)
                    && Guid.TryParse(preparers.GetValueOrDefault(AccountingExpenseVatSplitRulesV1.PreparerKey(row.Id)), out var preparer) ? preparer : null,
                PeriodClosed = row.Status == 1 && closed.Any(x => x.StartsOn <= row.DocumentDate && x.EndsOn >= row.DocumentDate) ? true : null,
                MikroOwned = hold == AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro ? true : null,
                OwnerUnknown = hold == AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown ? true : null,
                OffsetDay = row.DocumentKind == AccountingSourceDocumentKindsV1.AdvanceAllocation ? rows.Where(x => x.DocumentKind == row.DocumentKind
                    && x.InvoiceId == row.InvoiceId && x.FinalizedVersion < row.FinalizedVersion).MinBy(x => x.FinalizedVersion)?.DocumentDate : null,
                Lines = view.Lines.Select(line =>
                {
                    var account = plan?.CompanyId == companyId && plan.Status == ApprovedAccountingSourceCatalogStatusV1.Active
                        ? plan.Package.Mirror.Lookup(new AccountRef(companyId, line.AccountId)) : null;
                    return line with { AccountCode = account?.Code, AccountName = account?.Name };
                }).ToArray(),
            });
        }
        return result.AsReadOnly();
    }

    public async Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> ListWaitingAsync(CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        var rows = await db.SourceDocumentAdmissions.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting
                && x.ReasonCode != AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro
                && !AccountingStockEventHoldV1.Reasons.Contains(x.ReasonCode))
            .StillWaiting(db.InventoryCostSources).NotCancelled(db.SourceInvoiceCancellations)
            // Filtered here, so closed rows never use up the page.
            .WithoutPostedFinanceReversal(db, companyId)
            .OrderBy(x => x.FirstAttemptedAtUtc).ThenBy(x => x.SourceDocumentId)
            .Take(AccountingSourceVoucherListV1.MaximumWaiting + 1).ToListAsync(cancellationToken);
        var originals = await OriginalVouchersAsync(rows, cancellationToken);
        RequireCompany(companyId);
        return rows.Select(x => new AccountingWaitingSourceDocumentViewV1(x.SourceDocumentId, x.DocumentKind, x.InvoiceId, x.FinalizedVersion,
            x.ReasonCode, x.AttemptCount, x.FirstAttemptedAtUtc, x.LastAttemptedAtUtc) { OriginalVoucher = originals.GetValueOrDefault(x.SourceDocumentId) }).ToArray();
    }

    public async Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> ListWithoutRuleAsync(CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        var rows = await db.SourceDocumentAdmissions.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting
                && AccountingStockEventHoldV1.Reasons.Contains(x.ReasonCode))
            .OrderBy(x => x.FirstAttemptedAtUtc).ThenBy(x => x.SourceDocumentId)
            .Take(AccountingSourceVoucherListV1.MaximumWaiting + 1).ToListAsync(cancellationToken);
        RequireCompany(companyId);
        return rows.Select(x => new AccountingWaitingSourceDocumentViewV1(x.SourceDocumentId, x.DocumentKind, x.InvoiceId, x.FinalizedVersion,
            x.ReasonCode, x.AttemptCount, x.FirstAttemptedAtUtc, x.LastAttemptedAtUtc)).ToArray();
    }

    public async Task<IReadOnlyList<AccountingWaitingSourceDocumentViewV1>> ListMikroOwnedAsync(CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        var rows = await db.SourceDocumentAdmissions.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == (int)AccountingSourceDocumentAdmissionStatusV1.Waiting
                && x.ReasonCode == AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro)
            .NotCancelled(db.SourceInvoiceCancellations)
            .OrderByDescending(x => x.FirstAttemptedAtUtc).ThenBy(x => x.SourceDocumentId)
            .Take(AccountingSourceVoucherListV1.MaximumWaiting + 1).ToListAsync(cancellationToken);
        RequireCompany(companyId);
        return rows.Select(x => new AccountingWaitingSourceDocumentViewV1(x.SourceDocumentId, x.DocumentKind, x.InvoiceId, x.FinalizedVersion,
            x.ReasonCode, x.AttemptCount, x.FirstAttemptedAtUtc, x.LastAttemptedAtUtc)).ToArray();
    }

    /// <summary>
    /// AG-078: the voucher of a bank receipt is a person's own draft, so its taking back must say whether that voucher is missing, still a
    /// draft or already in the ledger. The held content names the receipt; nothing is written here.
    /// </summary>
    private async Task<IReadOnlyDictionary<Guid, string>> OriginalVouchersAsync(
        IReadOnlyList<AccountingSourceDocumentAdmissionRow> rows, CancellationToken cancellationToken)
    {
        var receipts = rows.Where(x => x.DocumentKind == AccountingSourceDocumentKindsV1.PartyBankReceipt
            && x.ReasonCode == AccountingSourceDocumentAdmissionReasonsV1.FinanceReversalPending).ToDictionary(x => x.SourceDocumentId,
            x => AccountingWaitingSourceDocumentV1.Thaw(x.RequestJson, x.CompanyId, x.SourceDocumentId)?.Finance?.ReversesSourceId);
        // An advance or a claim payment is a source voucher of its own: its journal and its draft carry the original's document id.
        var advances = rows.Where(x => AccountingEmployeeAdvanceRejectionV1.IsRejectable(x.DocumentKind))
            .Select(x => (x.SourceDocumentId, Held: AccountingWaitingSourceDocumentV1.Thaw(x.RequestJson, x.CompanyId, x.SourceDocumentId)))
            .Where(x => x.Held is not null && AccountingEmployeeAdvanceRejectionV1.OriginalOf(x.Held) is not null)
            .ToDictionary(x => x.SourceDocumentId, x => AccountingEmployeeAdvanceRejectionV1.OriginalOf(x.Held!)!.Value);
        if (receipts.Count == 0 && advances.Count == 0) return new Dictionary<Guid, string>();
        var sources = receipts.Values.OfType<Guid>().Concat(advances.Values).Distinct().ToArray();
        var companyId = Company();
        var journals = await db.Journals.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Kind == (int)JournalKind.Original && sources.Contains(x.SourceId))
            .Select(x => new { x.SourceId, Reversed = db.Journals.Any(y => y.CompanyId == companyId && y.LinkedJournalId == x.Id && y.Kind == (int)JournalKind.Reversal) })
            .ToListAsync(cancellationToken);
        var drafts = await db.NormalJournalDrafts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && (x.Status == (int)NormalJournalDraftStatusV1.Draft
                || x.Status == (int)NormalJournalDraftStatusV1.AwaitingGeneralManager) && sources.Contains(x.SourceId))
            .Select(x => x.SourceId).ToListAsync(cancellationToken);
        var closed = advances.Count == 0 ? [] : await db.SourceDocumentVoucherDrafts.AsNoTracking()
            .Where(x => x.CompanyId == companyId && x.Status == AccountingSourceVoucherDraftStatusV1.Closed && x.ReturnReason == null && sources.Contains(x.SourceDocumentId))
            .Select(x => x.SourceDocumentId).ToListAsync(cancellationToken);
        return receipts.Concat(advances.Select(x => new KeyValuePair<Guid, Guid?>(x.Key, x.Value)))
            .ToDictionary(x => x.Key, x => x.Value is not { } source ? AccountingOriginalVoucherStatesV1.Unknown
            : journals.Any(y => y.SourceId == source && !y.Reversed) ? AccountingOriginalVoucherStatesV1.Posted
            : drafts.Contains(source) ? AccountingOriginalVoucherStatesV1.Draft
            : journals.Any(y => y.SourceId == source) ? AccountingOriginalVoucherStatesV1.Reversed
            : closed.Contains(source) ? AccountingOriginalVoucherStatesV1.Closed
            : AccountingOriginalVoucherStatesV1.None);
    }

    public async Task<AccountingSourceVoucherViewV1?> FindAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var companyId = Company();
        var row = await db.SourceDocumentVoucherDrafts.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (row is null) { RequireCompany(companyId); return null; }
        var lines = await db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(x => x.DraftId == id)
            .OrderBy(x => x.LineNumber).ToListAsync(cancellationToken);
        var cancellation = await db.SourceInvoiceCancellations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.SourceDocumentId == row.SourceDocumentId, cancellationToken);
        var reversals = await db.JournalReversalProposals.AsNoTracking().Where(x => x.SourceJournalId == row.JournalId)
            .ToListAsync(cancellationToken);
        var effective = await AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, row, lines, cancellationToken);
        RequireCompany(companyId);
        return WithCancellation(View(row, effective.Lines, cancellation?.Reason), cancellation, reversals);
    }

    public async Task<AccountingSourceVoucherViewV1> ApproveAsync(Guid id, long expectedVersion, Guid actorId,
        Func<CancellationToken, Task> freshAuthorityFence, AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default)
    {
        if (!IsOwnedApproval) throw Refuse("source_voucher_source_unavailable");
        var companyId = Company();
        if (actorId == Guid.Empty || !Guid.TryParse(metadata.ActorId, out var auditActor) || auditActor != actorId)
            throw Refuse("source_voucher_approval_refused");
        await freshAuthorityFence(cancellationToken);
        var source = await ApprovalRead(() => db.SourceDocumentVoucherDrafts.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.SourceDocumentId }).SingleOrDefaultAsync(cancellationToken), cancellationToken)
            ?? throw Refuse("source_voucher_not_found");
        RequireCompany(companyId);
        // The source-cancellation key range and the accounting period remain protected through the journal commit.
        var cancelled = await ApprovalRead(() => db.SourceInvoiceCancellations.AnyAsync(x => x.SourceDocumentId == source.SourceDocumentId, cancellationToken), cancellationToken);
        var row = await ApprovalRead(() => db.SourceDocumentVoucherDrafts.SingleAsync(x => x.Id == id, cancellationToken), cancellationToken);
        if (expectedVersion < 1 || row.Version != expectedVersion) throw new AccountingVersionConflictException(expectedVersion, row.Version);
        AccountingSourceVoucherRulesV1.RequireApproval(row.Status, row.SourceActorId, actorId, cancelled);
        // M-01: a draft older than the ownership record never becomes a second voucher beside Mikro's.
        if (await AccountingVoucherOwnerRulesV1.HoldReasonAsync(voucherOwners, companyId, row.DocumentKind, row.DocumentDate, cancellationToken) is not null)
            throw Refuse(AccountingVoucherOwnerRulesV1.ApprovalRefused);
        if (AccountingSourceDocumentKindsV1.IsExpenseClaim(row.DocumentKind))
        {
            var splitKey = AccountingExpenseVatSplitRulesV1.PreparerKey(row.Id);
            var preparer = await ApprovalRead(() => db.Commands.AsNoTracking().Where(x => x.CommandName == AccountingExpenseVatSplitRulesV1.PreparerCommand
                && x.IdempotencyKeyHash == splitKey).Select(x => x.ActorId).SingleOrDefaultAsync(cancellationToken), cancellationToken);
            AccountingExpenseVatSplitRulesV1.RequireOtherApprover(preparer, actorId);
        }

        var period = await ApprovalRead(() => db.Periods.SingleOrDefaultAsync(x => x.Status == 1 && x.StartsOn <= row.DocumentDate
            && x.EndsOn >= row.DocumentDate, cancellationToken), cancellationToken);
        if (period is null) throw Refuse("source_voucher_period_waiting");
        // FNS-D264 A2 (safe hold): no automatic journal into a closed-then-reopened period until a General Manager releases it;
        // the voucher keeps waiting with the existing period-waiting code and status.
        if (await ApprovalRead(() => AccountingReopenedPeriodHoldV1.IsReopenedAsync(db, period.Id, cancellationToken), cancellationToken))
            throw Refuse("source_voucher_period_waiting");
        var lines = await ApprovalRead(() => db.SourceDocumentVoucherDraftLines.AsNoTracking().Where(x => x.DraftId == id)
            .OrderBy(x => x.LineNumber).ToListAsync(cancellationToken), cancellationToken);
        var effective = await ApprovalRead(() => AccountingFiscalEffectiveVoucherLinesV1.ReadAsync(db, row, lines, cancellationToken), cancellationToken);
        lines = effective.Lines.ToList();
        if (row.DocumentKind == AccountingSourceDocumentKindsV1.RejectedExpenseReceivable)
        {
            // Asked again under the lock the reversal takes too: an expense voucher reversed since the draft was made leaves nothing to close.
            await AccountingRejectedExpenseReceivableGuardV1.LockAsync(db, companyId, row.InvoiceId, cancellationToken);
            var standing = await ApprovalRead(() => AccountingPostingAccountMappingStoreV1.ReadStandingExpenseAsync(db, row.InvoiceId, cancellationToken), cancellationToken);
            if (!AccountingRejectedExpenseReceivableV1.StillCloses([.. lines.Select(line =>
                new AccountingPostedExpenseLineV1(line.MappingKey, line.Side, line.AccountId, line.Amount))], standing))
                throw Refuse(AccountingRejectedExpenseReceivableV1.OriginalNotStanding);
        }

        var plan = await ApprovalRead(() => accountPlans.ReadActiveAsync(cancellationToken), cancellationToken);
        RequireCompany(companyId);
        if (plan is null || plan.CompanyId != companyId || plan.Status != ApprovedAccountingSourceCatalogStatusV1.Active
            || plan.Package.Mirror.CompanyId != companyId) throw Refuse("source_voucher_account_plan_missing");
        if (lines.Count == 0 || lines.Any(line => plan.Package.Mirror.Lookup(new AccountRef(companyId, line.AccountId)) is null))
            throw Refuse("source_voucher_account_not_in_plan");
        if ((await ApprovalRead(() => AccountingPostingAccountMappingStoreV1.ClosedAccountsAsync(db, [.. lines.Select(line => line.AccountId)], cancellationToken), cancellationToken)).Count > 0)
            throw Refuse("source_voucher_account_closed");
        var currency = MoneyCurrencyCandidatesV1.EnsureWellFormed(await ApprovalRead(() => currencies.GetMoneyCurrencyCandidatesAsync(cancellationToken), cancellationToken))
            .Where(x => x.Code == "TRY").ToArray();
        if (currency.Length != 1) throw Refuse("source_voucher_tl_currency_unavailable");
        // FNS-D259 second lock: the journal below is always in TL with the draft's functional amounts. A draft whose source is in
        // another currency is posted only when its TL equivalent was recorded with a rate; otherwise its amounts are foreign and the
        // approval refuses with the defined amount code, writing nothing.
        if (!AccountingSourceVoucherRulesV1.HasTlEquivalent(row.CurrencyId, currency[0].CurrencyId, row.ExchangeRate,
            [.. lines.Select(AccountingForeignLines.Read)])
            || lines.Any(line => AccountingForeignLines.Read(line)?.Gives(line.Amount) == false))
            throw Refuse("source_voucher_amount_unaccepted");
        foreach (var snapshot in effective.Snapshots)
        {
            if (fiscalMoney is null || snapshot.CurrencyId != currency[0].CurrencyId)
                throw Refuse("source_voucher_fiscal_profile_changed");
            var profile = await ApprovalRead(() => fiscalMoney.ReadProfileAsync(companyId, snapshot.CurrencyId, row.DocumentDate,
                cancellationToken), cancellationToken);
            if (profile.Profile.ProfileId != snapshot.MoneyProfileId || profile.Profile.Version != snapshot.MoneyProfileVersion
                || profile.Scale != snapshot.MoneyScale) throw Refuse("source_voucher_fiscal_profile_changed");
        }
        await freshAuthorityFence(cancellationToken);
        RequireCompany(companyId);
        var before = JsonSerializer.Serialize(View(row, lines, null), Json);
        var request = new PostingRequest("accounting.invoice-journal", row.Id.ToString("D"), row.Id,
            new SourceReference(companyId, row.SourceDocumentId, AccountingSourceDocumentPostingPurposesV1.InvoiceSource),
            "invoice-mapping/" + row.MappingVersion.ToString(CultureInfo.InvariantCulture), currency[0].CurrencyId,
            new PostingDates(row.DocumentDate, row.DocumentDate, null, clock.GetUtcNow()),
            lines.Select(line => new ProposedLine(line.MappingKey, new AccountRef(companyId, line.AccountId),
                (PostingSide)line.Side, line.Amount)).ToArray());
        var outcome = await ApprovalRead(() => posting.ReceiveAsync(request, period.Id, metadata with { Completion = null },
            lines.Select(AccountingForeignLines.Read).ToArray(), cancellationToken), cancellationToken);
        if (outcome.Kind != PostingOutcomeKind.Posted || outcome.Journal?.Id != row.Id)
            throw Refuse("source_voucher_posting_conflict");
        await freshAuthorityFence(cancellationToken);
        RequireCompany(companyId);
        var version = row.Version;
        row.Status = 2;
        row.PeriodId = period.Id;
        row.JournalId = outcome.Journal.Id;
        row.ApprovedBy = actorId;
        row.ApprovedAtUtc = clock.GetUtcNow();
        row.UpdatedAtUtc = row.ApprovedAtUtc.Value;
        row.Version = checked(version + 1);
        // S9p / FNS-D236: a Finance party reversal that waited for this original becomes its one proposal in this transaction.
        if (Application.Inbox.AccountingFinanceRejectionReversalInboxV1.HasSourceVoucherOriginal(row.DocumentKind))
        {
            await ApprovalReadFence(cancellationToken);
            await posting.AdvanceOwnedSourceVoucherPartyReversalsAsync(this, db, audit, approvalAuditWriter!, row, metadata, cancellationToken);
            await ApprovalReadFence(cancellationToken);
        }
        var result = View(row, lines, null);
        audit.Enqueue(new AuditEventDraft(companyId, "accounting.source-voucher.approved.v1", "Accounting.SourceVoucher",
            row.Id.ToString("D"), "Approve", version, row.Version, AuditActorTypes.User, metadata.ActorId,
            metadata.PermissionCode, metadata.RoleCodes, before, JsonSerializer.Serialize(result, Json),
            "Kesinleşmiş kaynak faturanın taslak fişi ayrı muhasebe yetkilisince onaylandı.", null,
            AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        if (metadata.Completion?.Invoke(result) is { } command)
            posting.CompleteOwnedSourceVoucherApproval(this, db, audit, approvalAuditWriter!, command);
        await posting.SaveOwnedSourceVoucherApprovalAsync(this, db, audit, approvalAuditWriter!, cancellationToken);
        await ApprovalReadFence(cancellationToken);
        return result;
    }

    internal static AccountingSourceVoucherViewV1 View(AccountingSourceDocumentVoucherDraftRow row,
        IEnumerable<AccountingSourceDocumentVoucherDraftLineRow> lines, string? cancellationReason) => new AccountingSourceVoucherViewV1(row.Id,
        row.CompanyId, row.DocumentKind, row.SourceDocumentId, row.InvoiceId, row.FinalizedVersion, row.SourceActorId,
        row.PartyId, row.CurrencyId, row.ExchangeRate, row.DocumentDate, row.DueDate,
        row.Status switch { 1 => row.PeriodId is null ? "PeriodWaiting" : "AwaitingApproval",
            2 => cancellationReason is null ? "Posted" : "CancellationReversalPending", 3 => "Cancelled", _ => throw new InvalidOperationException() },
        row.Version, row.MappingVersion, row.PeriodId, row.JournalId, row.ApprovedBy, row.ApprovedAtUtc,
        cancellationReason ?? (row.ReturnReason is { } returned ? "Geri gönderildi: " + returned : null) ?? (row.Status == AccountingSourceVoucherDraftStatusV1.Closed && row.EmployeeId is not null
            ? AccountingEmployeeAdvanceRejectionV1.ClosedReasonOf(row.DocumentKind) : null),
        lines.Select(line => new AccountingSourceVoucherLineViewV1(line.LineNumber, line.MappingKey,
            line.Side, line.AccountId, line.Amount.ToString("0.############################", CultureInfo.InvariantCulture),
            line.SourceLineNumber, line.VatRateCode, Foreign: ForeignView(line))).ToArray(), row.OfficialInvoiceNo,
        row.FunctionalPayable.ToString("0.############################", CultureInfo.InvariantCulture), EmployeeId: row.EmployeeId)
        {
            AdvanceUnknown = row.Status == 1 && row.AdvanceAmount is null && AccountingSourceDocumentKindsV1.CarriesAdvance(row.DocumentKind),
        };

    private static AccountingForeignAmountViewV1? ForeignView(AccountingSourceDocumentVoucherDraftLineRow line) =>
        AccountingForeignLines.Read(line) is not { } foreign ? null : new AccountingForeignAmountViewV1(foreign.CurrencyId, Text(foreign.Amount), Text(foreign.Rate), foreign.RateDate,
            foreign.RateType, foreign.RateSource);

    private static string Text(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);

    private Guid Company() => company.IsResolved && company.CompanyId != Guid.Empty ? company.CompanyId
        : throw Refuse(AccountingStoreCodes.CompanyContextMismatch);
    private void RequireCompany(Guid captured) { if (Company() != captured) throw Refuse(AccountingStoreCodes.CompanyContextMismatch); }
    private static AccountingStoreException Refuse(string code) => new AccountingStoreException(code, "Kaynak fatura fişi işlemi tamamlanamadı.");
}
