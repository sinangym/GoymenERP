using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

/// <summary>
/// AG-067: offers one finalised customer return invoice to Accounting's admission port. Amounts are the producer's, never
/// recomputed. A waiting mapping, a closed authority and a port that does not accept the kind yet are retried, so the return is not
/// dropped; an unreadable event is a permanent, recorded failure. The voucher date is the customer's return document date.
/// </summary>
public sealed class AccountingSalesReturnInvoiceFinalizedInboxConsumer(
    IAccountingSourceDocumentAdmissionPortV1 admission,
    ICompanyContext companyContext)
    : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(WorkInboxEventV1 inboxEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        cancellationToken.ThrowIfCancellationRequested();
        var answer = await admission.AdmitAsync(Read(inboxEvent, companyContext), cancellationToken);
        switch (answer.Outcome)
        {
            case AccountingSourceDocumentAdmissionOutcomeV1.Admitted:
                return;
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused when answer.Parked:
                return; // Accounting holds the waiting return and retries it; later events are not held back.
            case AccountingSourceDocumentAdmissionOutcomeV1.Unavailable:
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused
                when answer.Retryable || answer.Reason is AccountingSourceDocumentAdmissionReasonsV1.AuthorityDenied
                    or AccountingSourceDocumentAdmissionReasonsV1.DocumentKindUnsupported:
                throw new AccountingInvoiceJournalRetryException(answer.Reason,
                    "Muhasebe iade faturasını henüz kabul edemedi (eşleme, yetki ya da kabul kapısı bekliyor); aynı anahtarla yeniden denenecek.");
            case AccountingSourceDocumentAdmissionOutcomeV1.Refused:
                throw Poison(OutboxPermanentFailureException.IsValidCode(answer.Reason) ? answer.Reason : "accounting_admission_refused",
                    "Muhasebe bu iade faturası sürümünü kesin olarak reddetti; aynı anahtar yeniden denenmez.");
            default:
                throw new InvalidOperationException("Muhasebe iade faturası kabulünün bilinmeyen sonucu.");
        }
    }

    /// <summary>Validates the envelope and decodes the admission offer; every refusal here is permanent.</summary>
    public static AccountingSourceDocumentAdmissionRequestV1 Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (inboxEvent.SourceName != AccountingSalesReturnInvoiceFinalizedInboxV1.SourceName
            || inboxEvent.EventType != AccountingSalesReturnInvoiceFinalizedInboxV1.EventType
            || inboxEvent.Version != AccountingSalesReturnInvoiceFinalizedInboxV1.Version)
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        if (inboxEvent.EventId == Guid.Empty || string.IsNullOrWhiteSpace(inboxEvent.CorrelationId))
        {
            throw Poison("invalid_envelope", "Olay zarfı kimlik ve correlation taşımalıdır.");
        }

        AccountingSalesReturnInvoiceFinalizedEventV1? payload;
        try
        {
            payload = JsonSerializer.Deserialize<AccountingSalesReturnInvoiceFinalizedEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        if (payload is null || payload.CompanyId != inboxEvent.CompanyId || payload.CustomerReturnId == Guid.Empty
            || payload.OriginalInvoiceId == Guid.Empty || payload.Version < 1 || payload.PartyId == Guid.Empty
            || payload.CurrencyId == Guid.Empty)
        {
            throw Poison("invalid_payload", "Olay içeriği şirket, iade, asıl fatura, cari ve para birimi kimliklerini ve sürümü eksiksiz taşımalıdır.");
        }

        if (payload.CustomerDocumentDate is not { } documentDate || documentDate == default)
        {
            throw Poison("return_document_date_missing", "Olay iade faturasının tarihini taşımıyor; fiş dönemi tahmin edilmez.");
        }

        if (!Guid.TryParse(payload.FinalizedBy, out var sourceActorId) || sourceActorId == Guid.Empty)
        {
            throw Poison("finalized_by_missing", "Olay iadeyi kesinleştiren kullanıcıyı taşımıyor; kaynak aktör tahmin edilmez.");
        }

        // Without lines the VAT accounts cannot be selected: the admission records the return as waiting, never a voucher from totals.
        var sourceLines = payload.Lines ?? [];
        var foreignCurrency = payload.Rate is not null;
        var document = Totals(payload.Net, payload.Vat, payload.Withholding, payload.LineTotal);
        var functional = foreignCurrency
            ? Totals(payload.FunctionalNet, payload.FunctionalVat, payload.FunctionalWithholding, payload.FunctionalLineTotal)
            : payload is { FunctionalNet: null, FunctionalVat: null, FunctionalWithholding: null, FunctionalLineTotal: null }
                ? document
                : null;
        var lines = sourceLines.Select(line => Line(line, foreignCurrency)).OfType<AccountingSourceDocumentLineV1>().ToArray();
        if (document is null || functional is null || lines.Length != sourceLines.Count)
        {
            throw Poison("invalid_payload", "Olay içeriği iade ve TL toplamlarını ve satır tutarlarını eksiksiz taşımalıdır.");
        }

        return new AccountingSourceDocumentAdmissionRequestV1(
            inboxEvent.CompanyId,
            AccountingSalesReturnInvoiceFinalizedInboxV1.ActorId,
            inboxEvent.CorrelationId.Trim(),
            inboxEvent.EventId.ToString("D"),
            AccountingSalesReturnInvoiceFinalizedInboxV1.DocumentKey(payload.CustomerReturnId, payload.Version),
            AccountingSalesReturnInvoiceFinalizedInboxV1.DocumentKind,
            SourceDocumentId: payload.CustomerReturnId,
            InvoiceId: payload.CustomerReturnId,
            payload.Version,
            sourceActorId,
            payload.PartyId,
            payload.CurrencyId,
            payload.Rate is { } rate ? AccountingSalesInvoiceFinalizedInboxConsumer.Text(rate) : null,
            documentDate,
            DueDate: null,
            document,
            functional,
            lines,
            string.IsNullOrWhiteSpace(payload.CustomerDocumentNo) ? null : payload.CustomerDocumentNo.Trim());
    }

    private static AccountingSourceDocumentTotalsV1? Totals(decimal? net, decimal? vat, decimal? withholding, decimal? payable) =>
        net is { } n && vat is { } v && withholding is { } w && payable is { } p
            ? new(AccountingSalesInvoiceFinalizedInboxConsumer.Text(n), AccountingSalesInvoiceFinalizedInboxConsumer.Text(v),
                AccountingSalesInvoiceFinalizedInboxConsumer.Text(w), AccountingSalesInvoiceFinalizedInboxConsumer.Text(p))
            : null;

    private static AccountingSourceDocumentLineV1? Line(AccountingSalesReturnInvoiceFinalizedLineV1? line, bool foreignCurrency) =>
        line is { LineNo: >= 1, VatPercent: { } percent }
        && Totals(foreignCurrency ? line.FunctionalNet : line.Net, foreignCurrency ? line.FunctionalVat : line.Vat,
            foreignCurrency ? line.FunctionalWithholding : line.Withholding, 0m) is { } amounts
            ? new(line.LineNo, string.IsNullOrWhiteSpace(line.ItemType) ? null : line.ItemType.Trim(),
                AccountingSalesReturnVoucherPlanV1.LinePurpose, IsExport: null,
                AccountingSalesInvoiceFinalizedInboxConsumer.Text(percent), amounts.Net, amounts.Vat, amounts.Withholding)
            : null;

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
