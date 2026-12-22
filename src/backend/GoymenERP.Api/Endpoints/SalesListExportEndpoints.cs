using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-039 (KLN-D152): the six Sales lists as files, each through its screen's own read, so a representative's file carries the records
/// that person sees. Only invoices and customer returns show amounts; those columns are there only under the price read. No list shows a
/// margin. An invoice list is exported under its own read, not under <c>sales.invoices.export</c> (KLN-D152 widened SAT-D276).
/// </summary>
internal static class SalesListExportEndpoints
{
    private const int PageSize = 100;
    private const string Price = ErpPermissions.SalesOrdersPriceRead;

    /// <summary>A dispatch note with one of its lines: each shipped line is a row, so a quantity stays one number in one cell.</summary>
    private sealed record DispatchRow(SalesDispatchSummaryView Note, SalesDispatchLineView? Line);

    private static readonly IReadOnlyList<ListExportColumn<SalesOrderDraftReadSummaryViewV1>> OrderColumns =
    [
        new("documentNo", "Belge no", ReportingColumnKindV1.Identifier, item => item.DocumentNo),
        new("partyCode", "Cari kodu", ReportingColumnKindV1.Identifier, item => item.PartyDisplay.Code),
        new("partyName", "Cari", ReportingColumnKindV1.Text, item => item.PartyDisplay.LegalName),
        new("businessDate", "Sipariş tarihi", ReportingColumnKindV1.Date, item => Day(item.BusinessDate)),
        new("commercialStage", "Ticari aşama", ReportingColumnKindV1.Text, item => item.CommercialStage switch
        {
            SalesCommercialStageV1.Quote => "Teklif", SalesCommercialStageV1.Order => "Sipariş", _ => "Aşama bilgisi kullanılamıyor",
        }),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.State switch
        {
            "Draft" => "Taslak", "Cancelled" => "İptal edildi", "Closed" => "Kapalı", _ => item.State,
        }),
        new("approvalState", "İç onay", ReportingColumnKindV1.Text, item => item.ApprovalState switch
        {
            "Preparing" => "Hazırlanıyor", "PendingApproval" => "Onay bekliyor", "Approved" => "Onaylı", "Rejected" => "Reddedildi",
            "Withdrawn" => "Geri çekildi", _ => item.ApprovalState,
        }),
        new("revision", "Revizyon", ReportingColumnKindV1.Text, item => item.Revision),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        new("createdAt", "Oluşturulma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
    ];

    private static readonly IReadOnlyList<ListExportColumn<SalesQuoteSummaryView>> QuoteColumns =
    [
        new("documentNo", "Belge no", ReportingColumnKindV1.Identifier, item => item.DocumentNo),
        new("revision", "Revizyon", ReportingColumnKindV1.Text, item => item.Revision),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.State switch
        {
            "Open" => "Açık", "Converted" => "Siparişe dönüştü", "Lost" => "Kaybedildi", _ => item.State,
        }),
        new("partyId", "Cari kimliği", ReportingColumnKindV1.Identifier, item => item.PartyId.ToString("D")),
        new("businessDate", "Tarih", ReportingColumnKindV1.Date, item => Day(item.BusinessDate)),
        new("validUntil", "Geçerlilik", ReportingColumnKindV1.Date, item => item.ValidUntil is { } day ? Day(day) : null),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        new("createdAt", "Oluşturulma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
    ];

    private static readonly IReadOnlyList<ListExportColumn<SalesRequestSummaryView>> RequestColumns =
    [
        new("documentNo", "Belge no", ReportingColumnKindV1.Identifier, item => item.DocumentNo),
        new("partyId", "Cari kimliği", ReportingColumnKindV1.Identifier, item => item.PartyId.ToString("D")),
        new("businessDate", "Tarih", ReportingColumnKindV1.Date, item => Day(item.BusinessDate)),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.State switch
        {
            "Submitted" => "Onay bekliyor", "Approved" => "Onaylı", "Rejected" => "Reddedildi", _ => item.State,
        }),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        new("createdAt", "Oluşturulma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
    ];

    private static readonly IReadOnlyList<ListExportColumn<SalesInvoiceSummaryView>> InvoiceColumns =
    [
        new("documentNo", "Fatura no", ReportingColumnKindV1.Identifier, item => item.DocumentNo),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.State switch
        {
            "Draft" => "Taslak", "PendingApproval" => "Onay bekliyor", "Approved" => "Onaylandı", "Rejected" => "Reddedildi",
            "Cancelled" => "İptal edildi", "Finalized" => "Kesinleşti", "OfficiallyCancelled" => "Resmî iptal kaydedildi", _ => item.State,
        }),
        new("businessDate", "Fatura tarihi", ReportingColumnKindV1.Date, item => Day(item.BusinessDate)),
        new("partyId", "Müşteri kimliği", ReportingColumnKindV1.Identifier, item => item.PartyId.ToString("D")),
        new("payableAmount", "Ödenecek tutar (belge para birimi)", ReportingColumnKindV1.Number, item => item.PayableAmount, Price),
        // The amount above is in the invoice's own currency; without it, a USD and a TL invoice would look addable.
        new("currencyId", "Belge para birimi kimliği", ReportingColumnKindV1.Identifier, item => item.CurrencyId.ToString("D"), Price),
        new("functionalPayableAmount", "Ödenecek tutar (şirket para birimi)", ReportingColumnKindV1.Number, item => item.FunctionalPayableAmount, Price),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        new("createdAt", "Oluşturma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
    ];

    private static readonly IReadOnlyList<ListExportColumn<SalesCustomerReturnSummaryView>> ReturnColumns =
    [
        new("customerDocumentNo", "Müşteri belge no", ReportingColumnKindV1.Identifier, item => item.CustomerDocumentNo),
        new("customerDocumentDate", "Müşteri belge tarihi", ReportingColumnKindV1.Date, item => Day(item.CustomerDocumentDate)),
        new("originalDocumentNo", "Asıl satış faturası", ReportingColumnKindV1.Identifier, item => item.OriginalDocumentNo),
        new("partyId", "Cari kimliği", ReportingColumnKindV1.Identifier, item => item.PartyId.ToString("D")),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.State switch
        {
            "Draft" => "Taslak", "PendingApproval" => "Onay bekliyor", "Approved" => "Onaylandı", "Finalized" => "Kesinleşti",
            "Rejected" => "Reddedildi", "Cancelled" => "İptal edildi", _ => item.State,
        }),
        new("lineTotalAmount", "İade toplamı", ReportingColumnKindV1.Number, item => item.LineTotalAmount, Price),
        new("currencyId", "Para birimi kimliği", ReportingColumnKindV1.Identifier, item => item.CurrencyId.ToString("D"), Price),
        new("shipment", "Sevkiyat bağı", ReportingColumnKindV1.Text, item => item.IsShipmentLinked ? "Sevkiyata bağlı" : "Sevkiyat belirtilmedi"),
        new("needsReview", "Kur farkı incelemesi gerekli", ReportingColumnKindV1.Flag, item => item.NeedsReview ? "true" : "false"),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        new("createdAt", "Oluşturulma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
    ];

    private static readonly IReadOnlyList<ListExportColumn<DispatchRow>> DispatchColumns =
    [
        new("dispatchId", "İrsaliye (teknik referans)", ReportingColumnKindV1.Identifier, row => row.Note.Id.ToString("D")),
        new("number", "İrsaliye no", ReportingColumnKindV1.Identifier, row => row.Note.SystemNumber),
        new("state", "Durum", ReportingColumnKindV1.Text, row => row.Note.State switch
        {
            SalesDispatchNoteStateView.Draft => "Taslak", SalesDispatchNoteStateView.Approved => "Onaylı",
            SalesDispatchNoteStateView.Cancelled => "İptal", var state => state.ToString(),
        }),
        new("eDispatchNumber", "e-İrsaliye no", ReportingColumnKindV1.Identifier, row => row.Note.EDispatchNumber),
        new("customerCode", "Müşteri kodu", ReportingColumnKindV1.Identifier, row => row.Note.Customer.Code),
        new("customerName", "Müşteri", ReportingColumnKindV1.Text, row => row.Note.Customer.LegalName),
        new("order", "Sipariş", ReportingColumnKindV1.Identifier, row => row.Line?.SalesOrderDocumentNo),
        new("orderLine", "Sipariş satırı", ReportingColumnKindV1.Number, row => row.Line is { } line ? Number(line.SalesOrderLineNo) : null),
        new("productCode", "Ürün kodu", ReportingColumnKindV1.Identifier, row => row.Line?.ProductCode),
        new("productName", "Ürün", ReportingColumnKindV1.Text, row => row.Line?.ProductName),
        new("quantity", "Miktar", ReportingColumnKindV1.Number, row => row.Line?.Quantity),
        new("unit", "Birim", ReportingColumnKindV1.Text, row => row.Line?.UnitCode),
        new("shippedAt", "Sevk zamanı", ReportingColumnKindV1.Instant, row => ListExportEndpoints.LocalTime(row.Line?.ShippedAtUtc)),
        new("createdAt", "Oluşturma", ReportingColumnKindV1.Instant, row => ListExportEndpoints.LocalTime(row.Note.CreatedAtUtc)),
        new("approvedAt", "Onay zamanı", ReportingColumnKindV1.Instant, row => ListExportEndpoints.LocalTime(row.Note.ApprovedAtUtc)),
    ];

    public static void MapSalesOrderListExport(this RouteGroupBuilder orders) => orders.MapPost("/export", (HttpContext http,
            [FromServices] ISalesDraftReadServiceV1 service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["approvalState"], (format, filters) => new ListExportRequest<SalesOrderDraftReadSummaryViewV1>(
            "satis-siparisleri", "Satış Siparişleri", format, ErpPermissions.SalesDraftsRead, filters, OrderColumns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
            {
                var page = await service.GetDraftListAsync(new SalesOrderDraftListQuery(PageSize, cursor, filters.GetValueOrDefault("approvalState")), token);
                return (page.Items, page.NextCursor);
            }))), cancellationToken))
        .RequireAuthorization(ErpPermissions.SalesDraftsRead)
        .WithListExportContract("ExportSalesOrderDraftsV1");

    public static void MapSalesQuoteListExport(this RouteGroupBuilder quotes) => quotes.MapPost("/export", (HttpContext http,
            [FromServices] ISalesQuoteService service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["state"], (format, filters) => new ListExportRequest<SalesQuoteSummaryView>(
            "satis-teklifleri", "Satış Teklifleri", format, ErpPermissions.SalesQuotesRead, filters, QuoteColumns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
            {
                var page = await service.GetQuoteListAsync(new SalesQuoteListQuery(PageSize, cursor, filters.GetValueOrDefault("state")), token);
                return (page.Items, page.NextCursor);
            }))), cancellationToken))
        .RequireAuthorization(ErpPermissions.SalesQuotesRead)
        .WithListExportContract("ExportSalesQuotesV1");

    public static void MapSalesRequestListExport(this RouteGroupBuilder requests) => requests.MapPost("/export", (HttpContext http,
            [FromServices] ISalesRequestService service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["state"], (format, filters) => new ListExportRequest<SalesRequestSummaryView>(
            "satis-talepleri", "Satış Talepleri", format, ErpPermissions.SalesRequestsRead, filters, RequestColumns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
            {
                var page = await service.GetRequestListAsync(new SalesRequestListQuery(PageSize, cursor, filters.GetValueOrDefault("state")), token);
                return (page.Items, page.NextCursor);
            }))), cancellationToken))
        .RequireAuthorization(ErpPermissions.SalesRequestsRead)
        .WithListExportContract("ExportSalesRequestsV1");

    public static void MapSalesInvoiceListExport(this RouteGroupBuilder invoices) => invoices.MapPost("/list-export", (HttpContext http,
            [FromServices] ISalesInvoiceService service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, [], (format, filters) => new ListExportRequest<SalesInvoiceSummaryView>(
            "satis-faturalari", "Satış Faturaları", format, ErpPermissions.SalesInvoicesRead, filters, InvoiceColumns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
            {
                var page = await service.GetInvoicesAsync(new SalesInvoiceListQuery(PageSize, cursor), token);
                return (page.Items, page.NextCursor);
            }))), cancellationToken))
        .RequireAuthorization(ErpPermissions.SalesInvoicesRead)
        .WithListExportContract("ExportSalesInvoiceListV1");

    public static void MapSalesCustomerReturnListExport(this RouteGroupBuilder returns) => returns.MapPost("/export", (HttpContext http,
            [FromServices] ISalesCustomerReturnService service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["invoiceId"], (format, filters) =>
        {
            Guid? invoice = null;
            if (filters.TryGetValue("invoiceId", out var text))
            {
                invoice = Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty ? id
                    : throw new ReportingException(StatusCodes.Status400BadRequest, ReportingProblemCodesV1.ParameterInvalid);
            }

            return new ListExportRequest<SalesCustomerReturnSummaryView>("musteri-iadeleri", "Müşteri İade Faturaları", format,
                ErpPermissions.SalesReturnsRead, filters, ReturnColumns, async (_, token) =>
                {
                    var items = (await OwnerAsync(() => service.ListCustomerReturnsAsync(invoice, token))).Items;
                    // The owner's list has no next page: a full one may hide older returns, and a file must not look complete then.
                    return items.Count < SalesCustomerReturnApiV1.MaximumListed ? items
                        : throw new ReportingException(StatusCodes.Status422UnprocessableEntity, ListExportLimits.TooLargeCode);
                });
        }, cancellationToken))
        .RequireAuthorization(ErpPermissions.SalesReturnsRead)
        .WithListExportContract("ExportSalesCustomerReturnsV1");

    public static void MapSalesDispatchListExport(this IEndpointRouteBuilder endpoints) => endpoints.MapPost(SalesEndpoints.DispatchesPath + "/export", (
            HttpContext http, [FromServices] ISalesDispatchReadService service, [FromServices] IListExportService export,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["state"], (format, filters) => new ListExportRequest<DispatchRow>(
            "satis-irsaliyeleri", "Satış İrsaliyeleri", format, ErpPermissions.SalesDraftsRead, filters, DispatchColumns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
            {
                var page = await service.GetDispatchesAsync(new SalesDispatchListQuery(PageSize, cursor, filters.GetValueOrDefault("state")), token);
                IReadOnlyList<DispatchRow> rows = [.. page.Items.SelectMany(note =>
                    note.Lines.Count == 0 ? [new DispatchRow(note, null)] : note.Lines.Select(line => new DispatchRow(note, line)))];
                return (rows, page.NextCursor);
            }))), cancellationToken))
        .WithTags("Sales")
        .RequireAuthorization(ErpPermissions.SalesDraftsRead)
        .WithListExportContract("ExportSalesDispatchesV1");

    private static async Task<T> OwnerAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (SalesDraftServiceException exception)
        {
            throw new ReportingException(exception.Status, exception.Code);
        }
    }

    private static string Day(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
