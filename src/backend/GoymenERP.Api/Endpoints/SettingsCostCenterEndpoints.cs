using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-15 / FNS-D145 (YOL-D72): the company's two-level cost centers (department → line/plant) as persistent Settings records
/// that expense, purchasing and finance read (<see cref="ISettingsCostCenterReaderV1"/>). Every route runs in the
/// server-resolved company (X-Company-Id) under <see cref="SettingsCostCenterPermissionManifestV1.Manage"/> (company-wide,
/// not Critical, granted to no role here), re-authorized by the service. Responses are private, no-store.
/// <list type="bullet">
/// <item><c>GET /api/v1/settings/cost-centers</c> — every cost center (active and inactive): departments by code, each
/// followed by its lines.</item>
/// <item><c>POST /api/v1/settings/cost-centers</c> (204) — a new active department or line; a code already in use is 409, a
/// line under an unknown/inactive department is 409.</item>
/// <item><c>POST /api/v1/settings/cost-centers/{costCenterId}/versions</c> (204) — rename, deactivate or reactivate; nothing
/// is deleted.</item>
/// </list>
/// Commands: one Idempotency-Key (stored terminal answers replay with <c>Idempotency-Replayed</c>), the expected version for a
/// new version, a mandatory reason (≤ 4000).
/// </summary>
public static class SettingsCostCenterEndpoints
{
    public const string CostCentersPath = "/api/v1/settings/cost-centers";
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int MaximumIdempotencyKeyLength = 128;
    private const string Permission = SettingsCostCenterPermissionManifestV1.Manage;

    internal static readonly string[] CommandBadRequestCodes =
    [
        SettingsCostCenterProblemCodesV1.RequestInvalid,
        SettingsCostCenterProblemCodesV1.CommandMetadataInvalid,
        SettingsCostCenterProblemCodesV1.ReasonRequired,
        SettingsCostCenterProblemCodesV1.ReasonTooLong,
    ];

    public static IEndpointRouteBuilder MapSettingsCostCenterEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(CostCentersPath)
            .RequireAuthorization()
            .WithTags("Settings");

        group.MapGet("", async (
                HttpContext httpContext,
                ISettingsCostCenterAdministrationV1 service,
                CancellationToken cancellationToken) =>
            await ReadAsync(httpContext, () => service.GetAsync(cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("GetSettingsCostCentersV1")
            .Produces<SettingsCostCenterListViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(SettingsCostCenterProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(SettingsCostCenterProblemCodesV1.ProviderUnavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("", async (
                CreateSettingsCostCenterRequestV1 request,
                ISettingsCostCenterAdministrationV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlationContext,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await CommandAsync(httpContext, currentUser, companyContext, correlationContext,
                metadata => service.CreateAsync(request, metadata, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("CreateSettingsCostCenterV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status409Conflict)
            .Accepts<CreateSettingsCostCenterRequestV1>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CommandBadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(
                SettingsCostCenterProblemCodesV1.IdempotencyConflict,
                SettingsCostCenterProblemCodesV1.CodeConflict,
                SettingsCostCenterProblemCodesV1.ParentInvalid,
                SettingsCostCenterProblemCodesV1.ParentInactive)
            .ProducesErpServiceUnavailable(SettingsCostCenterProblemCodesV1.ProviderUnavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{costCenterId:guid}/versions", async (
                Guid costCenterId,
                RecordSettingsCostCenterRequestV1 request,
                ISettingsCostCenterAdministrationV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlationContext,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await CommandAsync(httpContext, currentUser, companyContext, correlationContext,
                metadata => service.RecordAsync(costCenterId, request, metadata, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("RecordSettingsCostCenterVersionV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .Accepts<RecordSettingsCostCenterRequestV1>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CommandBadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(SettingsCostCenterProblemCodesV1.EntryNotFound)
            .ProducesErpConflict(
                SettingsCostCenterProblemCodesV1.IdempotencyConflict,
                SettingsCostCenterProblemCodesV1.VersionConflict,
                SettingsCostCenterProblemCodesV1.HasActiveLines,
                SettingsCostCenterProblemCodesV1.ParentInactive)
            .ProducesErpServiceUnavailable(SettingsCostCenterProblemCodesV1.ProviderUnavailable)
            .ProducesErpAuthenticatedProblems();

        return endpoints;
    }

    private static async Task<IResult> ReadAsync<T>(HttpContext httpContext, Func<Task<T>> read)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        if (httpContext.Request.Query.Count != 0)
        {
            return Problem(StatusCodes.Status400BadRequest, SettingsCostCenterProblemCodesV1.RequestInvalid,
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
        catch (SettingsPrerequisiteException exception)
        {
            return FromPrerequisite(exception);
        }
    }

    private static async Task<IResult> CommandAsync(
        HttpContext httpContext,
        ICurrentUser currentUser,
        ICompanyContext companyContext,
        ICorrelationContext correlationContext,
        Func<SettingsCommandMetadataV1, Task<SettingsCostCenterCommandResultV1>> execute)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        if (httpContext.Request.Query.Count != 0)
        {
            return Problem(StatusCodes.Status400BadRequest, SettingsCostCenterProblemCodesV1.RequestInvalid,
                "İstek geçersiz.", "Sorgu parametresi kabul edilmez; şirket sunucu tarafından belirlenir.");
        }

        if (!TryReadMetadata(httpContext, currentUser, companyContext, correlationContext, out var metadata))
        {
            return Problem(StatusCodes.Status400BadRequest, SettingsCostCenterProblemCodesV1.CommandMetadataInvalid,
                "Komut bilgisi eksik.", "İşlem için tek ve geçerli bir Idempotency-Key ve correlation bilgisi gerekir.");
        }

        SettingsCostCenterCommandResultV1 result;
        try
        {
            result = await execute(metadata);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        catch (SettingsPrerequisiteException exception)
        {
            return FromPrerequisite(exception);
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
            _ => throw new InvalidOperationException("Masraf merkezi komut sonucu HTTP durumuyla eşleşmiyor."),
        };
    }

    private static IResult FromPrerequisite(SettingsPrerequisiteException exception) => exception.Code switch
    {
        SettingsCostCenterProblemCodesV1.AccessDenied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
        SettingsCostCenterProblemCodesV1.RequestInvalid => Problem(StatusCodes.Status400BadRequest,
            SettingsCostCenterProblemCodesV1.RequestInvalid, "İstek geçersiz.", "İstek alanları geçersiz."),
        _ => Problem(StatusCodes.Status503ServiceUnavailable, SettingsCostCenterProblemCodesV1.ProviderUnavailable,
            "Ayarlar kullanılamıyor.",
            "Masraf merkezleri şu anda okunamıyor veya yazılamıyor; daha sonra yeniden deneyin."),
    };

    private static IResult Problem(int status, string code, string title, string detail) =>
        Results.Problem(title: title, detail: detail, statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static bool TryReadMetadata(
        HttpContext httpContext,
        ICurrentUser currentUser,
        ICompanyContext companyContext,
        ICorrelationContext correlationContext,
        out SettingsCommandMetadataV1 metadata)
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

        metadata = new SettingsCommandMetadataV1(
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
