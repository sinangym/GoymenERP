using System.Globalization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure.Lists;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-039 (KLN-D152): what every <c>POST …/export?format=xlsx&amp;…</c> of a list shares. A list states its filters, its columns and its
/// owner's authorized read; the file, its record and its audit event come from <see cref="IListExportService"/>.
/// </summary>
internal static class ListExportEndpoints
{
    /// <summary>
    /// The query is the list's own filters, each once, and <c>format</c>. An unknown name (a page size, a cursor, a company) is refused:
    /// it would be recorded as a filter that did not narrow anything.
    /// </summary>
    public static bool TryReadFilters(HttpContext http, IReadOnlyCollection<string> accepted, out IReadOnlyDictionary<string, string> filters)
    {
        var asked = http.Request.Query;
        var valid = asked["format"].Count == 1 && asked.All(item => item.Value.Count == 1 && (item.Key == "format" || accepted.Contains(item.Key)));
        filters = valid
            ? asked.Where(item => item.Key != "format").ToDictionary(item => item.Key, item => item.Value.ToString())
            : new Dictionary<string, string>();
        return valid;
    }

    public static async Task<IResult> AnswerAsync<TRow>(HttpContext http, IListExportService export, ICorrelationContext correlation,
        IReadOnlyCollection<string> acceptedFilters, Func<string?, IReadOnlyDictionary<string, string>, ListExportRequest<TRow>> request,
        CancellationToken cancellationToken)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Pragma = "no-cache";
        try
        {
            if (!TryReadFilters(http, acceptedFilters, out var filters))
            {
                throw new ReportingException(StatusCodes.Status400BadRequest, ReportingProblemCodesV1.ParameterInvalid);
            }

            return ReportingEndpoints.File(http, await export.ExportAsync(request(http.Request.Query["format"], filters), cancellationToken));
        }
        catch (ReportingException refusal)
        {
            return ReportingEndpoints.Problem(refusal, correlation);
        }
    }

    /// <summary>The screen's own read, page after page, until the list ends or <paramref name="limit"/> rows are there.</summary>
    public static async Task<IReadOnlyList<TRow>> ReadPagesAsync<TRow>(int limit,
        Func<string?, Task<(IReadOnlyList<TRow> Items, string? NextCursor)>> read)
    {
        var rows = new List<TRow>();
        string? cursor = null;
        do
        {
            var page = await read(cursor);
            rows.AddRange(page.Items);
            cursor = page.NextCursor;
        }
        while (cursor is not null && rows.Count < limit);
        return rows;
    }

    /// <summary>An instant as its screen shows it: the business time zone's clock, not UTC. Without the zone it stays an exact UTC text.</summary>
    public static string? LocalTime(DateTimeOffset? value)
    {
        if (value is not { } instant) return null;
        return TimeZoneInfo.TryFindSystemTimeZoneById(AiReadToolSupportV1.BusinessTimeZoneId, out var zone)
            ? TimeZoneInfo.ConvertTime(instant, zone).ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)
            : instant.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture);
    }

    public static RouteHandlerBuilder WithListExportContract(this RouteHandlerBuilder builder, string operationId) => builder
        .RequireCompanyContext()
        .WithName(operationId)
        .Produces<Stream>(StatusCodes.Status200OK, "text/csv", "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet")
        .ProducesErpBadRequest(ReportingProblemCodesV1.FormatInvalid, ReportingProblemCodesV1.ParameterInvalid)
        .ProducesErpUnprocessableEntity(ListExportLimits.TooLargeCode)
        .ProducesErpServiceUnavailable(ReportingProblemCodesV1.SourceUnavailable, ReportingProblemCodesV1.PermissionUnregistered)
        .ProducesErpAuthenticatedProblems();
}
