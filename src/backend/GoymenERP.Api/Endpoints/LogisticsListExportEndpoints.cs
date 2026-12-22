using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>AG-039 (KLN-D152): the loading instruction list as a file. The list names its customer by id only, and has no price.</summary>
internal static class LogisticsListExportEndpoints
{
    private const int PageSize = 100;

    private static readonly IReadOnlyList<ListExportColumn<LoadingInstructionSummaryView>> Columns =
    [
        new("instructionId", "Talimat", ReportingColumnKindV1.Identifier, item => item.Id.ToString("D")),
        new("status", "Durum", ReportingColumnKindV1.Text, item => item.Status switch
        {
            "Draft" => "Taslak", "Issued" => "Yayımlandı", "Cancelled" => "İptal edildi", _ => item.Status,
        }),
        new("unloadMark", "İndirme kaydı", ReportingColumnKindV1.Text, item => item.UnloadRecord == "Missing" ? "İndirme kaydı yok" : null),
        new("effectiveOn", "İş tarihi", ReportingColumnKindV1.Date, item => item.EffectiveOn.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
        new("customerPartyId", "Müşteri kimliği", ReportingColumnKindV1.Identifier, item => item.CustomerPartyId.ToString("D")),
        new("lineCount", "Satır", ReportingColumnKindV1.Number, item => item.LineCount.ToString(CultureInfo.InvariantCulture)),
        new("createdAt", "Oluşturulma", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.CreatedAtUtc)),
    ];

    public static void MapLoadingInstructionListExport(this RouteGroupBuilder instructions) => instructions.MapPost("/export", (
            HttpContext http, [FromServices] ILogisticsInstructionService service, [FromServices] IListExportService export,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, ["status"], (format, filters) => new ListExportRequest<LoadingInstructionSummaryView>(
            "yukleme-talimatlari", "Yükleme Talimatları", format, ErpPermissions.LogisticsLoadingInstructionsRead, filters, Columns,
            async (limit, token) => await ListExportEndpoints.ReadPagesAsync(limit, async cursor =>
            {
                try
                {
                    var page = await service.GetInstructionListAsync(new LoadingInstructionListQuery(PageSize, cursor, filters.GetValueOrDefault("status")), token);
                    return (page.Items, page.NextCursor);
                }
                catch (LogisticsInstructionServiceException exception)
                {
                    throw new ReportingException(exception.Status, exception.Code);
                }
            })), cancellationToken))
        .RequireAuthorization(ErpPermissions.LogisticsLoadingInstructionsRead)
        .WithListExportContract("ExportLoadingInstructionsV1");
}
