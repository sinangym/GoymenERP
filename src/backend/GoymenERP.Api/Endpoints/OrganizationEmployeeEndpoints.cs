using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Organization.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-15 / FNS-D142 (Sinan #1189 7874130749): the company's minimal employee list (code, name, optional ERP user link,
/// active) under <see cref="OrganizationEmployeePermissionManifestV1.Manage"/> (company-wide, not Critical, granted to no
/// role). <c>GET</c> lists by code; <c>POST</c> adds; <c>POST /{employeeId}/versions</c> records a new version. Nothing is
/// deleted. Commands take Idempotency-Key, the expected version for a new version and a reason.
/// </summary>
public static class OrganizationEmployeeEndpoints
{
    public const string EmployeesPath = "/api/v1/organization/employees";
    public const string UserChoicesPath = EmployeesPath + "/user-choices";
    private const string UserQueryName = "query";
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int MaximumIdempotencyKeyLength = 128;
    private const string Permission = OrganizationEmployeePermissionManifestV1.Manage;

    internal static readonly string[] CommandBadRequestCodes =
    [
        OrganizationEmployeeProblemCodesV1.RequestInvalid,
        OrganizationEmployeeProblemCodesV1.CommandMetadataInvalid,
        OrganizationEmployeeProblemCodesV1.ReasonRequired,
            ];

    public static IEndpointRouteBuilder MapOrganizationEmployeeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(EmployeesPath)
            .RequireAuthorization()
            .WithTags("Organization");

        group.MapGet("", async (
                HttpContext httpContext,
                IOrganizationEmployeeServiceV1 service,
                CancellationToken cancellationToken) =>
            await ReadAsync(httpContext, () => service.ListAsync(cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("GetOrganizationEmployeesV1")
            .Produces<OrganizationEmployeeListViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OrganizationEmployeeProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(OrganizationEmployeeProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/user-choices", async (
                string? query,
                HttpContext httpContext,
                IOrganizationEmployeeServiceV1 service,
                CancellationToken cancellationToken) =>
            await SearchUsersAsync(query, httpContext, service, cancellationToken))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("GetOrganizationEmployeeUserChoicesV1")
            .Produces<OrganizationEmployeeUserChoicesViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(OrganizationEmployeeProblemCodesV1.RequestInvalid)
            .ProducesErpServiceUnavailable(OrganizationEmployeeProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("", async (
                CreateOrganizationEmployeeRequestV1 request,
                IOrganizationEmployeeServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlationContext,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await CommandAsync(httpContext, currentUser, companyContext, correlationContext,
                metadata => service.CreateAsync(request, metadata, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("CreateOrganizationEmployeeV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status409Conflict)
            .Accepts<CreateOrganizationEmployeeRequestV1>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CommandBadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(
                OrganizationEmployeeProblemCodesV1.IdempotencyConflict,
                OrganizationEmployeeProblemCodesV1.CodeConflict,
                OrganizationEmployeeProblemCodesV1.UserInvalid,
                OrganizationEmployeeProblemCodesV1.UserAlreadyLinked)
            .ProducesErpServiceUnavailable(OrganizationEmployeeProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{employeeId:guid}/versions", async (
                Guid employeeId,
                RecordOrganizationEmployeeRequestV1 request,
                IOrganizationEmployeeServiceV1 service,
                ICurrentUser currentUser,
                ICompanyContext companyContext,
                ICorrelationContext correlationContext,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await CommandAsync(httpContext, currentUser, companyContext, correlationContext,
                metadata => service.RecordAsync(employeeId, request, metadata, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(Permission)
            .WithName("RecordOrganizationEmployeeVersionV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .Accepts<RecordOrganizationEmployeeRequestV1>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CommandBadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(OrganizationEmployeeProblemCodesV1.NotFound)
            .ProducesErpConflict(
                OrganizationEmployeeProblemCodesV1.IdempotencyConflict,
                OrganizationEmployeeProblemCodesV1.VersionConflict,
                OrganizationEmployeeProblemCodesV1.UserInvalid,
                OrganizationEmployeeProblemCodesV1.UserAlreadyLinked)
            .ProducesErpServiceUnavailable(OrganizationEmployeeProblemCodesV1.Unavailable)
            .ProducesErpAuthenticatedProblems();

        return endpoints;
    }

    private static async Task<IResult> ReadAsync<T>(HttpContext httpContext, Func<Task<T>> read)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        if (httpContext.Request.Query.Count != 0)
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid,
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
        catch (OrganizationEmployeeUnavailableException)
        {
            return Unavailable();
        }
    }

    /// <summary>The user picker accepts only one optional <c>query</c> (display-name fragment); the company is the header's.</summary>
    private static async Task<IResult> SearchUsersAsync(string? query, HttpContext httpContext,
        IOrganizationEmployeeServiceV1 service, CancellationToken cancellationToken)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        var parameters = httpContext.Request.Query;
        if (parameters.Keys.Any(key => !string.Equals(key, UserQueryName, StringComparison.Ordinal))
            || (parameters.TryGetValue(UserQueryName, out var values) && values.Count > 1))
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid,
                "İstek geçersiz.", "Yalnız tek bir 'query' parametresi kabul edilir; şirket X-Company-Id başlığından belirlenir.");
        }

        try
        {
            return Results.Ok(await service.SearchUsersAsync(query, cancellationToken));
        }
        catch (ArgumentOutOfRangeException exception) when (exception.ParamName == "query")
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid,
                "İstek geçersiz.", $"Arama metni en fazla {OrganizationEmployeeInputLimitsV1.UserQueryMaximumLength.ToString(System.Globalization.CultureInfo.InvariantCulture)} karakter olabilir ve kontrol karakteri içeremez.");
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        catch (OrganizationEmployeeUnavailableException)
        {
            return Unavailable();
        }
    }

    private static async Task<IResult> CommandAsync(
        HttpContext httpContext,
        ICurrentUser currentUser,
        ICompanyContext companyContext,
        ICorrelationContext correlationContext,
        Func<OrganizationEmployeeCommandMetadataV1, Task<OrganizationEmployeeCommandResultV1>> execute)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        if (httpContext.Request.Query.Count != 0)
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationEmployeeProblemCodesV1.RequestInvalid,
                "İstek geçersiz.", "Sorgu parametresi kabul edilmez; şirket sunucu tarafından belirlenir.");
        }

        if (!TryReadMetadata(httpContext, currentUser, companyContext, correlationContext, out var metadata))
        {
            return Problem(StatusCodes.Status400BadRequest, OrganizationEmployeeProblemCodesV1.CommandMetadataInvalid,
                "Komut bilgisi eksik.", "İşlem için tek ve geçerli bir Idempotency-Key ve correlation bilgisi gerekir.");
        }

        OrganizationEmployeeCommandResultV1 result;
        try
        {
            result = await execute(metadata);
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        catch (OrganizationEmployeeUnavailableException)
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
            _ => throw new InvalidOperationException("Çalışan komut sonucu HTTP durumuyla eşleşmiyor."),
        };
    }

    private static IResult Unavailable() => Problem(StatusCodes.Status503ServiceUnavailable,
        OrganizationEmployeeProblemCodesV1.Unavailable, "Çalışan listesi kullanılamıyor.",
        "Çalışan listesi şu anda okunamıyor veya yazılamıyor; daha sonra yeniden deneyin.");

    private static IResult Problem(int status, string code, string title, string detail) =>
        Results.Problem(title: title, detail: detail, statusCode: status,
            extensions: new Dictionary<string, object?> { ["code"] = code });

    private static bool TryReadMetadata(
        HttpContext httpContext,
        ICurrentUser currentUser,
        ICompanyContext companyContext,
        ICorrelationContext correlationContext,
        out OrganizationEmployeeCommandMetadataV1 metadata)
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

        metadata = new OrganizationEmployeeCommandMetadataV1(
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
