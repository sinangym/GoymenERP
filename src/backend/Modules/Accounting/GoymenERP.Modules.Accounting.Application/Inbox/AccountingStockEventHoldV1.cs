using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public static class AccountingStockEventHoldInboxV1
{
    public const string ConsumerName = "accounting.stock-event-hold";
    public const string SentBack = "inventory.customer-return-send-back.recorded.v1";
    public const string SendingCancelled = "inventory.customer-return-send-back.cancelled.v1";

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } =
    [
        new(AccountingWeighingDifferenceEventsV1.SourceName, AccountingWeighingDifferenceEventsV1.Valued, 1),
        new(AccountingWeighingDifferenceEventsV1.SourceName, AccountingWeighingDifferenceEventsV1.Reversed, 1),
        new(AccountingWeighingDifferenceEventsV1.SourceName, SentBack, 1),
        new(AccountingWeighingDifferenceEventsV1.SourceName, SendingCancelled, 1),
    ];
}

/// <summary>
/// The keys Accounting reads of the event that rejected return goods went back to the customer, or of its cancellation. The cost stays in the
/// kept event; it is null while Inventory does not know it. <c>RecordedBy</c> is not published today.
/// </summary>
public sealed record AccountingReturnSendBackEventV1(Guid CompanyId, Guid SendBackId, Guid CustomerReturnId, Guid InventoryMovementId,
    Guid? CancelledMovementId, decimal QuantityKg, DateTimeOffset OccurredAtUtc, string? RecordedBy = null);

/// <summary>One stock event as it waits: its identity as a document, its day, its reason and who recorded it.</summary>
public sealed record AccountingHeldStockEventV1(string DocumentKind, Guid SourceDocumentId, Guid SourceId, long SourceVersion, DateOnly Day,
    Guid RecordedBy, string Reason);

/// <summary>
/// Stock events that have no voucher here yet. Each is kept with its original event and waits, so Inventory's stream goes on. No amount,
/// account or voucher is written for it, and a new mapping does not end the wait.
/// </summary>
public static class AccountingStockEventHoldV1
{
    public const string WeighingDifference = "weighing-difference";
    public const string WeighingDifferenceReversal = "weighing-difference-reversal";
    public const string ReturnSendBack = "return-send-back";
    public const string ReturnSendBackCancellation = "return-send-back-cancellation";
    public const string WeighingDifferencePending = "weighing_difference_rule_pending";
    public const string ReturnSendBackPending = "return_send_back_rule_pending";
    public static readonly string[] Reasons = [WeighingDifferencePending, ReturnSendBackPending];

    /// <summary>Written when the event names no recorder. It is no user, so it can never pass for a person who may or may not approve.</summary>
    public static readonly Guid RecorderNotStated = Guid.Parse("00000000-0000-4000-8000-00000000a078");

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { NumberHandling = JsonNumberHandling.AllowReadingFromString };

    public static bool IsKind(string? documentKind) =>
        documentKind is WeighingDifference or WeighingDifferenceReversal or ReturnSendBack or ReturnSendBackCancellation;

    public static string Freeze(WorkInboxEventV1 envelope) => JsonSerializer.Serialize(envelope, Json);

    /// <summary>Every refusal is permanent and nothing missing is guessed.</summary>
    public static AccountingHeldStockEventV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(company);
        switch (envelope.EventType)
        {
            case AccountingWeighingDifferenceEventsV1.Reversed:
                var back = AccountingWeighingDifferenceEventsV1.ReadReversed(envelope, company);
                return Weighing(WeighingDifferenceReversal, back.EntryMovementId, back.EntryMovementLineNumber, back.ReversedOn, back.ReversedBy);
            case AccountingStockEventHoldInboxV1.SentBack:
            case AccountingStockEventHoldInboxV1.SendingCancelled:
                return SendBack(envelope, company);
            default:
                var entry = AccountingWeighingDifferenceEventsV1.ReadValued(envelope, company);
                return Weighing(WeighingDifference, entry.EntryMovementId, entry.EntryMovementLineNumber, entry.SaleDate, entry.RecordedBy);
        }
    }

    /// <summary>The day of a held event; null when its content is unreadable, another company's or another document's.</summary>
    public static DateOnly? Day(string? heldJson, Guid companyId, Guid sourceDocumentId)
    {
        if (string.IsNullOrWhiteSpace(heldJson) || companyId == Guid.Empty) return null;
        var company = new CompanyContext();
        company.Set(companyId);
        try
        {
            return JsonSerializer.Deserialize<WorkInboxEventV1>(heldJson, Json) is { PayloadJson: not null } envelope
                && Read(envelope, company) is var held && held.SourceDocumentId == sourceDocumentId ? held.Day : null;
        }
        catch (Exception error) when (error is JsonException or OutboxPermanentFailureException)
        {
            return null;
        }
    }

    private static AccountingHeldStockEventV1 Weighing(string kind, Guid movementId, int line, DateOnly day, string? recordedBy) =>
        new(kind, AccountingWeighingDifferenceVoucherPlanV1.DocumentId(kind, movementId, line), movementId, line, day, Recorder(recordedBy), WeighingDifferencePending);

    private static AccountingHeldStockEventV1 SendBack(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        if (envelope.SourceName != AccountingWeighingDifferenceEventsV1.SourceName || envelope.Version != 1)
            throw new OutboxPermanentFailureException("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        if (!company.IsResolved || company.CompanyId == Guid.Empty || envelope.CompanyId != company.CompanyId)
            throw new OutboxPermanentFailureException("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        AccountingReturnSendBackEventV1? item;
        try
        {
            item = JsonSerializer.Deserialize<AccountingReturnSendBackEventV1>(envelope.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw new OutboxPermanentFailureException("invalid_payload", "Olay içeriği okunamadı.");
        }

        var cancelled = envelope.EventType == AccountingStockEventHoldInboxV1.SendingCancelled;
        if (item is null || item.CompanyId != envelope.CompanyId || item.SendBackId == Guid.Empty || item.CustomerReturnId == Guid.Empty
            || item.InventoryMovementId == Guid.Empty || item.QuantityKg <= 0m || item.OccurredAtUtc == default
            || cancelled != (item.CancelledMovementId is { } original && original != Guid.Empty && original != item.InventoryMovementId))
            throw new OutboxPermanentFailureException("invalid_payload", "İade geri gönderme olayı kimlik, hareket, miktar ve gününü tutarlı taşımalıdır.");
        var kind = cancelled ? ReturnSendBackCancellation : ReturnSendBack;
        return new(kind, AccountingFinanceMovementVoucherPlanV1.DocumentId(kind, item.SendBackId, 1.ToString(CultureInfo.InvariantCulture)), item.SendBackId, 1,
            AccountingCostComparisonRulesV1.Day(item.OccurredAtUtc), Recorder(item.RecordedBy), ReturnSendBackPending);
    }

    private static Guid Recorder(string? recordedBy) => Guid.TryParse(recordedBy, out var user) && user != Guid.Empty ? user : RecorderNotStated;
}

public interface IAccountingStockEventHoldStoreV1
{
    /// <summary>Keeps the event once. The same event again changes nothing; other content for the same document is refused for good.</summary>
    Task HoldAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken = default);
}

/// <summary>Receives these events so that none is passed over and none stops the stream. Not subscribed here: the host adds the subscription.</summary>
public sealed class AccountingStockEventHoldInboxConsumerV1(IAccountingStockEventHoldStoreV1 store, ICompanyContext company) : IWorkInboxConsumerV1
{
    public async Task HandleAsync(WorkInboxEventV1 envelope, CancellationToken cancellationToken)
    {
        await store.HoldAsync(envelope, cancellationToken);
        if (!company.IsResolved || company.CompanyId != envelope.CompanyId)
            throw new InvalidOperationException("Stok olayının kabulünde şirket bağlamı değişti.");
    }
}
