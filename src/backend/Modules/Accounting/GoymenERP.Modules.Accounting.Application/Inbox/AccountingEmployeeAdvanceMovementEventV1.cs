using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed record AccountingEmployeeAdvanceMovementV1(Guid Id, Guid AdvanceId, long Version, string? Kind, string? SourceKind,
    Guid TreasuryAccountId, Guid CurrencyId, string? Amount, DateOnly OccurredOn, DateOnly? ReversalOn, string? RecordedBy = null,
    string? Status = null, string? DecidedBy = null);

/// <summary>
/// AG-078: the keys Accounting reads of Finance's employee advance movement events. An approval
/// has no event; a rejection takes the recorded movement back on its own day. <paramref name="ReceivableSource"/> says which debt a refund
/// pays back: a paid advance, or the receivable of a rejected payment (FNS-D249). An event from before that key carries none.
/// </summary>
public sealed record AccountingEmployeeAdvanceMovementEventV1(Guid EventId, Guid EmployeeId, AccountingEmployeeAdvanceMovementV1? Movement,
    AccountingReceivableSourceV1? ReceivableSource = null)
{
    public const string PaymentRecorded = "finance.employee-advance.payment-recorded.v1";
    public const string RefundRecorded = "finance.employee-advance.refund-recorded.v1";
    public const string RejectionReversed = "finance.employee-advance.movement-rejection-reversed.v1";
    public const string Payment = "Payment";
    public const string Refund = "Refund";
    public const string Cash = "Cash";
    public const string Bank = "Bank";

    /// <summary>The rejected payment whose receivable this refund closes; null when it closes a paid advance.</summary>
    internal Guid? ClosedReceivableOf => ReceivableSource?.RejectedPayment;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    /// <summary>Validates the envelope and decodes the payload; every refusal is permanent and nothing missing is guessed.</summary>
    public static AccountingEmployeeAdvanceMovementEventV1 Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (inboxEvent.SourceName != AccountingFinancePartyMovementEventV1.SourceName || inboxEvent.Version != 1
            || inboxEvent.EventType is not (PaymentRecorded or RefundRecorded or RejectionReversed))
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        AccountingEmployeeAdvanceMovementEventV1? payload;
        try
        {
            payload = JsonSerializer.Deserialize<AccountingEmployeeAdvanceMovementEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        var rejection = inboxEvent.EventType == RejectionReversed;
        if (payload?.Movement is not { } movement || payload.EventId == Guid.Empty || payload.EventId != inboxEvent.EventId
            || payload.EmployeeId == Guid.Empty || movement.Id == Guid.Empty || movement.AdvanceId == Guid.Empty
            || movement.TreasuryAccountId == Guid.Empty || movement.CurrencyId == Guid.Empty || movement.OccurredOn == default
            || movement.SourceKind is not (Cash or Bank) || payload.ReceivableSource is { IsKnown: false }
            || payload.ClosedReceivableOf is not null && movement.Kind != Refund || movement.Version != (inboxEvent.EventType == PaymentRecorded ? 1 : 2)
            || !(inboxEvent.EventType switch
            {
                PaymentRecorded => movement.Kind == Payment,
                // FNS-D284: a refund enters the till, the balance and this event only when a second person approves it.
                RefundRecorded => movement.Kind == Refund && movement.Status == "Approved" && Guid.TryParse(movement.DecidedBy, out var decidedBy)
                    && decidedBy != Guid.Empty && !(Guid.TryParse(movement.RecordedBy, out var recordedBy) && recordedBy == decidedBy),
                // A refund that was rejected never entered, so there is nothing to take back.
                _ => movement.Kind == Payment,
            })
            || rejection != (movement.ReversalOn is { } day && day != default)
            || !AccountingSourceDocumentAmountsV1.TryParse(movement.Amount, out var amount) || amount <= 0m)
        {
            throw Poison("invalid_payload", "Avans hareketi kimlik, tür, sürüm, kasa ya da banka, gün ve kesin tutarını tutarlı taşımalıdır.");
        }

        return payload;
    }

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
