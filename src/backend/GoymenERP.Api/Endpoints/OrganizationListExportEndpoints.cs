using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>AG-039 (KLN-D152): the work centre list as a file. The location is an id without a name in this read, so no location column is written.</summary>
internal static class OrganizationListExportEndpoints
{
    private const string LocationFilter = "locationId";

    private static readonly IReadOnlyList<ListExportColumn<WorkCenterSummary>> WorkCenterColumns =
    [
        new("code", "Kod", ReportingColumnKindV1.Text, item => item.Code),
        new("name", "Ad", ReportingColumnKindV1.Text, item => item.Name),
        new("kind", "Tür", ReportingColumnKindV1.Text, item => item.Kind switch
        {
            "Paint" => "Boyama", "TubeProfile" => "Boru/Profil", "Slitting" => "Dilme", "ColdRolling" => "Soğuk haddeleme", "CutToLength" => "Boy kesme", _ => item.Kind,
        }),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.IsActive ? "Aktif" : "Pasif"),
    ];

    public static void MapWorkCenterListExport(this RouteGroupBuilder organization) => organization.MapPost("/work-centers/export", (
            HttpContext http, IOrganizationService service, [FromServices] IListExportService export, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        ListExportEndpoints.AnswerAsync(http, export, correlation, [LocationFilter], (format, filters) =>
        {
            // The screen narrows the same read to one location; the read itself has no filter.
            Guid? location = null;
            if (filters.TryGetValue(LocationFilter, out var text))
            {
                location = Guid.TryParseExact(text, "D", out var id) ? id
                    : throw new ReportingException(StatusCodes.Status400BadRequest, ReportingProblemCodesV1.ParameterInvalid);
            }

            return new ListExportRequest<WorkCenterSummary>("is-merkezleri", "İş Merkezleri", format, ErpPermissions.OrganizationWorkCentersRead, filters,
                WorkCenterColumns, async (_, token) =>
                    [.. (await service.GetWorkCentersAsync(token)).Where(item => location is null || item.LocationId == location)]);
        }, cancellationToken))
        .RequireAuthorization(ErpPermissions.OrganizationWorkCentersRead)
        .WithListExportContract("ExportOrganizationWorkCentersV1");
}
