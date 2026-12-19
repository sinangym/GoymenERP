using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// AG-113: stages <see cref="FinanceReceiptDocumentEventsV1.SubmittedForApproval"/> in the submitting command's own save.
/// A failed command, audit or save rolls this row back with it; a replayed command returns before reaching it. The
/// row goes to the existing committed Finance outbox (<c>finance.outbox.v1</c>); nothing here calls the print module.
/// </summary>
internal static class FinanceReceiptDocumentOutboxV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    internal static void Submitted(FinanceDbContext database, FinanceContext context, string sourceKind, Guid sourceId,
        long sourceVersion, Guid companyId, ManualBankPaymentLinkedDocument document, DateTimeOffset submittedAt)
    {
        if (sourceId == Guid.Empty || companyId == Guid.Empty || companyId != context.CompanyId || sourceVersion < 1
            || document.DocumentId == Guid.Empty || string.IsNullOrWhiteSpace(document.Version)
            || string.IsNullOrWhiteSpace(context.ActorId) || submittedAt == default
            || !string.Equals(sourceKind, FinanceReceiptDocumentEventsV1.ManualBankPaymentSourceKind, StringComparison.Ordinal))
            throw new InvalidOperationException("A receipt-document event must name its exact company, record, version and document.");
        var id = Guid.NewGuid();
        var payload = new FinanceReceiptDocumentSubmittedV1(id, companyId, sourceKind, sourceId,
            sourceVersion.ToString(CultureInfo.InvariantCulture), document.DocumentId, document.Version, context.ActorId,
            submittedAt);
        database.OutboxMessages.Add(new FinanceOutboxRow
        {
            Id = id,
            CompanyId = companyId,
            AggregateId = sourceId,
            AggregateVersion = sourceVersion,
            EventType = FinanceReceiptDocumentEventsV1.SubmittedForApproval,
            SchemaVersion = FinanceReceiptDocumentEventsV1.SchemaVersion,
            PayloadJson = JsonSerializer.Serialize(payload, Json),
            OccurredAtUtc = submittedAt,
            CorrelationId = context.CorrelationId,
            CausationId = context.CausationId,
        });
    }
}
