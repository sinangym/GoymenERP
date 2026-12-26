using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// MOD-01: the Finance-owned answer to the Sales-declared <see cref="ISalesPartyRiskReadPortV1"/> — one customer account's risk
/// inputs in the server-resolved company, from Finance's OWN store only (the Logistics AT-024 port shape). Untracked; it creates
/// nothing (no attempt, audit or version effect) and carries no authority: the Sales risk read measures its own name around it.
/// <list type="bullet">
/// <item><b>Open receivables</b> (DEC-FIN-005 / DEC-FIN-007 "açık alacak"): the OUTSTANDING amount of every OPEN Finance open
/// item of the party's company account, summed per currency as exact decimal text (no conversion, no rounding), LESS the
/// customer's unallocated payments in that currency, net of refunds paid back to the account (SAT-D52; down to zero, never
/// below). 2A: a cash receipt still waiting for its second person (FNS-D207 Pending)
/// is no payment here — neither its unallocated part nor an item it closed by an allocation (that item counts as open; see
/// <see cref="OpenReceivableSharesAsync"/>). No customer named is "Unavailable", never a recorded zero. The admitted open
/// items are approved official invoice installments (<see cref="FinanceOpenItemSourceKinds"/>), so the amounts include taxes. A
/// stored row that does not parse, or a per-currency sum that does not fit an exact <see cref="decimal"/>, makes the figure
/// <see cref="SalesPartyRiskFigureStateV1.Unavailable"/> — never a partial sum. No open item is a recorded zero (an empty list).
/// Customer instruments not yet collected are NOT added: the debt closes at collection (DEC-FIN-016), so the open item still
/// carries it — adding the instrument too would count it twice.</item>
/// <item><b>Credit limit</b> (API-85a, F018 §L1; Finance owns it, SAT-D51; Cari only shows it): the account's ONE approved
/// record of the credit limit master (<see cref="FinancePartyCreditLimitService"/>). An approved Set answers its exact amount in
/// its one currency (<c>IncludesTax</c> null: the notion does not apply to a limit). No approved record, or an approved Remove,
/// is <see cref="SalesPartyRiskFigureStateV1.NoSource"/> (<see cref="CreditLimitNotSet"/>) — never zero, never unlimited. A
/// stored record Finance cannot read exactly (or one naming another party) is <see cref="SalesPartyRiskFigureStateV1.Unavailable"/>.
/// A pending proposal never counts.</item>
/// <item><b>Collateral</b> (API-85b, F018 §L2; FNS-D31, FNS-D57): the account's held received collaterals of the collateral
/// master (<see cref="FinancePartyCollateralService"/>) in force on the read date (the company business day, FNS-D75),
/// each weighted by the Settings rate of its type at READ time (amount x rate / 100, exact), summed per currency
/// (<see cref="FinancePartyCollateralFigures"/>; <c>IncludesTax</c> null). No collateral in force is a recorded zero (an
/// empty list). A Settings catalog that cannot answer (the default until Settings registers one), an unknown type, a rate
/// outside 0–100, a stored row Finance cannot read, or a sum System.Decimal cannot hold exactly is
/// <see cref="SalesPartyRiskFigureStateV1.Unavailable"/> — never a partial sum and never an assumed rate. The collateral
/// haircut is OPEN-010 (still open): none is applied. The documentary risk (FNS-D58) is not part of this contract.</item>
/// </list>
/// </summary>
internal sealed partial class FinanceSalesPartyRiskReadPortV1(FinanceDbContext dbContext, ICompanyContext companyContext,
    IFinanceCollateralTypeCatalogReader collateralTypes, TimeProvider timeProvider, IFinanceCollateralPolicyReaderV1? collateralPolicies = null)
    : ISalesPartyRiskReadPortV1, ISalesPartyRiskReadPortV2
{
    /// <summary>Without a Settings collateral type catalog: the collateral figure fails closed when any collateral is held.</summary>
    public FinanceSalesPartyRiskReadPortV1(FinanceDbContext dbContext, ICompanyContext companyContext)
        : this(dbContext, companyContext, new UnavailableFinanceCollateralTypeCatalogReader(), TimeProvider.System)
    {
    }

    /// <summary>The stable source names this owner answers under.</summary>
    public const string OpenItemsSource = "finance.open-items";
    public const string CreditLimitSource = "finance.party-credit-limit";
    public const string CollateralSource = "finance.party-collateral";
    public const string BalanceDeductionsSource = "finance.balance-deductions";
    public const string DocumentaryRiskSource = "finance.customer-instruments";
    public const string PendingCashReceiptsSource = "finance.pending-cash-receipts";

    /// <summary>The stable reason codes of this owner's figures.</summary>
    public const string CreditLimitNotSet = "finance_credit_limit_not_set";
    public const string CreditLimitUnreadable = "finance_credit_limit_unreadable";
    public const string OpenItemUnreadable = "finance_open_item_unreadable";
    public const string CustomerUnidentified = "finance_customer_unidentified";

    public async Task<SalesPartyRiskReadAnswerV1> ReadPartyRiskAsync(Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Cari risk okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        var companyId = companyContext.CompanyId;
        // No customer named: nothing can be read for it — never a recorded zero.
        // SAT-D492: the gross open receivables and, separately, what the balance component nets off them; Sales nets both in TL.
        var unidentified = partyId == Guid.Empty || companyAccountId == Guid.Empty;
        var receivables = unidentified
            ? Unavailable(CustomerUnidentified)
            : await OpenReceivablesAsync(companyId, partyId, companyAccountId, cancellationToken, netPayments: false);
        var deductions = unidentified
            ? new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, BalanceDeductionsSource, [], null, CustomerUnidentified)
            : await BalanceDeductionsAsync(companyId, partyId, companyAccountId, cancellationToken);
        var (documentary, covering) = unidentified
            ? (new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, DocumentaryRiskSource, [], null, CustomerUnidentified),
                new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, DocumentaryRiskSource, [], null, CustomerUnidentified))
            : await DocumentaryRiskAsync(companyId, partyId, companyAccountId, cancellationToken);
        var creditLimit = partyId == Guid.Empty || companyAccountId == Guid.Empty
            ? new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CreditLimitSource, [], null, CustomerUnidentified)
            : await CreditLimitAsync(companyId, partyId, companyAccountId, cancellationToken);
        var collateral = partyId == Guid.Empty || companyAccountId == Guid.Empty
            ? new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CollateralSource, [], null, CustomerUnidentified)
            : await CollateralAsync(companyId, partyId, companyAccountId, cancellationToken);
        return new SalesPartyRiskReadAnswerV1(companyId, partyId, companyAccountId, receivables, creditLimit, collateral, deductions,
            documentary, covering);
    }

    /// <summary>
    /// API-85b: the weighted collateral of the account — its held received collaterals (effective, not released) in force on
    /// the read date, at the Settings rate of their type read now.
    /// </summary>
    private async Task<SalesPartyRiskFigureV1> CollateralAsync(Guid companyId, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        var held = await FinancePartyCollateralService.HeldReceivedAsync(dbContext, companyId, companyAccountId,
            cancellationToken);
        if (held.Any(row => row.PartyId != partyId))
        {
            // A collateral of another party on this account: never a guess.
            return new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CollateralSource, [], null,
                FinancePartyCollateralFigures.CollateralUnreadable);
        }

        var inputs = held.Select(FinancePartyCollateralService.HeldInput).ToList();
        if (FinancePartyCollateralService.ReadDate(timeProvider) is not { } asOf)
        {
            // FNS-D75: no collateral is dated in force by a UTC guess; with none held the figure is still a recorded zero.
            return inputs.Count == 0
                ? new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, CollateralSource, [], null, null)
                : new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CollateralSource, [], null,
                    FinanceBusinessDay.BusinessDayUnavailable);
        }

        var catalog = inputs.Any(input => FinancePartyCollateralFigures.IsInForce(input.ValidFrom, input.ValidUntil, asOf))
            ? await collateralTypes.ListAsync(companyId, asOf, cancellationToken)
            : null;
        var figure = await FinanceCollateralPolicyFigures.WeighAsync(companyId, inputs, catalog, collateralPolicies, asOf, cancellationToken);
        if (!figure.IsAvailable)
        {
            return new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CollateralSource, [], null,
                figure.ReasonCode);
        }

        var amounts = new List<SalesPartyRiskAmountV1>(figure.Amounts.Count);
        foreach (var amount in figure.Amounts)
        {
            if (!FinancePartyCollateralFigures.TryExactDecimal(amount.Amount, out var value))
            {
                // A weighted sum System.Decimal cannot hold exactly is never rounded to fit.
                return new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CollateralSource, [], null,
                    FinancePartyCollateralFigures.CollateralUnreadable);
            }

            amounts.Add(new SalesPartyRiskAmountV1(amount.CurrencyId, value));
        }

        return new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, CollateralSource, amounts,
            IncludesTax: null, null, figure.PolicyProofs?.Select(x => new SalesPartyRiskPolicyProofV1(x.CompanyId, x.CollateralId,
                x.CollateralRevision, x.CollateralTypeId, x.TypeVersion, x.BankInstitutionId, x.BankSourceVersion,
                x.RatePercent, x.SourceVersion, x.Scope, x.BusinessDate)).ToArray());
    }

    /// <summary>
    /// API-85a: the account's effective credit limit — its one approved record. A proposal (pending, rejected or superseded)
    /// and a superseded approved record never count.
    /// </summary>
    internal async Task<SalesPartyRiskFigureV1> CreditLimitAsync(Guid companyId, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        const int approved = FinancePartyCreditLimitService.Approved;
        var rows = await dbContext.PartyCreditLimits.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.CompanyAccountId == companyAccountId && row.Status == approved)
            .Select(row => new { row.PartyId, row.Kind, row.CurrencyId, row.AmountText })
            .Take(2)
            .ToListAsync(cancellationToken);
        if (rows.Count == 0)
        {
            return new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.NoSource, CreditLimitSource, [], null, CreditLimitNotSet);
        }

        var unreadable = new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, CreditLimitSource, [], null,
            CreditLimitUnreadable);
        var effective = rows[0];
        if (rows.Count > 1 || effective.PartyId != partyId)
        {
            // More than one effective record, or a record of another party on this account: never a guess.
            return unreadable;
        }

        if (effective.Kind == FinancePartyCreditLimitService.RemoveKind)
        {
            // An approved Remove: "no limit" — not zero and not unlimited.
            return effective.CurrencyId is null && effective.AmountText is null
                ? new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.NoSource, CreditLimitSource, [], null, CreditLimitNotSet)
                : unreadable;
        }

        if (effective.Kind != FinancePartyCreditLimitService.SetKind || effective.CurrencyId is not { } currencyId
            || currencyId == Guid.Empty || !FinancePartyCreditLimitService.IsExactAmount(effective.AmountText))
        {
            return unreadable;
        }

        var amount = decimal.Parse(effective.AmountText!, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        return new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, CreditLimitSource,
            [new SalesPartyRiskAmountV1(currencyId, amount)], IncludesTax: null, null);
    }

    /// <summary>
    /// The account's open receivables per currency. <paramref name="netPayments"/> true (the credit panel's per-currency view, the
    /// pre-SAT-D492 shape): less the unallocated payments of the same currency, down to zero. False (the risk port, SAT-D492): the
    /// gross receivables PLUS the unlinked part of every recorded outgoing payment to the account (a refund, SINAN-CEVAP
    /// 7545246157: money the customer received back reverses its credit; review A P1-1: it is netted in TL with every other
    /// item by Sales, never floored per currency); the deductions are answered on their own by <see cref="BalanceDeductionsAsync"/>.
    /// </summary>
    internal async Task<SalesPartyRiskFigureV1> OpenReceivablesAsync(Guid companyId, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken, bool netPayments = true)
    {
        if (await ReceivableItemSumsAsync(dbContext, companyId, partyId, companyAccountId, null, cancellationToken) is not { } sums)
        {
            return Unavailable();
        }

        if (!netPayments)
        {
            var refunds = new SortedDictionary<Guid, FinanceExactDecimalText>();
            if (await UnallocatedPaymentsAsync(companyId, partyId, companyAccountId, cancellationToken, refunds) is null)
            {
                return Unavailable();
            }

            foreach (var (currencyId, paidOut) in refunds)
            {
                sums[currencyId] = sums.TryGetValue(currencyId, out var sum) ? sum.Add(paidOut) : paidOut;
            }
        }
        else
        {
            // SAT-D52: the customer's payments not yet allocated to an invoice are deducted, per currency.
            if (await UnallocatedPaymentsAsync(companyId, partyId, companyAccountId, cancellationToken) is not { } unallocated)
            {
                return Unavailable();
            }

            foreach (var (currencyId, paid) in unallocated)
            {
                if (sums.TryGetValue(currencyId, out var owed))
                {
                    // Open receivables are deducted down to zero, never below: an advance beyond them is not a negative receivable.
                    sums[currencyId] = owed.CompareTo(paid) > 0 ? owed.Subtract(paid) : owed.Subtract(owed);
                }
            }
        }

        return Figure(sums, OpenItemsSource, OpenItemUnreadable);
    }

    /// <summary>
    /// The gross open receivable items of the account per currency (the item kinds and balance-transfer shares
    /// <see cref="OpenReceivablesAsync"/> counts), less the items in <paramref name="excludedItemIds"/>; null when a row cannot be
    /// read (no partial sum).
    /// </summary>
    private static async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> ReceivableItemSumsAsync(FinanceDbContext dbContext,
        Guid companyId, Guid partyId, Guid companyAccountId, IReadOnlySet<Guid>? excludedItemIds, CancellationToken cancellationToken,
        IDictionary<Guid, FinanceExactDecimalText>? excludedShares = null)
    {
        if (await OpenReceivableSharesAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken) is not { } items)
        {
            return null;
        }

        var sums = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var item in items)
        {
            // An excluded item is left out of the sums; its share of this account (the same transfer rule) is handed back.
            if (excludedItemIds?.Contains(item.Id) == true)
            {
                excludedShares?.Add(item.Id, item.Outstanding);
                continue;
            }

            sums[item.CurrencyId] = sums.TryGetValue(item.CurrencyId, out var sum) ? sum.Add(item.Outstanding) : item.Outstanding;
        }

        return sums;
    }

    /// <summary>One open receivable item the risk counts, with this account's share of its outstanding amount.</summary>
    internal sealed record OpenReceivableShare(Guid Id, Guid CurrencyId, string SourceKind, Guid SourceId, DateOnly? DueOn,
        FinanceExactDecimalText Outstanding);

    /// <summary>
    /// The OPEN receivable items the risk counts on the account (its own and those transferred to it), each with the account's
    /// share of its outstanding amount; null when a row cannot be read (no partial list). Shared by the risk's receivables and
    /// the cash-cover overdue debt (<see cref="FinancePartyCashCoverReadV1"/>), so both read one rule.
    /// <para>
    /// 2A (FNS-D241): a cash receipt still waiting for its
    /// second person (FNS-D207, <see cref="ReceiptApprovalStatuses.Pending"/>) opens no limit or shipment right — neither
    /// directly (its unallocated part, <see cref="UnallocatedPaymentsAsync(FinanceDbContext, Guid, Guid, Guid, CancellationToken, SortedDictionary{Guid, FinanceExactDecimalText}?, SortedDictionary{Guid, FinanceExactDecimalText}?, bool)"/>)
    /// nor through an item it closed. Every ACTIVE receipt allocation (<see cref="FinanceAllocationRow"/>, the only path by which
    /// a receipt closes an item) whose source is such a receipt is ignored here: its item-side amount is put back on the item
    /// (on the position the allocation spent: its beneficiary account, or the item's own account), so the item counts as open
    /// in the risk — a Closed item included. The stored item, the party ledger and the cash book are untouched (FNS-D207: the
    /// balance changes at once). Once the receipt is approved the allocation counts; a rejected receipt cannot be distributed.
    /// With <paramref name="pendingAllocated"/> the amounts put back on THIS account are collected per item currency.
    /// </para>
    /// </summary>
    internal static async Task<List<OpenReceivableShare>?> OpenReceivableSharesAsync(FinanceDbContext dbContext,
        Guid companyId, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken,
        SortedDictionary<Guid, FinanceExactDecimalText>? pendingAllocated = null, bool cashCoverVerifiedEndorsementOnly = false)
    {
        var open = FinanceOpenItemStatuses.Open;
        var closed = FinanceOpenItemStatuses.Closed;
        // 2A v3.1: the one approval filter (Pending, and a Rejected one that is never a payment either).
        var awaiting = FinanceCashReceiptApproval.AwaitingAllocations(dbContext, companyId);
        // FNS-D276 (kural; replaces SAT-D527 (2)'s interim "ciro sayılmaz"): for the CASH cover alone an ACTIVE
        // endorsement allocation is a payment of its item only when its instrument is a VERIFIED settlement
        // (FinanceVerifiedEndorsement); any other one (endorsed, unverified, revoked) is put back, so the item counts as open (in
        // the overdue debt when due). The credit (Vadeli) risk keeps the P2-f1a rule (the default, false).
        var uncollectedEndorsements = CashCoverEndorsementAllocations(dbContext, companyId);
        // MOD-15 / ALS-D42: only RECEIVABLE items are the customer's risk. A payable to the same party (it may also be a
        // supplier, DEC-CAR-001) is the company's own debt: it is neither added nor netted off here.
        var receivable = FinanceOpenItemDirectionCodes.Receivable;
        // FNS cari devir (PartyBalanceAssignments): an item transferred to this account counts with its transferred amount;
        // an item of this account transferred away counts only with what stays here. Historical rows are never rewritten.
        // 2A: a Closed item is read only when a Pending cash receipt's active allocation closed (part of) it.
        var rows = await FinancePartyBalanceAssignment.OpenItemsOf(dbContext, partyId, companyAccountId).AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Direction == receivable
                && (row.Status == open || row.Status == closed && awaiting.Any(allocation =>
                    allocation.CompanyId == companyId && allocation.OpenItemId == row.Id)
                    || row.Status == closed && cashCoverVerifiedEndorsementOnly && uncollectedEndorsements.Any(allocation =>
                        allocation.CompanyId == companyId && allocation.OpenItemId == row.Id)))
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.SourceKind, row.SourceId, row.DueOn,
                row.OutstandingAmountText })
            .ToListAsync(cancellationToken);
        var itemIds = rows.Select(row => row.Id).ToList();
        var itemAssignments = await AssignmentsAsync(dbContext, companyId, FinanceBalanceAssignmentKinds.OpenItem, itemIds,
            cancellationToken);
        var pendingAllocations = itemIds.Count == 0
            ? Array.Empty<FinanceAllocationRow>().ToLookup(allocation => allocation.OpenItemId)
            : (await awaiting.AsNoTracking()
                .Where(allocation => allocation.CompanyId == companyId && itemIds.Contains(allocation.OpenItemId))
                .ToListAsync(cancellationToken)).ToLookup(allocation => allocation.OpenItemId);
        if (cashCoverVerifiedEndorsementOnly && itemIds.Count != 0)
        {
            // The endorsement allocation is put back like an awaiting receipt allocation: same item, same position (it has no
            // beneficiary of its own, so the item's own account). Its source (the instrument) is never a Pending receipt, so it
            // is not "pending money".
            var endorsementPutBacks = (await uncollectedEndorsements.AsNoTracking()
                    .Where(allocation => itemIds.Contains(allocation.OpenItemId))
                    .ToListAsync(cancellationToken))
                .Select(allocation => new FinanceAllocationRow
                {
                    Id = allocation.Id, CompanyId = allocation.CompanyId, SourceId = allocation.InstrumentId,
                    OpenItemId = allocation.OpenItemId, CurrencyId = allocation.CurrencyId, AmountText = allocation.AmountText,
                    ItemCurrencyId = allocation.ItemCurrencyId, ItemAmountText = allocation.ItemAmountText,
                    Status = allocation.Status,
                });
            pendingAllocations = pendingAllocations.SelectMany(group => group).Concat(endorsementPutBacks)
                .ToLookup(allocation => allocation.OpenItemId);
        }

        // Only a Pending receipt's allocation is "pending money" (information); a Rejected one is put back all the same but shown nowhere.
        var awaitingSourceIds = pendingAllocations.SelectMany(group => group).Select(allocation => allocation.SourceId).Distinct().ToList();
        int? pendingStatus = ReceiptApprovalStatuses.Pending;
        var pendingSources = pendingAllocated is null || awaitingSourceIds.Count == 0
            ? new HashSet<Guid>()
            : (await dbContext.ReceiptDrafts.AsNoTracking()
                .Where(receipt => receipt.CompanyId == companyId && awaitingSourceIds.Contains(receipt.Id)
                    && receipt.ApprovalStatus == pendingStatus)
                .Select(receipt => receipt.Id).ToListAsync(cancellationToken)).ToHashSet();

        var items = new List<OpenReceivableShare>(rows.Count);
        foreach (var row in rows)
        {
            var assignments = itemAssignments[row.Id].ToArray();
            var basis = row.OutstandingAmountText;
            if (pendingAllocations[row.Id].Any())
            {
                if (!FinanceExactDecimalText.TryParseNonNegative(row.OutstandingAmountText, out var stored)
                    || PutBack(row.PartyId, row.CompanyAccountId, row.CurrencyId, stored, assignments, pendingAllocations[row.Id],
                        partyId, companyAccountId, pendingAllocated, pendingSources) is not { } restored)
                {
                    return null;
                }

                (basis, assignments) = restored;
            }

            // P2-e: a given supplier advance or overpayment (159) is money a supplier owes in goods or refund, not this
            // customer's credit exposure: it is neither added nor netted off (like a payable).
            if (row.SourceKind is FinanceOpenItemSourceKinds.OpeningSupplierAdvance or FinanceOpenItemSourceKinds.OpeningSupplierOverpayment)
                continue;
            // An opening receivable invoice (P2-e, Mikro 120 at 31.12, gross like the official invoice) is open exposure.
            if (row.CurrencyId == Guid.Empty
                || row.SourceKind is not (FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    or FinanceOpenItemSourceKinds.OpeningReceivableInvoice
                    // P2-f2 (SINAN-CEVAP 7591553851 item 2): the receivable an opening instrument re-opened on its dishonour
                    // or return is an open item like the invoice a normal dishonoured cheque leaves open — counted once, here,
                    // at its outstanding amount (a collection allocated to it reduces it).
                    or FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable
                    // P2-e3 (YOL-D115): the receivable of a cheque dishonoured / note protested before the opening, from the
                    // open receivables file — counted once, here. Its opening Bounced / Protested instrument is documentary risk
                    // and (being a receivable still open) also in the covering part, exactly like a dishonour in the ERP, so
                    // Sales takes it out of the balance and adds it back after the floor: the amount is not counted twice.
                    or FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable)
                || !FinanceExactDecimalText.TryParseNonNegative(basis, out _)
                || Share(row.PartyId, row.CompanyAccountId, row.CurrencyId, basis, assignments, partyId, companyAccountId)
                    is not { } outstanding)
            {
                // A stored row Finance cannot read (or an open-item source whose tax basis is not known here): no partial sum.
                return null;
            }

            items.Add(new OpenReceivableShare(row.Id, row.CurrencyId, row.SourceKind, row.SourceId, row.DueOn, outstanding));
        }

        return items;
    }

    /// <summary>
    /// FNS-D276: every ACTIVE endorsement allocation (F-03) whose instrument is NOT a verified settlement
    /// (<see cref="FinanceVerifiedEndorsement"/>) is no payment of its item for the cash cover. Company-pinned beside the
    /// tenant filter.
    /// </summary>
    internal static IQueryable<CustomerInstrumentAllocationRow> CashCoverEndorsementAllocations(FinanceDbContext dbContext,
        Guid companyId)
    {
        var active = FinanceAllocationStatuses.Active;
        var verified = FinanceVerifiedEndorsement.VerifiedSettledIds(dbContext, companyId);
        return dbContext.CustomerInstrumentAllocations.Where(allocation => allocation.CompanyId == companyId
            && allocation.Status == active && !verified.Contains(allocation.InstrumentId));
    }

    /// <summary>
    /// 2A: the item's outstanding amount and balance-transfer positions as if the Pending cash receipts' active allocations
    /// had not been made — each allocation's item-side amount (<see cref="FinanceAllocationSides.ItemAmount(FinanceAllocationRow)"/>)
    /// goes back to the position it spent (its beneficiary account, else the item's own account). The stored rows are not
    /// changed (copies). An allocation in another currency than the item's, an unreadable amount, or a beneficiary with no
    /// transfer position on the item → null (Unavailable, never a guess).
    /// </summary>
    private static (string Basis, FinancePartyBalanceAssignmentRow[] Assignments)? PutBack(Guid itemPartyId, Guid itemAccountId,
        Guid currencyId, FinanceExactDecimalText stored, FinancePartyBalanceAssignmentRow[] assignments,
        IEnumerable<FinanceAllocationRow> allocations, Guid partyId, Guid companyAccountId,
        SortedDictionary<Guid, FinanceExactDecimalText>? pendingAllocated, IReadOnlySet<Guid> pendingSources)
    {
        var total = stored;
        var copies = assignments.Select(row => new FinancePartyBalanceAssignmentRow
        {
            CompanyId = row.CompanyId, Kind = row.Kind, SourceId = row.SourceId, OriginalPartyId = row.OriginalPartyId,
            OriginalAccountId = row.OriginalAccountId, CurrentPartyId = row.CurrentPartyId, CurrentAccountId = row.CurrentAccountId,
            CurrencyId = row.CurrencyId, AvailableAmountText = row.AvailableAmountText, LastTransferId = row.LastTransferId,
            Version = row.Version,
        }).ToArray();
        foreach (var allocation in allocations)
        {
            if (FinanceAllocationSides.ItemCurrency(allocation) != currencyId
                || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var amount)
                || allocation.AllocationPartyId.HasValue != allocation.AllocationAccountId.HasValue)
            {
                return null;
            }

            total = total.Add(amount);
            var beneficiaryParty = allocation.AllocationPartyId ?? itemPartyId;
            var beneficiaryAccount = allocation.AllocationAccountId ?? itemAccountId;
            if (beneficiaryAccount != itemAccountId)
            {
                var position = copies.SingleOrDefault(row => row.CurrentAccountId == beneficiaryAccount);
                if (position is null || position.CurrentPartyId != beneficiaryParty
                    || !FinanceExactDecimalText.TryParseNonNegative(position.AvailableAmountText, out var available))
                {
                    return null;
                }

                position.AvailableAmountText = available.Add(amount).Text;
            }

            if (pendingAllocated is not null && pendingSources.Contains(allocation.SourceId)
                && beneficiaryParty == partyId && beneficiaryAccount == companyAccountId)
            {
                pendingAllocated[currencyId] = pendingAllocated.TryGetValue(currencyId, out var sum) ? sum.Add(amount) : amount;
            }
        }

        return (total.Text, copies);
    }

    /// <summary>
    /// 2A: per currency, what the account's Pending cash receipts (FNS-D207) would have
    /// given and the limit does NOT count yet — their unallocated share (<see cref="UnallocatedPaymentsAsync(FinanceDbContext, Guid, Guid, Guid, CancellationToken, SortedDictionary{Guid, FinanceExactDecimalText}?, SortedDictionary{Guid, FinanceExactDecimalText}?, bool)"/>)
    /// plus what they allocated to this account's items (put back by <see cref="OpenReceivableSharesAsync"/>, in the item's
    /// currency). Information only (the credit panel shows it); nothing is netted here. A row Finance cannot read → Unavailable.
    /// </summary>
    internal async Task<SalesPartyRiskFigureV1> PendingCashReceiptsAsync(Guid companyId, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        var pending = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var allocated = new SortedDictionary<Guid, FinanceExactDecimalText>();
        if (await UnallocatedPaymentsAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken,
                new SortedDictionary<Guid, FinanceExactDecimalText>(), pending) is null
            || await OpenReceivableSharesAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken, allocated) is null)
        {
            return Unavailable(OpenItemUnreadable) with { Source = PendingCashReceiptsSource };
        }

        foreach (var (currencyId, amount) in allocated)
        {
            pending[currencyId] = pending.TryGetValue(currencyId, out var sum) ? sum.Add(amount) : amount;
        }

        // A currency whose pending receipts are wholly allocated to items of another currency (FX-D) holds nothing here.
        foreach (var currencyId in pending.Where(pair => pair.Value.IsZero).Select(pair => pair.Key).ToList())
        {
            pending.Remove(currencyId);
        }

        return Figure(pending, PendingCashReceiptsSource, OpenItemUnreadable);
    }

    /// <summary>
    /// SAT-D492 (SAT-D488, SAT-D490, SAT-D491, SAT-D494): per currency, what the risk's balance component deducts from the gross
    /// open receivables — the customer's unallocated payments, received opening advances and overpayments (refunds paid back are
    /// on the receivable side, <see cref="OpenReceivablesAsync"/>, so one TL pool nets them; <see cref="UnallocatedPaymentsAsync"/>; SAT-D52: a cheque or DBS not yet paid is not a payment), PLUS every OPEN supplier
    /// invoice installment of the same account, due or not (an approved incoming official invoice or an opening payable invoice;
    /// SAT-D490: an order not yet invoiced is not one). A supplier advance or overpayment we gave is a receivable-direction item and
    /// is neither added nor deducted (SAT-D494). A payable item of a kind Finance does not know here, or any row it cannot read,
    /// makes the figure Unavailable — never a partial deduction. The amounts include taxes (gross invoice installments, money).
    /// </summary>
    internal async Task<SalesPartyRiskFigureV1> BalanceDeductionsAsync(Guid companyId, Guid partyId, Guid companyAccountId,
        CancellationToken cancellationToken)
    {
        // Review A P1-1: refunds are not netted here (per currency, down to zero, they could vanish); OpenReceivablesAsync adds them
        // to the receivable side and Sales nets everything in TL. The collected refunds are ignored here.
        if (await UnallocatedPaymentsAsync(companyId, partyId, companyAccountId, cancellationToken,
                new SortedDictionary<Guid, FinanceExactDecimalText>()) is not { } sums)
        {
            return Unavailable(OpenItemUnreadable) with { Source = BalanceDeductionsSource };
        }

        var open = FinanceOpenItemStatuses.Open;
        var payable = FinanceOpenItemDirectionCodes.Payable;
        const string customerAdvance = FinanceOpenItemSourceKinds.OpeningCustomerAdvance;
        const string customerOverpayment = FinanceOpenItemSourceKinds.OpeningCustomerOverpayment;
        // The customer advances are already in the unallocated payments; every other payable item must be a supplier invoice.
        var invoices = await FinancePartyBalanceAssignment.OpenItemsOf(dbContext, partyId, companyAccountId).AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Status == open && row.Direction == payable
                && row.SourceKind != customerAdvance && row.SourceKind != customerOverpayment)
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.SourceKind, row.OutstandingAmountText })
            .ToListAsync(cancellationToken);
        var assignments = await AssignmentsAsync(companyId, FinanceBalanceAssignmentKinds.OpenItem,
            invoices.Select(row => row.Id).ToList(), cancellationToken);
        var payables = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var invoice in invoices)
        {
            if (invoice.CurrencyId == Guid.Empty
                || invoice.SourceKind is not (FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                    or FinanceOpenItemSourceKinds.OpeningPayableInvoice)
                || !FinanceExactDecimalText.TryParseNonNegative(invoice.OutstandingAmountText, out _)
                || Share(invoice.PartyId, invoice.CompanyAccountId, invoice.CurrencyId, invoice.OutstandingAmountText,
                    assignments[invoice.Id].ToArray(), partyId, companyAccountId) is not { } owed)
            {
                return Unavailable(OpenItemUnreadable) with { Source = BalanceDeductionsSource };
            }

            payables[invoice.CurrencyId] = payables.TryGetValue(invoice.CurrencyId, out var owedSum) ? owedSum.Add(owed) : owed;
        }

        // SINAN-CEVAP 7568133617 item 3 (SAT-D492 deducts only OPEN supplier debt): in a dual-role party, the supplier debt
        // closed by an own cheque / note given to this account (P2-f1b, issued or paid — a returned or cancelled one re-opened
        // it) or by a customer instrument endorsed to it (P2-f1a, endorsed or settled — one that came back unpaid re-opened it)
        // is not open any more, so it is not deducted from the customer's risk. Those instruments are not allocated to the
        // supplier invoices, so they are taken off the open supplier invoices here, per currency and down to zero: an excess is
        // an advance to the supplier, which never changes the customer's risk (SAT-D494). A row Finance cannot read → Unavailable.
        // P2-f1c (#1285 review P3): an endorsement is allocatable only on the CUSTOMER side (the endorser's receivables); an
        // allocation never touches the endorsee's supplier invoices, so on this side the whole face value is the part not yet
        // closed against those invoices and nothing is deducted twice.
        if (await ClosedSupplierDebtAsync(companyId, partyId, companyAccountId, cancellationToken) is not { } closed)
        {
            return Unavailable(OpenItemUnreadable) with { Source = BalanceDeductionsSource };
        }

        foreach (var (currencyId, owedTotal) in payables)
        {
            var stillOpen = closed.TryGetValue(currencyId, out var paidByInstrument)
                ? owedTotal.CompareTo(paidByInstrument) > 0 ? owedTotal.Subtract(paidByInstrument) : owedTotal.Subtract(owedTotal)
                : owedTotal;
            sums[currencyId] = sums.TryGetValue(currencyId, out var sum) ? sum.Add(stillOpen) : stillOpen;
        }

        return Figure(sums, BalanceDeductionsSource, OpenItemUnreadable);
    }

    /// <summary>
    /// SINAN-CEVAP 7568133617 item 3: per currency, the supplier debt of the account closed by an instrument and not re-opened
    /// — own given cheques / notes Issued or Paid to it, and customer instruments Endorsed (or EndorsementSettled) to it.
    /// Null when a row cannot be read.
    /// <para>
    /// P2-f1c (#1285 review P3, pinned by a test): the open supplier invoices are read through the FX-D balance-assignment
    /// path (<see cref="FinancePartyBalanceAssignment.OpenItemsOf"/> + <see cref="Share"/>), but these instruments are read
    /// by the account they NAME (the given instrument's payee, the endorsee). They are not balance-assignment sources on
    /// this side (P2-f1d: <see cref="FinanceBalanceAssignmentKinds.Endorsement"/> moves only the ENDORSER's unallocated
    /// customer credit), so a balance transfer never moves them and the same path cannot be applied: an instrument stays
    /// with the account it names, as its party ledger row does.
    /// </para>
    /// </summary>
    private async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> ClosedSupplierDebtAsync(Guid companyId, Guid partyId,
        Guid companyAccountId, CancellationToken cancellationToken)
    {
        const int issued = (int)GivenInstrumentStatus.Issued;
        const int paid = (int)GivenInstrumentStatus.Paid;
        const int endorsed = (int)CustomerInstrumentStatus.Endorsed;
        const int settled = (int)CustomerInstrumentStatus.EndorsementSettled;
        // P2-f2: an opening given instrument, or one endorsed to it before the opening, closed a debt Mikro had already closed
        // (the payables opening file does not carry it), so it is not taken off the open supplier invoices again.
        var given = await dbContext.GivenInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                && (row.Status == issued || row.Status == paid) && row.OpeningOn == null)
            .Select(row => new { row.CurrencyId, row.AmountText })
            .ToListAsync(cancellationToken);
        var endorsedToIt = await dbContext.CustomerInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.EndorseePartyId == partyId
                && row.EndorseeCompanyAccountId == companyAccountId && (row.Status == endorsed || row.Status == settled)
                && (row.OpeningStatus == null || row.OpeningStatus != endorsed))
            .Select(row => new { row.CurrencyId, row.AmountText })
            .ToListAsync(cancellationToken);
        var sums = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var row in given.Concat(endorsedToIt))
        {
            if (row.CurrencyId == Guid.Empty || !FinanceExactDecimalText.TryParsePositive(row.AmountText, out var amount))
            {
                return null;
            }

            sums[row.CurrencyId] = sums.TryGetValue(row.CurrencyId, out var sum) ? sum.Add(amount) : amount;
        }

        return sums;
    }

    /// <summary>
    /// SAT-D492 with SINAN-CEVAP 7545199574 §3 (FNS-D31 (2), DEC-FIN-016): per currency, the customer's received cheques and notes
    /// not yet collected — in the portfolio or at the bank for collection. Their receivable stays open until collection, so Sales
    /// takes this amount out of the balance component and adds it back after the zero floor as documentary risk (never netted with
    /// supplier debt). SINAN-CEVAP 7551598203: a bounced or protested instrument is counted the same way — its debt is an open
    /// receivable, but it is never netted with supplier debt or advances. A collected one (its money is a payment) or one returned
    /// to the customer (its debt is an ordinary open receivable) is not counted. A row
    /// Finance cannot read → Unavailable. P2-f2's opening instruments in the portfolio or at the bank (whose opening receivable the
    /// instrument closed, Mikro's way) are NOT in the covering part: their receivable is not open, so nothing is taken out of the balance.
    /// <para>
    /// P2-f1a (SINAN-CEVAP 7555933914 item 2): an instrument ENDORSED to a supplier (and not yet settled) stays in the
    /// documentary risk until it is paid, but its receivable closed at the endorsement — so it is in the documentary risk and
    /// NOT in the covering part (the second figure: what is taken out of the balance, i.e. only the instruments whose
    /// receivable is still open — in the portfolio, at the bank, bounced or protested, an endorsed one that came back unpaid
    /// included). Sales adds the whole documentary risk after the zero floor and takes only the covering part out of the
    /// balance (e.g. endorsed 40, receivable closed, supplier debt 80 → 0 + 40 = 40). A settled endorsement
    /// (<see cref="CustomerInstrumentStatus.EndorsementSettled"/>) is neither.
    /// </para>
    /// <para>
    /// A dishonoured instrument whose receivable is a linked open item (<see cref="FinanceDishonouredInstrumentLink"/>: the
    /// opening <c>KarsiliksizEvrak</c> link, P2-e3, and — SINAN-CEVAP 7696971544 item 1 — the re-opened receivable of an
    /// instrument whose receivable the opening closed) counts only what is not yet collected on that item. A LIVE bounced /
    /// protested instrument (no opening status: a plain live cheque, a live endorsed one that came back unpaid; SINAN-CEVAP
    /// 7697199223 item 3, "Açık alacakla sınırla") counts at most the account's open receivable in its currency. SINAN-CEVAP
    /// 7704604342 item 1 and 7708109041 ("Açılış ve canlı aynı davranır"): ONE pool per currency, never below zero = the
    /// unlinked open receivable items <see cref="OpenReceivablesAsync"/> counts (same kinds and transfer shares) + every linked
    /// instrument's remaining amount (face value − collected on its item) − the face values of the same customer's covering
    /// portfolio / bank instruments. It is shared out in two passes, each oldest first (dishonour day, then due date, then id):
    /// the linked instruments first, each min(its remaining, what is left), then the live unlinked ones, each min(face value,
    /// what is left) — so without covering every amount is exactly what it was before (the pool is U + Σ remaining). The same
    /// amount is the documentary and the covering part. It changes no status (a linked instrument's 4/5 ↔ 10 step follows
    /// its item alone); a 0 is a 0. See <see cref="DocumentaryInstrumentsAsync"/>.
    /// </para>
    /// </summary>
    internal async Task<(SalesPartyRiskFigureV1 Documentary, SalesPartyRiskFigureV1 Covering)> DocumentaryRiskAsync(
        Guid companyId, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        const int inPortfolio = (int)CustomerInstrumentStatus.InPortfolio;
        const int atBank = (int)CustomerInstrumentStatus.AtBankForCollection;
        const int endorsed = (int)CustomerInstrumentStatus.Endorsed;
        if (await DocumentaryInstrumentsAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken) is not { } rows)
        {
            var unreadable = Unavailable(OpenItemUnreadable) with { Source = DocumentaryRiskSource };
            return (unreadable, unreadable);
        }

        var sums = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var covering = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var row in rows)
        {
            var amount = row.Amount;
            sums[row.CurrencyId] = sums.TryGetValue(row.CurrencyId, out var sum) ? sum.Add(amount) : amount;
            // P2-f2: an opening instrument in the portfolio or at the bank whose receivable the opening closed (Mikro's way)
            // has no open receivable to take out of the balance; it is documentary risk only, like an endorsed one. Once
            // dishonoured, its re-opened receivable is counted on the receivable side and covered here like any other.
            var closedByOpening = row.Status is inPortfolio or atBank && CustomerInstrumentOpening.ClosedReceivable(row.OpeningStatus);
            if (row.Status != endorsed && !closedByOpening)
            {
                covering[row.CurrencyId] = covering.TryGetValue(row.CurrencyId, out var open) ? open.Add(amount) : amount;
            }
        }

        return (Figure(sums, DocumentaryRiskSource, OpenItemUnreadable), Figure(covering, DocumentaryRiskSource, OpenItemUnreadable));
    }

    /// <summary>One instrument in the documentary risk and the amount it counts there (its face value, less what a linked item
    /// collected, or capped by the open receivable pool).</summary>
    internal sealed record DocumentaryInstrument(Guid Id, int Status, int? OpeningStatus, Guid CurrencyId, string AmountText,
        FinanceExactDecimalText Amount);

    /// <summary>
    /// The ONE documentary-risk amount rule, read by the Sales risk (<see cref="DocumentaryRiskAsync"/>) and the Finance credit
    /// panel / collateral view (<see cref="FinancePartyCollateralService.PortfolioAsync"/>) so both show the same figure: every
    /// instrument of the account in the portfolio, at the bank, bounced, protested or endorsed, with the amount it counts
    /// (P2-e3 / P2-e3c linked items, SINAN-CEVAP 7697199223 item 3 cap, 7704604342 item 1 and 7708109041 one pool for linked
    /// and live dishonoured instruments — see <see cref="DocumentaryRiskAsync"/>). A null <paramref name="partyId"/> reads the
    /// account's instruments whatever their party (the collateral view); the pool is then the one party the dishonoured
    /// instruments it shares out name (two parties → null). Null when anything cannot be read, the pool included.
    /// </summary>
    internal static async Task<List<DocumentaryInstrument>?> DocumentaryInstrumentsAsync(FinanceDbContext dbContext,
        Guid companyId, Guid? partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        var inRisk = DocumentaryRow.RiskStatuses;
        var query = dbContext.CustomerInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.CompanyAccountId == companyAccountId && inRisk.Contains(row.Status));
        if (partyId is { } party) query = query.Where(row => row.PartyId == party);
        var rows = await query
            .Select(row => new DocumentaryRow(row.Id, row.PartyId, row.Status, row.CurrencyId, row.AmountText, row.OpeningStatus,
                row.DueOn, row.StatusChangedOn))
            .ToListAsync(cancellationToken);
        return await DocumentaryInstrumentsAsync(dbContext, companyId, companyAccountId, rows, cancellationToken);
    }

    /// <summary>One customer instrument as the documentary-risk rule reads it.</summary>
    internal sealed record DocumentaryRow(Guid Id, Guid PartyId, int Status, Guid CurrencyId, string AmountText, int? OpeningStatus,
        DateOnly DueOn, DateOnly StatusChangedOn)
    {
        /// <summary>
        /// The statuses in the documentary risk, the one list the query filter and <see cref="InRisk"/> read: in the portfolio,
        /// at the bank, bounced, protested or endorsed.
        /// </summary>
        internal static readonly int[] RiskStatuses =
        [
            (int)CustomerInstrumentStatus.InPortfolio, (int)CustomerInstrumentStatus.AtBankForCollection,
            (int)CustomerInstrumentStatus.Bounced, (int)CustomerInstrumentStatus.Protested, (int)CustomerInstrumentStatus.Endorsed,
        ];

        /// <summary>In the documentary risk (<see cref="RiskStatuses"/>).</summary>
        internal bool InRisk => RiskStatuses.Contains(Status);
    }

    /// <summary>
    /// The rule over instruments already read (the account's, of one party or all; only <see cref="DocumentaryRow.InRisk"/> ones
    /// are counted), so a caller that reads the account's instruments for its own figure reads them once
    /// (<see cref="FinancePartyCollateralService.PortfolioAsync"/>).
    /// </summary>
    internal static async Task<List<DocumentaryInstrument>?> DocumentaryInstrumentsAsync(FinanceDbContext dbContext,
        Guid companyId, Guid companyAccountId, IReadOnlyList<DocumentaryRow> instruments, CancellationToken cancellationToken)
    {
        const int inPortfolio = (int)CustomerInstrumentStatus.InPortfolio;
        const int atBank = (int)CustomerInstrumentStatus.AtBankForCollection;
        const int bounced = (int)CustomerInstrumentStatus.Bounced;
        const int protested = (int)CustomerInstrumentStatus.Protested;
        var rows = instruments.Where(row => row.InRisk).ToList();
        // P2-e3 (SINAN-CEVAP 7655514554 item 1) and P2-e3c (7696971544 item 1): a dishonoured instrument linked to an open item
        // (KarsiliksizEvrak line, or its re-opened opening receivable) counts only what is not yet collected on that item (a
        // DishonouredSettled one is not read at all).
        var linked = rows.Where(row => FinanceDishonouredInstrumentLink.IsLinkable(row.OpeningStatus, row.Status))
            .Select(row => row.Id).ToList();
        var claimedItems = new Dictionary<Guid, Guid>();
        if (await FinanceDishonouredInstrumentLink.CollectedAsync(dbContext, linked, cancellationToken, claimedItems) is not { } collected)
        {
            return null;
        }

        // SINAN-CEVAP 7697199223 item 3, 7704604342 item 1, 7708109041: ONE pool per currency (never below zero) = the unlinked
        // open receivable items (U, this account's share) + every linked instrument's pooled part s = min(r, its item's share
        // of this account) (r = face − collected; the same transfer rule as U) − the covering portfolio / bank instruments' face
        // values; shared out in two passes, each oldest first: the linked ones (min(s, left) + (r − s): the part of its item a
        // balance transfer moved to another customer is never this customer's receivable, so this account's cheques never
        // cover it and it counts whole, like an unlinked opening instrument — #1384 review A P2-1), then the live unlinked ones
        // (min(face, left)). Without covering the pool is U + Σs, so every linked one keeps s + (r − s) = r and the unlinked
        // ones share U — exactly the amounts before, whatever the order or a balance transfer. An opening instrument left
        // unlinked keeps its whole face value outside the pool (README P2-e3, #1325 review B P3-1: the cautious side), and so
        // does one whose re-opened item cannot be found.
        var remaining = new Dictionary<Guid, FinanceExactDecimalText>();
        foreach (var row in rows.Where(row => collected.ContainsKey(row.Id)))
        {
            if (!FinanceDishonouredInstrumentLink.TryRemaining(row.AmountText, collected[row.Id], out var left)) return null;
            remaining[row.Id] = left;
        }

        var linkedShare = rows.Where(row => remaining.ContainsKey(row.Id)).ToList();
        var unlinked = rows.Where(row => row.Status is bounced or protested && row.OpeningStatus is null
            && !collected.ContainsKey(row.Id)).ToList();
        var capped = new Dictionary<Guid, FinanceExactDecimalText>();
        if (linkedShare.Count + unlinked.Count > 0)
        {
            var parties = linkedShare.Concat(unlinked).Select(row => row.PartyId).Distinct().ToList();
            var shares = new Dictionary<Guid, FinanceExactDecimalText>();
            if (parties.Count != 1
                || await ReceivableItemSumsAsync(dbContext, companyId, parties[0], companyAccountId, claimedItems.Keys.ToHashSet(),
                    cancellationToken, shares) is not { } pool)
            {
                return null;
            }

            var itemOf = claimedItems.ToDictionary(pair => pair.Value, pair => pair.Key);
            var pooled = new Dictionary<Guid, FinanceExactDecimalText>();
            foreach (var row in linkedShare)
            {
                // Its item's share of this account (none when the item is no longer open here or moved away entirely).
                var r = remaining[row.Id];
                var share = itemOf.TryGetValue(row.Id, out var itemId) && shares.TryGetValue(itemId, out var here) ? here : r.Subtract(r);
                var s = share.CompareTo(r) < 0 ? share : r;
                pooled[row.Id] = s;
                pool[row.CurrencyId] = pool.TryGetValue(row.CurrencyId, out var open) ? open.Add(s) : s;
            }

            // The covering part's portfolio / bank instruments of the same customer (an endorsed one, or one whose receivable the
            // opening closed, covers nothing): the receivable they already cover is not there for a dishonoured one too. Sales
            // deducts the covering part once from the balance (SAT-D492): risk = max(0, balance − covering) + documentary; a
            // dishonoured instrument's pooled amount is in both, so the same receivable is never counted twice.
            foreach (var row in rows.Where(row => row.PartyId == parties[0] && row.Status is inPortfolio or atBank
                         && !CustomerInstrumentOpening.ClosedReceivable(row.OpeningStatus)))
            {
                if (!FinanceExactDecimalText.TryParsePositive(row.AmountText, out var face)) return null;
                if (pool.TryGetValue(row.CurrencyId, out var open))
                {
                    pool[row.CurrencyId] = open.CompareTo(face) > 0 ? open.Subtract(face) : open.Subtract(open);
                }
            }

            // The dishonour day: a bounced / protested instrument's status date is the day of the step that made it so (no user
            // step leaves 4 / 5 for another dishonoured status), the same date its dishonour movement carries. Linked ones
            // first (#1376 follow-up: an older unlinked cheque never takes a linked instrument's own receivable), then the rest.
            foreach (var row in Oldest(linkedShare))
            {
                var s = pooled[row.Id];
                var fromPool = FinanceDishonouredInstrumentLink.Capped(s, pool.GetValueOrDefault(row.CurrencyId), out var left);
                capped[row.Id] = fromPool.Add(remaining[row.Id].Subtract(s));
                pool[row.CurrencyId] = left;
            }

            foreach (var row in Oldest(unlinked))
            {
                if (!FinanceDishonouredInstrumentLink.TryCapped(row.AmountText, pool.GetValueOrDefault(row.CurrencyId), out var amount,
                        out var left))
                {
                    return null;
                }

                capped[row.Id] = amount;
                pool[row.CurrencyId] = left;
            }
        }

        var result = new List<DocumentaryInstrument>(rows.Count);
        foreach (var row in rows)
        {
            if (row.CurrencyId == Guid.Empty
                || !FinanceDishonouredInstrumentLink.TryRemaining(row.AmountText, collected.GetValueOrDefault(row.Id), out var amount))
            {
                return null;
            }

            result.Add(new DocumentaryInstrument(row.Id, row.Status, row.OpeningStatus, row.CurrencyId, row.AmountText,
                capped.TryGetValue(row.Id, out var cap) ? cap : amount));
        }

        return result;
    }

    private static IEnumerable<DocumentaryRow> Oldest(IEnumerable<DocumentaryRow> rows) =>
        rows.OrderBy(row => row.StatusChangedOn).ThenBy(row => row.DueOn).ThenBy(row => row.Id);

    /// <summary>Exact per-currency sums as an available figure (taxes included), or Unavailable when one does not fit a decimal.</summary>
    private static SalesPartyRiskFigureV1 Figure(SortedDictionary<Guid, FinanceExactDecimalText> sums, string source, string unreadable)
    {
        var amounts = new List<SalesPartyRiskAmountV1>(sums.Count);
        foreach (var (currencyId, sum) in sums)
        {
            var text = sum.Text;
            if (!decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                || !FinanceExactDecimalText.Equal(text, amount.ToString(CultureInfo.InvariantCulture)))
            {
                // Finance keeps amounts without a digit limit; a sum System.Decimal cannot hold exactly is never rounded to fit.
                return Unavailable(unreadable) with { Source = source };
            }

            amounts.Add(new SalesPartyRiskAmountV1(currencyId, amount));
        }

        return Available(amounts) with { Source = source };
    }

    /// <summary>
    /// SAT-D52: per currency, the UNALLOCATED amount of every customer payment Finance recorded for the account — a recorded
    /// bank/POS receipt (<see cref="MoneyEventKinds.ManualBankReceiptRecorded"/>) or a COLLECTED cheque/note
    /// (<see cref="MoneyEventKinds.CustomerInstrumentCollected"/>). A cheque or note not yet collected (and DBS) has no money
    /// event, so it is never counted as paid before the bank pays (DEC-FIN-008, DEC-FIN-016). A source with no allocation state
    /// is wholly unallocated; an allocated one counts its state's unallocated amount; a payment with an APPROVED reversal is
    /// excluded (FIN-T06; its state is also zeroed by the barrier) and the reversal event itself is not a payment. Any row Finance cannot read → null (the caller answers
    /// Unavailable rather than a receivable that is too small or too large). Recorded outgoing payments to the same account
    /// (refunds; <c>OutgoingMoneyEventRow</c>): without <paramref name="refunds"/> (the credit panel) the whole payment is netted
    /// off the result per currency, down to zero; with it (SAT-D492, the risk port) only the part not linked to a supplier invoice
    /// (review A P1-2) is collected into <paramref name="refunds"/> per currency and the result is not netted (review A P1-1).
    /// Allocation itself is not touched here. 2A: a recorded cash
    /// receipt still waiting for its second person (FNS-D207, <see cref="ReceiptApprovalStatuses.Pending"/>) is NEVER in the
    /// result, whoever reads (the risk port, the credit panel, the cash cover <see cref="FinancePartyCashCoverReadV1"/>); with
    /// <paramref name="pendingCash"/> its unallocated share is collected there per currency (shown apart, information only).
    /// What such a receipt already allocated is put back on its items by <see cref="OpenReceivableSharesAsync"/>.
    /// </summary>
    internal Task<SortedDictionary<Guid, FinanceExactDecimalText>?> UnallocatedPaymentsAsync(Guid companyId, Guid partyId,
        Guid companyAccountId, CancellationToken cancellationToken, SortedDictionary<Guid, FinanceExactDecimalText>? refunds = null,
        SortedDictionary<Guid, FinanceExactDecimalText>? pendingCash = null) =>
        UnallocatedPaymentsAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken, refunds, pendingCash);

    /// <inheritdoc cref="UnallocatedPaymentsAsync(Guid, Guid, Guid, CancellationToken, SortedDictionary{Guid, FinanceExactDecimalText}?, SortedDictionary{Guid, FinanceExactDecimalText}?)"/>
    internal static async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> UnallocatedPaymentsAsync(FinanceDbContext dbContext,
        Guid companyId, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken,
        SortedDictionary<Guid, FinanceExactDecimalText>? refunds, SortedDictionary<Guid, FinanceExactDecimalText>? pendingCash,
        bool cashCoverVerifiedEndorsementOnly = false)
    {
        var unlinkedOutgoingOnly = refunds is not null;
        if (await UnallocatedReceiptCreditAsync(dbContext, companyId, partyId, companyAccountId, includeEndorsements: true,
                cancellationToken, pendingCash, cashCoverVerifiedEndorsementOnly) is not { } sums)
        {
            return null;
        }

        // P2-e SAT-D486 (SAT-D52): an opening customer advance or overpayment counts like an unallocated payment
        // (OpeningCustomerAdvancesAsync, the one reading the refundable advance shares). Any row Finance cannot read → null.
        if (await OpeningCustomerAdvancesAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken)
            is not { } openingAdvances)
        {
            return null;
        }

        foreach (var (currencyId, credit) in openingAdvances)
        {
            sums[currencyId] = sums.TryGetValue(currencyId, out var sum) ? sum.Add(credit) : credit;
        }

        // S41: a FINALIZED customer return credit counts ONCE. Its applied part already lowered the
        // original invoice's open items (the receivables, the overdue debt, the cash cover's per-invoice ReturnedAmount); its
        // ADVANCE part — what the items no longer held because the customer had already paid them (SAT-D294) — is money the
        // customer has, so it counts here like an opening customer advance, for every caller (the Sales risk / limit, the credit
        // panel, the cash cover). A refund of it is an outgoing payment netted below (SAT-D492): never both refunded and used.
        // FNS-D241: while an allocation of a cash receipt still awaiting its second person sits on the same invoice, that much of
        // the advance is withheld (the receipt, not yet money, may be what "paid" the items). Any unreadable row → null.
        if (await ReturnCreditAdvancesAsync(dbContext, companyId, partyId, companyAccountId, cancellationToken,
                cashCoverVerifiedEndorsementOnly) is not { } returnAdvances)
        {
            return null;
        }

        foreach (var (currencyId, advanceShare) in returnAdvances)
        {
            sums[currencyId] = sums.TryGetValue(currencyId, out var sum) ? sum.Add(advanceShare) : advanceShare;
        }

        // inceleme: recorded refunds to the same customer account give that money back (RecordedRefundsAsync): the credit
        // panel nets them off the unallocated credit per currency, down to zero (netting the sum once equals netting each row
        // down to zero); the risk port collects their unlinked part into `refunds` for the receivable side (SAT-D492).
        if (await RecordedRefundsAsync(dbContext, companyId, partyId, companyAccountId, unlinkedOutgoingOnly, cancellationToken)
            is not { } paidOutByCurrency)
        {
            return null;
        }

        foreach (var (currencyId, paidOut) in paidOutByCurrency)
        {
            if (refunds is not null)
            {
                refunds[currencyId] = refunds.TryGetValue(currencyId, out var given) ? given.Add(paidOut) : paidOut;
            }
            else if (sums.TryGetValue(currencyId, out var credit))
            {
                sums[currencyId] = credit.CompareTo(paidOut) > 0 ? credit.Subtract(paidOut) : credit.Subtract(credit);
            }
        }

        return sums;
    }

    /// <summary>
    /// The unallocated credit of the read account per currency: recorded receipts and collections (their unallocated part;
    /// an approved reversal or a rejected cash receipt has none), held where the explicit balance transfers
    /// (PartyBalanceAssignments, KLN-D38) put it now — the original account keeps what was not moved, a successor holds what
    /// was assigned to it — and, with <paramref name="includeEndorsements"/>, the unallocated part of this customer's endorsed
    /// instruments by the same rule. One reading for the risk port, the credit panel and the passive party gate (inceleme
    /// P2-1). 2A: a recorded cash receipt still waiting for its second person (FNS-D207,
    /// <see cref="ReceiptApprovalStatuses.Pending"/>) is never in the result, whoever reads; with <paramref name="pendingCash"/>
    /// its unallocated share is collected there per currency (information only). With <paramref name="cashCoverVerifiedEndorsementOnly"/>
    /// (FNS-D276, replacing SAT-D527 (2)) an endorsed instrument counts only once its collection is verified. Any row Finance
    /// cannot reconcile → null.
    /// </summary>
    internal static async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> UnallocatedReceiptCreditAsync(
        FinanceDbContext dbContext, Guid companyId, Guid partyId, Guid companyAccountId, bool includeEndorsements,
        CancellationToken cancellationToken, SortedDictionary<Guid, FinanceExactDecimalText>? pendingCash = null,
        bool cashCoverVerifiedEndorsementOnly = false)
    {
        var receipt = MoneyEventKinds.ManualBankReceiptRecorded;
        var collected = MoneyEventKinds.CustomerInstrumentCollected;
        const int receiptAssignment = FinanceBalanceAssignmentKinds.Receipt;
        var payments = await dbContext.MoneyEvents.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.Kind == receipt || row.Kind == collected)
                && (row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                    || row.Kind == receipt && dbContext.PartyBalanceAssignments.Any(a => a.CompanyId == companyId
                        && a.Kind == receiptAssignment && a.SourceId == row.SourceId
                        && a.CurrentPartyId == partyId && a.CurrentAccountId == companyAccountId)))
            .Select(row => new { row.SourceId, row.Kind, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.AmountText })
            .ToListAsync(cancellationToken);
        var sourceIds = payments.Select(row => row.SourceId).ToList();
        var approved = ReversalProposalStatuses.Approved;
        var reversed = sourceIds.Count == 0
            ? new HashSet<Guid>()
            : (await dbContext.ReversalProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && row.Status == approved && sourceIds.Contains(row.OriginalSourceId))
                .Select(row => row.OriginalSourceId)
                // E-35 / FNS-D211: a rejected cash receipt counts as reversed.
                .Concat(dbContext.ReceiptRejections.Where(row => row.CompanyId == companyId && sourceIds.Contains(row.OriginalSourceId))
                    .Select(row => row.OriginalSourceId))
                .ToListAsync(cancellationToken)).ToHashSet();
        var states = sourceIds.Count == 0
            ? []
            : await dbContext.SourceAllocationStates.AsNoTracking()
                .Where(row => row.CompanyId == companyId && sourceIds.Contains(row.SourceId))
                .Select(row => new { row.SourceId, row.CurrencyId, row.OriginalAmountText, row.UnallocatedAmountText })
                .ToListAsync(cancellationToken);
        var stateBySource = states.ToDictionary(row => row.SourceId);
        // FNS-D263 / FNS-D312: money a supplier paid back out of an advance or for a return is no customer payment and lowers no receivable.
        var refundParts = sourceIds.Count == 0
            ? []
            : (await dbContext.ReceiptDrafts.AsNoTracking()
                .Where(row => row.CompanyId == companyId && (row.RefundsAdvanceId != null || row.RefundsReturnId != null) && sourceIds.Contains(row.Id))
                .Select(row => new { row.Id, row.Purpose, row.AdvanceAmountText })
                .ToListAsync(cancellationToken)).ToDictionary(row => row.Id);
        var receiptAssignments = await AssignmentsAsync(dbContext, companyId, receiptAssignment,
            payments.Where(row => row.Kind == receipt).Select(row => row.SourceId).ToList(), cancellationToken);
        // 2A: read for every caller now (the risk port, the credit panel and the cash cover alike).
        var pendingSourceIds = sourceIds.Count == 0
            ? new Dictionary<Guid, int?>()
            : await PendingCashReceiptIdsAsync(dbContext, companyId,
                payments.Where(row => row.Kind == receipt).Select(row => row.SourceId).ToList(), cancellationToken);

        var sums = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var payment in payments)
        {
            if (payment.SourceId == Guid.Empty || payment.CurrencyId == Guid.Empty
                || !FinanceExactDecimalText.TryParsePositive(payment.AmountText, out var amount))
            {
                return null;
            }

            if (reversed.Contains(payment.SourceId))
            {
                // An approved reversal undid the payment (FIN-T06): it is not a payment any more, allocated or not.
                continue;
            }

            var unallocated = amount;
            if (stateBySource.TryGetValue(payment.SourceId, out var state))
            {
                if (state.CurrencyId != payment.CurrencyId
                    || !FinanceExactDecimalText.Equal(state.OriginalAmountText, payment.AmountText)
                    || !FinanceExactDecimalText.TryParseNonNegative(state.UnallocatedAmountText, out unallocated)
                    || unallocated.CompareTo(amount) > 0)
                {
                    return null;
                }
            }

            // A transferred receipt: only the unallocated amount explicitly assigned to an account counts there.
            var assigned = payment.Kind == receipt ? receiptAssignments[payment.SourceId].ToArray() : [];
            if (Share(payment.PartyId, payment.CompanyAccountId, payment.CurrencyId, unallocated.Text, assigned,
                    partyId, companyAccountId) is not { } share)
            {
                return null;
            }

            if (refundParts.TryGetValue(payment.SourceId, out var marked))
            {
                if (FinanceAdvanceRefundsV1.RefundPart(marked.Purpose, marked.AdvanceAmountText) is not { } part)
                {
                    return null;
                }

                share = share.CompareTo(part) <= 0 ? part.Subtract(part) : share.Subtract(part);
            }

            if (payment.Kind == receipt && pendingSourceIds.TryGetValue(payment.SourceId, out var approval))
            {
                // FNS-D207 + 2A: a cash receipt still waiting for its second person is
                // not yet collected money — for the cash cover, the Sales risk (limit and shipment) and the credit panel alike.
                // The party ledger and the cash book still move at once; only this credit is withheld until approval.
                // A rejected one (normally already out as reversed) is not pending money either: it is shown nowhere.
                if (pendingCash is not null && approval == ReceiptApprovalStatuses.Pending)
                {
                    pendingCash[payment.CurrencyId] = pendingCash.TryGetValue(payment.CurrencyId, out var waiting) ? waiting.Add(share) : share;
                }

                continue;
            }

            sums[payment.CurrencyId] = sums.TryGetValue(payment.CurrencyId, out var sum) ? sum.Add(share) : share;
        }

        if (!includeEndorsements) return sums;

        // P2-f1a (SINAN-CEVAP 7555933914 item 1): an instrument endorsed to a supplier closed the customer's receivable as if it
        // had been collected — like a collected cheque's money event, its face value is customer credit. P2-f1c (SINAN-CEVAP
        // 7568133617 item 2): the endorsement is an F-03 source now, so like a receipt only its UNALLOCATED part counts here —
        // the allocated part already reduced the invoice items' outstanding amount, and counting it again would deduct it
        // twice. Without an allocation state the whole face value is unallocated. It stays so after the endorsement is
        // settled; a dishonour after the endorsement re-opens the receivable (and reverses its allocations; the instrument is
        // Bounced / Protested again), so it is no longer counted. A state Finance cannot reconcile → null (Unavailable).
        // P2-f1d (SINAN-CEVAP 7578572430 item 2): a party balance transfer moves that unallocated credit like a receipt's —
        // it counts on the account that holds it now (the instrument's own account keeps only what was not moved), read
        // through the same assignment path as a transferred receipt, so it is counted once and on one account. The
        // instrument itself and its documentary risk stay with the account it names (DocumentaryRiskAsync is unchanged).
        const int endorsedStatus = (int)CustomerInstrumentStatus.Endorsed;
        const int settledStatus = (int)CustomerInstrumentStatus.EndorsementSettled;
        const int endorsementAssignment = FinanceBalanceAssignmentKinds.Endorsement;
        // P2-f2: an opening instrument whose customer was credited before the ERP (closed at the opening, or endorsed in
        // Mikro) carries no endorsement credit here.
        const int openingInPortfolio = (int)CustomerInstrumentStatus.InPortfolio;
        const int openingAtBank = (int)CustomerInstrumentStatus.AtBankForCollection;
        // FNS-D276 (kural; replaces SAT-D527 (2)'s interim "ciro sayılmaz"): for the CASH cover alone
        // (cashCoverVerifiedEndorsementOnly, FinancePartyCashCoverReadV1, and so the S10 refundable measure) an endorsed cheque is
        // money only as a VERIFIED settlement (FinanceVerifiedEndorsement), its unallocated part only. The credit (Vadeli) risk,
        // the credit panel and every other caller keep the P2-f1a rule (Endorsed and EndorsementSettled).
        var endorsedCounts = !cashCoverVerifiedEndorsementOnly;
        var verifiedSettled = FinanceVerifiedEndorsement.VerifiedSettledIds(dbContext, companyId);
        var endorsedInstruments = await dbContext.CustomerInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (endorsedCounts ? (row.Status == settledStatus || row.Status == endorsedStatus)
                    : verifiedSettled.Contains(row.Id))
                && (row.OpeningStatus == null || (row.OpeningStatus != openingInPortfolio && row.OpeningStatus != openingAtBank
                    && row.OpeningStatus != endorsedStatus))
                && (row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                    || dbContext.PartyBalanceAssignments.Any(a => a.CompanyId == companyId && a.Kind == endorsementAssignment
                        && a.SourceId == row.Id && a.CurrentPartyId == partyId && a.CurrentAccountId == companyAccountId)))
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.AmountText })
            .ToListAsync(cancellationToken);
        var endorsedIds = endorsedInstruments.Select(row => row.Id).ToList();
        var endorsementStates = endorsedIds.Count == 0
            ? []
            : (await dbContext.CustomerInstrumentAllocationStates.AsNoTracking()
                .Where(row => row.CompanyId == companyId && endorsedIds.Contains(row.InstrumentId))
                .Select(row => new { row.InstrumentId, row.CurrencyId, row.OriginalAmountText, row.UnallocatedAmountText })
                .ToListAsync(cancellationToken)).ToDictionary(row => row.InstrumentId);
        var endorsementAssignments = await AssignmentsAsync(dbContext, companyId, endorsementAssignment, endorsedIds, cancellationToken);
        foreach (var endorsedInstrument in endorsedInstruments)
        {
            if (endorsedInstrument.CurrencyId == Guid.Empty
                || !FinanceExactDecimalText.TryParsePositive(endorsedInstrument.AmountText, out var endorsedAmount))
            {
                return null;
            }

            if (endorsementStates.TryGetValue(endorsedInstrument.Id, out var endorsementState))
            {
                if (endorsementState.CurrencyId != endorsedInstrument.CurrencyId
                    || !FinanceExactDecimalText.Equal(endorsementState.OriginalAmountText, endorsedInstrument.AmountText)
                    || !FinanceExactDecimalText.TryParseNonNegative(endorsementState.UnallocatedAmountText, out var notAllocated)
                    || notAllocated.CompareTo(endorsedAmount) > 0)
                {
                    return null;
                }

                endorsedAmount = notAllocated;
            }

            if (Share(endorsedInstrument.PartyId, endorsedInstrument.CompanyAccountId, endorsedInstrument.CurrencyId,
                    endorsedAmount.Text, endorsementAssignments[endorsedInstrument.Id].ToArray(), partyId, companyAccountId)
                is not { } endorsedShare)
            {
                return null;
            }

            sums[endorsedInstrument.CurrencyId] = sums.TryGetValue(endorsedInstrument.CurrencyId, out var sum)
                ? sum.Add(endorsedShare) : endorsedShare;
        }

        return sums;
    }

    /// <summary>
    /// P2-e SAT-D486 (SAT-D52; down to zero is the implementation detail): per currency, the open amount of the account's
    /// opening customer advances and overpayments (<see cref="FinanceOpenItemSourceKinds.OpeningCustomerAdvance"/>,
    /// <see cref="FinanceOpenItemSourceKinds.OpeningCustomerOverpayment"/>: Mikro 340 at 31.12, an open payable item until it
    /// is offset). That is money the customer has already paid, so it counts like an unallocated payment; balance transfers
    /// are followed (the item's share held by the read account now). One reading for the risk port, the credit panel and the
    /// cash cover (<see cref="FinancePartyCashCoverReadV1"/>, the refundable-money measure's collected figure). Any row Finance
    /// cannot read → null (Unavailable), never a partial sum.
    /// </summary>
    internal static async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> OpeningCustomerAdvancesAsync(
        FinanceDbContext dbContext, Guid companyId, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        const string advance = FinanceOpenItemSourceKinds.OpeningCustomerAdvance;
        const string overpayment = FinanceOpenItemSourceKinds.OpeningCustomerOverpayment;
        var open = FinanceOpenItemStatuses.Open;
        var payable = FinanceOpenItemDirectionCodes.Payable;
        var advances = await FinancePartyBalanceAssignment.OpenItemsOf(dbContext, partyId, companyAccountId).AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Status == open && row.Direction == payable
                && (row.SourceKind == advance || row.SourceKind == overpayment))
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.OutstandingAmountText })
            .ToListAsync(cancellationToken);
        var advanceAssignments = await AssignmentsAsync(dbContext, companyId, FinanceBalanceAssignmentKinds.OpenItem,
            advances.Select(row => row.Id).ToList(), cancellationToken);
        var sums = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var prepaid in advances)
        {
            if (prepaid.CurrencyId == Guid.Empty || !FinanceExactDecimalText.TryParseNonNegative(prepaid.OutstandingAmountText, out _)
                || Share(prepaid.PartyId, prepaid.CompanyAccountId, prepaid.CurrencyId, prepaid.OutstandingAmountText,
                    advanceAssignments[prepaid.Id].ToArray(), partyId, companyAccountId) is not { } credit)
            {
                return null;
            }

            sums[prepaid.CurrencyId] = sums.TryGetValue(prepaid.CurrencyId, out var sum) ? sum.Add(credit) : credit;
        }

        return sums;
    }

    /// <summary>
    /// Per currency, the recorded R47 outgoing payments that gave customer credit back to the read account (refunds), held
    /// where the explicit balance transfers put them now. inceleme: a recorded outgoing payment to the same customer
    /// account (e.g. an advance refunded) gives that money back. kural: a payment recorded as a supplier
    /// payment is not a refund — its unlinked part is an advance given to the supplier, which does not change the customer's
    /// risk (SAT-D494) — so it is left out; a customer advance refund, or a payment recorded before the purpose existed
    /// (null, the conservative reading), is a refund. API-23: an outgoing payment with an approved reversal gave nothing
    /// back, so it is not counted. With <paramref name="unlinkedOnly"/> (SAT-D492, the risk port; kural, the customer's
    /// refundable money, through the cash cover) only the part not linked to an open payable item counts — its allocation
    /// state's unallocated amount; without it the whole payment counts (the credit panel). One reading for the
    /// risk port, the credit panel and the cash cover.
    /// Any outgoing row Finance cannot read → null (Unavailable), never a partial sum.
    /// </summary>
    internal static async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> RecordedRefundsAsync(FinanceDbContext dbContext,
        Guid companyId, Guid partyId, Guid companyAccountId, bool unlinkedOnly, CancellationToken cancellationToken)
    {
        const int paymentAssignment = FinanceBalanceAssignmentKinds.Payment;
        const int supplierPayment = (int)ManualBankPaymentPurpose.SupplierPayment;
        var outgoing = await dbContext.OutgoingMoneyEvents.AsNoTracking()
            .Where(row => row.CompanyId == companyId
                && (row.PartyId == partyId && row.CompanyAccountId == companyAccountId
                    || dbContext.PartyBalanceAssignments.Any(a => a.CompanyId == companyId && a.Kind == paymentAssignment
                        && a.SourceId == row.PaymentId && a.CurrentPartyId == partyId && a.CurrentAccountId == companyAccountId))
                && !dbContext.OutgoingMoneyEventReversals.Any(reversal =>
                    reversal.CompanyId == companyId && reversal.OriginalEventId == row.Id)
                && (row.Purpose == null || row.Purpose != supplierPayment))
            .Select(row => new { row.PaymentId, row.PartyId, row.CompanyAccountId, row.CurrencyId, row.AmountText })
            .ToListAsync(cancellationToken);
        var paymentAssignments = await AssignmentsAsync(dbContext, companyId, paymentAssignment,
            outgoing.Select(row => row.PaymentId).ToList(), cancellationToken);
        var outgoingIds = outgoing.Select(row => row.PaymentId).ToList();
        var outgoingStates = !unlinkedOnly || outgoingIds.Count == 0
            ? []
            : (await dbContext.PaymentAllocationStates.AsNoTracking()
                .Where(row => row.CompanyId == companyId && outgoingIds.Contains(row.PaymentId))
                .Select(row => new { row.PaymentId, row.CurrencyId, row.OriginalAmountText, row.UnallocatedAmountText })
                .ToListAsync(cancellationToken)).ToDictionary(row => row.PaymentId);
        var paid = new SortedDictionary<Guid, FinanceExactDecimalText>();
        foreach (var refund in outgoing)
        {
            if (refund.CurrencyId == Guid.Empty || !FinanceExactDecimalText.TryParsePositive(refund.AmountText, out var whole))
            {
                return null;
            }

            // SAT-D492 deductions: the part of the payment linked to a supplier invoice is already out of that invoice's open
            // amount; only the unlinked part gives customer credit back. A state Finance cannot reconcile → null (Unavailable).
            var basis = refund.AmountText;
            if (outgoingStates.TryGetValue(refund.PaymentId, out var linked))
            {
                if (linked.CurrencyId != refund.CurrencyId || !FinanceExactDecimalText.Equal(linked.OriginalAmountText, refund.AmountText)
                    || !FinanceExactDecimalText.TryParseNonNegative(linked.UnallocatedAmountText, out var unlinked)
                    || unlinked.CompareTo(whole) > 0)
                {
                    return null;
                }

                basis = linked.UnallocatedAmountText;
            }

            if (Share(refund.PartyId, refund.CompanyAccountId, refund.CurrencyId, basis,
                    paymentAssignments[refund.PaymentId].ToArray(), partyId, companyAccountId) is not { } paidOut)
            {
                return null;
            }

            paid[refund.CurrencyId] = paid.TryGetValue(refund.CurrencyId, out var given) ? given.Add(paidOut) : paidOut;
        }

        return paid;
    }

    /// <summary>
    /// S41: per currency, the advance part of the account's finalized customer return credits (the credit's own party and
    /// account), less — per original invoice — the item-side amounts of ACTIVE allocations of cash receipts still awaiting their
    /// second person on that invoice's receivable items (FNS-D241), never below zero; with <paramref name="cashCover"/> also never
    /// above what the ACTIVE allocations on those items really collected (<see cref="FinanceEndorsementCollectionEvidence"/>;
    /// S10 inceleme, inceleme). Null
    /// when a stored amount is unreadable.
    /// </summary>
    internal static async Task<SortedDictionary<Guid, FinanceExactDecimalText>?> ReturnCreditAdvancesAsync(FinanceDbContext dbContext,
        Guid companyId, Guid partyId, Guid companyAccountId, CancellationToken cancellationToken, bool cashCover = false)
    {
        const string customerReturn = FinanceCustomerReturnCreditRules.SourceKind;
        var result = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var credits = await dbContext.CustomerReturnCredits.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == customerReturn && row.PartyId == partyId
                && row.CompanyAccountId == companyAccountId)
            .Select(row => new { row.Id, row.OriginalInvoiceId, row.CurrencyId, row.AdvanceAmountText })
            .ToListAsync(cancellationToken);
        var advances = new Dictionary<(Guid Invoice, Guid Currency), FinanceExactDecimalText>();
        foreach (var credit in credits.OrderBy(row => row.Id))
        {
            if (credit.CurrencyId == Guid.Empty || !FinanceExactDecimalText.TryParseNonNegative(credit.AdvanceAmountText, out var advance))
            {
                return null;
            }

            if (advance.IsZero) continue;
            var key = (credit.OriginalInvoiceId, credit.CurrencyId);
            advances[key] = advances.TryGetValue(key, out var sum) ? sum.Add(advance) : advance;
        }

        if (advances.Count == 0) return result;
        var invoiceIds = advances.Keys.Select(key => key.Invoice).Distinct().ToList();
        const string installment = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment;
        var receivable = FinanceOpenItemDirectionCodes.Receivable;
        var items = await dbContext.OpenItems.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == installment && row.Direction == receivable
                && invoiceIds.Contains(row.SourceId))
            .Select(row => new { row.Id, row.SourceId, row.CurrencyId })
            .ToListAsync(cancellationToken);
        var awaiting = await FinanceCashReceiptApproval.AwaitingItemAmountsAsync(dbContext, items.Select(row => row.Id).ToList(),
            cancellationToken);
        // S10 inceleme + A P2: for the CASH cover alone (refund cap, cash-shipment gate) the advance is also capped by what
        // the ACTIVE allocations on the invoice really collected (FinanceEndorsementCollectionEvidence: approved receipts and
        // collected endorsements; a released allocation is neither counted nor deducted). The credit (Vadeli) risk keeps P2-f1a.
        var collected = cashCover
            ? await FinanceEndorsementCollectionEvidence.CollectedItemAmountsAsync(dbContext, companyId,
                items.Select(row => row.Id).ToList(), cancellationToken)
            : null;
        foreach (var ((invoiceId, currencyId), advance) in advances.OrderBy(pair => pair.Key.Invoice).ThenBy(pair => pair.Key.Currency))
        {
            var withheld = new FinanceExactDecimalText(0, 0);
            var paid = new FinanceExactDecimalText(0, 0);
            foreach (var item in items.Where(row => row.SourceId == invoiceId && row.CurrencyId == currencyId))
            {
                foreach (var text in awaiting[item.Id])
                {
                    if (!FinanceExactDecimalText.TryParsePositive(text, out var amount)) return null;
                    withheld = withheld.Add(amount);
                }

                foreach (var text in collected?[item.Id] ?? Enumerable.Empty<string>())
                {
                    if (!FinanceExactDecimalText.TryParsePositive(text, out var amount)) return null;
                    paid = paid.Add(amount);
                }
            }

            var counted = FinanceEndorsementCollectionEvidence.CountedAdvance(advance, withheld, collected is null ? null : paid);
            if (counted.IsZero) continue;
            result[currencyId] = result.TryGetValue(currencyId, out var sum) ? sum.Add(counted) : counted;
        }

        return result;
    }

    /// <summary>
    /// FNS-D207: the recorded cash receipts among <paramref name="receiptIds"/> whose second-person approval is not given, with
    /// their status. 2A v3.1: the one approval filter
    /// (<see cref="FinanceCashReceiptApproval.AwaitingReceipts"/>, Pending AND Rejected) — neither is collected money.
    /// </summary>
    private static async Task<Dictionary<Guid, int?>> PendingCashReceiptIdsAsync(FinanceDbContext dbContext, Guid companyId,
        IReadOnlyList<Guid> receiptIds, CancellationToken cancellationToken)
    {
        if (receiptIds.Count == 0)
        {
            return [];
        }

        return await FinanceCashReceiptApproval.AwaitingReceipts(dbContext).AsNoTracking()
            .Where(row => row.CompanyId == companyId && receiptIds.Contains(row.Id))
            .ToDictionaryAsync(row => row.Id, row => row.ApprovalStatus, cancellationToken);
    }

    private Task<ILookup<Guid, FinancePartyBalanceAssignmentRow>> AssignmentsAsync(Guid companyId, int kind,
        IReadOnlyList<Guid> sourceIds, CancellationToken cancellationToken) =>
        AssignmentsAsync(dbContext, companyId, kind, sourceIds, cancellationToken);

    private static async Task<ILookup<Guid, FinancePartyBalanceAssignmentRow>> AssignmentsAsync(FinanceDbContext dbContext,
        Guid companyId, int kind, IReadOnlyList<Guid> sourceIds, CancellationToken cancellationToken) => sourceIds.Count == 0
        ? Array.Empty<FinancePartyBalanceAssignmentRow>().ToLookup(row => row.SourceId)
        : (await dbContext.PartyBalanceAssignments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Kind == kind && sourceIds.Contains(row.SourceId))
            .ToListAsync(cancellationToken)).ToLookup(row => row.SourceId);

    /// <summary>
    /// The part of one source's amount that belongs to the read account under the explicit balance transfers
    /// (<see cref="FinanceAllocationPositions"/>): the original account keeps what was not transferred, a successor holds
    /// its assigned amount. An assignment Finance cannot reconcile with its source → null (Unavailable, never a guess).
    /// </summary>
    private static FinanceExactDecimalText? Share(Guid originalPartyId, Guid originalAccountId, Guid currencyId,
        string basis, IReadOnlyList<FinancePartyBalanceAssignmentRow> assignments, Guid partyId, Guid companyAccountId)
    {
        try
        {
            var position = new FinanceAllocationPositions(originalPartyId, originalAccountId, currencyId, basis, assignments)
                .All().SingleOrDefault(x => x.PartyId == partyId && x.CompanyAccountId == companyAccountId);
            var zero = new FinanceExactDecimalText(0, 0);
            return position is null ? zero : FinanceAllocationPositions.Amount(position.AvailableAmount);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static SalesPartyRiskFigureV1 Available(IReadOnlyList<SalesPartyRiskAmountV1> amounts) =>
        new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, OpenItemsSource, amounts, IncludesTax: true, null);

    private static SalesPartyRiskFigureV1 Unavailable(string reasonCode = OpenItemUnreadable) =>
        new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Unavailable, OpenItemsSource, [], null, reasonCode);
}
