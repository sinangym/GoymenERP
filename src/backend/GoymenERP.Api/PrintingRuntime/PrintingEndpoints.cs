using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Domain;

namespace GoymenERP.Api.PrintingRuntime;

/// <summary>
/// AG-112 routes: the print queue and history (read), retry, reprint with a reason, and the physical outcome of a sent job.
/// The service fences company and the print module's own permission names afresh; these routes bind only the wire. Not
/// mapped yet: the composition root calls <see cref="MapPrintingEndpoints"/> in the train together with the permission
/// catalogue and the OpenAPI pin (the hand-off names both).
/// </summary>
public static class PrintingEndpoints
{
    public const string JobsPath = "/api/v1/printing/jobs";
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int MaximumIdempotencyKeyLength = 128;
    private static readonly JsonSerializerOptions ContractJson = new(JsonSerializerDefaults.Web);

    public static IEndpointRouteBuilder MapPrintingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapGet(JobsPath, async (string? status, string? cursor, IPrintJobServiceV1 service, HttpContext http,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            PrintJobStatus? wanted = null;
            if (status is not null)
            {
                if (!Enum.TryParse<PrintJobStatus>(status, ignoreCase: false, out var parsed) || !Enum.IsDefined(parsed)
                    || int.TryParse(status, out _))
                    return Results.Problem(statusCode: 400);
                wanted = parsed;
            }

            return Read(await service.ListAsync(wanted, cursor, token));
        }).WithName("ListPrintJobsV1").WithTags("Printing").RequireAuthorization().RequireCompanyContext()
            .Produces<PrintJobPageV1>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();

        endpoints.MapGet(JobsPath + "/{jobId:guid}", async (Guid jobId, IPrintJobServiceV1 service, HttpContext http,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            return Read(await service.DetailAsync(jobId, token));
        }).WithName("GetPrintJobV1").WithTags("Printing").RequireAuthorization().RequireCompanyContext()
            .Produces<PrintJobDetailV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        CommandProblems(endpoints.MapPost(JobsPath + "/{jobId:guid}/retry", async (Guid jobId, IPrintJobServiceV1 service,
            ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<VersionBodyV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var result = await service.RetryAsync(Metadata(key, correlation), new(jobId, body.ExpectedVersion), token);
            return Command(http, result);
        }).WithName("RetryPrintJobV1").Accepts<VersionBodyV1>("application/json"));

        CommandProblems(endpoints.MapPost(JobsPath + "/{jobId:guid}/reprint", async (Guid jobId, IPrintJobServiceV1 service,
            ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<ReprintBodyV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var result = await service.ReprintAsync(Metadata(key, correlation), new(jobId, body.ExpectedVersion, body.Reason), token);
            return Command(http, result);
        }).WithName("ReprintPrintJobV1").Accepts<ReprintBodyV1>("application/json"));

        CommandProblems(endpoints.MapPost(JobsPath + "/{jobId:guid}/physical-outcome", async (Guid jobId,
            IPrintJobServiceV1 service, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<PhysicalOutcomeBodyV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var result = await service.RecordPhysicalOutcomeAsync(Metadata(key, correlation),
                new(jobId, body.ExpectedVersion, body.Printed), token);
            return Command(http, result);
        }).WithName("RecordPrintJobPhysicalOutcomeV1").Accepts<PhysicalOutcomeBodyV1>("application/json"));
        // Sinan R8 (5) "Belgeyi bas": reasoned, separately authorized first print of an original verified afterwards.
        CommandProblems(endpoints.MapPost("/api/v1/printing/documents/{documentId:guid}/print-first", async (Guid documentId,
            IPrintJobServiceV1 service, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
            if (await ReadBodyAsync<FirstPrintBodyV1>(http, token) is not { } body)
                return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
            var result = await service.PrintDocumentFirstAsync(Metadata(key, correlation),
                new(body.SourceKind, body.SourceId, documentId, body.DocumentVersion, body.Reason), token);
            return Command(http, result);
        }).WithName("PrintDocumentFirstV1").Accepts<FirstPrintBodyV1>("application/json"));
        return endpoints;
    }

    private static RouteHandlerBuilder CommandProblems(RouteHandlerBuilder builder) => builder.WithTags("Printing")
        .RequireAuthorization().RequireCompanyContext()
        .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
        .Produces<PrintCommandResultV1>()
        .Produces<PrintCommandResultV1>(StatusCodes.Status422UnprocessableEntity)
        .Produces<PrintCommandResultV1>(StatusCodes.Status409Conflict)
        .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().ProducesErpUnsupportedMediaType()
        .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable();

    private static PrintCommandMetadataV1 Metadata(string key, ICorrelationContext correlation) =>
        new(key, correlation.CorrelationId, correlation.CausationId);

    private static IResult Read<T>(PrintReadResultV1<T> result)
        where T : class => result.Outcome switch
    {
        PrintReadOutcomeV1.Found when result.Resource is not null => Results.Json(result.Resource, ContractJson),
        PrintReadOutcomeV1.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
        PrintReadOutcomeV1.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound),
        _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
    };

    private static IResult Command(HttpContext http, PrintCommandResultV1 result)
    {
        if (result.IsReplay)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
        }

        return result.Outcome switch
        {
            PrintCommandOutcomeV1.Succeeded => Results.Json(result, ContractJson),
            PrintCommandOutcomeV1.ValidationFailed => Results.Json(result, ContractJson, statusCode: StatusCodes.Status422UnprocessableEntity),
            PrintCommandOutcomeV1.VersionConflict or PrintCommandOutcomeV1.IdempotencyConflict =>
                Results.Json(result, ContractJson, statusCode: StatusCodes.Status409Conflict),
            PrintCommandOutcomeV1.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
            PrintCommandOutcomeV1.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound),
            _ => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
        };
    }

    private static bool TryReadIdempotencyKey(IHeaderDictionary headers, out string idempotencyKey)
    {
        idempotencyKey = string.Empty;
        if (!headers.TryGetValue(IdempotencyHeaderName, out var values) || values.Count != 1 || values[0] is not { } value
            || string.IsNullOrWhiteSpace(value) || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || value.Length > MaximumIdempotencyKeyLength || value.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        idempotencyKey = value;
        return true;
    }

    private static async Task<T?> ReadBodyAsync<T>(HttpContext http, CancellationToken cancellationToken)
        where T : class
    {
        if (!http.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(http.Request.Body, ContractJson, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static void SetPrivateNoStore(HttpContext http) => http.Response.Headers.CacheControl = "private, no-store";
}

/// <summary>Retry body: the job's current version.</summary>
public sealed record VersionBodyV1(string ExpectedVersion);

/// <summary>Reprint body: the job's current version and why it is printed again.</summary>
public sealed record ReprintBodyV1(string ExpectedVersion, string Reason);

/// <summary>Physical outcome body: printed (true) or not printed (false), seen at the printer.</summary>
public sealed record PhysicalOutcomeBodyV1(string ExpectedVersion, bool Printed);

/// <summary>"Belgeyi bas" body: the record the original belongs to, the vault version and why it is printed now.</summary>
public sealed record FirstPrintBodyV1(string SourceKind, Guid SourceId, string DocumentVersion, string Reason);
