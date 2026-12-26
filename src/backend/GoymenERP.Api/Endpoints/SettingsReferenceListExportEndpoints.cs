using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>AG-039 (KLN-D152): one company reference list as a file, under that list's own read right.</summary>
internal static class SettingsReferenceListExportEndpoints
{
    private static readonly IReadOnlyList<ListExportColumn<SettingsReferenceListEntryViewV1>> Columns =
    [
        new("code", "Kod", ReportingColumnKindV1.Identifier, item => item.Code),
        new("name", "Ad", ReportingColumnKindV1.Text, item => item.Name),
        new("state", "Durum", ReportingColumnKindV1.Text, item => item.Active ? "Aktif" : "Pasif"),
        new("version", "Sürüm", ReportingColumnKindV1.Number, item => item.Version),
        new("recordedBy", "Kaydeden", ReportingColumnKindV1.Identifier, item => item.RecordedBy),
        new("recordedAt", "Kayıt zamanı", ReportingColumnKindV1.Instant, item => ListExportEndpoints.LocalTime(item.RecordedAtUtc)),
    ];

    public static void MapReferenceListExport(this RouteGroupBuilder lists, SettingsReferenceListKindV1 kind, string slug, string permission, string nameStem) =>
        lists.MapPost($"/{slug}/export", (HttpContext http, [FromServices] ISettingsReferenceListAdministrationV1 service,
                [FromServices] IListExportService export, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            ListExportEndpoints.AnswerAsync(http, export, correlation, [], (format, filters) => new ListExportRequest<SettingsReferenceListEntryViewV1>(
                $"ayar-{slug}", Title(kind), format, permission, filters, Columns, async (_, token) =>
                {
                    try
                    {
                        return (await service.GetAsync(kind, token)).Entries;
                    }
                    catch (UnauthorizedAccessException)
                    {
                        throw new ReportingException(StatusCodes.Status403Forbidden, "forbidden");
                    }
                    catch (SettingsPrerequisiteException exception)
                    {
                        throw exception.Code == SettingsReferenceListProblemCodesV1.AccessDenied
                            ? new ReportingException(StatusCodes.Status403Forbidden, "forbidden")
                            : new ReportingException(StatusCodes.Status503ServiceUnavailable, ReportingProblemCodesV1.SourceUnavailable);
                    }
                }), cancellationToken))
            .RequireAuthorization(permission)
            .WithListExportContract($"ExportSettings{nameStem}ListV1");

    private static string Title(SettingsReferenceListKindV1 kind) => kind switch
    {
        SettingsReferenceListKindV1.ExpenseType => "Masraf tipleri", SettingsReferenceListKindV1.ServiceType => "Hizmet tipleri",
        SettingsReferenceListKindV1.PaintColor => "Boya renkleri", SettingsReferenceListKindV1.ScrapKind => "Hurda türleri",
        _ => "Şirket listesi",
    };
}
