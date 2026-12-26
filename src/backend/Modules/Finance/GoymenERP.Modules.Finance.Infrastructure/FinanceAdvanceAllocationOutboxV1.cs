using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D150/D166 (schema locked with Accounting, 23 December 2026): which part of a recorded money fact sits in the advance
/// account, and the applied / released events when that part is bound to an invoice item or set free again. Finance only
/// states facts; Accounting picks the accounts (customer advance 340, supplier advance 159).
/// <para>
/// A source's advance part is frozen once, at the end of its recording save (<c>AdvanceAmountText</c> on the row). An
/// allocation takes out of it at most what is left — the advance part less the advance parts its other active allocations
/// already took — and keeps what it took on its own row, so its release gives back exactly that. A bond in the recording
/// save itself is no applied event (the frozen part already excludes it). The event id is derived from the allocation, its
/// version and the kind, so a repeated write is the same event.
/// </para>
/// </summary>
internal static class FinanceAdvanceAllocationOutboxV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly Guid AppliedKind = new("6d1b0f0e-6f5e-4f7a-9a4e-1c0a5d7e2b01");
    private static readonly Guid ReleasedKind = new("6d1b0f0e-6f5e-4f7a-9a4e-1c0a5d7e2b02");

    /// <summary>
    /// A manual bank / cash payment's purpose and advance part: a chosen supplier
    /// payment with no invoice document is an advance to the supplier (all of it); with one it is an invoice payment (none);
    /// a customer advance refund takes all of it out of the customer advance; a payment saved before purposes existed is
    /// unspecified and its advance part unknown (Accounting holds it).
    /// </summary>
    internal static (string Purpose, string? Advance) Payment(ManualBankPaymentRow payment) =>
        payment.Purpose switch
        {
            (int)ManualBankPaymentPurpose.SupplierPayment when payment.LinkedDocumentId is null =>
                (FinancePartyMovementPurposesV1.SupplierAdvance, payment.AmountText),
            (int)ManualBankPaymentPurpose.SupplierPayment => (FinancePartyMovementPurposesV1.SupplierPayment, "0"),
            (int)ManualBankPaymentPurpose.CustomerAdvanceRefund =>
                (FinancePartyMovementPurposesV1.CustomerAdvanceRefund, payment.AmountText),
            _ => (FinancePartyMovementPurposesV1.Unspecified, null),
        };

    /// <summary>
    /// FNS-D166: an instrument or endorsement paying a supplier. An advance puts all of it in the supplier advance; a
    /// customer advance refund takes all of it out of the customer advance; an invoice payment with no invoice bound to it
    /// is unknown (null: Accounting holds it, never guessed as an advance or a debt).
    /// </summary>
    internal static string? Outgoing(FinanceOutgoingPurposeV1 purpose, string amount) => purpose switch
    {
        FinanceOutgoingPurposeV1.SupplierAdvance or FinanceOutgoingPurposeV1.CustomerAdvanceRefund => amount,
        _ => null,
    };

    /// <summary>The event purpose of a stored <see cref="FinanceOutgoingPurposeV1"/>; unspecified when none was chosen.</summary>
    internal static string OutgoingPurpose(int? purpose) => purpose switch
    {
        (int)FinanceOutgoingPurposeV1.SupplierPayment => FinancePartyMovementPurposesV1.SupplierPayment,
        (int)FinanceOutgoingPurposeV1.SupplierAdvance => FinancePartyMovementPurposesV1.SupplierAdvance,
        (int)FinanceOutgoingPurposeV1.CustomerAdvanceRefund => FinancePartyMovementPurposesV1.CustomerAdvanceRefund,
        _ => FinancePartyMovementPurposesV1.Unspecified,
    };

    /// <summary>
    /// A recorded receipt: a customer receipt, none of it bound in its recording save, so all of it (POS: the gross amount)
    /// is the customer's advance until an allocation binds it.
    /// </summary>
    internal static (string Purpose, string? Advance) Receipt(ReceiptDraftRow receipt) =>
        // FNS-D263: a marked refund's part was measured and frozen by the recording command; it leaves the supplier advance.
        receipt.Purpose == (int)ManualReceiptPurposeV1.SupplierAdvanceRefund
            ? (FinancePartyMovementPurposesV1.SupplierAdvanceRefund, receipt.AdvanceAmountText
                ?? throw new InvalidOperationException("A marked advance refund is recorded with its measured part."))
            // FNS-D312: money for returned goods moves no advance; its own part is told as the return refund.
            : receipt.Purpose == (int)ManualReceiptPurposeV1.SupplierReturnRefund ? (FinancePartyMovementPurposesV1.SupplierReturnRefund, "0")
            : (FinancePartyMovementPurposesV1.CustomerReceipt, receipt.AmountText);

    /// <summary>
    /// What an allocation of <paramref name="allocationAmount"/> takes out of <paramref name="sourceAdvance"/>, given what
    /// the source's other active allocations already took: the smaller of the two, or null when nothing (no advance part or
    /// none left). inceleme: a stored amount that cannot be read is not "nothing" — the advance would silently stay in
    /// 159 — so it throws <see cref="FinanceAdvanceAmountUnreadableException"/> and the command answers unavailable (503).
    /// </summary>
    internal static string? Take(string? sourceAdvance, IEnumerable<string?> alreadyTaken, string allocationAmount)
    {
        if (sourceAdvance is null) return null;
        if (!FinanceExactDecimalText.TryParseNonNegative(sourceAdvance, out var left)
            || !FinanceExactDecimalText.TryParsePositive(allocationAmount, out var amount))
            throw new FinanceAdvanceAmountUnreadableException();
        foreach (var text in alreadyTaken)
        {
            if (text is null) continue;
            if (!FinanceExactDecimalText.TryParseNonNegative(text, out var taken)) throw new FinanceAdvanceAmountUnreadableException();
            left = left.CompareTo(taken) <= 0 ? Zero() : left.Subtract(taken);
        }
        if (left.IsZero) return null;
        return (amount.CompareTo(left) <= 0 ? amount : left).Text;
    }

    /// <summary>
    /// A payment allocation (by hand, or an AG-043 offset approval) of an advance to the supplier: takes its part out of what
    /// the payment's advance still holds, keeps it on the allocation and writes the applied event. Any other payment (an
    /// invoice payment, a refund, an unspecified one) takes nothing.
    /// </summary>
    internal static async Task PaymentAppliedAsync(FinanceDbContext database, FinanceContext context, ManualBankPaymentRow payment,
        FinancePaymentAllocationRow allocation, FinanceOpenItemRow item, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (Payment(payment).Purpose != FinancePartyMovementPurposesV1.SupplierAdvance) return;
        var taken = await database.PaymentAllocations.AsNoTracking()
            .Where(x => x.CompanyId == context.CompanyId && x.PaymentId == payment.Id && x.Id != allocation.Id
                && x.Status == FinanceAllocationStatuses.Active)
            .Select(x => x.AdvanceAmountText).ToListAsync(cancellationToken);
        if (Take(payment.AdvanceAmountText, taken, allocation.AmountText) is not { } advance) return;
        allocation.AdvanceAmountText = advance;
        Applied(database, context, new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.PaymentSource, payment.Id,
                Version(payment.Version)), FinanceAdvanceAllocationEventsV1.SupplierAdvance, allocation.Id, allocation.Version,
            item, advance, allocation.CurrencyId, allocation.EconomicDate ?? Today(now), now);
    }

    /// <summary>The release of a payment allocation that took an advance part: the released event gives exactly it back.</summary>
    internal static void PaymentReleased(FinanceDbContext database, FinanceContext context, Guid paymentId, long paymentVersion,
        FinancePaymentAllocationRow allocation, FinanceOpenItemRow item, DateTimeOffset now)
    {
        if (allocation.AdvanceAmountText is not { } advance) return;
        Released(database, context, new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.PaymentSource, paymentId,
                Version(paymentVersion)), FinanceAdvanceAllocationEventsV1.SupplierAdvance, allocation.Id, allocation.Version,
            item, advance, allocation.CurrencyId, allocation.ReleaseEconomicDate ?? Today(now), now);
    }

    /// <summary>A receipt allocation: takes its part out of what the receipt's customer advance still holds (applied).</summary>
    internal static async Task ReceiptAppliedAsync(FinanceDbContext database, FinanceContext context, ReceiptDraftRow receipt,
        FinanceAllocationRow allocation, FinanceOpenItemRow item, DateTimeOffset now, CancellationToken cancellationToken)
    {
        // FNS-D263: a marked refund's frozen part is the supplier's advance (159), never the customer's; the command lets only
        // the money beyond it be allocated, so the whole allocation is that excess and says so. FNS-D312: the same for money
        // beyond a return's receivable.
        if (FinanceAdvanceRefundsV1.IsMarkedRefund(receipt.Purpose))
        {
            allocation.AdvanceAmountText = allocation.AmountText;
            Applied(database, context, new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.ReceiptSource, receipt.Id,
                    Version(receipt.Version)), ReceiptDirection(receipt.Purpose), allocation.Id, allocation.Version, item,
                allocation.AmountText, allocation.CurrencyId, allocation.EconomicDate ?? Today(now),
                now);
            return;
        }

        var taken = await database.Allocations.AsNoTracking()
            .Where(x => x.CompanyId == context.CompanyId && x.SourceId == receipt.Id && x.Id != allocation.Id
                && x.Status == FinanceAllocationStatuses.Active)
            .Select(x => x.AdvanceAmountText).ToListAsync(cancellationToken);
        if (Take(receipt.AdvanceAmountText, taken, allocation.AmountText) is not { } advance) return;
        allocation.AdvanceAmountText = advance;
        Applied(database, context, new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.ReceiptSource, receipt.Id,
                Version(receipt.Version)), ReceiptDirection(receipt.Purpose), allocation.Id, allocation.Version,
            item, advance, allocation.CurrencyId, allocation.EconomicDate ?? Today(now), now);
    }

    /// <summary>What an allocation of a receipt of this stored purpose takes from: its customer advance, or a refund's excess.</summary>
    private static string ReceiptDirection(int? receiptPurpose) =>
        receiptPurpose switch
        {
            (int)ManualReceiptPurposeV1.SupplierAdvanceRefund => FinanceAdvanceAllocationEventsV1.AdvanceRefundExcess,
            (int)ManualReceiptPurposeV1.SupplierReturnRefund => FinanceAdvanceAllocationEventsV1.ReturnRefundExcess,
            _ => FinanceAdvanceAllocationEventsV1.CustomerAdvance,
        };

    /// <summary>The release of a receipt allocation that took an advance part (or a marked refund's excess).</summary>
    internal static void ReceiptReleased(FinanceDbContext database, FinanceContext context, Guid receiptId, long receiptVersion,
        int? receiptPurpose, FinanceAllocationRow allocation, FinanceOpenItemRow item, DateTimeOffset now)
    {
        if (allocation.AdvanceAmountText is not { } advance) return;
        Released(database, context, new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.ReceiptSource, receiptId,
                Version(receiptVersion)), ReceiptDirection(receiptPurpose), allocation.Id, allocation.Version,
            item, advance, allocation.CurrencyId, allocation.ReleaseEconomicDate ?? Today(now), now);
    }

    /// <summary>
    /// Which side of a party offset is an opening advance (FNS-D155): a supplier advance item on the receivable side, a
    /// customer advance item on the payable side; both, or neither (null: an invoice-against-invoice offset).
    /// </summary>
    internal static string? OffsetSide(FinanceOpenItemRow receivable, FinanceOpenItemRow payable) =>
        (receivable.SourceKind == FinanceOpenItemSourceKinds.OpeningSupplierAdvance,
            payable.SourceKind == FinanceOpenItemSourceKinds.OpeningCustomerAdvance) switch
        {
            (true, true) => FinancePartyOffsetAdvanceSidesV1.Both,
            (true, false) => FinancePartyOffsetAdvanceSidesV1.Receivable,
            (false, true) => FinancePartyOffsetAdvanceSidesV1.Payable,
            _ => null,
        };

    /// <summary>
    /// An approved offset with ONE advance side binds that opening advance to the other item: the applied event (source
    /// opening-advance, the offset as the allocation). Both sides advances: none (Accounting holds that offset).
    /// <paramref name="releasedOn"/> (FNS-D311): the offset is reversed; the released event carries the day the
    /// bond was really taken back — the reversal's own day — not the offset's day and not the day of the approval.
    /// </summary>
    internal static void OffsetApplied(FinanceDbContext database, FinanceContext context, FinancePartyOffsetRow offset,
        FinanceOpenItemRow receivable, FinanceOpenItemRow payable, string? side, DateTimeOffset now, DateOnly? releasedOn = null)
    {
        var (advanceItem, other, direction) = side switch
        {
            FinancePartyOffsetAdvanceSidesV1.Receivable => (receivable, payable, FinanceAdvanceAllocationEventsV1.SupplierAdvance),
            FinancePartyOffsetAdvanceSidesV1.Payable => (payable, receivable, FinanceAdvanceAllocationEventsV1.CustomerAdvance),
            _ => (null, null, null),
        };
        if (advanceItem is null || other is null || direction is null) return;
        var source = new FinanceAdvanceSourceV1(FinanceAdvanceAllocationEventsV1.OpeningAdvanceSource, advanceItem.Id,
            Version(advanceItem.Version));
        if (releasedOn is not { } releaseDay)
            Applied(database, context, source, direction, offset.Id, offset.Version, other, offset.AmountText, offset.CurrencyId,
                offset.OccurredOn, now);
        else
            Released(database, context, source, direction, offset.Id, offset.Version, other, offset.AmountText, offset.CurrencyId,
                releaseDay, now);
    }

    /// <summary>The applied event of an allocation that took <paramref name="advance"/> out of its source's advance part.</summary>
    internal static void Applied(FinanceDbContext database, FinanceContext context, FinanceAdvanceSourceV1 source, string direction,
        Guid allocationId, long allocationVersion, FinanceOpenItemRow item, string advance, Guid currencyId, DateOnly economicDay,
        DateTimeOffset recordedAtUtc) =>
        Write(database, context, FinanceAdvanceAllocationEventsV1.Applied, AppliedKind, source, direction, allocationId,
            allocationVersion, item, advance, currencyId, economicDay, recordedAtUtc, null);

    /// <summary>The released event of an allocation whose advance part comes back to its source.</summary>
    internal static void Released(FinanceDbContext database, FinanceContext context, FinanceAdvanceSourceV1 source, string direction,
        Guid allocationId, long allocationVersion, FinanceOpenItemRow item, string advance, Guid currencyId, DateOnly economicDay,
        DateTimeOffset recordedAtUtc) =>
        Write(database, context, FinanceAdvanceAllocationEventsV1.Released, ReleasedKind, source, direction, allocationId,
            allocationVersion, item, advance, currencyId, economicDay, recordedAtUtc, allocationId);

    /// <summary>The day of an undated allocation or release: the company's business day of the save, never the UTC day.</summary>
    private static DateOnly Today(DateTimeOffset now) => FinanceBusinessDay.TryDateOf(now, out var day) ? day
        : throw new InvalidOperationException(FinanceBusinessDay.BusinessDayUnavailable);

    internal static string Version(long version) => version.ToString(CultureInfo.InvariantCulture);

    private static void Write(FinanceDbContext database, FinanceContext context, string eventType, Guid kind,
        FinanceAdvanceSourceV1 source, string direction, Guid allocationId, long allocationVersion, FinanceOpenItemRow item,
        string advance, Guid currencyId, DateOnly economicDay, DateTimeOffset recordedAtUtc, Guid? releases)
    {
        if (allocationId == Guid.Empty || allocationVersion < 1 || context.CompanyId == Guid.Empty
            || item.CompanyId != context.CompanyId || string.IsNullOrWhiteSpace(context.ActorId) || recordedAtUtc == default)
            throw new InvalidOperationException("An advance allocation event names its exact company, allocation and person.");
        var eventId = FinanceSupplierAdvanceServiceV1.Derive(FinanceSupplierAdvanceServiceV1.Derive(allocationId, kind),
            new Guid((int)allocationVersion, 0, 0, new byte[8]));
        var body = new FinanceAdvanceAllocationEventV1(eventId, context.CompanyId, allocationId, Version(allocationVersion),
            source, direction, item.Id,
            item.SourceKind is FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment
                or FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment ? item.SourceId : null, item.PartyId, item.CompanyAccountId, new MoneyText(advance, currencyId),
            FinancePartyMovementOutboxV1.Tl(currencyId, advance), economicDay, recordedAtUtc, context.ActorId, releases);
        database.OutboxMessages.Add(new FinanceOutboxRow
        {
            Id = eventId, CompanyId = context.CompanyId, AggregateId = allocationId, AggregateVersion = allocationVersion,
            EventType = eventType, SchemaVersion = FinanceAdvanceAllocationEventsV1.SchemaVersion,
            PayloadJson = JsonSerializer.Serialize(body, Json), OccurredAtUtc = recordedAtUtc,
            CorrelationId = context.CorrelationId, CausationId = context.CausationId,
        });
    }

    private static FinanceExactDecimalText Zero() => new(System.Numerics.BigInteger.Zero, 0);
}

/// <summary>
/// inceleme: a stored advance amount (the source's advance part or an allocation's part) that cannot be read. The
/// allocating command answers unavailable with <see cref="Code"/> and saves nothing.
/// </summary>
internal sealed class FinanceAdvanceAmountUnreadableException() : Exception("A stored advance amount cannot be read.")
{
    internal const string Code = "finance_advance_amount_unreadable";
}
