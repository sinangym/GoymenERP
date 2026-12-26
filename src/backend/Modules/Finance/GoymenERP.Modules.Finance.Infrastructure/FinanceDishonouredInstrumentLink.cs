using System.Text.Json;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// P2-e3 (SINAN-CEVAP 7655514554 item 1, YOL-D115): the link between the open receivables file's <c>KarsiliksizEvrak</c> open item
/// and the opening bounced cheque / protested note of the same Cari account with the same serial number, currency and amount.
/// The link is resolved once, when the file is analysed, and stored on the batch line
/// (<see cref="FinanceOpenItemOpeningBatchLineRow.LinkedInstrumentId"/>); nothing re-matches serial numbers later.
/// <list type="bullet">
/// <item>Risk: the instrument's documentary risk (and its covering part) is its amount less what has been collected on the
/// linked item (the item's initial amount less its outstanding), never below zero — a collection allocated to the item lowers
/// the risk by the same amount, and a released allocation restores it. The item itself stays the receivable, counted once.</item>
/// <item>Closing: when the item's outstanding reaches zero the instrument steps to
/// <see cref="CustomerInstrumentStatus.DishonouredSettled"/> (it leaves the risk); when it rises again (a release) the instrument
/// steps back to its opening status. Each step is a recorded movement on the instrument's next version, written in the same save
/// as the item's change (<see cref="FinanceDbContext"/>), so the item's and the instrument's version fences decide any race.</item>
/// </list>
/// <para>
/// P2-e3c (SINAN-CEVAP 7696971544 item 1, "Evet, aynı kural"): the same rule for an instrument dishonoured in the ERP whose
/// receivable the opening closed (<see cref="CustomerInstrumentOpening.ClosedReceivable"/>: in the portfolio, at the bank or
/// endorsed at the opening, then bounced / protested live). Its dishonour wrote ONE open item
/// (<see cref="FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable"/>, <c>SourceId</c> = the instrument), which is the
/// link: what is collected on it (its initial amount less its outstanding) comes off the instrument's documentary risk and
/// covering part, its full collection settles the instrument (<see cref="CustomerInstrumentStatus.DishonouredSettled"/>) and a
/// release steps it back to the dishonoured status it settled from (its last movement's). One returned to the customer is out
/// of the risk already and never steps.
/// </para>
/// A live dishonoured instrument (a plain live cheque, or a live endorsed one that came back unpaid) has no item link of its
/// own and never steps: SINAN-CEVAP 7697199223 item 3 ("Açık alacakla sınırla") caps its documentary amount by the account's
/// open receivable instead (<see cref="TryCapped"/>, applied once in
/// <see cref="FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync"/> for the Sales risk, the credit panel and today's
/// risk view; SINAN-CEVAP 7699654748).
/// </summary>
internal static class FinanceDishonouredInstrumentLink
{
    internal const string SettledNote = "Karşılıksız evrak alacağı tamamen tahsil edildi; evrak riskten çıktı.";
    internal const string ReopenedNote = "Karşılıksız evrak alacağının tahsilatı geri alındı; evrak yeniden riskte.";

    /// <summary>
    /// Whether an instrument in <paramref name="status"/> is a dishonoured one whose receivable may be a linked open item: an
    /// opening bounced cheque / protested note (its <c>KarsiliksizEvrak</c> line, when linked) or, P2-e3c, a bounced / protested
    /// instrument whose receivable the opening closed (its re-opened receivable item). Callers read
    /// <see cref="CollectedAsync"/> / <see cref="CollectedAsOfAsync"/> for exactly these.
    /// </summary>
    internal static bool IsLinkable(int? openingStatus, int status) =>
        status is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested
        && (openingStatus is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested
            || CustomerInstrumentOpening.ClosedReceivable(openingStatus));

    /// <summary>
    /// Per linked instrument (of <paramref name="instrumentIds"/>), what has been collected on its <c>KarsiliksizEvrak</c> item:
    /// the line's document amount less the item's outstanding (exact text), or null when a linked item cannot be read.
    /// SINAN-CEVAP 7657376509 card 1 item 1: a line links when its document amount (<c>originalAmount</c>) equals the
    /// instrument's, so what the customer paid before go-live (document amount − the item's amount at load) is collected too,
    /// and the instrument keeps only the amount still open. P2-e3c: an instrument's re-opened receivable item
    /// (<c>SourceId</c> = the instrument) counts the same way, its document amount being its own initial amount. An instrument
    /// with two linked items is unreadable (null), never summed. <paramref name="claimedItems"/>, when given, receives every
    /// linked item read with its instrument (item id → instrument id; SINAN-CEVAP 7697199223 item 3: a receivable that backs a
    /// linked instrument never also backs an unlinked one).
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, string>?> CollectedAsync(FinanceDbContext dbContext,
        IReadOnlyCollection<Guid> instrumentIds, CancellationToken cancellationToken, IDictionary<Guid, Guid>? claimedItems = null)
    {
        if (instrumentIds.Count == 0) return new Dictionary<Guid, string>();
        var kind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var reopenedKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        var reopened = await dbContext.OpenItems.AsNoTracking()
            .Where(item => item.SourceKind == reopenedKind && instrumentIds.Contains(item.SourceId))
            .Select(item => new
            {
                InstrumentId = item.SourceId, ItemId = item.Id, DocumentAmount = item.OriginalAmountText, item.OriginalAmountText,
                item.OutstandingAmountText,
            })
            .ToListAsync(cancellationToken);
        var rows = await (
                from line in dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                join item in dbContext.OpenItems.AsNoTracking() on line.OpenItemId equals item.Id
                where line.LinkedInstrumentId != null && !line.Released && instrumentIds.Contains(line.LinkedInstrumentId!.Value)
                    && item.SourceKind == kind
                select new
                {
                    InstrumentId = line.LinkedInstrumentId!.Value, ItemId = item.Id, DocumentAmount = line.OriginalAmountText,
                    item.OriginalAmountText, item.OutstandingAmountText,
                })
            .ToListAsync(cancellationToken);
        // 2A v3.1: an allocation of a cash receipt not yet approved (FNS-D207) took the item's outstanding down
        // but collected nothing: its item-side amount stays on the instrument (FinanceCashReceiptApproval, the one filter).
        var all = rows.Concat(reopened).ToList();
        var awaiting = await FinanceCashReceiptApproval.AwaitingItemAmountsAsync(dbContext,
            all.Select(row => row.ItemId).ToList(), cancellationToken);
        var collected = new Dictionary<Guid, string>();
        foreach (var row in all)
        {
            if (!FinanceExactDecimalText.TryParsePositive(row.DocumentAmount, out var document)
                || !FinanceExactDecimalText.TryParsePositive(row.OriginalAmountText, out var original)
                || !FinanceExactDecimalText.TryParseNonNegative(row.OutstandingAmountText, out var outstanding)
                || original.CompareTo(document) > 0 || outstanding.CompareTo(original) > 0
                || Withheld(awaiting[row.ItemId], original.Subtract(outstanding)) is not { } withheld
                || !collected.TryAdd(row.InstrumentId, document.Subtract(outstanding).Subtract(withheld).Text))
            {
                return null;
            }

            // One item backs one instrument; anything else is a record the rule cannot read.
            if (claimedItems is not null && !claimedItems.TryAdd(row.ItemId, row.InstrumentId)) return null;
        }

        return collected;
    }

    /// <summary>
    /// Review B v2 P2-1: per linked instrument, what had been collected on its <c>KarsiliksizEvrak</c> item AS OF a business
    /// day — the part paid before go-live (from the opening day on), every receipt, payment and endorsement allocation dated (economic date; an undated one by its recording day) on or before it and not released by then,
    /// and every approved offset of it on or before it and not reversed by then. The undated sum must equal the item's own
    /// initial amount less its outstanding; a reduction Finance does not read here (or an undated one) makes it null.
    /// P2-e3c: an instrument's re-opened receivable item counts by the same rules (it has no part paid before go-live).
    /// </summary>
    internal static async Task<IReadOnlyDictionary<Guid, string>?> CollectedAsOfAsync(FinanceDbContext dbContext,
        IReadOnlyCollection<Guid> instrumentIds, DateOnly asOf, CancellationToken cancellationToken)
    {
        if (instrumentIds.Count == 0) return new Dictionary<Guid, string>();
        var kind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var items = await (
                from line in dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                join item in dbContext.OpenItems.AsNoTracking() on line.OpenItemId equals item.Id
                where line.LinkedInstrumentId != null && !line.Released && instrumentIds.Contains(line.LinkedInstrumentId!.Value)
                    && item.SourceKind == kind
                join instrument in dbContext.CustomerInstruments.AsNoTracking() on line.LinkedInstrumentId equals instrument.Id
                select new
                {
                    InstrumentId = line.LinkedInstrumentId!.Value, item.Id, DocumentAmount = line.OriginalAmountText,
                    item.OriginalAmountText, item.OutstandingAmountText, instrument.OpeningOn,
                })
            .ToListAsync(cancellationToken);
        var reopenedKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        items.AddRange(await (
                from item in dbContext.OpenItems.AsNoTracking()
                where item.SourceKind == reopenedKind && instrumentIds.Contains(item.SourceId)
                join instrument in dbContext.CustomerInstruments.AsNoTracking() on item.SourceId equals instrument.Id
                select new
                {
                    InstrumentId = item.SourceId, item.Id, DocumentAmount = item.OriginalAmountText,
                    item.OriginalAmountText, item.OutstandingAmountText, instrument.OpeningOn,
                })
            .ToListAsync(cancellationToken));
        var itemIds = items.Select(item => item.Id).ToList();
        var reductions = new List<(Guid ItemId, string Amount, DateOnly? On, DateOnly? UndoneOn, bool Undone)>();
        // 2A v3.1: a cash receipt's allocation collects only once the receipt is approved, and never before the
        // approval's business day (FinanceCashReceiptApproval, the one filter); while it awaits it counts in the item's
        // reconciliation below but never in the dated figure. A bank receipt has no approval and collects from its own day.
        var receiptAllocations = await (
                from row in dbContext.Allocations.AsNoTracking()
                where itemIds.Contains(row.OpenItemId)
                join receipt in dbContext.ReceiptDrafts.AsNoTracking() on row.SourceId equals receipt.Id into receipts
                from receipt in receipts.DefaultIfEmpty()
                select new
                {
                    row.OpenItemId, Amount = row.ItemAmountText ?? row.AmountText, EconomicDate = (DateOnly?)row.EconomicDate,
                    row.CreatedAtUtc, row.ReleaseEconomicDate, row.ReleasedAtUtc, row.Status,
                    ApprovalStatus = receipt == null ? null : receipt.ApprovalStatus,
                    ApprovedAtUtc = receipt == null ? null : receipt.ApprovedAtUtc,
                })
            .ToListAsync(cancellationToken);
        var withheld = new HashSet<int>();
        foreach (var row in receiptAllocations)
        {
            var undone = row.Status == FinanceAllocationStatuses.Released;
            var day = Dated(row.EconomicDate, row.CreatedAtUtc);
            var awaits = FinanceCashReceiptApproval.Awaits(row.ApprovalStatus);
            var from = awaits ? day : FinanceCashReceiptApproval.CollectsFrom(row.ApprovalStatus,
                row.ApprovedAtUtc is { } approvedAt ? BusinessDay(approvedAt) : null, day);
            if (awaits) withheld.Add(reductions.Count);
            reductions.Add((row.OpenItemId, row.Amount, from,
                row.ReleaseEconomicDate ?? (row.ReleasedAtUtc is { } released ? BusinessDay(released) : null), undone));
        }
        reductions.AddRange((await dbContext.PaymentAllocations.AsNoTracking().Where(row => itemIds.Contains(row.OpenItemId))
                .Select(row => new { row.OpenItemId, Amount = row.ItemAmountText ?? row.AmountText, EconomicDate = (DateOnly?)row.EconomicDate,
                    row.CreatedAtUtc, row.ReleaseEconomicDate, row.ReleasedAtUtc, row.Status }).ToListAsync(cancellationToken))
            .Select(row => (row.OpenItemId, row.Amount, Dated(row.EconomicDate, row.CreatedAtUtc),
                row.ReleaseEconomicDate ?? (row.ReleasedAtUtc is { } released ? BusinessDay(released) : null),
                row.Status == FinanceAllocationStatuses.Released)));
        reductions.AddRange((await dbContext.CustomerInstrumentAllocations.AsNoTracking().Where(row => itemIds.Contains(row.OpenItemId))
                .Select(row => new { row.OpenItemId, Amount = row.ItemAmountText ?? row.AmountText, EconomicDate = (DateOnly?)row.EconomicDate,
                    row.CreatedAtUtc, row.ReleaseEconomicDate, row.ReleasedAtUtc, row.Status }).ToListAsync(cancellationToken))
            .Select(row => (row.OpenItemId, row.Amount, Dated(row.EconomicDate, row.CreatedAtUtc),
                row.ReleaseEconomicDate ?? (row.ReleasedAtUtc is { } released ? BusinessDay(released) : null),
                row.Status == FinanceAllocationStatuses.Released)));
        var approved = FinancePartyOffsetStatuses.Approved;
        reductions.AddRange((await dbContext.PartyOffsets.AsNoTracking()
                .Where(row => row.Status == approved && itemIds.Contains(row.ReceivableOpenItemId))
                .Select(row => new
                {
                    row.ReceivableOpenItemId, row.AmountText, row.OccurredOn,
                    ReversedOn = dbContext.PartyOffsetReversals.Where(reversal => reversal.OffsetId == row.Id && reversal.Status == approved)
                        .Select(reversal => (DateOnly?)reversal.OccurredOn).SingleOrDefault(),
                }).ToListAsync(cancellationToken))
            .Select(row => (row.ReceivableOpenItemId, row.AmountText, (DateOnly?)row.OccurredOn, row.ReversedOn, row.ReversedOn != null)));

        var collected = new Dictionary<Guid, string>();
        foreach (var item in items)
        {
            if (!FinanceExactDecimalText.TryParsePositive(item.DocumentAmount, out var document)
                || !FinanceExactDecimalText.TryParsePositive(item.OriginalAmountText, out var original)
                || !FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding)
                || original.CompareTo(document) > 0 || outstanding.CompareTo(original) > 0 || item.OpeningOn is not { } openingOn) return null;
            var total = original.Subtract(original);
            // SINAN-CEVAP 7657376509 card 1 item 1: the part paid before go-live (document amount − the item's amount at load)
            // has no allocation of its own; its day is not known, so it counts from the instrument's opening day on.
            var dated = openingOn <= asOf ? document.Subtract(original) : total;
            foreach (var (reduction, index) in reductions.Select((reduction, index) => (reduction, index))
                         .Where(pair => pair.reduction.ItemId == item.Id))
            {
                if (!FinanceExactDecimalText.TryParsePositive(reduction.Amount, out var amount) || reduction.On is not { } on
                    || reduction.Undone && reduction.UndoneOn is null) return null;
                if (!reduction.Undone) total = total.Add(amount);
                // An allocation of an unapproved cash receipt is in the item's reconciliation (when active), never collected.
                if (withheld.Contains(index)) continue;
                if (on <= asOf && !(reduction.Undone && reduction.UndoneOn <= asOf)) dated = dated.Add(amount);
            }

            // Every reduction of the item is read here, or the figure is not answered.
            if (total.CompareTo(original.Subtract(outstanding)) != 0 || !collected.TryAdd(item.InstrumentId, dated.Text)) return null;
        }

        return collected;
    }

    /// <summary>
    /// The sum of an item's awaiting allocations (<see cref="FinanceCashReceiptApproval.AwaitingItemAmountsAsync"/>); null when
    /// one is not a positive exact decimal or they exceed what the item's outstanding took off (a record the rule cannot read).
    /// </summary>
    private static FinanceExactDecimalText? Withheld(IEnumerable<string> amounts, FinanceExactDecimalText reduced)
    {
        var sum = reduced.Subtract(reduced);
        foreach (var text in amounts)
        {
            if (!FinanceExactDecimalText.TryParsePositive(text, out var amount)) return null;
            sum = sum.Add(amount);
        }

        return sum.CompareTo(reduced) > 0 ? null : sum;
    }

    /// <summary>An allocation's day: its economic date, or (recorded before dates were required) its recording business day.</summary>
    private static DateOnly? Dated(DateOnly? economicDate, DateTimeOffset createdAtUtc) => economicDate ?? BusinessDay(createdAtUtc);

    /// <summary>The instrument's remaining documentary amount: its amount less the collected part, never below zero.</summary>
    internal static bool TryRemaining(string amountText, string? collectedText, out FinanceExactDecimalText remaining)
    {
        remaining = default;
        if (!FinanceExactDecimalText.TryParsePositive(amountText, out var amount)) return false;
        if (collectedText is null)
        {
            remaining = amount;
            return true;
        }

        if (!FinanceExactDecimalText.TryParseNonNegative(collectedText, out var collected)) return false;
        remaining = amount.CompareTo(collected) > 0 ? amount.Subtract(collected) : amount.Subtract(amount);
        return true;
    }

    /// <summary>
    /// SINAN-CEVAP 7697199223 item 3 ("Açık alacakla sınırla"), 7704604342 item 1 and 7708109041: a dishonoured instrument's
    /// documentary amount out of the one pool of its currency (unlinked open items + linked instruments' remaining − covering
    /// portfolio / bank face values; <see cref="FinanceSalesPartyRiskReadPortV1.DocumentaryInstrumentsAsync"/>): what it asks for
    /// (a linked one its remaining, a live unlinked one its face value) capped by what is left of <paramref name="pool"/>
    /// (default when there is none), never below zero; <paramref name="left"/> is the pool after it.
    /// </summary>
    internal static FinanceExactDecimalText Capped(FinanceExactDecimalText amount, FinanceExactDecimalText pool,
        out FinanceExactDecimalText left)
    {
        var zero = amount.Subtract(amount);
        var available = pool.CompareTo(zero) > 0 ? pool : zero;
        var wanted = amount.CompareTo(zero) > 0 ? amount : zero;
        var capped = wanted.CompareTo(available) < 0 ? wanted : available;
        left = available.Subtract(capped);
        return capped;
    }

    /// <summary><see cref="Capped"/> of a face value text (false when it is not a positive exact decimal).</summary>
    internal static bool TryCapped(string amountText, FinanceExactDecimalText pool, out FinanceExactDecimalText capped,
        out FinanceExactDecimalText left)
    {
        capped = default;
        left = default;
        if (!FinanceExactDecimalText.TryParsePositive(amountText, out var amount)) return false;
        capped = Capped(amount, pool, out left);
        return true;
    }

    /// <summary>The audit actor of the step Finance takes on its own (the triggering user is in the audit's context).</summary>
    internal const string StepActor = "finance.dishonoured-instrument-link";

    internal const string SettledEventType = "finance.customer-instrument.dishonoured-settled.v1";
    internal const string ReopenedEventType = "finance.customer-instrument.dishonoured-reopened.v1";

    /// <summary>
    /// Called by <see cref="FinanceDbContext"/> before every save: for each tracked <c>KarsiliksizEvrak</c> item whose outstanding
    /// changed, steps its linked opening instrument to <see cref="CustomerInstrumentStatus.DishonouredSettled"/> at zero, or back
    /// to its opening status above zero. P2-e3c: the same for each tracked re-opened receivable item and its instrument
    /// (<c>SourceId</c>) whose receivable the opening closed — settled from bounced / protested, back to the status its
    /// settlement movement left. Idempotent: an instrument already in the target status is left alone. Each step is
    /// authorised for the save's write guard only here (after the item's outstanding was read), records its movement and —
    /// with the request's audit collector — its audit event under the triggering command's correlation id (the one the
    /// save's own command or fact rows carry; the item's version marker when they name none or several).
    /// </summary>
    internal static async Task SyncAsync(FinanceDbContext dbContext, IAuditEventCollector? auditEvents,
        CancellationToken cancellationToken)
    {
        var kind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
        var reopenedKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable;
        var changed = dbContext.ChangeTracker.Entries<FinanceOpenItemRow>()
            .Where(entry => entry.State == EntityState.Modified && (entry.Entity.SourceKind == kind || entry.Entity.SourceKind == reopenedKind)
                && entry.Property(row => row.OutstandingAmountText).IsModified)
            .Select(entry => entry.Entity).ToList();
        // 2A v3.1: a cash receipt approved (or rejected) in this save re-reads the linked items its active
        // allocations reduced — the approval is what settles the instrument, not the allocation that preceded it.
        var decided = FinanceCashReceiptApproval.DecidedInSave(dbContext);
        var decidedBy = new Dictionary<Guid, ReceiptDraftRow>();
        if (decided.Count > 0)
        {
            var decidedIds = decided.Select(receipt => receipt.Id).ToList();
            var active = FinanceAllocationStatuses.Active;
            var allocated = await dbContext.Allocations.AsNoTracking()
                .Where(allocation => decidedIds.Contains(allocation.SourceId) && allocation.Status == active)
                .Select(allocation => new { allocation.OpenItemId, allocation.SourceId })
                .ToListAsync(cancellationToken);
            var pendingItemIds = allocated.Select(row => row.OpenItemId).Where(id => changed.All(item => item.Id != id))
                .Distinct().ToList();
            var items = pendingItemIds.Count == 0
                ? []
                : await dbContext.OpenItems.AsNoTracking()
                    .Where(item => pendingItemIds.Contains(item.Id) && (item.SourceKind == kind || item.SourceKind == reopenedKind))
                    .ToListAsync(cancellationToken);
            foreach (var item in items)
            {
                // Read only (the item does not change in this save): its untracked copy is enough.
                changed.Add(item);
                decidedBy[item.Id] = decided.First(receipt => allocated.Any(row => row.OpenItemId == item.Id && row.SourceId == receipt.Id));
            }
        }

        if (changed.Count == 0) return;
        // The one approval filter: an item still carrying an unapproved cash allocation (this save's state) is not settled.
        var awaiting = await FinanceCashReceiptApproval.ItemsAwaitingInSaveAsync(dbContext,
            changed.Select(item => item.Id).ToList(), cancellationToken);

        var itemIds = changed.Where(item => item.SourceKind == kind).Select(item => item.Id).ToList();
        var links = itemIds.Count == 0
            ? []
            : await dbContext.OpenItemOpeningBatchLines.AsNoTracking()
                .Where(line => itemIds.Contains(line.OpenItemId) && !line.Released && line.LinkedInstrumentId != null)
                .Select(line => new { line.OpenItemId, InstrumentId = line.LinkedInstrumentId!.Value })
                .ToListAsync(cancellationToken);
        // P2-e3c: a re-opened receivable names its instrument itself (written once by the dishonour, SourceId = the instrument).
        links.AddRange(changed.Where(item => item.SourceKind == reopenedKind)
            .Select(item => new { OpenItemId = item.Id, InstrumentId = item.SourceId }));
        var correlation = TriggeringCorrelation(dbContext);
        foreach (var link in links)
        {
            var item = changed.Single(row => row.Id == link.OpenItemId);
            var reopenedLink = item.SourceKind == reopenedKind;
            var instrument = dbContext.CustomerInstruments.Local.FirstOrDefault(row => row.Id == link.InstrumentId)
                ?? await dbContext.CustomerInstruments.SingleOrDefaultAsync(row => row.Id == link.InstrumentId, cancellationToken);
            if (instrument is null || instrument.CompanyId != item.CompanyId
                || !(reopenedLink
                    ? CustomerInstrumentOpening.ClosedReceivable(instrument.OpeningStatus)
                    : instrument.OpeningStatus is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested))
            {
                continue;
            }

            // Review B v2 P3-2: the instrument changing in the same save as its linked item would leave the step undecided;
            // no writer does that today, so it is refused rather than skipped.
            if (dbContext.Entry(instrument).State != EntityState.Unchanged)
            {
                // This save step already took the instrument's step (a save retried on the same context): nothing more.
                if (dbContext.IsAuthorizedDishonouredStep(instrument.Id, instrument.Version, instrument.Status)) continue;
                throw new InvalidOperationException(
                    "Karşılıksız evrak alacağı ile bağlı evrak aynı kayıtta birlikte değişemez; evrak adımı belirlenemedi.");
            }

            var settled = FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding) && outstanding.IsZero
                && !awaiting.Contains(item.Id);
            int to;
            if (!reopenedLink)
            {
                if (settled && instrument.Status == instrument.OpeningStatus) to = (int)CustomerInstrumentStatus.DishonouredSettled;
                else if (!settled && instrument.Status == (int)CustomerInstrumentStatus.DishonouredSettled) to = instrument.OpeningStatus!.Value;
                else continue;
            }
            // P2-e3c: settled from the dishonoured status it holds; back to the one its settlement movement left (never its
            // opening status, which here is the portfolio, the bank or endorsed). Returned to the customer: no step.
            else if (settled && instrument.Status is (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested)
            {
                to = (int)CustomerInstrumentStatus.DishonouredSettled;
            }
            else if (!settled && instrument.Status == (int)CustomerInstrumentStatus.DishonouredSettled)
            {
                to = await StatusBeforeSettlementAsync(dbContext, instrument, cancellationToken);
            }
            else
            {
                continue;
            }

            var from = instrument.Status;
            var before = AuditJson(instrument);
            // The step's moment: the approval's (who approved, when) when an approval in this save decides it, else the item's.
            var stepBy = decidedBy.TryGetValue(item.Id, out var receipt) && receipt.ApprovedBy is { } approvedBy ? approvedBy : item.UpdatedBy;
            var stepAt = receipt?.ApprovedAtUtc ?? item.UpdatedAtUtc;
            var day = BusinessDay(stepAt);
            var occurredOn = day > instrument.StatusChangedOn ? day : instrument.StatusChangedOn;
            instrument.Status = to;
            instrument.Version = checked(instrument.Version + 1);
            instrument.StatusChangedOn = occurredOn;
            instrument.UpdatedBy = stepBy;
            instrument.UpdatedAtUtc = stepAt;
            dbContext.AuthorizeDishonouredStep(instrument.Id, instrument.Version, to);
            var settling = to == (int)CustomerInstrumentStatus.DishonouredSettled;
            var correlationId = correlation ?? $"open-item:{item.Id:N}:v{item.Version}";
            dbContext.CustomerInstrumentMovements.Add(new CustomerInstrumentMovementRow
            {
                Id = Guid.NewGuid(), CompanyId = instrument.CompanyId, InstrumentId = instrument.Id, Version = instrument.Version,
                FromStatus = from, ToStatus = to, OccurredOn = occurredOn, Note = settling ? SettledNote : ReopenedNote,
                RecordedBy = stepBy, RecordedAtUtc = stepAt, CorrelationId = correlationId,
            });
            auditEvents?.Enqueue(new AuditEventDraft(instrument.CompanyId, settling ? SettledEventType : ReopenedEventType,
                "Finance.CustomerInstrument", instrument.Id.ToString("D"), settling ? "Settle" : "Reopen", instrument.Version - 1,
                instrument.Version, AuditActorTypes.System, StepActor, StepActor, [], before, AuditJson(instrument),
                settling ? SettledNote : ReopenedNote,
                JsonSerializer.Serialize(new
                {
                    rule = reopenedLink ? "SINAN-CEVAP 7696971544 item 1" : "SINAN-CEVAP 7655514554 item 1", triggeredBy = stepBy, openItemId = item.Id,
                    openItemVersion = item.Version, outstanding = item.OutstandingAmountText,
                }),
                AuditAiInvolvement.None, null, SourceChannels.System, null, null, correlationId, null,
                $"{StepActor}:{instrument.Id:N}:v{instrument.Version}"));
        }
    }

    /// <summary>
    /// P2-e3c: the dishonoured status a settled instrument left — the <c>FromStatus</c> of its settlement movement (the one on
    /// its current version). Anything else is a record the link cannot decide: refused, never guessed.
    /// </summary>
    private static async Task<int> StatusBeforeSettlementAsync(FinanceDbContext dbContext, CustomerInstrumentRow instrument,
        CancellationToken cancellationToken)
    {
        var settlement = await dbContext.CustomerInstrumentMovements.AsNoTracking()
            .Where(movement => movement.InstrumentId == instrument.Id && movement.Version == instrument.Version)
            .Select(movement => new { movement.CompanyId, movement.FromStatus, movement.ToStatus })
            .SingleOrDefaultAsync(cancellationToken);
        if (settlement is not { FromStatus: (int)CustomerInstrumentStatus.Bounced or (int)CustomerInstrumentStatus.Protested }
            || settlement.ToStatus != (int)CustomerInstrumentStatus.DishonouredSettled || settlement.CompanyId != instrument.CompanyId)
        {
            throw new InvalidOperationException(
                "Karşılıksız evrakın kapanış hareketi okunamadı; evrak yeniden riske alınamadı.");
        }

        return settlement.FromStatus.Value;
    }

    /// <summary>
    /// The correlation id the save's own new command / fact rows carry (an allocation, its command record, an offset…), when
    /// they all name the same one; null otherwise.
    /// </summary>
    private static string? TriggeringCorrelation(FinanceDbContext dbContext)
    {
        var values = dbContext.ChangeTracker.Entries()
            .Where(entry => entry.State == EntityState.Added)
            .Select(entry => entry.Metadata.FindProperty("CorrelationId") is { ClrType: var type } property && type == typeof(string)
                ? entry.Property(property.Name).CurrentValue as string : null)
            .Where(value => !string.IsNullOrWhiteSpace(value))
            .Distinct(StringComparer.Ordinal)
            .Take(2)
            .ToList();
        return values.Count == 1 ? values[0] : null;
    }

    /// <summary>The instrument's identities and status for the audit (the face value is never copied into audit JSON).</summary>
    private static string AuditJson(CustomerInstrumentRow row) => JsonSerializer.Serialize(new
    {
        row.Id, version = row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
        status = ((CustomerInstrumentStatus)row.Status).ToString(), row.PartyId, row.CompanyAccountId, row.SerialNumber,
        row.StatusChangedOn, openingStatus = row.OpeningStatus is { } opening ? ((CustomerInstrumentStatus)opening).ToString() : null,
    });

    /// <summary>The Europe/Istanbul business day of an instant; never the UTC day (<see cref="FinanceBusinessDay"/>).</summary>
    internal static DateOnly BusinessDay(DateTimeOffset instant) => FinanceBusinessDay.DateOf(instant);
}
