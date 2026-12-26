using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>Read-only evidence over existing admission, allocation and return-credit records. It verifies the
/// stored outstanding projection using Finance's existing exact arithmetic; it neither allocates nor records money.</summary>
public sealed class FinanceSalesInvoiceSettlementReaderV1(
    FinanceDbContext db, ICompanyContext company, ICurrentUser user) : IFinanceSalesInvoiceSettlementPortV1
{
    public const int MaximumInvoiceIds = 128;
    private const int MaximumRows = 4096;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<ReadResult<FinanceSalesInvoiceSettlementBatchV1>> ReadAsync(
        FinanceContext context, IReadOnlyList<Guid> invoiceIds,
        Func<CancellationToken, Task> freshConsumerFence, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!Current(context)) return new(ReadOutcome.Denied, null);
        if (freshConsumerFence is null || invoiceIds is null || invoiceIds.Count > MaximumInvoiceIds
            || invoiceIds.Any(id => id == Guid.Empty) || invoiceIds.Distinct().Count() != invoiceIds.Count)
            return new(ReadOutcome.Unavailable, null);
        var ids = invoiceIds.Order().ToArray();
        try
        {
            await Fence();
            var first = await ReadSnapshot();
            var second = await ReadSnapshot();
            if (JsonSerializer.Serialize(first, Json) != JsonSerializer.Serialize(second, Json))
                return new(ReadOutcome.Unavailable, null);
            var invoices = ids.Select(id => Project(context.CompanyId, id, first)).ToArray();
            await Fence();
            return new(ReadOutcome.Found, new(context.CompanyId, invoices));
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { return new(ReadOutcome.Unavailable, null); }

        async Task Fence()
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current(context)) throw new UnauthorizedAccessException();
            await freshConsumerFence(cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            if (!Current(context)) throw new UnauthorizedAccessException();
        }
        async Task<T[]> Rows<T>(IQueryable<T> query)
        {
            await Fence();
            var rows = await query.Take(MaximumRows + 1).ToArrayAsync(cancellationToken);
            await Fence();
            if (rows.Length > MaximumRows) throw new InvalidOperationException("Settlement proof exceeds its bounded read.");
            return rows;
        }
        async Task<Snapshot> ReadSnapshot()
        {
            var companyId = context.CompanyId;
            var items = await Rows(db.OpenItems.AsNoTracking().Where(x => x.CompanyId == companyId
                && ids.Contains(x.SourceId)).OrderBy(x => x.Id));
            var itemIds = items.Select(x => x.Id).ToArray();
            var batches = items.Select(x => x.SourceBatchId).Distinct().ToArray();
            var admissions = await Rows(db.OpenItemSourceBatches.AsNoTracking().Where(x => x.CompanyId == companyId
                && batches.Contains(x.Id)).OrderBy(x => x.Id));
            var allocations = await Rows(db.Allocations.AsNoTracking().Where(x => x.CompanyId == companyId
                && itemIds.Contains(x.OpenItemId)).OrderBy(x => x.Id));
            var sourceIds = allocations.Select(x => x.SourceId).Distinct().ToArray();
            // A receipt may settle other invoices too. Validate its entire allocation aggregate, not this subset.
            allocations = await Rows(db.Allocations.AsNoTracking().Where(x => x.CompanyId == companyId
                && sourceIds.Contains(x.SourceId)).OrderBy(x => x.Id));
            var states = await Rows(db.SourceAllocationStates.AsNoTracking().Where(x => x.CompanyId == companyId
                && sourceIds.Contains(x.SourceId)).OrderBy(x => x.SourceId));
            var assignments = await Rows(db.PartyBalanceAssignments.AsNoTracking().Where(x => x.CompanyId == companyId
                && (x.Kind == FinanceBalanceAssignmentKinds.Receipt && sourceIds.Contains(x.SourceId)
                    || x.Kind == FinanceBalanceAssignmentKinds.OpenItem && itemIds.Contains(x.SourceId)))
                .OrderBy(x => x.Kind).ThenBy(x => x.SourceId).ThenBy(x => x.CurrentAccountId));
            var sources = await Rows(db.ReceiptDrafts.AsNoTracking().Where(x => x.CompanyId == companyId
                && sourceIds.Contains(x.Id)).OrderBy(x => x.Id));
            var events = await Rows(db.MoneyEvents.AsNoTracking().Where(x => x.CompanyId == companyId
                && sourceIds.Contains(x.SourceId)).OrderBy(x => x.Id));
            var instruments = await Rows(db.CustomerInstruments.AsNoTracking().Where(x => x.CompanyId == companyId
                && sourceIds.Contains(x.CollectionSourceId ?? Guid.Empty)).OrderBy(x => x.Id));
            var instrumentIds = instruments.Select(x => x.Id).ToArray();
            var movements = await Rows(db.CustomerInstrumentMovements.AsNoTracking().Where(x => x.CompanyId == companyId
                && instrumentIds.Contains(x.InstrumentId) && x.ToStatus == (int)CustomerInstrumentStatus.Collected)
                .OrderBy(x => x.Id));
            var bankClaims = await Rows(db.BankTransactionClaims.AsNoTracking().Where(x => x.CompanyId == companyId
                && x.SourceKind == (int)FinanceBankSourceV1.InstrumentCollection && instrumentIds.Contains(x.SourceId))
                .OrderBy(x => x.SourceId).ThenBy(x => x.BankAccountId));
            var reversals = await Rows(db.ReversalProposals.AsNoTracking().Where(x => x.CompanyId == companyId
                && (sourceIds.Contains(x.OriginalSourceId) || sourceIds.Contains(x.ReversalSourceId ?? Guid.Empty)))
                .OrderBy(x => x.Id));
            var credits = await Rows(db.CustomerReturnCredits.AsNoTracking().Where(x => x.CompanyId == companyId
                && ids.Contains(x.OriginalInvoiceId)).OrderBy(x => x.Id));
            var creditIds = credits.Select(x => x.Id).ToArray();
            var reductions = await Rows(db.CustomerReturnCreditItems.AsNoTracking().Where(x => x.CompanyId == companyId
                && (itemIds.Contains(x.OpenItemId) || creditIds.Contains(x.CreditId)))
                .OrderBy(x => x.CreditId).ThenBy(x => x.OpenItemId));
            var cancellations = await Rows(db.InvoiceCancellations.AsNoTracking().Where(x => x.CompanyId == companyId
                && ids.Contains(x.InvoiceId)).OrderBy(x => x.Id));
            var cancellationIds = cancellations.Select(x => x.Id).ToArray();
            var cancellationItems = await Rows(db.InvoiceCancellationItems.AsNoTracking().Where(x => x.CompanyId == companyId
                && (cancellationIds.Contains(x.CancellationId) || itemIds.Contains(x.OpenItemId)))
                .OrderBy(x => x.CancellationId).ThenBy(x => x.OpenItemId));
            // FX-F: approved offsets lower the receivable item's outstanding like a settlement (no money event).
            var offsets = await Rows(db.PartyOffsets.AsNoTracking().Where(x => x.CompanyId == companyId
                && itemIds.Contains(x.ReceivableOpenItemId) && x.Status == FinancePartyOffsetStatuses.Approved).OrderBy(x => x.Id));
            // FX-F3: an approved reversal restored its offset's amount, so that offset no longer settles the item.
            var offsetIds = offsets.Select(x => x.Id).ToArray();
            var offsetReversals = await Rows(db.PartyOffsetReversals.AsNoTracking().Where(x => x.CompanyId == companyId
                && offsetIds.Contains(x.OffsetId) && x.Status == FinancePartyOffsetStatuses.Approved).OrderBy(x => x.Id));
            // P2-f1c: an endorsed instrument's F-03 allocations, each endorsement's whole allocation aggregate and its state.
            var endorsementAllocations = await Rows(db.CustomerInstrumentAllocations.AsNoTracking().Where(x => x.CompanyId == companyId
                && itemIds.Contains(x.OpenItemId)).OrderBy(x => x.Id));
            var endorsedIds = endorsementAllocations.Select(x => x.InstrumentId).Distinct().ToArray();
            endorsementAllocations = await Rows(db.CustomerInstrumentAllocations.AsNoTracking().Where(x => x.CompanyId == companyId
                && endorsedIds.Contains(x.InstrumentId)).OrderBy(x => x.Id));
            var endorsementStates = await Rows(db.CustomerInstrumentAllocationStates.AsNoTracking().Where(x => x.CompanyId == companyId
                && endorsedIds.Contains(x.InstrumentId)).OrderBy(x => x.InstrumentId));
            var endorsed = await Rows(db.CustomerInstruments.AsNoTracking().Where(x => x.CompanyId == companyId
                && endorsedIds.Contains(x.Id)).OrderBy(x => x.Id));
            // P2-f1d (item 2): the endorsement credit positions a balance transfer moved (the beneficiary resolver's input).
            var endorsementAssignments = await Rows(db.PartyBalanceAssignments.AsNoTracking().Where(x => x.CompanyId == companyId
                    && x.Kind == FinanceBalanceAssignmentKinds.Endorsement && endorsedIds.Contains(x.SourceId))
                .OrderBy(x => x.SourceId).ThenBy(x => x.CurrentAccountId));
            const int settled = (int)CustomerInstrumentStatus.EndorsementSettled;
            var revoked = (await Rows(db.CustomerInstrumentMovements.AsNoTracking().Where(x => x.CompanyId == companyId
                    && endorsedIds.Contains(x.InstrumentId) && x.FromStatus == settled
                    && (x.ToStatus == (int)CustomerInstrumentStatus.Bounced || x.ToStatus == (int)CustomerInstrumentStatus.Protested))
                .OrderBy(x => x.Id))).Select(x => x.InstrumentId).ToArray();
            return new(items, admissions, allocations, sources, events, reversals, credits, reductions, cancellations,
                states, assignments, cancellationItems, instruments, movements, bankClaims,
                endorsementAllocations, endorsementStates, endorsed, offsets, endorsementAssignments, offsetReversals, revoked);
        }
    }

    private bool Current(FinanceContext context) => company.IsResolved && context.CompanyId != Guid.Empty
        && company.CompanyId == context.CompanyId && user.IsAuthenticated && !string.IsNullOrWhiteSpace(user.UserId)
        && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId);

    internal sealed record Snapshot(FinanceOpenItemRow[] Items, FinanceOpenItemSourceBatchRow[] Admissions,
        FinanceAllocationRow[] Allocations, ReceiptDraftRow[] Sources, MoneyEventRow[] Events,
        ReversalProposalRow[] Reversals, FinanceCustomerReturnCreditRow[] Credits,
        FinanceCustomerReturnCreditItemRow[] Reductions, FinanceInvoiceCancellationRow[] Cancellations,
        FinanceSourceAllocationStateRow[] States, FinancePartyBalanceAssignmentRow[] Assignments,
        FinanceInvoiceCancellationItemRow[]? CancellationItems = null,
        CustomerInstrumentRow[]? Instruments = null, CustomerInstrumentMovementRow[]? InstrumentMovements = null,
        FinanceBankTransactionClaimRow[]? BankClaims = null,
        CustomerInstrumentAllocationRow[]? EndorsementAllocations = null,
        CustomerInstrumentAllocationStateRow[]? EndorsementStates = null,
        CustomerInstrumentRow[]? EndorsedInstruments = null, FinancePartyOffsetRow[]? Offsets = null,
        FinancePartyBalanceAssignmentRow[]? EndorsementAssignments = null,
        FinancePartyOffsetReversalRow[]? OffsetReversals = null,
        // FNS-D276: the endorsed instruments whose verified settlement was revoked (their kept allocations stay readable).
        Guid[]? RevokedSettlements = null);

    internal static FinanceSalesInvoiceSettlementV1 Project(Guid companyId, Guid invoiceId, Snapshot proof)
    {
        var unknown = new FinanceSalesInvoiceSettlementV1(invoiceId, FinanceSalesInvoiceSettlementStatusV1.Unknown, null, null);
        try
        {
            var items = proof.Items.Where(x => x.SourceId == invoiceId).ToArray();
            if (items.Length == 0) return unknown;
            var first = items[0];
            if (first.SourceBatchId == Guid.Empty || string.IsNullOrWhiteSpace(first.SourceVersion)
                || items.Select(x => x.Id).Distinct().Count() != items.Length
                || items.Select(x => x.SourceLineId).Distinct().Count() != items.Length) return unknown;
            var admission = proof.Admissions.Single(x => x.Id == first.SourceBatchId);
            var receipt = JsonSerializer.Deserialize<FinanceOpenItemAdmissionResult>(admission.ResultJson, Json);
            if (admission.CompanyId != companyId || admission.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                || admission.SourceVersion != first.SourceVersion || admission.SourceChecksum != first.SourceBatchChecksum
                || admission.PayloadHash != admission.SourceChecksum || admission.SourceChecksum.Length != 64
                || receipt is null || receipt.Outcome != CommandOutcome.Succeeded
                || receipt.OpenItemIds is null || !receipt.OpenItemIds.Order().SequenceEqual(items.Select(x => x.Id).Order())) return unknown;
            if (proof.Cancellations.Any(x => x.InvoiceId == invoiceId) || items.Any(x => x.Status == FinanceOpenItemStatuses.Cancelled)
                || proof.CancellationItems?.Any(x => items.Any(item => item.Id == x.OpenItemId)) == true)
                return FinanceOfficialSalesInvoiceReversalProofV1.IsComplete(companyId, invoiceId, items, admission, proof)
                    ? new(invoiceId, FinanceSalesInvoiceSettlementStatusV1.OfficiallyReversed, first.SourceBatchId, first.SourceVersion)
                    : unknown;
            var zero = new FinanceExactDecimalText();
            var reduced = items.ToDictionary(x => x.Id, _ => zero);
            foreach (var credit in proof.Credits.Where(x => x.OriginalInvoiceId == invoiceId))
            {
                if (credit.CompanyId != companyId || credit.SourceKind != FinanceCustomerReturnCreditRules.SourceKind
                    || credit.OriginalInvoiceVersion != first.SourceVersion || credit.PartyId != first.PartyId
                    || credit.CompanyAccountId != first.CompanyAccountId || credit.CurrencyId != first.CurrencyId
                    || !FinanceExactDecimalText.TryParsePositive(credit.AmountText, out var total)
                    || !FinanceExactDecimalText.TryParseNonNegative(credit.AppliedAmountText, out var applied)
                    || !FinanceExactDecimalText.TryParseNonNegative(credit.AdvanceAmountText, out var advance)
                    || applied.Add(advance).CompareTo(total) != 0) return unknown;
                var creditItems = proof.Reductions.Where(x => x.CreditId == credit.Id).ToArray();
                var result = JsonSerializer.Deserialize<FinanceInvoiceAcceptanceResultV2>(credit.ResultJson, Json);
                if (result is null || result.Outcome != CommandOutcome.Succeeded || result.CreditId != credit.Id
                    || result.Reductions is null || result.Reductions.Count != creditItems.Length) return unknown;
                var appliedProof = zero;
                foreach (var reduction in creditItems)
                {
                    if (reduction.CompanyId != companyId || !reduced.ContainsKey(reduction.OpenItemId)
                        || !FinanceExactDecimalText.TryParsePositive(reduction.ReducedAmountText, out var amount)
                        || !result.Reductions.Any(x => x.OpenItemId == reduction.OpenItemId
                            && FinanceExactDecimalText.Equal(x.Amount, reduction.ReducedAmountText))) return unknown;
                    reduced[reduction.OpenItemId] = reduced[reduction.OpenItemId].Add(amount);
                    appliedProof = appliedProof.Add(amount);
                }
                if (appliedProof.CompareTo(applied) != 0) return unknown;
            }
            if (proof.Reductions.Any(x => reduced.ContainsKey(x.OpenItemId)
                && !proof.Credits.Any(c => c.Id == x.CreditId && c.OriginalInvoiceId == invoiceId))) return unknown;
            var settled = true;
            foreach (var item in items)
            {
                if (item.CompanyId != companyId || item.Id == Guid.Empty || item.SourceLineId == Guid.Empty
                    || item.SourceKind != FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                    || item.Direction != FinanceOpenItemDirectionCodes.Receivable || item.SourceBatchId != first.SourceBatchId
                    || item.SourceVersion != first.SourceVersion || item.SourceBatchVersion != first.SourceVersion
                    || item.SourceBatchChecksum != admission.SourceChecksum || item.PartyId == Guid.Empty
                    || item.CompanyAccountId == Guid.Empty || item.CurrencyId == Guid.Empty || item.Version < 1
                    || item.PartyId != first.PartyId || item.CompanyAccountId != first.CompanyAccountId
                    || item.CurrencyId != first.CurrencyId || item.Status is not (FinanceOpenItemStatuses.Open or FinanceOpenItemStatuses.Closed)
                    || !FinanceExactDecimalText.TryParsePositive(item.OriginalAmountText, out var original)
                    || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding)
                    || outstanding.CompareTo(original) > 0 || (item.Status == FinanceOpenItemStatuses.Closed) != outstanding.IsZero)
                    return unknown;
                var applied = reduced[item.Id];
                // 2A v3.1: an active allocation of a cash receipt not yet
                // approved by its second person (FNS-D207) is verified like any other, but it does not settle the item.
                var awaitingApproval = false;
                foreach (var offset in proof.Offsets?.Where(x => x.ReceivableOpenItemId == item.Id) ?? [])
                {
                    if (offset.CompanyId != companyId || offset.Status != FinancePartyOffsetStatuses.Approved
                        || offset.PartyId != item.PartyId || offset.CompanyAccountId != item.CompanyAccountId
                        || offset.CurrencyId != item.CurrencyId
                        || !FinanceExactDecimalText.TryParsePositive(offset.AmountText, out var offsetAmount)) return unknown;
                    var reversals = proof.OffsetReversals?.Where(x => x.OffsetId == offset.Id).ToArray() ?? [];
                    if (reversals.Any(x => x.CompanyId != companyId || x.Status != FinancePartyOffsetStatuses.Approved)
                        || reversals.Length > 1) return unknown;
                    if (reversals.Length == 0) applied = applied.Add(offsetAmount);
                }
                foreach (var allocation in proof.Allocations.Where(x => x.OpenItemId == item.Id))
                {
                    if (allocation.CompanyId != companyId || FinanceAllocationSides.ItemCurrency(allocation) != item.CurrencyId
                        || allocation.Id == Guid.Empty || allocation.Version < 1
                        || allocation.Status is not (FinanceAllocationStatuses.Active or FinanceAllocationStatuses.Released)) return unknown;
                    if (allocation.Status == FinanceAllocationStatuses.Released) continue;
                    var source = proof.Sources.Single(x => x.Id == allocation.SourceId);
                    var money = proof.Events.Single(x => x.SourceId == source.Id);
                    var state = proof.States.Single(x => x.SourceId == source.Id);
                    if (state.CompanyId != companyId || state.CurrencyId != source.CurrencyId || state.Version < 1
                        || !FinanceExactDecimalText.Equal(state.OriginalAmountText, source.AmountText)
                        || !FinanceExactDecimalText.TryParseNonNegative(state.UnallocatedAmountText, out var unallocated)) return unknown;
                    var allocatedTotal = zero;
                    foreach (var sibling in proof.Allocations.Where(x => x.SourceId == source.Id))
                    {
                        if (sibling.CompanyId != companyId || sibling.CurrencyId != source.CurrencyId
                            || sibling.Status is not (FinanceAllocationStatuses.Active or FinanceAllocationStatuses.Released)) return unknown;
                        if (sibling.Status == FinanceAllocationStatuses.Released) continue;
                        if (!FinanceExactDecimalText.TryParsePositive(sibling.AmountText, out var siblingAmount)) return unknown;
                        allocatedTotal = allocatedTotal.Add(siblingAmount);
                    }
                    if (!FinanceExactDecimalText.Equal(unallocated.Add(allocatedTotal).Text, source.AmountText)) return unknown;
                    // Reuse the command's beneficiary resolver: explicit amount-scoped transfers may legitimately
                    // give the receipt and item different historical original accounts. Zero available is valid here:
                    // the allocation already spent this beneficiary's amount; this read does not allocate it again.
                    FinanceAllocationPosition Position(int kind, Guid id, Guid partyId, Guid accountId, Guid currency, string available) =>
                        new FinanceAllocationPositions(partyId, accountId, currency, available,
                            proof.Assignments.Where(x => x.Kind == kind && x.SourceId == id && x.CompanyId == companyId).ToArray())
                            .Select(allocation.AllocationPartyId, allocation.AllocationAccountId);
                    var sourceOwner = Position(FinanceBalanceAssignmentKinds.Receipt, source.Id, source.PartyId,
                        source.CompanyAccountId, source.CurrencyId, state.UnallocatedAmountText);
                    var itemOwner = Position(FinanceBalanceAssignmentKinds.OpenItem, item.Id, item.PartyId,
                        item.CompanyAccountId, item.CurrencyId, item.OutstandingAmountText);
                    if (sourceOwner.PartyId != itemOwner.PartyId || sourceOwner.CompanyAccountId != itemOwner.CompanyAccountId)
                        return unknown;
                    if (source.CompanyId != companyId || source.Stage != ReceiptStages.Recorded
                        || source.RecordedAtUtc is null || string.IsNullOrWhiteSpace(source.RecordedBy)
                        // FX-D (FNS-D159): the receipt side is in the receipt's currency, the item side in the item's.
                        || source.CurrencyId != allocation.CurrencyId || allocation.ReleasedAtUtc is not null
                        || allocation.ReleasedBy is not null || allocation.ReleaseReason is not null
                        || money.CompanyId != companyId || !RecordedCollection(companyId, source, money, proof)
                        || money.CurrencyId != source.CurrencyId || money.CompanyAccountId != source.CompanyAccountId
                        || money.PartyId != source.PartyId || money.RecordedAtUtc != source.RecordedAtUtc
                        || money.RecordedBy != source.RecordedBy || money.TreasuryAccountId != source.TreasuryAccountId
                        || !FinanceExactDecimalText.Equal(money.AmountText, source.AmountText)
                        || proof.Reversals.Any(x => x.Status == ReversalProposalStatuses.Approved
                            && (x.OriginalSourceId == source.Id || x.ReversalSourceId == source.Id))
                        || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var amount))
                        return unknown;
                    applied = applied.Add(amount);
                    awaitingApproval |= AwaitsCashApproval(source);
                }
                if (EndorsementApplied(companyId, item, proof) is not { } endorsementApplied) return unknown;
                applied = applied.Add(endorsementApplied);
                if (outstanding.Add(applied).CompareTo(original) != 0) return unknown;
                settled &= outstanding.IsZero && !awaitingApproval;
            }
            return new(invoiceId, settled ? FinanceSalesInvoiceSettlementStatusV1.Settled : FinanceSalesInvoiceSettlementStatusV1.Open,
                first.SourceBatchId, first.SourceVersion);
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException or ArgumentException
            or FormatException or FinanceAllocationPolicyException)
        { return unknown; }
    }

    /// <summary>
    /// P2-f1c (SINAN-CEVAP 7568133617 item 2): what the ACTIVE endorsement allocations closed of one item. Each must belong to
    /// an endorsement still standing (Endorsed / EndorsementSettled), and the endorsement's whole aggregate must reconcile
    /// (unallocated + active = face value, in the instrument's currency). P2-f1d: a cross-currency allocation counts its item
    /// side in the item's currency (FX-D), and the instrument's and the item's positions are resolved for the allocation's
    /// beneficiary exactly as the command resolved them (the receipt path's resolver). Null when anything disagrees.
    /// </summary>
    private static FinanceExactDecimalText? EndorsementApplied(Guid companyId, FinanceOpenItemRow item, Snapshot proof)
    {
        var applied = new FinanceExactDecimalText();
        foreach (var allocation in (proof.EndorsementAllocations ?? []).Where(x => x.OpenItemId == item.Id))
        {
            if (allocation.CompanyId != companyId || allocation.Id == Guid.Empty
                || FinanceAllocationSides.ItemCurrency(allocation) != item.CurrencyId || allocation.Version < 1
                || allocation.Status is not (FinanceAllocationStatuses.Active or FinanceAllocationStatuses.Released)) return null;
            if (allocation.Status == FinanceAllocationStatuses.Released) continue;
            var instrument = (proof.EndorsedInstruments ?? []).Single(x => x.Id == allocation.InstrumentId);
            var state = (proof.EndorsementStates ?? []).Single(x => x.InstrumentId == instrument.Id);
            FinanceAllocationPosition Position(int kind, Guid id, Guid partyId, Guid accountId, Guid currency, string available,
                FinancePartyBalanceAssignmentRow[] rows) =>
                new FinanceAllocationPositions(partyId, accountId, currency, available,
                    rows.Where(x => x.Kind == kind && x.SourceId == id && x.CompanyId == companyId).ToArray())
                    .Select(allocation.AllocationPartyId, allocation.AllocationAccountId);
            var sourceOwner = Position(FinanceBalanceAssignmentKinds.Endorsement, instrument.Id, instrument.PartyId,
                instrument.CompanyAccountId, instrument.CurrencyId, state.UnallocatedAmountText, proof.EndorsementAssignments ?? []);
            var itemOwner = Position(FinanceBalanceAssignmentKinds.OpenItem, item.Id, item.PartyId, item.CompanyAccountId,
                item.CurrencyId, item.OutstandingAmountText, proof.Assignments);
            // FNS-D276: a revoked settlement (Bounced / Protested after EndorsementSettled, its revocation step read) keeps the
            // allocations it had made — the used part is not reversed — so they still settle their item; a dishonour from
            // Endorsed released every allocation, so an active one on any other dishonoured instrument never reconciles.
            var revokedSettlement = instrument.Status is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested
                && (proof.RevokedSettlements ?? []).Contains(instrument.Id);
            if (instrument.CompanyId != companyId
                || !(instrument.Status is (int)CustomerInstrumentStatus.Endorsed or (int)CustomerInstrumentStatus.EndorsementSettled
                    || revokedSettlement)
                || instrument.EndorseePartyId is null
                || sourceOwner.PartyId != itemOwner.PartyId || sourceOwner.CompanyAccountId != itemOwner.CompanyAccountId
                || FinanceAllocationSides.ItemCurrency(allocation) != item.CurrencyId
                || allocation.CurrencyId != instrument.CurrencyId
                || state.CompanyId != companyId || state.CurrencyId != instrument.CurrencyId || state.Version < 1
                || !FinanceExactDecimalText.Equal(state.OriginalAmountText, instrument.AmountText)
                || !FinanceExactDecimalText.TryParseNonNegative(state.UnallocatedAmountText, out var unallocated)
                || allocation.ReleasedAtUtc is not null || allocation.ReleasedBy is not null || allocation.ReleaseKind is not null
                || !FinanceExactDecimalText.TryParsePositive(FinanceAllocationSides.ItemAmount(allocation), out var amount))
                return null;
            var allocatedTotal = new FinanceExactDecimalText();
            foreach (var sibling in (proof.EndorsementAllocations ?? []).Where(x => x.InstrumentId == instrument.Id))
            {
                if (sibling.CompanyId != companyId || sibling.CurrencyId != instrument.CurrencyId
                    || sibling.Status is not (FinanceAllocationStatuses.Active or FinanceAllocationStatuses.Released)) return null;
                if (sibling.Status == FinanceAllocationStatuses.Released) continue;
                if (!FinanceExactDecimalText.TryParsePositive(sibling.AmountText, out var siblingAmount)) return null;
                allocatedTotal = allocatedTotal.Add(siblingAmount);
            }

            if (!FinanceExactDecimalText.Equal(unallocated.Add(allocatedTotal).Text, instrument.AmountText)) return null;
            applied = applied.Add(amount);
        }

        return applied;
    }

    /// <summary>
    /// 2A v3.1: a cash receipt whose second-person approval is not given (FNS-D207 Pending; a rejected one is never a payment
    /// either). The settlement DECISION only: the <see cref="Snapshot"/> and what <see cref="FinanceOfficialSalesInvoiceReversalProofV1"/>
    /// sees are unchanged, so an invoice cancellation still has to release such an allocation before its proof is complete.
    /// </summary>
    internal static bool AwaitsCashApproval(ReceiptDraftRow source) => FinanceCashReceiptApproval.Awaits(source.ApprovalStatus);

    private static bool RecordedCollection(Guid companyId, ReceiptDraftRow source, MoneyEventRow money, Snapshot proof)
    {
        if (money.Kind == MoneyEventKinds.ManualBankReceiptRecorded) return true;
        if (money.Kind != MoneyEventKinds.CustomerInstrumentCollected) return false;
        // DEC-FIN-016: portfolio admission is not a collection. The native Collect command atomically creates
        // this source, its money event, the final instrument movement and the verified bank identity claim.
        var instrument = (proof.Instruments ?? []).Single(x => x.CollectionSourceId == source.Id);
        var movement = (proof.InstrumentMovements ?? []).Single(x => x.InstrumentId == instrument.Id);
        var claim = (proof.BankClaims ?? []).Single(x => x.SourceId == instrument.Id);
        return instrument.Id != Guid.Empty && instrument.CompanyId == companyId && instrument.Version >= 2
            && instrument.Kind is (int)CustomerInstrumentKind.Cheque or (int)CustomerInstrumentKind.PromissoryNote
            && instrument.Status == (int)CustomerInstrumentStatus.Collected
            && instrument.PartyId == source.PartyId && instrument.CompanyAccountId == source.CompanyAccountId
            && instrument.CurrencyId == source.CurrencyId && FinanceExactDecimalText.Equal(instrument.AmountText, source.AmountText)
            && instrument.TreasuryAccountId == source.TreasuryAccountId && source.TreasuryAccountId != Guid.Empty
            && instrument.StatusChangedOn == source.OccurredOn && source.OccurredOn != default
            && instrument.UpdatedAtUtc == source.RecordedAtUtc && instrument.UpdatedBy == source.RecordedBy
            && movement.Id != Guid.Empty && movement.CompanyId == companyId && movement.Version == instrument.Version
            && movement.FromStatus is { } from && CustomerInstrumentRules.CanCollect((CustomerInstrumentStatus)from)
            && movement.ToStatus == (int)CustomerInstrumentStatus.Collected && movement.CollectionSourceId == source.Id
            && movement.TreasuryAccountId == source.TreasuryAccountId && movement.OccurredOn == source.OccurredOn
            && movement.RecordedAtUtc == source.RecordedAtUtc && movement.RecordedBy == source.RecordedBy
            && movement.CorrelationId == money.CorrelationId
            && money.OccurredOn == source.OccurredOn && money.ValueOn == source.ValueOn
            && !string.IsNullOrWhiteSpace(source.ProfileId) && !string.IsNullOrWhiteSpace(source.ProfileVersion)
            && money.ProfileId == source.ProfileId && money.ProfileVersion == source.ProfileVersion
            && claim.CompanyId == companyId && claim.SourceKind == (int)FinanceBankSourceV1.InstrumentCollection
            && claim.BankAccountId == source.TreasuryAccountId && claim.CurrencyId == source.CurrencyId
            && FinanceExactDecimalText.Equal(claim.AmountText, source.AmountText)
            && claim.TransactionOn == source.OccurredOn && claim.Direction == (int)FinanceBankDirectionV1.Incoming
            && claim.EvidenceId != Guid.Empty && !string.IsNullOrWhiteSpace(claim.EvidenceVersion)
            && claim.EvidenceVersion.Length <= 128 && claim.IdentityHash.Length == 64
            && claim.IdentityHash.All(c => c is >= '0' and <= '9' or >= 'A' and <= 'F');
    }
}
