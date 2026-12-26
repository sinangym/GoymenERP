using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-039 (KLN-D152): the purchase requests and the purchase orders as files. Neither list shows an amount; whether an order still
/// waits for a price is itself price knowledge, so that column is there only for who may read purchase prices.
/// </summary>
internal static class PurchasingListExportEndpoints
{
    private const int PageSize = 100;
    private const string SupplierFilter = "supplierPartyId";

    private static readonly IReadOnlyList<ListExportColumn<PurchaseRequestSummaryView>> RequestColumns =
    [
        new("requestId", "Talep", ReportingColumnKindV1.Identifier, item => item.Id.ToString("D")),
        new("status", "Durum", ReportingColumnKindV1.Text, item => item.Status switch
        {
            "Draft" => "Taslak", "Submitted" => "Gönderildi", "Approved" => "Onaylandı", "Rejected" => "Reddedildi", "Withdrawn" => "Geri çekildi", _ => item.Status,
        }),
        new("effectiveOn", "İş tarihi", ReportingColumnKindV1.Date, item => Day(item.EffectiveOn)),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        new("source", "Kaynak", ReportingColumnKindV1.Text, item => string.Join(", ", item.SourceKinds.Select(Source))),
        new("updatedAt", "Güncellendi", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.UpdatedAtUtc)),
    ];

    private static readonly IReadOnlyList<ListExportColumn<PurchaseOrderReadSummaryViewV1>> OrderColumns =
    [
        new("orderId", "Sipariş (teknik referans)", ReportingColumnKindV1.Identifier, item => item.Id.ToString("D")),
        new("documentNumber", "Sipariş", ReportingColumnKindV1.Identifier, item => item.DocumentNumber),
        new("status", "Durum", ReportingColumnKindV1.Text, item => item.Status switch
        {
            "Draft" => "Taslak", "Approved" => "Onaylandı", "Cancelled" => "Kalanı iptal edildi", _ => item.Status,
        }),
        new("pricePending", "Fiyat bekliyor", ReportingColumnKindV1.Flag,
            item => item.PricePending switch { true => "true", false => "false", null => null }, ErpPermissions.PurchasingOrdersPriceRead),
        new("supplierCode", "Tedarikçi kodu", ReportingColumnKindV1.Identifier, item => item.SupplierDisplay.Code),
        new("supplierName", "Tedarikçi", ReportingColumnKindV1.Text, item => item.SupplierDisplay.LegalName),
        new("effectiveOn", "İş tarihi", ReportingColumnKindV1.Date, item => Day(item.EffectiveOn)),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => Number(item.LineCount)),
        // As on the screen: the server's own kilogram totals, never added up; two weight units stay two texts in one cell.
        new("kilograms", "Sipariş kg", ReportingColumnKindV1.Number, item =>
            string.Join(" · ", (item.QuantityTotals ?? []).Where(total => total.UnitKind == "Kilogram").Select(total => total.Ordered))),
        new("receipt", "Kabul", ReportingColumnKindV1.Text, item => item.ReceiptState switch
        {
            PurchaseOrderReceiptStatesV1.None => "Kabul yok", PurchaseOrderReceiptStatesV1.Partial => "Kısmi kabul",
            PurchaseOrderReceiptStatesV1.Complete => "Tamamlandı", PurchaseOrderReceiptStatesV1.ClosedShort => "Eksik kapandı", var state => state,
        }),
        new("updatedAt", "Güncellendi", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.UpdatedAtUtc)),
    ];

    public static void MapPurchaseRequestListExport(this RouteGroupBuilder requests) => requests.MapPost("/export", (HttpContext http,
            [FromServices] IPurchasingService service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["status"], (format, filters) => new ListExportRequest<PurchaseRequestSummaryView>(
            "satin-alma-talepleri", "Satın Alma Talepleri", format, ErpPermissions.PurchasingOrdersRead, filters, RequestColumns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
            {
                var page = await service.GetRequestListAsync(new PurchaseRequestListQuery(PageSize, cursor, filters.GetValueOrDefault("status")), token);
                return (page.Items, page.NextCursor);
            }))), cancellationToken))
        .RequireAuthorization(ErpPermissions.PurchasingOrdersRead)
        .WithListExportContract("ExportPurchaseRequestsV1");

    public static void MapPurchaseOrderListExport(this RouteGroupBuilder orders) => orders.MapPost("/export", (HttpContext http,
            [FromServices] IPurchasingOrderReadServiceV1 service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["status", SupplierFilter], (format, filters) =>
        {
            Guid? supplier = null;
            if (filters.TryGetValue(SupplierFilter, out var text))
            {
                supplier = Guid.TryParseExact(text, "D", out var id) && id != Guid.Empty ? id
                    : throw new ReportingException(StatusCodes.Status400BadRequest, ReportingProblemCodesV1.ParameterInvalid);
            }

            return new ListExportRequest<PurchaseOrderReadSummaryViewV1>("satin-alma-siparisleri", "Satın Alma Siparişleri", format,
                ErpPermissions.PurchasingOrdersRead, filters, OrderColumns,
                async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, cursor => OwnerAsync(async () =>
                {
                    var page = await service.GetOrderListAsync(new PurchaseOrderListQuery(PageSize, cursor, filters.GetValueOrDefault("status"), supplier), token);
                    return (page.Items, page.NextCursor);
                })));
        }, cancellationToken))
        .RequireAuthorization(ErpPermissions.PurchasingOrdersRead)
        .WithListExportContract("ExportPurchaseOrdersV1");

    private static async Task<T> OwnerAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return await read();
        }
        catch (PurchasingServiceException exception)
        {
            throw new ReportingException(exception.Status, exception.Code);
        }
    }

    private static string Source(string kind) => kind switch
    {
        "Manual" => "Manuel", "Stock" => "Stok", "Sales" => "Satış", "Production" => "Üretim",
        _ => kind,
    };

    private static string Day(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
