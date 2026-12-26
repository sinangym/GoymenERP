using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-15 / FNS-D146, FNS-D153 (YOL-D72): the company's fixed asset cards. Every route runs in the server-resolved company
/// (X-Company-Id) under <see cref="OrganizationFixedAssetPermissionManifestV1.Manage"/> (company-wide, not Critical, granted to
/// no role here), re-authorized by the service. Responses are private, no-store.
/// <list type="bullet">
/// <item><c>GET /api/v1/organization/fixed-assets</c> — every card by number with its latest version.</item>
/// <item><c>GET /api/v1/organization/fixed-assets/choices</c> — the active locations and fixed asset classes a card may point at.</item>
/// <item><c>POST /api/v1/organization/fixed-assets</c> (204) — open a card; the number is given by the system.</item>
/// <item><c>POST /api/v1/organization/fixed-assets/{fixedAssetId}/versions</c> (204) — a new version (name, location, class,
/// custodian, serial, Mikro code, status); nothing is deleted.</item>
/// </list>
/// Commands: one Idempotency-Key (stored terminal answers replay with <c>Idempotency-Replayed</c>), the expected version for
/// a new version, a mandatory reason.
/// </summary>
public static class OrganizationFixedAssetEndpoints
{
    public const string FixedAssetsPath = "/api/v1/organization/fixed-assets";
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int MaximumIdempotencyKeyLength = 128;
    private const string Permission = OrganizationFixedAssetPermissionManifestV1.Manage;

    internal static readonly string[] CommandBadRequestCodes =
    [
        OrganizationFixedAssetProblemCodesV1.RequestInvalid,
        OrganizationFixedAssetProblemCodesV1.CommandMetadataInvalid,
        OrganizationFixedAssetProblemCodesV1.ReasonRequired,
            ];

    public static IEndpointRouteBuilder MapOrganizationFixedAssetEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(FixedAssetsPath)
            .RequireAuthorization()
            .WithTags("Organization");

        group.MapGet("", async (
                HttpContext httpContext,
                IOrganizationFixedAssetServiceV1 service,
                CancellationToken cancellationToken) =>
            await ReadAsync(httpContext, () => service.ListAsync(cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("GetOrganizationFixedAssetsV1")
            .Produces<OrganizationFixedAssetListViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OrganizationFixedAssetProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(OrganizationFixedAssetProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/choices", async (
                HttpContext httpContext,
                IOrganizationFixedAssetServiceV1 service,
                CancellationToken cancellationToken) =>
            await ReadAsync(httpContext, () => service.GetChoicesAsync(cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("GetOrganizationFixedAssetChoicesV1")
            .Produces<OrganizationFixedAssetChoicesViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OrganizationFixedAssetProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(OrganizationFixedAssetProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("", async (
                CreateOrganizationFixedAssetRequestV1 request,
                IOrganizationFixedAssetServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlationContext,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await CommandAsync(httpContext, currentUser, companyContext, correlationContext,
                metadata => service.CreateAsync(request, metadata, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("CreateOrganizationFixedAssetV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status409Conflict)
            .Accepts<CreateOrganizationFixedAssetRequestV1>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CommandBadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(
                OrganizationFixedAssetProblemCodesV1.IdempotencyConflict,
                OrganizationFixedAssetProblemCodesV1.LocationInvalid,
                OrganizationFixedAssetProblemCodesV1.ClassInvalid,
                OrganizationFixedAssetProblemCodesV1.MoneyProfileUnavailable,
                OrganizationFixedAssetProblemCodesV1.NumberExhausted)
            .ProducesErpServiceUnavailable(OrganizationFixedAssetProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{fixedAssetId:guid}/versions", async (
                Guid fixedAssetId,
                RecordOrganizationFixedAssetRequestV1 request,
                IOrganizationFixedAssetServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlationContext,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await CommandAsync(httpContext, currentUser, companyContext, correlationContext,
                metadata => service.RecordAsync(fixedAssetId, request, metadata, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("RecordOrganizationFixedAssetVersionV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .Accepts<RecordOrganizationFixedAssetRequestV1>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CommandBadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(OrganizationFixedAssetProblemCodesV1.NotFound)
            .ProducesErpConflict(
                OrganizationFixedAssetProblemCodesV1.IdempotencyConflict,
                OrganizationFixedAssetProblemCodesV1.VersionConflict,
                OrganizationFixedAssetProblemCodesV1.LocationInvalid,
                OrganizationFixedAssetProblemCodesV1.ClassInvalid,
                OrganizationFixedAssetProblemCodesV1.MoneyProfileUnavailable)
            .ProducesErpServiceUnavailable(OrganizationFixedAssetProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        return endpoints;
    }

    private static async Task<IResult> ReadAsync<T>(HttpContext httpContext, Func<Task<T>> read)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        if (httpContext.Request.Query.Count != 0)
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid,
                "İstek geçersiz.", "Şirket yalnız X-Company-Id başlığından belirlenir; sorgu parametresi kabul edilmez.");
        }

        try
        {
            return Results.Ok(await read());
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        catch (OrganizationFixedAssetUnavailableException)
        {
            return Unavailable();
        }
    }

    private static async Task<IResult> CommandAsync(
        HttpContext httpContext,
        ICurrentUser currentUser,
        ICompanyContext companyContext,
        ICorrelationContext correlationContext,
        Func<OrganizationFixedAssetCommandMetadataV1, Task<OrganizationFixedAssetCommandResultV1>> execute)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        if (httpContext.Request.Query.Count != 0)
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationFixedAssetProblemCodesV1.RequestInvalid,
                "İstek geçersiz.", "Sorgu parametresi kabul edilmez; şirket sunucu tarafından belirlenir.");
        }

        if (!TryReadMetadata(httpContext, currentUser, companyContext, correlationContext, out var metadata))
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationFixedAssetProblemCodesV1.CommandMetadataInvalid,
                "Komut bilgisi eksik.", "İşlem için tek ve geçerli bir Idempotency-Key ve correlation bilgisi gerekir.");
        }

        OrganizationFixedAssetCommandResultV1 result;
        try
        {
            result = await execute(metadata);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        catch (OrganizationFixedAssetUnavailableException)
        {
            return Unavailable();
        }

        if (result.IsReplay)
        {
            httpContext.Response.Headers["Idempotency-Replayed"] = "true";
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
        }

        var answer = result.Answer;
        return answer.StatusCode switch
        {
            StatusCodes.Status204NoContent => Results.NoContent(),
            _ when answer.Code is { } code => Problem(answer.StatusCode, code, answer.Title, answer.Detail),
            _ => throw new InvalidOperationException("Demirbaş komut sonucu HTTP durumuyla eşleşmiyor."),
        };
    }

    private static IResult Unavailable() => Problem(StatusCodes.Status503ServiceUnavailable,
        OrganizationFixedAssetProblemCodesV1.Unavailable, "Demirbaş kayıtları kullanılamıyor.",
        "Demirbaş kayıtları şu anda okunamıyor veya yazılamıyor; daha sonra yeniden deneyin.");

    private static IResult Problem(int status, string code, string title, string detail) =>
        Results.Problem(title: title, detail: detail, statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static bool TryReadMetadata(
        HttpContext httpContext,
        ICurrentUser currentUser,
        ICompanyContext companyContext,
        ICorrelationContext correlationContext,
        out OrganizationFixedAssetCommandMetadataV1 metadata)
    {
        metadata = null!;
        if (!httpContext.Request.Headers.TryGetValue(IdempotencyHeaderName, out var values)
            || values.Count != 1
            || values[0] is not { } raw
            || raw.Trim() is not { Length: > 0 and <= MaximumIdempotencyKeyLength } key
            || key.Contains(',', StringComparison.Ordinal)
            || !correlationContext.IsResolved
            || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !companyContext.IsResolved)
        {
            return false;
        }

        metadata = new OrganizationFixedAssetCommandMetadataV1(
            companyContext.CompanyId,
            currentUser.UserId,
            correlationContext.CorrelationId,
            correlationContext.CausationId,
            correlationContext.SourceChannel,
            correlationContext.ClientIpAddress,
            correlationContext.UserAgent,
            key);
        return true;
    }
}
