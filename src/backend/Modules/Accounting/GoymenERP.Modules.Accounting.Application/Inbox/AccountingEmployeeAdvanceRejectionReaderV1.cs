using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// AG-078: a rejected employee advance movement as the rejection reversal path keeps it. The rejection carries the movement's own id at
/// version 2; its original is the source voucher of that id at version 1. Both people are kept, so neither approves the counter journal.
/// </summary>
public static class AccountingEmployeeAdvanceRejectionReaderV1
{
    public const string Kind = Contracts.AccountingSourceDocumentKindsV1.EmployeeAdvance;
    public const long OriginalVersion = 1;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Decision(string? DecidedBy, DateTimeOffset? DecidedAtUtc, string? RejectionReason);

    private sealed record DecisionEvent(Decision? Movement);

    public static bool Reads(string eventType) => eventType == AccountingEmployeeAdvanceMovementEventV1.RejectionReversed;

    /// <summary>Everything the movement reader refuses is refused here too; missing rejection evidence is never guessed.</summary>
    public static AccountingFinanceRejectionV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        if (!Reads(envelope.EventType))
        {
            throw new OutboxPermanentFailureException("finance_rejection_envelope_invalid", "Finans ret zarfı uyuşmuyor.");
        }

        var movement = AccountingEmployeeAdvanceMovementEventV1.Read(envelope, company).Movement!;
        var decision = Decode(envelope.PayloadJson);
        if (decision?.DecidedAtUtc is not { } decidedAt || !Guid.TryParse(decision.DecidedBy, out var rejectedBy) || rejectedBy == Guid.Empty
            || !Guid.TryParse(movement.RecordedBy, out var recordedBy) || recordedBy == Guid.Empty || recordedBy == rejectedBy
            || decision.RejectionReason?.Trim() is not { Length: > 0 and <= AccountingFinanceRejectionReversalInboxV1.ReasonMaximumLength } reason
            || string.IsNullOrWhiteSpace(envelope.CorrelationId))
        {
            throw Invalid();
        }

        return new(envelope.CompanyId, envelope.EventId, Kind, movement.Id, rejectedBy, recordedBy, decidedAt.ToUniversalTime(),
            movement.ReversalOn!.Value, reason, envelope.CorrelationId, envelope.CausationId ?? envelope.EventId.ToString("D"));
    }

    private static Decision? Decode(string payloadJson)
    {
        try
        {
            return JsonSerializer.Deserialize<DecisionEvent>(payloadJson, Json)?.Movement;
        }
        catch (JsonException)
        {
            throw Invalid();
        }
    }

    private static OutboxPermanentFailureException Invalid() => new("finance_rejection_payload_invalid", "Finans avans ret olayında ret kanıtı eksik.");
}
