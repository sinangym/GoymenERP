using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-078: stages a party movement event (<see cref="FinancePartyMovementEventsV1"/>) in the producer's own unit of work,
/// next to the money event it publishes, so the command's one SaveChanges writes both or neither. A replayed command
/// returns before reaching this writer, and the outbox key (company, event type, source id, source version) refuses a
/// second row for the same fact.
/// </summary>
internal static class FinancePartyMovementOutboxV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>
    /// A recorded receipt (bank, cash or POS). A cheque / note collection is not published here: its one economic event
    /// is the instrument's own step (AG-078 (b)).
    /// </summary>
    internal static void ReceiptRecorded(FinanceDbContext database, FinanceContext context, ReceiptDraftRow source,
        MoneyEventRow moneyEvent, string? reviewAmount = null)
    {
        if (moneyEvent.Kind != MoneyEventKinds.ManualBankReceiptRecorded || source.Stage != ReceiptStages.Recorded)
            throw new InvalidOperationException("Only a recorded receipt's own money event is published as a receipt.");
        // FNS-D150: the advance part is frozen on the receipt in this, its recording save.
        var (purpose, advance) = FinanceAdvanceAllocationOutboxV1.Receipt(source);
        // FNS-D312: a return refund keeps the part measured by the recording command; it is no advance.
        if (source.Purpose == (int)ManualReceiptPurposeV1.SupplierReturnRefund)
        {
            if (source.AdvanceAmountText is null || source.RefundsReturnId is null)
                throw new InvalidOperationException("A marked return refund is recorded with its return and measured part.");
        }
        else source.AdvanceAmountText = advance;
        if (reviewAmount is not null && purpose == FinancePartyMovementPurposesV1.CustomerReceipt)
            purpose = FinancePartyMovementPurposesV1.ReceiptUnderReview;
        Receipt(database, context, FinancePartyMovementEventsV1.PartyReceiptRecorded, source, moneyEvent, null, null,
            purpose: purpose, advance: advance, review: reviewAmount);
    }

    /// <summary>
    /// The counter of a receipt: an approved reversal or (FNS-D211) a rejected cash receipt. <paramref name="reversal"/> is
    /// the new counter record, <paramref name="original"/> the receipt it reverses, at the version it was reversed from.
    /// </summary>
    internal static void ReceiptReversed(FinanceDbContext database, FinanceContext context, ReceiptDraftRow reversal,
        MoneyEventRow moneyEvent, ReceiptDraftRow original, string preparedBy, IReadOnlyList<string>? revisedBy = null)
    {
        if (moneyEvent.Kind != MoneyEventKinds.ManualBankReceiptReversed || original.Id == reversal.Id
            || original.CompanyId != reversal.CompanyId || original.Stage != ReceiptStages.Recorded)
            throw new InvalidOperationException("Only a receipt reversal's own money event is published as its counter.");
        Receipt(database, context, FinancePartyMovementEventsV1.PartyReceiptReversed, reversal, moneyEvent, original.Id,
            Version(original.Version), Persons(original.RecordedBy, original.CreatedBy, preparedBy), revisedBy);
    }

    /// <summary>
    /// FNS-D237 ("dokunan onaylayamaz"): everyone who saved the original's draft successfully other than its preparer and its
    /// recorder, read from the draft-save command receipts (receipt: <c>DraftId</c>; payment: <c>ManualBankPaymentId</c>),
    /// in ordinal id order. An unreadable receipt is never skipped silently: it throws, so the reversal is not published
    /// with a shortened list.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> RevisersAsync(FinanceDbContext database, string draftCommand, Guid id,
        bool payment, string? preparedBy, string? recordedBy, CancellationToken cancellationToken)
    {
        var rows = await database.Commands.AsNoTracking()
            .Where(command => command.CommandName == draftCommand
                && (payment ? command.ManualBankPaymentId == id : command.DraftId == id))
            .Select(command => new { command.ActorId, command.ResultJson })
            .ToListAsync(cancellationToken);
        var actors = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            using var document = System.Text.Json.JsonDocument.Parse(row.ResultJson);
            var outcome = document.RootElement.EnumerateObject()
                .FirstOrDefault(property => string.Equals(property.Name, "outcome", StringComparison.OrdinalIgnoreCase));
            if (outcome.Value.ValueKind == System.Text.Json.JsonValueKind.Undefined)
                throw new InvalidOperationException("Taslak kayıt sonucu okunamadı.");
            var succeeded = outcome.Value.ValueKind == System.Text.Json.JsonValueKind.String
                ? string.Equals(outcome.Value.GetString(), nameof(CommandOutcome.Succeeded), StringComparison.Ordinal)
                : outcome.Value.ValueKind == System.Text.Json.JsonValueKind.Number
                    && outcome.Value.GetInt32() == (int)CommandOutcome.Succeeded;
            if (succeeded && !string.Equals(row.ActorId, preparedBy, StringComparison.Ordinal)
                && !string.Equals(row.ActorId, recordedBy, StringComparison.Ordinal))
                actors.Add(row.ActorId);
        }
        return [.. actors];
    }

    /// <summary>FNS-D237: the original's recorder, its preparer only when someone else, and the reversal's preparer.</summary>
    private static (string? RecordedBy, string? PreparedBy, string? ReversalPreparedBy) Persons(string? originalRecordedBy,
        string? originalPreparedBy, string? reversalPreparedBy) =>
        (originalRecordedBy, string.Equals(originalPreparedBy, originalRecordedBy, StringComparison.Ordinal) ? null : originalPreparedBy,
            reversalPreparedBy);

    internal static void PaymentRecorded(FinanceDbContext database, FinanceContext context, ManualBankPaymentRow payment,
        OutgoingMoneyEventRow moneyEvent)
    {
        if (payment.Status != ManualBankPaymentStatuses.Recorded || moneyEvent.PaymentId != payment.Id
            || payment.RecordedAtUtc is null || payment.RecordedBy != context.ActorId)
            throw new InvalidOperationException("Only a recorded payment's own money event is published as a payment.");
        // FNS-D150/D166: the advance part is frozen on the payment in this, its recording save.
        var (purpose, advance) = FinanceAdvanceAllocationOutboxV1.Payment(payment);
        payment.AdvanceAmountText = advance;
        Add(database, context, FinancePartyMovementEventsV1.PartyPaymentRecorded, payment.Id, payment.Version, id => new FinancePartyMovementEventV1(
            id, payment.CompanyId, FinancePartyMovementEventsV1.PaymentSourceKind, payment.Id, Version(payment.Version),
            moneyEvent.PartyId, moneyEvent.CompanyAccountId, Treasury(moneyEvent.TreasuryKind, moneyEvent.TreasuryAccountId),
            new MoneyText(moneyEvent.AmountText, moneyEvent.CurrencyId), Tl(moneyEvent.CurrencyId, moneyEvent.AmountText),
            moneyEvent.OccurredOn, moneyEvent.RecordedAtUtc, moneyEvent.RecordedBy,
            new ProfileReference(moneyEvent.ProfileId, moneyEvent.ProfileVersion), null, null) with
        {
            Purpose = purpose,
            AdvanceAmount = advance,
        });
    }

    /// <summary>
    /// The counter of a payment (API-23 maker-checker reversal). The reversal has no record of its own beyond its money
    /// event, so the event names that counter event (version 1) and the payment at the version it was reversed from.
    /// </summary>
    internal static void PaymentReversed(FinanceDbContext database, FinanceContext context, ManualBankPaymentRow payment,
        OutgoingMoneyEventReversalRow reversal, string preparedBy, IReadOnlyList<string>? revisedBy = null)
    {
        if (payment.Status != ManualBankPaymentStatuses.Recorded || reversal.PaymentId != payment.Id
            || reversal.CompanyId != payment.CompanyId || reversal.RecordedBy != context.ActorId)
            throw new InvalidOperationException("Only a recorded payment's approved reversal is published as its counter.");
        Add(database, context, FinancePartyMovementEventsV1.PartyPaymentReversed, reversal.Id, 1, id => new FinancePartyMovementEventV1(
            id, reversal.CompanyId, FinancePartyMovementEventsV1.PaymentSourceKind, reversal.Id, Version(1),
            reversal.PartyId, reversal.CompanyAccountId, Treasury(reversal.TreasuryKind, reversal.TreasuryAccountId),
            new MoneyText(reversal.AmountText, reversal.CurrencyId), Tl(reversal.CurrencyId, reversal.AmountText),
            reversal.OccurredOn, reversal.RecordedAtUtc, reversal.RecordedBy,
            new ProfileReference(reversal.ProfileId, reversal.ProfileVersion), payment.Id, Version(payment.Version)) with
        {
            ReversesRecordedBy = payment.RecordedBy,
            ReversesPreparedBy = string.Equals(payment.PreparedBy, payment.RecordedBy, StringComparison.Ordinal) ? null : payment.PreparedBy,
            PreparedBy = preparedBy,
            ReversesRevisedBy = revisedBy is { Count: > 0 } ? revisedBy : null,
        });
    }

    /// <summary>
    /// One step of a received cheque / note, on the instrument's version that step created. Only a collection moves money
    /// through a bank account; every other step names no treasury. A collection's receipt source is named in
    /// <see cref="FinancePartyMovementInstrumentV1.CollectionSourceId"/> and is not published as a receipt (AG-078 (b)).
    /// </summary>
    internal static void CustomerInstrumentMoved(FinanceDbContext database, FinanceContext context, CustomerInstrumentRow row,
        CustomerInstrumentMovementRow movement)
    {
        if (movement.InstrumentId != row.Id || movement.CompanyId != row.CompanyId || movement.Version != row.Version
            || movement.ToStatus != row.Status || movement.RecordedBy != context.ActorId)
            throw new InvalidOperationException("Only an instrument's own latest step is published.");
        var collected = movement.ToStatus == (int)CustomerInstrumentStatus.Collected;
        if (collected && movement.TreasuryAccountId is null)
            throw new InvalidOperationException("A collection names the bank account it was collected into.");
        Add(database, context, FinancePartyMovementEventsV1.CustomerInstrumentMoved, row.Id, row.Version, id => new FinancePartyMovementEventV1(
            id, row.CompanyId, FinancePartyMovementEventsV1.CustomerInstrumentSourceKind, row.Id, Version(row.Version),
            row.PartyId, row.CompanyAccountId,
            collected ? new FinancePartyMovementTreasuryV1(FinanceTreasuryAccountKindV1.Bank, movement.TreasuryAccountId!.Value) : null,
            new MoneyText(row.AmountText, row.CurrencyId), Tl(row.CurrencyId, row.AmountText),
            movement.OccurredOn, movement.RecordedAtUtc, movement.RecordedBy,
            new ProfileReference(row.ProfileId, row.ProfileVersion), null, null, null,
            new FinancePartyMovementInstrumentV1(((CustomerInstrumentKind)row.Kind).ToString(),
                movement.FromStatus is { } from ? ((CustomerInstrumentStatus)from).ToString() : null,
                ((CustomerInstrumentStatus)movement.ToStatus).ToString(), row.DueOn, movement.CollectionSourceId,
                movement.EndorseePartyId, movement.EndorseeCompanyAccountId)) with
        {
            // FNS-D166: the endorsement to a supplier carries its chosen purpose and the part it puts in the supplier
            // advance (frozen on the step); the endorsed instrument's return unpaid (Endorsed → Bounced/Protested) carries
            // the same two, taking that advance back. Other steps carry none.
            Purpose = EndorsementPartyStep(movement)
                ? FinanceAdvanceAllocationOutboxV1.OutgoingPurpose(movement.Purpose) : null,
            AdvanceAmount = EndorsementPartyStep(movement) ? movement.AdvanceAmountText : null,
            AdvanceHold = EndorsementPartyStep(movement) && movement.Purpose == (int)FinanceOutgoingPurposeV1.SupplierAdvance
                ? FinanceAdvanceHoldsV1.InstrumentAdvanceNoOrderPath : null,
        });
    }

    private static bool EndorsementPartyStep(CustomerInstrumentMovementRow movement) =>
        CustomerInstrumentRules.IsEndorsementPartyStep((CustomerInstrumentStatus?)movement.FromStatus,
            (CustomerInstrumentStatus)movement.ToStatus);

    /// <summary>One step of an own (given) cheque / note; only its payment moves money through its bank account.</summary>
    internal static void GivenInstrumentMoved(FinanceDbContext database, FinanceContext context, GivenInstrumentRow row,
        GivenInstrumentMovementRow movement)
    {
        if (movement.InstrumentId != row.Id || movement.CompanyId != row.CompanyId || movement.Version != row.Version
            || movement.ToStatus != row.Status || movement.RecordedBy != context.ActorId
            || movement.AmountText != row.AmountText || movement.CurrencyId != row.CurrencyId)
            throw new InvalidOperationException("Only an instrument's own latest step is published.");
        var paid = movement.ToStatus == (int)GivenInstrumentStatus.Paid;
        Add(database, context, FinancePartyMovementEventsV1.GivenInstrumentMoved, row.Id, row.Version, id => new FinancePartyMovementEventV1(
            id, row.CompanyId, FinancePartyMovementEventsV1.GivenInstrumentSourceKind, row.Id, Version(row.Version),
            movement.PartyId, movement.CompanyAccountId,
            paid ? new FinancePartyMovementTreasuryV1(FinanceTreasuryAccountKindV1.Bank, movement.BankAccountId) : null,
            new MoneyText(movement.AmountText, movement.CurrencyId), Tl(movement.CurrencyId, movement.AmountText),
            movement.OccurredOn, movement.RecordedAtUtc, movement.RecordedBy,
            new ProfileReference(row.ProfileId, row.ProfileVersion), null, null, null,
            new FinancePartyMovementInstrumentV1(((GivenInstrumentKind)row.Kind).ToString(),
                movement.FromStatus is { } from ? ((GivenInstrumentStatus)from).ToString() : null,
                ((GivenInstrumentStatus)movement.ToStatus).ToString(), row.DueOn, null, null, null)) with
        {
            // FNS-D166: the issue, return and cancellation are the party steps — they carry the chosen purpose and the
            // part in (issue) or leaving (return / cancellation) the supplier advance. The payment step moves bank money only.
            Purpose = paid ? null : FinanceAdvanceAllocationOutboxV1.OutgoingPurpose(row.Purpose),
            AdvanceAmount = paid ? null : row.AdvanceAmountText,
            AdvanceHold = !paid && row.Purpose == (int)FinanceOutgoingPurposeV1.SupplierAdvance
                ? FinanceAdvanceHoldsV1.InstrumentAdvanceNoOrderPath : null,
        });
    }

    /// <summary>FX-F: an approved offset, on the version its approval created. No treasury and no payment profile.</summary>
    internal static void OffsetApproved(FinanceDbContext database, FinanceContext context, FinancePartyOffsetRow offset,
        IReadOnlyList<Guid> realizedExchangeDifferenceIds, string? advanceSide = null)
    {
        if (offset.Status != FinancePartyOffsetStatuses.Approved || offset.DecidedBy != context.ActorId
            || offset.DecidedAtUtc is not { } decidedAt || offset.ProposedBy == offset.DecidedBy)
            throw new InvalidOperationException("Only another person's approval of an offset is published.");
        Add(database, context, FinancePartyMovementEventsV1.PartyOffsetApproved, offset.Id, offset.Version, id => new(
            id, offset.CompanyId, FinancePartyMovementEventsV1.OffsetSourceKind, offset.Id, Version(offset.Version),
            offset.PartyId, offset.CompanyAccountId, null, new MoneyText(offset.AmountText, offset.CurrencyId),
            Tl(offset.CurrencyId, offset.AmountText), offset.OccurredOn, decidedAt, context.ActorId, null, null, null,
            Offset: new FinancePartyMovementOffsetV1(offset.ReceivableOpenItemId, offset.PayableOpenItemId,
                realizedExchangeDifferenceIds), AdvanceSide: advanceSide));
    }

    /// <summary>FX-F3: the approved reversal of an approved offset; it names the offset at its current version.</summary>
    internal static void OffsetReversalApproved(FinanceDbContext database, FinanceContext context,
        FinancePartyOffsetReversalRow reversal, FinancePartyOffsetRow offset, IReadOnlyList<Guid> realizedExchangeDifferenceIds)
    {
        if (reversal.Status != FinancePartyOffsetStatuses.Approved || reversal.OffsetId != offset.Id
            || reversal.CompanyId != offset.CompanyId || offset.Status != FinancePartyOffsetStatuses.Approved
            || reversal.DecidedBy != context.ActorId || reversal.DecidedAtUtc is not { } decidedAt
            || reversal.ProposedBy == reversal.DecidedBy)
            throw new InvalidOperationException("Only another person's approval of an offset reversal is published.");
        Add(database, context, FinancePartyMovementEventsV1.PartyOffsetReversalApproved, reversal.Id, reversal.Version, id => new(
            id, reversal.CompanyId, FinancePartyMovementEventsV1.OffsetReversalSourceKind, reversal.Id, Version(reversal.Version),
            offset.PartyId, offset.CompanyAccountId, null, new MoneyText(offset.AmountText, offset.CurrencyId),
            Tl(offset.CurrencyId, offset.AmountText), reversal.OccurredOn, decidedAt, context.ActorId, null, offset.Id,
            Version(offset.Version), Offset: new FinancePartyMovementOffsetV1(offset.ReceivableOpenItemId,
                offset.PayableOpenItemId, realizedExchangeDifferenceIds),
            // FNS-D237: an offset is made effective by its approver and prepared by its proposer (always another person).
            ReversesRecordedBy: offset.DecidedBy, ReversesPreparedBy: offset.ProposedBy, PreparedBy: reversal.ProposedBy));
    }

    private static void Receipt(FinanceDbContext database, FinanceContext context, string eventType, ReceiptDraftRow source,
        MoneyEventRow moneyEvent, Guid? reversesSourceId, string? reversesSourceVersion,
        (string? RecordedBy, string? PreparedBy, string? ReversalPreparedBy) persons = default,
        IReadOnlyList<string>? revisedBy = null, string? purpose = null, string? advance = null, string? review = null)
    {
        if (moneyEvent.SourceId != source.Id || moneyEvent.CompanyId != source.CompanyId
            || moneyEvent.RecordedBy != context.ActorId || moneyEvent.AmountText != source.AmountText
            || moneyEvent.CurrencyId != source.CurrencyId)
            throw new InvalidOperationException("A receipt event must name its own source and money event.");
        var pos = moneyEvent.PosCommissionBearer is { } bearer && moneyEvent.PosCommissionAmountText is { } commission
            && moneyEvent.PosBankNetAmountText is { } net
            ? new FinancePartyMovementPosV1(commission, net, (PosCommissionBearer)bearer) : null;
        Add(database, context, eventType, source.Id, source.Version, id => new(
            id, source.CompanyId, FinancePartyMovementEventsV1.ReceiptSourceKind, source.Id, Version(source.Version),
            moneyEvent.PartyId, moneyEvent.CompanyAccountId, Treasury(moneyEvent.TreasuryKind, moneyEvent.TreasuryAccountId),
            new MoneyText(moneyEvent.AmountText, moneyEvent.CurrencyId), Tl(moneyEvent.CurrencyId, moneyEvent.AmountText),
            moneyEvent.OccurredOn, moneyEvent.RecordedAtUtc, moneyEvent.RecordedBy,
            new ProfileReference(moneyEvent.ProfileId, moneyEvent.ProfileVersion), reversesSourceId, reversesSourceVersion, pos,
            ReversesRecordedBy: persons.RecordedBy, ReversesPreparedBy: persons.PreparedBy, PreparedBy: persons.ReversalPreparedBy,
            ReversesRevisedBy: revisedBy is { Count: > 0 } ? revisedBy : null, Purpose: purpose, AdvanceAmount: advance,
            ReviewAmount: review, RefundsAdvanceId: purpose is null ? null : source.RefundsAdvanceId,
            RefundsReturnId: purpose is null ? null : source.RefundsReturnId,
            ReturnRefundAmount: purpose is null || source.RefundsReturnId is null ? null : source.AdvanceAmountText,
            ReturnRefundExcessAmount: purpose is null || source.RefundsReturnId is null ? null : Beyond(source)));
    }

    /// <summary>FNS-D312: what a marked return refund brought beyond the return's receivable; never a guessed figure.</summary>
    private static string Beyond(ReceiptDraftRow source)
    {
        if (!FinanceExactDecimalText.TryParsePositive(source.AmountText, out var amount)
            || !FinanceExactDecimalText.TryParsePositive(source.AdvanceAmountText ?? string.Empty, out var part)
            || part.CompareTo(amount) > 0)
            throw new InvalidOperationException("A return refund's part is above zero and at most the receipt.");
        return part.CompareTo(amount) == 0 ? "0" : amount.Subtract(part).Text;
    }

    /// <summary>
    /// TRY is its own TL equivalent. A foreign currency stays <see cref="FinancePartyMovementTlStateV1.Pending"/> until the
    /// voucher TL rate rule is decided; the event never carries a guessed figure.
    /// </summary>
    internal static FinancePartyMovementTlEquivalentV1 Tl(Guid currencyId, string amount) =>
        currencyId == SettingsCurrencyIdentitiesV1.TurkishLira
            ? new(FinancePartyMovementTlStateV1.NotApplicable, amount)
            : new(FinancePartyMovementTlStateV1.Pending, null);

    private static FinancePartyMovementTreasuryV1 Treasury(int kind, Guid accountId) => new(kind switch
    {
        TreasuryKinds.Bank => FinanceTreasuryAccountKindV1.Bank,
        TreasuryKinds.Cash => FinanceTreasuryAccountKindV1.Cash,
        _ => throw new InvalidOperationException("A party movement names a bank or a cash account."),
    }, accountId);

    private static string Version(long version) => version.ToString(CultureInfo.InvariantCulture);

    private static void Add(FinanceDbContext database, FinanceContext context, string eventType, Guid sourceId,
        long sourceVersion, Func<Guid, FinancePartyMovementEventV1> payload)
    {
        if (sourceId == Guid.Empty || sourceVersion < 1 || context.CompanyId == Guid.Empty)
            throw new InvalidOperationException("A Finance event must name its exact recorded company and source version.");
        var eventId = Guid.NewGuid();
        var body = payload(eventId);
        if (body.CompanyId != context.CompanyId || body.RecordedAtUtc == default)
            throw new InvalidOperationException("A Finance event must name its exact recorded company and source version.");
        database.OutboxMessages.Add(new FinanceOutboxRow
        {
            Id = eventId, CompanyId = body.CompanyId, AggregateId = sourceId, AggregateVersion = sourceVersion,
            EventType = eventType, SchemaVersion = FinancePartyMovementEventsV1.SchemaVersion,
            PayloadJson = JsonSerializer.Serialize(body, Json), OccurredAtUtc = body.RecordedAtUtc,
            CorrelationId = context.CorrelationId, CausationId = context.CausationId,
        });
    }
}
