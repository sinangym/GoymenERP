using System.Security.Cryptography;
using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The Finance-owned answer to <see cref="IFinancePartyCashCoverReadV1"/>: what one customer account has collected and may
/// still use for a cash sale, and what it owes overdue, in ONE currency, from Finance's own store only. Untracked; it writes
/// nothing (no attempt, audit or version effect) and carries no authority (the consumer fences around it).
/// <list type="bullet">
/// <item><b>CollectedAvailable</b>: the Sales risk's balance component for the account and currency
/// (<see cref="FinanceSalesPartyRiskReadPortV1.UnallocatedPaymentsAsync(FinanceDbContext, Guid, Guid, Guid, CancellationToken, SortedDictionary{Guid, FinanceExactDecimalText}?, SortedDictionary{Guid, FinanceExactDecimalText}?, bool)"/>,
/// the same helper the risk port reads): unallocated recorded bank/POS/cash receipts and collected instruments, the
/// the unallocated part of VERIFIED endorsement settlements only (FNS-D276, kural, <see cref="FinanceVerifiedEndorsement"/>;
/// it replaces SAT-D527 (2)'s interim "ciro sayılmaz"; the credit risk keeps its P2-f1a rule), the advance part of finalized customer return credits (S41), opening customer
/// advances and overpayments (their remaining open amount) —
/// LESS the unlinked part of refunds paid back (the risk port's sign: a refund is on the debt side, SAT-D492), down to zero.
/// A recorded cash receipt whose second-person approval is not given (FNS-D207 Pending, or Rejected) is left out.</item>
/// <item><b>PendingCashAmount</b>: what those Pending cash receipts hold for the account in the currency — their unallocated
/// share plus what they allocated to the account's items; information only. Such an
/// allocation is not a payment: its item counts as open (in the overdue debt when due), the allocation is not in
/// <c>AllocatedAmount</c>, and the exclusion is taken from the item's rest as if the allocation had not been made.</item>
/// <item><b>OverdueDebt</b>: the account's share of every OPEN receivable item the risk counts
/// (<see cref="FinanceSalesPartyRiskReadPortV1.OpenReceivableSharesAsync"/>) in the currency with an outstanding amount above
/// zero and due before <c>AsOf</c> or without a due date, LESS the per-invoice cash-use exclusions.
/// <b>NoDueDateDebt</b> is its undated part.</item>
/// <item><b>Per invoice</b>: the Sales invoice's items are the open items Finance admitted for it
/// (<see cref="FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment"/>, <c>SourceId</c> = the Sales invoice id, the
/// F2a admission binding). Excluded = min(the invoice's overdue remaining, the used amount); Allocated = the item-side sum of
/// its ACTIVE receipt allocations; Known = it has an Open or Closed item on the account.</item>
/// </list>
/// An account whose records in this company name another party, or a request whose company is empty or not the resolved one,
/// answers null. An account Finance has no record of in this company (another company's account included: the company filter
/// shows none of its rows) answers every amount "0" with <c>HasFinanceActivity</c> false — "no collection", never "unreadable";
/// the consumer proves the party ↔ account pair with its own party read. A row Finance cannot read throws (fail-closed). <c>SourceVersion</c> is the SHA-256 of the
/// sorted identities and versions of every row the read depends on, taken before and after the figures: when they differ the
/// read is repeated, and after <see cref="ConsistentReadAttempts"/> it throws rather than answer a torn read.
/// </summary>
internal sealed class FinancePartyCashCoverReadV1(FinanceDbContext dbContext, ICompanyContext companyContext)
    : IFinancePartyCashCoverReadV1
{
    internal const int ConsistentReadAttempts = 3;
    private static readonly FinanceExactDecimalText Zero = new FinanceExactDecimalText(0, 0);

    public async Task<FinancePartyCashCoverV1?> ReadAsync(FinancePartyCashCoverRequestV1 request, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CompanyId == Guid.Empty)
        {
            // An empty company is not a company: the same answer as another company's request.
            return null;
        }

        var uses = Validate(request);
        ct.ThrowIfCancellationRequested();
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty)
        {
            // Without a server-resolved company there is no tenant filter to read under: refuse, never read unscoped.
            throw new InvalidOperationException("Peşin kapsam okuması yalnız çözümlenmiş şirket bağlamında yapılır.");
        }

        if (request.CompanyId != companyContext.CompanyId)
        {
            // A request for another company than the server-resolved one is invalid here: null, never that company's rows.
            return null;
        }

        for (var attempt = 0; attempt < ConsistentReadAttempts; attempt++)
        {
            var before = await EvidenceAsync(request.CompanyId, request.PartyId, request.CompanyAccountId, ct);
            if (before.Mismatch)
            {
                return null;
            }

            // Without records the figures read nothing and every amount is zero: the same code path, no special answer.
            var figures = await FiguresAsync(request, uses, ct);
            var after = await EvidenceAsync(request.CompanyId, request.PartyId, request.CompanyAccountId, ct);
            if (string.Equals(before.Digest, after.Digest, StringComparison.Ordinal) && before.Known == after.Known
                && !after.Mismatch)
            {
                return figures with { HasFinanceActivity = before.Known, SourceVersion = before.Digest };
            }
        }

        throw new InvalidOperationException("Peşin kapsam okuması sırasında kayıtlar değişti; tutarlı bir okuma alınamadı.");
    }

    /// <summary>Input rules: identities set, a real day, each invoice once with an exact non-negative invariant decimal.</summary>
    internal static IReadOnlyList<(Guid InvoiceId, FinanceExactDecimalText Used)> Validate(FinancePartyCashCoverRequestV1 request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.CompanyId == Guid.Empty || request.PartyId == Guid.Empty || request.CompanyAccountId == Guid.Empty
            || request.CurrencyId == Guid.Empty)
        {
            throw new ArgumentException("Şirket, cari, hesap ve döviz kimlikleri boş olamaz.", nameof(request));
        }

        if (request.AsOf == default)
        {
            throw new ArgumentException("Okuma günü boş olamaz.", nameof(request));
        }

        if (request.CashUseInvoices is null)
        {
            throw new ArgumentException("Peşin kullanım listesi boş (null) olamaz; kullanım yoksa boş liste gönderilir.", nameof(request));
        }

        var seen = new HashSet<Guid>();
        var uses = new List<(Guid, FinanceExactDecimalText)>(request.CashUseInvoices.Count);
        foreach (var use in request.CashUseInvoices)
        {
            if (use is null || use.SalesInvoiceId == Guid.Empty)
            {
                throw new ArgumentException("Peşin kullanım satırında fatura kimliği yok.", nameof(request));
            }

            if (!seen.Add(use.SalesInvoiceId))
            {
                throw new ArgumentException("Aynı fatura peşin kullanım listesinde iki kez geçiyor.", nameof(request));
            }

            if (!FinanceExactDecimalText.TryParseNonNegative(use.UsedAmountText, out var used))
            {
                throw new ArgumentException("Kullanım tutarı negatif olmayan, değişmez kültürde ondalık metin olmalı.", nameof(request));
            }

            uses.Add((use.SalesInvoiceId, used));
        }

        return uses;
    }

    private async Task<FinancePartyCashCoverV1> FiguresAsync(FinancePartyCashCoverRequestV1 request,
        IReadOnlyList<(Guid InvoiceId, FinanceExactDecimalText Used)> uses, CancellationToken ct)
    {
        var (companyId, partyId, accountId, currencyId) = (request.CompanyId, request.PartyId, request.CompanyAccountId, request.CurrencyId);
        var refunds = new SortedDictionary<Guid, FinanceExactDecimalText>();
        var pending = new SortedDictionary<Guid, FinanceExactDecimalText>();
        // FNS-D276: an endorsed cheque is money here only as a verified settlement, its unallocated part only.
        var credit = await FinanceSalesPartyRiskReadPortV1.UnallocatedPaymentsAsync(dbContext, companyId, partyId, accountId, ct,
            refunds, pending, cashCoverVerifiedEndorsementOnly: true) ?? throw Unreadable();
        var collected = credit.GetValueOrDefault(currencyId, Zero);
        var paidBack = refunds.GetValueOrDefault(currencyId, Zero);
        // The risk port's sign: a refund paid back lowers the customer's credit. A single-currency "available" figure stops at zero.
        var collectedAvailable = collected.CompareTo(paidBack) > 0 ? collected.Subtract(paidBack) : Zero;

        // 2A: what a Pending cash receipt allocated is put back on its items (they stay open) and is still pending money.
        var pendingAllocated = new SortedDictionary<Guid, FinanceExactDecimalText>();
        // FNS-D276: an endorsement allocation is a payment of its item here only when its instrument is a verified settlement.
        var items = await FinanceSalesPartyRiskReadPortV1.OpenReceivableSharesAsync(dbContext, companyId, partyId, accountId, ct,
            pendingAllocated, cashCoverVerifiedEndorsementOnly: true) ?? throw Unreadable();
        var overdue = items.Where(item => item.CurrencyId == currencyId && !item.Outstanding.IsZero
            && (item.DueOn is null || item.DueOn < request.AsOf)).ToList();
        var gross = Sum(overdue.Select(item => item.Outstanding));
        var grossUndated = Sum(overdue.Where(item => item.DueOn is null).Select(item => item.Outstanding));

        var invoiceIds = uses.Select(use => use.InvoiceId).ToList();
        var (known, allocated, returned, offsets) = await InvoiceFactsAsync(companyId, partyId, accountId, currencyId, invoiceIds, ct);
        var excludedTotal = Zero;
        var excludedUndated = Zero;
        var covers = new List<FinanceCashUseInvoiceCoverV1>(uses.Count);
        foreach (var (invoiceId, used) in uses)
        {
            var invoiceItems = InvoiceOverdueItems(overdue, invoiceId);
            var excluded = Min(Sum(invoiceItems.Select(item => item.Outstanding)), used);
            excludedTotal = excludedTotal.Add(excluded);
            // ASSUMPTION: an invoice's exclusion is taken from its dated items first (oldest due first), then its undated ones.
            var left = excluded;
            foreach (var item in invoiceItems)
            {
                var take = Min(item.Outstanding, left);
                left = left.Subtract(take);
                if (item.DueOn is null)
                {
                    excludedUndated = excludedUndated.Add(take);
                }
            }

            covers.Add(new FinanceCashUseInvoiceCoverV1(invoiceId, Canonical(excluded),
                Canonical(allocated.GetValueOrDefault(invoiceId, Zero)), known.Contains(invoiceId),
                Canonical(returned.GetValueOrDefault(invoiceId, Zero)), Canonical(offsets.GetValueOrDefault(invoiceId, Zero))));
        }

        // S10 inceleme (FNS-D270): refund requests not yet recorded are reserved for the refund, so no shipment uses them.
        var reserved = await FinanceCustomerRefundCashUseGuard.ReservedRefundsAsync(dbContext, companyId, partyId, accountId, currencyId,
            null, ct) ?? throw Unreadable();
        return new FinancePartyCashCoverV1(companyId, partyId, accountId, currencyId, request.AsOf, Canonical(collectedAvailable),
            Canonical(pending.GetValueOrDefault(currencyId, Zero).Add(pendingAllocated.GetValueOrDefault(currencyId, Zero))),
            Canonical(gross.Subtract(excludedTotal)),
            Canonical(grossUndated.Subtract(excludedUndated)), covers, HasFinanceActivity: false, string.Empty, Canonical(reserved));
    }

    /// <summary>One invoice's items in the overdue debt, in the order its exclusion consumes them: dated (oldest due first), then undated.</summary>
    internal static List<FinanceSalesPartyRiskReadPortV1.OpenReceivableShare> InvoiceOverdueItems(
        IEnumerable<FinanceSalesPartyRiskReadPortV1.OpenReceivableShare> overdue, Guid invoiceId) =>
        [.. overdue.Where(item => item.SourceKind == FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment && item.SourceId == invoiceId)
            .OrderBy(item => item.DueOn is null ? 1 : 0).ThenBy(item => item.DueOn).ThenBy(item => item.Id)];

    /// <summary>
    /// Which requested invoices have an Open or Closed admitted item on the account (its own or transferred to it), and the
    /// item-side sum of the ACTIVE receipt allocations on those of its items in the read currency, and
    /// the sum of what FINALIZED customer return credits reduced on those items (<c>CustomerReturnCreditItems</c>, the credit's
    /// applied part; append-only, a credit is never cancelled).
    /// </summary>
    private async Task<(HashSet<Guid> Known, Dictionary<Guid, FinanceExactDecimalText> Allocated,
        Dictionary<Guid, FinanceExactDecimalText> Returned, Dictionary<Guid, FinanceExactDecimalText> Offsets)> InvoiceFactsAsync(Guid companyId,
        Guid partyId, Guid accountId, Guid currencyId, List<Guid> invoiceIds, CancellationToken ct)
    {
        var known = new HashSet<Guid>();
        var allocated = new Dictionary<Guid, FinanceExactDecimalText>();
        var returned = new Dictionary<Guid, FinanceExactDecimalText>();
        var offsets = new Dictionary<Guid, FinanceExactDecimalText>();
        if (invoiceIds.Count == 0)
        {
            return (known, allocated, returned, offsets);
        }

        const string kind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment;
        var open = FinanceOpenItemStatuses.Open;
        var closed = FinanceOpenItemStatuses.Closed;
        var receivable = FinanceOpenItemDirectionCodes.Receivable;
        var invoiceItems = await FinancePartyBalanceAssignment.OpenItemsOf(dbContext, partyId, accountId).AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == kind && row.Direction == receivable
                && invoiceIds.Contains(row.SourceId) && (row.Status == open || row.Status == closed))
            .Select(row => new { row.Id, row.SourceId, row.CurrencyId })
            .ToListAsync(ct);
        known.UnionWith(invoiceItems.Select(row => row.SourceId));

        var itemInvoice = invoiceItems.Where(row => row.CurrencyId == currencyId).ToDictionary(row => row.Id, row => row.SourceId);
        var itemIds = itemInvoice.Keys.ToList();
        if (itemIds.Count == 0)
        {
            return (known, allocated, returned, offsets);
        }

        var active = FinanceAllocationStatuses.Active;
        // 2A v3.1: the one approval filter — Pending and Rejected alike are no payment.
        var awaiting = FinanceCashReceiptApproval.AwaitingReceipts(dbContext);
        // 2A: an allocation of a cash receipt still waiting for its second person is not
        // a payment of the invoice yet — it is not in AllocatedAmount (and its item counts as open in the overdue debt).
        var allocations = await dbContext.Allocations.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Status == active && itemIds.Contains(row.OpenItemId)
                && !awaiting.Any(receipt => receipt.CompanyId == companyId && receipt.Id == row.SourceId))
            .ToListAsync(ct);
        foreach (var allocation in allocations)
        {
            if (FinanceAllocationSides.ItemCurrency(allocation) != currencyId
                || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var amount))
            {
                throw Unreadable();
            }

            var invoiceId = itemInvoice[allocation.OpenItemId];
            allocated[invoiceId] = allocated.TryGetValue(invoiceId, out var sum) ? sum.Add(amount) : amount;
        }

        // S10: the part of the invoice's items a finalized customer return took (the goods came back). Its advance part (what the
        // items no longer held) is collected money in UnallocatedPaymentsAsync instead — S41: never both.
        foreach (var reduction in await ReturnReductionsAsync(dbContext, companyId, itemIds, ct))
        {
            if (!FinanceExactDecimalText.TryParsePositive(reduction.ReducedAmountText, out var amount))
            {
                throw Unreadable();
            }

            var invoiceId = itemInvoice[reduction.OpenItemId];
            returned[invoiceId] = returned.TryGetValue(invoiceId, out var sum) ? sum.Add(amount) : amount;
        }

        // S10 offset fix: an approved party offset (cari mahsup) on the invoice's receivable item paid it without the collection;
        // its reversal, once approved, holds the use again. Item currency (an offset leg is in its item's currency).
        foreach (var offset in await OffsetsAsync(dbContext, companyId, itemIds, ct))
        {
            if (!FinanceExactDecimalText.TryParsePositive(offset.AmountText, out var amount) || offset.CurrencyId != currencyId)
            {
                throw Unreadable();
            }

            var invoiceId = itemInvoice[offset.ReceivableOpenItemId];
            offsets[invoiceId] = offsets.TryGetValue(invoiceId, out var sum) ? sum.Add(amount) : amount;
        }

        return (known, allocated, returned, offsets);
    }

    /// <summary>The customer return reductions (never a supplier return's) on <paramref name="itemIds"/>.</summary>
    internal static Task<List<FinanceCustomerReturnCreditItemRow>> ReturnReductionsAsync(FinanceDbContext dbContext, Guid companyId,
        List<Guid> itemIds, CancellationToken ct)
    {
        const string customerReturn = FinanceCustomerReturnCreditRules.SourceKind;
        return dbContext.CustomerReturnCreditItems.AsNoTracking()
            .Where(row => row.CompanyId == companyId && itemIds.Contains(row.OpenItemId)
                && dbContext.CustomerReturnCredits.Any(credit => credit.CompanyId == companyId && credit.Id == row.CreditId
                    && credit.SourceKind == customerReturn))
            .ToListAsync(ct);
    }

    /// <summary>The APPROVED party offsets on <paramref name="itemIds"/> (receivable leg) whose reversal is not approved.</summary>
    internal static Task<List<FinancePartyOffsetRow>> OffsetsAsync(FinanceDbContext dbContext, Guid companyId, List<Guid> itemIds,
        CancellationToken ct)
    {
        var approved = FinancePartyOffsetStatuses.Approved;
        return dbContext.PartyOffsets.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.Status == approved && itemIds.Contains(row.ReceivableOpenItemId)
                && !dbContext.PartyOffsetReversals.Any(reversal => reversal.CompanyId == companyId && reversal.OffsetId == row.Id
                    && reversal.Status == approved))
            .ToListAsync(ct);
    }

    internal sealed record Evidence(bool Known, bool Mismatch, string Digest);

    /// <summary>
    /// Every row the figures read (a superset is harmless: it only makes the version change more often), with whether Finance
    /// knows the account for this party and whether any record of the account names another party.
    /// </summary>
    private async Task<Evidence> EvidenceAsync(Guid companyId, Guid partyId, Guid accountId, CancellationToken ct)
    {
        var tokens = new List<string>();
        var known = false;
        var mismatch = false;
        void Own(Guid party, Guid account)
        {
            if (account != accountId) return;
            if (party == partyId) known = true;
            else mismatch = true;
        }

        var touching = await dbContext.PartyBalanceAssignments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.CurrentAccountId == accountId || row.OriginalAccountId == accountId))
            .Select(row => row.SourceId).Distinct().ToListAsync(ct);
        var assignments = touching.Count == 0
            ? []
            : await dbContext.PartyBalanceAssignments.AsNoTracking()
                .Where(row => row.CompanyId == companyId && touching.Contains(row.SourceId))
                .ToListAsync(ct);
        foreach (var row in assignments)
        {
            tokens.Add($"PBA|{row.Kind}|{row.SourceId:N}|{row.CurrentPartyId:N}|{row.CurrentAccountId:N}|{row.Version}");
            if (row.CurrentAccountId == accountId) Own(row.CurrentPartyId, row.CurrentAccountId);
            if (row.OriginalAccountId == accountId) Own(row.OriginalPartyId, row.OriginalAccountId);
        }

        List<Guid> Assigned(int kind) => [.. assignments.Where(row => row.Kind == kind).Select(row => row.SourceId).Distinct()];

        var assignedItems = Assigned(FinanceBalanceAssignmentKinds.OpenItem);
        var items = await dbContext.OpenItems.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.CompanyAccountId == accountId || assignedItems.Contains(row.Id)))
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.Version })
            .ToListAsync(ct);
        foreach (var row in items)
        {
            tokens.Add($"OI|{row.Id:N}|{row.Version}");
            Own(row.PartyId, row.CompanyAccountId);
        }

        var itemIds = items.Select(row => row.Id).ToList();
        var allocationSources = new List<Guid>();
        if (itemIds.Count > 0)
        {
            var allocations = await dbContext.Allocations.AsNoTracking()
                .Where(row => row.CompanyId == companyId && itemIds.Contains(row.OpenItemId))
                .Select(row => new { row.Id, row.SourceId, row.Version }).ToListAsync(ct);
            tokens.AddRange(allocations.Select(row => $"AL|{row.Id:N}|{row.Version}"));
            // 2A: an allocation counts only once its receipt is approved, so the approval of its receipt moves the version.
            allocationSources.AddRange(allocations.Select(row => row.SourceId).Distinct());
            // FNS-D276: an endorsement allocation counts only while its instrument is a verified settlement; the allocation and
            // its instrument's version (settlement with evidence, revocation; whatever account it is on) move the version.
            var endorsementAllocations = await dbContext.CustomerInstrumentAllocations.AsNoTracking()
                .Where(row => row.CompanyId == companyId && itemIds.Contains(row.OpenItemId))
                .Select(row => new { row.Id, row.InstrumentId, row.Version }).ToListAsync(ct);
            tokens.AddRange(endorsementAllocations.Select(row => $"CIA|{row.Id:N}|{row.Version}"));
            // S10 offset fix: an offset (and its reversal) on the account's items frees (holds again) the use.
            var offsetRows = await dbContext.PartyOffsets.AsNoTracking()
                .Where(row => row.CompanyId == companyId && itemIds.Contains(row.ReceivableOpenItemId))
                .Select(row => new { row.Id, row.Version }).ToListAsync(ct);
            tokens.AddRange(offsetRows.Select(row => $"PO|{row.Id:N}|{row.Version}"));
            var offsetIds = offsetRows.Select(row => row.Id).ToList();
            if (offsetIds.Count > 0)
            {
                tokens.AddRange((await dbContext.PartyOffsetReversals.AsNoTracking()
                    .Where(row => row.CompanyId == companyId && offsetIds.Contains(row.OffsetId))
                    .Select(row => new { row.Id, row.Version }).ToListAsync(ct)).Select(row => $"POR|{row.Id:N}|{row.Version}"));
            }

            // S10: a finalized return reduction on the account's items frees the use it returned.
            tokens.AddRange((await dbContext.CustomerReturnCreditItems.AsNoTracking()
                .Where(row => row.CompanyId == companyId && itemIds.Contains(row.OpenItemId))
                .Select(row => new { row.CreditId, row.OpenItemId }).ToListAsync(ct))
                .Select(row => $"CRI|{row.CreditId:N}|{row.OpenItemId:N}"));
            var endorsedIds = endorsementAllocations.Select(row => row.InstrumentId).Distinct().ToList();
            if (endorsedIds.Count > 0)
            {
                tokens.AddRange((await dbContext.CustomerInstruments.AsNoTracking()
                    .Where(row => row.CompanyId == companyId && endorsedIds.Contains(row.Id))
                    .Select(row => new { row.Id, row.Version }).ToListAsync(ct))
                    .Select(row => $"CIE|{row.Id:N}|{row.Version}"));
            }
        }

        // S41: a finalized customer return credit of the account (its advance part is collected money; append-only).
        tokens.AddRange((await dbContext.CustomerReturnCredits.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.CompanyAccountId == accountId)
            .Select(row => row.Id).ToListAsync(ct)).Select(id => $"CRC|{id:N}"));

        var assignedReceipts = Assigned(FinanceBalanceAssignmentKinds.Receipt);
        var events = await dbContext.MoneyEvents.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.CompanyAccountId == accountId || assignedReceipts.Contains(row.SourceId)))
            .Select(row => new { row.Id, row.SourceId, row.PartyId, row.CompanyAccountId })
            .ToListAsync(ct);
        foreach (var row in events)
        {
            tokens.Add($"ME|{row.Id:N}");
            Own(row.PartyId, row.CompanyAccountId);
        }

        var sourceIds = events.Select(row => row.SourceId).Distinct().ToList();
        var drafts = await dbContext.ReceiptDrafts.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.CompanyAccountId == accountId || sourceIds.Contains(row.Id)
                || allocationSources.Contains(row.Id)))
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.Version })
            .ToListAsync(ct);
        foreach (var row in drafts)
        {
            tokens.Add($"RD|{row.Id:N}|{row.Version}");
            Own(row.PartyId, row.CompanyAccountId);
        }

        if (sourceIds.Count > 0)
        {
            tokens.AddRange((await dbContext.SourceAllocationStates.AsNoTracking()
                .Where(row => row.CompanyId == companyId && sourceIds.Contains(row.SourceId))
                .Select(row => new { row.SourceId, row.Version }).ToListAsync(ct)).Select(row => $"SAS|{row.SourceId:N}|{row.Version}"));
            tokens.AddRange((await dbContext.ReversalProposals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && sourceIds.Contains(row.OriginalSourceId))
                .Select(row => new { row.Id, row.Version }).ToListAsync(ct)).Select(row => $"RP|{row.Id:N}|{row.Version}"));
            tokens.AddRange((await dbContext.ReceiptRejections.AsNoTracking()
                .Where(row => row.CompanyId == companyId && sourceIds.Contains(row.OriginalSourceId))
                .Select(row => row.Id).ToListAsync(ct)).Select(id => $"RR|{id:N}"));
        }

        var assignedEndorsements = Assigned(FinanceBalanceAssignmentKinds.Endorsement);
        var instruments = await dbContext.CustomerInstruments.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.CompanyAccountId == accountId || assignedEndorsements.Contains(row.Id)))
            .Select(row => new { row.Id, row.PartyId, row.CompanyAccountId, row.Version })
            .ToListAsync(ct);
        foreach (var row in instruments)
        {
            tokens.Add($"CI|{row.Id:N}|{row.Version}");
            Own(row.PartyId, row.CompanyAccountId);
        }

        var instrumentIds = instruments.Select(row => row.Id).ToList();
        if (instrumentIds.Count > 0)
        {
            tokens.AddRange((await dbContext.CustomerInstrumentAllocationStates.AsNoTracking()
                .Where(row => row.CompanyId == companyId && instrumentIds.Contains(row.InstrumentId))
                .Select(row => new { row.InstrumentId, row.Version }).ToListAsync(ct))
                .Select(row => $"CIS|{row.InstrumentId:N}|{row.Version}"));
        }

        var assignedPayments = Assigned(FinanceBalanceAssignmentKinds.Payment);
        var outgoing = await dbContext.OutgoingMoneyEvents.AsNoTracking()
            .Where(row => row.CompanyId == companyId && (row.CompanyAccountId == accountId || assignedPayments.Contains(row.PaymentId)))
            .Select(row => new { row.Id, row.PaymentId, row.PartyId, row.CompanyAccountId })
            .ToListAsync(ct);
        foreach (var row in outgoing)
        {
            tokens.Add($"OME|{row.Id:N}");
            Own(row.PartyId, row.CompanyAccountId);
        }

        var outgoingIds = outgoing.Select(row => row.Id).ToList();
        var paymentIds = outgoing.Select(row => row.PaymentId).Distinct().ToList();
        if (outgoingIds.Count > 0)
        {
            tokens.AddRange((await dbContext.OutgoingMoneyEventReversals.AsNoTracking()
                .Where(row => row.CompanyId == companyId && outgoingIds.Contains(row.OriginalEventId))
                .Select(row => row.Id).ToListAsync(ct)).Select(id => $"OMR|{id:N}"));
            tokens.AddRange((await dbContext.PaymentAllocationStates.AsNoTracking()
                .Where(row => row.CompanyId == companyId && paymentIds.Contains(row.PaymentId))
                .Select(row => new { row.PaymentId, row.Version }).ToListAsync(ct)).Select(row => $"PAS|{row.PaymentId:N}|{row.Version}"));
        }

        return new Evidence(known, mismatch, Digest(tokens));
    }

    /// <summary>The deterministic version text of a set of row tokens: order-free, any added, removed or re-versioned row changes it.</summary>
    internal static string Digest(IEnumerable<string> tokens)
    {
        var sorted = tokens.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', sorted)));
        return "sha256:" + Convert.ToHexStringLower(bytes);
    }

    internal static FinanceExactDecimalText Min(FinanceExactDecimalText left, FinanceExactDecimalText right) =>
        left.CompareTo(right) <= 0 ? left : right;

    private static FinanceExactDecimalText Sum(IEnumerable<FinanceExactDecimalText> amounts) =>
        amounts.Aggregate(Zero, (sum, amount) => sum.Add(amount));

    /// <summary>Exact invariant text without trailing fractional zeros ("1000.50", "1000", "0").</summary>
    internal static string Canonical(FinanceExactDecimalText amount)
    {
        var text = amount.Text;
        return text.Contains('.', StringComparison.Ordinal) ? text.TrimEnd('0').TrimEnd('.') : text;
    }

    private static InvalidOperationException Unreadable() =>
        new InvalidOperationException("Finance peşin kapsam okuması okunamayan bir kayda rastladı; kısmi toplam verilmez.");
}
