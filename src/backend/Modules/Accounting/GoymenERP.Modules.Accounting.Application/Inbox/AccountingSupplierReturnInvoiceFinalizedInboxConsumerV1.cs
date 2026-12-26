using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Contracts;

namespace GoymenERP.Modules.Accounting.Application.Inbox;

public sealed record AccountingSupplierReturnInvoiceLineV1(int LineNo, string? ItemType, string? LinePurpose, decimal? VatPercent, decimal? Net,
    decimal? Vat, decimal? Withholding, decimal? FunctionalNet, decimal? FunctionalVat, decimal? FunctionalWithholding);

/// <summary>AG-080: the keys Accounting reads of <c>purchasing.supplier-return-invoice.finalized.v1</c>.</summary>
public sealed record AccountingSupplierReturnInvoiceFinalizedEventV1(Guid ReturnInvoiceId, long Version, Guid CompanyId, Guid PartyId,
    Guid CurrencyId, decimal? Rate, decimal? Net, decimal? Vat, decimal? Withholding, decimal? Payable, decimal? FunctionalNet,
    decimal? FunctionalVat, decimal? FunctionalWithholding, decimal? FunctionalPayable, string? OfficialDocumentNo, DateOnly OfficialDocumentDate,
    string? FinalizedBy, IReadOnlyList<AccountingSupplierReturnInvoiceLineV1>? Lines);

public static class AccountingSupplierReturnInvoiceFinalizedInboxV1
{
    public const string ConsumerName = "accounting.supplier-return-invoice-journal";
    public const string SourceName = "purchasing";
    public const string EventType = "purchasing.supplier-return-invoice.finalized.v1";

    /// <summary>The consumer's own caller identity and its audit name; not a grantable permission name.</summary>
    public const string ActorId = "inbox." + ConsumerName;

    public static IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions { get; } = [new(SourceName, EventType, 1)];
}

/// <summary>
/// AG-080: receives a finalised supplier return invoice and holds it with its lines and amounts as <c>posting_rule_pending</c>. No side,
/// account or draft is made until its rule is approved; the event is never passed over.
/// </summary>
public sealed class AccountingSupplierReturnInvoiceFinalizedInboxConsumerV1(
    IAccountingSourceDocumentAdmissionPortV1 admission,
    ICompanyContext companyContext)
    : IWorkInboxConsumerV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task HandleAsync(WorkInboxEventV1 inboxEvent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        cancellationToken.ThrowIfCancellationRequested();
        AccountingInboxAdmissionAnswersV1.Complete(await admission.AdmitAsync(Read(inboxEvent, companyContext), cancellationToken));
    }

    /// <summary>Validates the envelope and decodes the offer; every refusal here is permanent and nothing missing is guessed.</summary>
    public static AccountingSourceDocumentAdmissionRequestV1 Read(WorkInboxEventV1 inboxEvent, ICompanyContext companyContext)
    {
        ArgumentNullException.ThrowIfNull(inboxEvent);
        ArgumentNullException.ThrowIfNull(companyContext);
        if (inboxEvent.SourceName != AccountingSupplierReturnInvoiceFinalizedInboxV1.SourceName
            || inboxEvent.EventType != AccountingSupplierReturnInvoiceFinalizedInboxV1.EventType || inboxEvent.Version != 1)
        {
            throw Poison("unsupported_event", "Muhasebe bu kaynağın bu olay türünü ya da sürümünü dinlemiyor.");
        }

        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || inboxEvent.CompanyId != companyContext.CompanyId)
        {
            throw Poison("company_context_mismatch", "Olayın şirketi etkin şirket bağlamıyla aynı değil.");
        }

        AccountingSupplierReturnInvoiceFinalizedEventV1? invoice;
        try
        {
            invoice = JsonSerializer.Deserialize<AccountingSupplierReturnInvoiceFinalizedEventV1>(inboxEvent.PayloadJson, Json);
        }
        catch (Exception error) when (error is JsonException or NotSupportedException)
        {
            throw Poison("invalid_payload", "Olay içeriği okunamadı.");
        }

        if (invoice is null || invoice.CompanyId != inboxEvent.CompanyId || invoice.ReturnInvoiceId == Guid.Empty || invoice.Version < 1
            || invoice.PartyId == Guid.Empty || invoice.CurrencyId == Guid.Empty || invoice.OfficialDocumentDate == default
            || invoice.Lines is not { Count: > 0 } lines || string.IsNullOrWhiteSpace(inboxEvent.CorrelationId))
        {
            throw Poison("invalid_payload", "Olay iade faturası, cari, para birimi, belge tarihi ve satırları eksiksiz taşımalıdır.");
        }

        if (!Guid.TryParse(invoice.FinalizedBy, out var finalizedBy) || finalizedBy == Guid.Empty)
        {
            throw Poison("finalized_by_missing", "Olay iadeyi kesinleştiren kullanıcıyı taşımıyor; kaynak aktör tahmin edilmez.");
        }

        var foreign = invoice.Rate is not null;
        var document = Totals(invoice.Net, invoice.Vat, invoice.Withholding, invoice.Payable);
        var functional = foreign
            ? Totals(invoice.FunctionalNet, invoice.FunctionalVat, invoice.FunctionalWithholding, invoice.FunctionalPayable)
            : invoice is { FunctionalNet: null, FunctionalVat: null, FunctionalWithholding: null, FunctionalPayable: null } ? document : null;
        var offered = lines.Select(line => Line(line, foreign)).OfType<AccountingSourceDocumentLineV1>().ToArray();
        if (document is null || functional is null || offered.Length != lines.Count)
        {
            throw Poison("invalid_payload", "Olay iade ve TL toplamlarını ve satır tutarlarını eksiksiz taşımalıdır.");
        }

        return new(
            inboxEvent.CompanyId,
            AccountingSupplierReturnInvoiceFinalizedInboxV1.ActorId,
            inboxEvent.CorrelationId.Trim(),
            inboxEvent.EventId.ToString("D"),
            AccountingSourceDocumentKindsV1.SupplierReturnInvoiceKey(invoice.ReturnInvoiceId, invoice.Version),
            AccountingSourceDocumentKindsV1.SupplierReturnInvoice,
            SourceDocumentId: invoice.ReturnInvoiceId,
            InvoiceId: invoice.ReturnInvoiceId,
            invoice.Version,
            finalizedBy,
            invoice.PartyId,
            invoice.CurrencyId,
            invoice.Rate is { } rate ? Text(rate) : null,
            invoice.OfficialDocumentDate,
            DueDate: null,
            document,
            functional,
            offered,
            string.IsNullOrWhiteSpace(invoice.OfficialDocumentNo) ? null : invoice.OfficialDocumentNo.Trim());
    }

    private static AccountingSourceDocumentLineV1? Line(AccountingSupplierReturnInvoiceLineV1? line, bool foreign) =>
        line is { LineNo: >= 1, VatPercent: { } percent }
        && Totals(foreign ? line.FunctionalNet : line.Net, foreign ? line.FunctionalVat : line.Vat,
            foreign ? line.FunctionalWithholding : line.Withholding, 0m) is { } amounts
            ? new(line.LineNo, line.ItemType, line.LinePurpose, null, Text(percent), amounts.Net, amounts.Vat, amounts.Withholding)
            : null;

    private static AccountingSourceDocumentTotalsV1? Totals(decimal? net, decimal? vat, decimal? withholding, decimal? payable) =>
        net is >= 0m and { } n && vat is >= 0m and { } v && withholding is >= 0m and { } w && payable is >= 0m and { } p
            ? new(Text(n), Text(v), Text(w), Text(p)) : null;

    private static string Text(decimal value) => AccountingSalesInvoiceFinalizedInboxConsumer.Text(value);

    private static OutboxPermanentFailureException Poison(string code, string message) => new(code, message);
}
