using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Domain;

namespace GoymenERP.Modules.Printing.Infrastructure.Inbox;

/// <summary>
/// AG-113: turns Finance's "a preparer sent this record to approval with its original dekont" event into ONE automatic
/// print job, then sends it to the printer port once. The decode is strict (exact keys, exact source, event and version,
/// the context company); anything else is poison at once and never becomes a job. Redelivery is harmless: the intake
/// answers the existing job and a dispatch happens only for a queued, unclaimed job. A printer failure is recorded on
/// the job and never thrown, so the inbox does not retry it and Finance's approval flow is never stopped or rolled back
/// (Finance committed before this event was readable; this module writes only its own schema).
/// </summary>
public sealed class AutomaticReceiptPrintInboxConsumerV1(ICompanyContext company, IAutomaticPrintIntakeV1 intake)
    : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public async Task HandleAsync(WorkInboxEventV1 inboxEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        var payload = Read(inboxEvent, company);
        var actor = "inbox." + PrintingReceiptInboxContractV1.ConsumerName;
        var intakeResult = await intake.EnqueueAsync(new AutomaticPrintRequestV1(payload.CompanyId,
            PrintTriggers.ReceiptSubmittedForApproval, payload.SourceKind, payload.SourceId, payload.SourceVersion,
            payload.DocumentId, payload.DocumentVersion, payload.SubmittedBy, payload.EventId, inboxEvent.CorrelationId,
            inboxEvent.CausationId ?? inboxEvent.EventId.ToString("D")), cancellationToken);
        // R8 (5): a busy document (another open job) gets no automatic job and nothing is sent for it here.
        // R9: an already printed document gets nothing either (no second physical copy on its own).
        if (intakeResult.Outcome is AutomaticPrintIntakeOutcomeV1.DocumentBusy or AutomaticPrintIntakeOutcomeV1.DocumentAlreadyPrinted)
            return;
        await intake.DispatchIfQueuedAsync(intakeResult.JobId, actor, inboxEvent.CorrelationId,
            inboxEvent.EventId.ToString("D"), cancellationToken);
    }

    public static PrintingReceiptSubmittedPayloadV1 Read(WorkInboxEventV1 envelope, ICompanyContext company)
    {
        ArgumentNullException.ThrowIfNull(envelope);
        ArgumentNullException.ThrowIfNull(company);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || company.CompanyId != envelope.CompanyId
            || envelope.SourceName != PrintingReceiptInboxContractV1.SourceName
            || envelope.EventType != PrintingReceiptInboxContractV1.EventType
            || envelope.Version != PrintingReceiptInboxContractV1.Version || envelope.EventId == Guid.Empty
            || envelope.OccurredAtUtc == default || !Text(envelope.CorrelationId, 128) || envelope.CausationId is { Length: > 128 })
            throw Invalid();
        PrintingReceiptSubmittedPayloadV1? value;
        try
        {
            value = JsonSerializer.Deserialize<PrintingReceiptSubmittedPayloadV1>(envelope.PayloadJson, Json);
        }
        catch (JsonException)
        {
            throw Invalid();
        }

        if (value is null || value.EventId != envelope.EventId || value.CompanyId != envelope.CompanyId
            || !PrintingReceiptInboxContractV1.SourceKinds.Contains(value.SourceKind) || value.SourceId == Guid.Empty
            || !Version(value.SourceVersion) || value.DocumentId == Guid.Empty || !Text(value.DocumentVersion, 40)
            || !Text(value.SubmittedBy, 128) || value.SubmittedAtUtc == default)
            throw Invalid();
        return value;
    }

    private static bool Text(string? value, int maximum) => !string.IsNullOrWhiteSpace(value) && value.Length <= maximum
        && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    private static bool Version(string? value) => long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
        && parsed >= 1 && parsed.ToString(CultureInfo.InvariantCulture) == value;

    private static OutboxPermanentFailureException Invalid() => new("printing_receipt_event_invalid",
        "Dekont onaya gönderildi olayı sözleşmeye uymuyor; baskı işi oluşturulmadı.");
}
