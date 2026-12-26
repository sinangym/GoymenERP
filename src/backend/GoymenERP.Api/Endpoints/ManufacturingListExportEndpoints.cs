using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-039 (KLN-D152): the production orders, the plans and the monthly scrap prices as files. The order and the plan list have no price.
/// The scrap price list is itself the price: who may not read scrap prices gets neither the list nor its file.
/// </summary>
internal static class ManufacturingListExportEndpoints
{
    private const int PageSize = 100;

    private static readonly IReadOnlyList<ListExportColumn<OrderSummaryViewV1>> OrderColumns =
    [
        new("orderId", "Emir (teknik referans)", ReportingColumnKindV1.Identifier, item => item.OrderId.ToString("D")),
        new("createdAt", "Oluşturma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
        new("status", "Durum", ReportingColumnKindV1.Text, item => item.Status switch { "Open" => "Açık", "Closed" => "Kapalı", "Cancelled" => "İptal", _ => item.Status }),
        new("closedAt", "Kapanış", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.ClosedAtUtc)),
        new("process", "Süreç", ReportingColumnKindV1.Text, item => Process(item.Process)),
        new("rollCount", "Ana rulo", ReportingColumnKindV1.Number, item => Number(item.PlannedRollCount)),
        new("plannedInputKg", "Planlanan girdi (kg)", ReportingColumnKindV1.Number, item => item.PlannedInputKg),
        new("targetBasis", "Hedef türü", ReportingColumnKindV1.Text, item => TargetBasis(item.Target)),
        new("targetKg", "Hedef (kg)", ReportingColumnKindV1.Number, item => item.Target?.Kg),
    ];

    private static readonly IReadOnlyList<ListExportColumn<PlanSummaryViewV1>> PlanColumns =
    [
        new("planId", "Plan (teknik referans)", ReportingColumnKindV1.Identifier, item => item.PlanId.ToString("D")),
        new("createdAt", "Oluşturma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
        new("status", "Durum", ReportingColumnKindV1.Text, item => item.Status switch { "Draft" => "Taslak", "Approved" => "Onaylı", "Cancelled" => "İptal", _ => item.Status }),
        new("approvedAt", "Onay", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.ApprovedAtUtc)),
        new("process", "Süreç", ReportingColumnKindV1.Text, item => Process(item.Process)),
        new("rollCount", "Ana rulo", ReportingColumnKindV1.Number, item => Number(item.PlannedRollCount)),
        new("plannedInputKg", "Planlanan girdi (kg)", ReportingColumnKindV1.Number, item => item.PlannedInputKg),
        new("targetBasis", "Hedef türü", ReportingColumnKindV1.Text, item => TargetBasis(item.Target)),
        new("targetKg", "Hedef (kg)", ReportingColumnKindV1.Number, item => item.Target?.Kg),
    ];

    private static readonly IReadOnlyList<ListExportColumn<MonthlyScrapPriceViewV1>> ScrapPriceColumns =
    [
        new("year", "Yıl", ReportingColumnKindV1.Number, item => Number(item.Year)),
        new("month", "Ay", ReportingColumnKindV1.Number, item => Number(item.Month)),
        new("tlPerKg", "Hurda fiyatı (TL/kg)", ReportingColumnKindV1.Number, item => item.TlPerKg, ErpPermissions.ManufacturingScrapPricesRead),
        new("version", "Sürüm", ReportingColumnKindV1.Number, item => Number(item.Version)),
        new("reason", "Düzeltme gerekçesi", ReportingColumnKindV1.Text, item => item.Reason),
        new("recordedAt", "Giriş zamanı", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.RecordedAtUtc)),
        new("recordedBy", "Giren (teknik kimlik)", ReportingColumnKindV1.Identifier, item => item.RecordedBy),
    ];

    public static void MapManufacturingListExports(this RouteGroupBuilder manufacturing)
    {
        manufacturing.MapPost("/orders/export", (HttpContext http, ManufacturingCommandService service, [FromServices] IListExportService export,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            ListExportEndpoints.AnswerAsync(http, export, correlation, ["status"], (format, filters) => new ListExportRequest<OrderSummaryViewV1>(
                "uretim-emirleri", "Üretim Emirleri", format, ErpPermissions.ManufacturingOrdersRead, filters, OrderColumns,
                async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, async cursor =>
                {
                    var page = Answered(await service.ListOrdersAsync(PageSize, cursor, filters.GetValueOrDefault("status"), token));
                    return (page.Orders, page.NextCursor);
                })), cancellationToken))
            .RequireAuthorization(ErpPermissions.ManufacturingOrdersRead)
            .WithListExportContract("ExportManufacturingOrdersV1");

        manufacturing.MapPost("/plans/export", (HttpContext http, ManufacturingCommandService service, [FromServices] IListExportService export,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            ListExportEndpoints.AnswerAsync(http, export, correlation, ["status"], (format, filters) => new ListExportRequest<PlanSummaryViewV1>(
                "uretim-planlari", "Üretim Planları", format, ErpPermissions.ManufacturingPlansRead, filters, PlanColumns,
                async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, async cursor =>
                {
                    var page = Answered(await service.ListPlansAsync(PageSize, cursor, filters.GetValueOrDefault("status"), token));
                    return (page.Plans, page.NextCursor);
                })), cancellationToken))
            .RequireAuthorization(ErpPermissions.ManufacturingPlansRead)
            .WithListExportContract("ExportManufacturingPlansV1");

        manufacturing.MapPost("/scrap-prices/export", (HttpContext http, ManufacturingCommandService service, [FromServices] IListExportService export,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            ListExportEndpoints.AnswerAsync(http, export, correlation, ["year"], (format, filters) =>
            {
                // The screen always shows one year.
                if (!int.TryParse(filters.GetValueOrDefault("year"), NumberStyles.None, CultureInfo.InvariantCulture, out var year)) throw Invalid();
                return new ListExportRequest<MonthlyScrapPriceViewV1>("hurda-fiyatlari", "Hurda Fiyatları", format,
                    ErpPermissions.ManufacturingScrapPricesRead, filters, ScrapPriceColumns,
                    async (_, token) => Answered(await service.ListMonthlyScrapPricesAsync(year, token)).Items);
            }, cancellationToken))
            .RequireAuthorization(ErpPermissions.ManufacturingScrapPricesRead)
            .WithListExportContract("ExportManufacturingMonthlyScrapPricesV1");
    }

    private static T Answered<T>(ManufacturingApiResult<T> result) where T : class => result switch
    {
        { Status: ManufacturingApiStatus.Ok, Resource: { } resource } => resource,
        { Status: ManufacturingApiStatus.Invalid } => throw Invalid(),
        { Status: ManufacturingApiStatus.Denied } => throw new ReportingException(StatusCodes.Status403Forbidden, "forbidden"),
        _ => throw new ReportingException(StatusCodes.Status503ServiceUnavailable, ReportingProblemCodesV1.SourceUnavailable),
    };

    private static ReportingException Invalid() => new(StatusCodes.Status400BadRequest, ReportingProblemCodesV1.ParameterInvalid);

    private static string Process(string process) => process switch
    {
        "Paint" => "Boyama", "TubeProfile" => "Boru/Profil", "Slitting" => "Dilme", "ColdRolling" => "Soğuk haddeleme", "CutToLength" => "Boy kesme", _ => process,
    };

    private static string? TargetBasis(TargetViewV1? target) => target?.Basis switch
    {
        "InputMass" => "Girdi kütlesi", "GoodOutputMass" => "İyi ürün kütlesi", var basis => basis,
    };

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);
}
