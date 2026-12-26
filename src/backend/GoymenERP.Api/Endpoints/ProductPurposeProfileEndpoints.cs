using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Product.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// Z-01 (KIM-D152/D153): the card purpose profile. GET reads under global Product Read; a proposal needs op 8 and a decision
/// op 9, never a company permission; the proposer cannot decide. No account, stock or document is written here.
/// </summary>
public static class ProductPurposeProfileEndpoints
{
    public const string BasePath = "/api/v1/product-purpose-profiles";

    public static IEndpointRouteBuilder MapProductPurposeProfileEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(BasePath).RequireAuthorization().WithTags("Product");
        // V6 2.3: the bulk mapping / capacity list of producible cards; ?after=<code>&limit=1..100 (default 50), nothing else.
        group.MapGet("", ListProducibleAsync).WithName("ListProducibleProductPurposeProfilesV1").RequireCompanyContext()
            .Produces<ProductPurposeMappingPageV1>(200).ProducesErpBadRequest(ProductPurposeProfileCodesV1.InvalidRequest)
            .ProducesErpServiceUnavailable(ProductPurposeProfileCodesV1.Unavailable).ProducesErpAuthenticatedProblems();
        Common(group.MapGet("/{productId:guid}", GetAsync).WithName("GetProductPurposeProfileV1"))
            .Produces<ProductPurposeProfileViewV1>(200);
        Common(group.MapPost("/{productId:guid}/proposals", ProposeAsync).WithName("ProposeProductPurposeProfileV1"))
            .Accepts<ProposeProductPurposeProfileV1>("application/json").Produces<ProductPurposeProfileMutationV1>(201)
            .AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpUnprocessableEntity(ProductPurposeProfileCodesV1.AttributeRequired, ProductPurposeProfileCodesV1.PurchasePurposeMismatch,
                ProductPurposeProfileCodesV1.WorkCenterRequiresManufacturing, ProductPurposeProfileCodesV1.WorkCentersNotSupported,
                ProductPurposeProfileCodesV1.DerivedRole, ProductPurposeProfileCodesV1.ResaleRequiresPurchasableAndSellable)
            .ProducesErpConflict(ProductPurposeProfileCodesV1.VersionConflict, ProductPurposeProfileCodesV1.PendingExists,
                ProductPurposeProfileCodesV1.CardIsDraft, ProductPurposeProfileCodesV1.IdempotencyConflict)
            .WithIdempotencyContract(201, 404, 409, 422);
        Common(group.MapPost("/{productId:guid}/proposals/{proposalId:guid}/decision", DecideAsync).WithName("DecideProductPurposeProfileV1"))
            .RequiresNonEmptyGuidPathParameter("proposalId")
            .Accepts<DecideProductPurposeProfileV1>("application/json").Produces<ProductPurposeProfileMutationV1>(200)
            .AllowsCodeLessErpBadRequestBody().ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(ProductPurposeProfileCodesV1.ProposalNotFound)
            .ProducesErpConflict(ProductPurposeProfileCodesV1.VersionConflict, ProductPurposeProfileCodesV1.AlreadyDecided,
                ProductPurposeProfileCodesV1.SelfDecision, ProductPurposeProfileCodesV1.IdempotencyConflict)
            .ProducesErpUnprocessableEntity(ProductPurposeProfileCodesV1.DerivedRole)
            .WithIdempotencyContract(200, 404, 409, 422);
        return endpoints;
    }

    private static RouteHandlerBuilder Common(RouteHandlerBuilder builder) => builder.RequireCompanyContext()
        .RequiresNonEmptyGuidPathParameter("productId").ProducesErpBadRequest(ProductPurposeProfileCodesV1.InvalidRequest)
        .ProducesErpNotFound(ProductPurposeProfileCodesV1.NotFound)
        .ProducesErpServiceUnavailable(ProductPurposeProfileCodesV1.Unavailable).ProducesErpAuthenticatedProblems();

    private static async Task<IResult> ListProducibleAsync(IProductPurposeMappingReadServiceV1 service, HttpContext http, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        var query = http.Request.Query;
        if (query.Keys.Any(key => key is not ("after" or "limit"))
            || query.TryGetValue("after", out var afterValues) && afterValues.Count != 1
            || query.TryGetValue("limit", out var limitValues) && (limitValues.Count != 1
                || !int.TryParse(limitValues[0], System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out _)))
            return Problem(400, ProductPurposeProfileCodesV1.InvalidRequest);
        var after = query.TryGetValue("after", out var a) ? a[0] : null;
        var limit = query.TryGetValue("limit", out var l)
            ? int.Parse(l[0]!, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture)
            : ProductPurposeMappingContractsV1.DefaultPageSize;
        try { return Results.Ok(await service.ListProducibleAsync(after, limit, ct)); }
        catch (UnauthorizedAccessException) { return Results.Problem(statusCode: 403); }
        catch (ProductPurposeProfileException exception) { return Problem(exception.StatusCode, exception.Code); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { return Problem(503, ProductPurposeProfileCodesV1.Unavailable); }
    }

    private static Task<IResult> GetAsync(Guid productId, IProductPurposeProfileServiceV1 service, HttpContext http, CancellationToken ct) =>
        RespondAsync(http, 200, () => service.GetAsync(productId, ct));

    private static Task<IResult> ProposeAsync(Guid productId, ProposeProductPurposeProfileV1 request, IProductPurposeProfileServiceV1 service,
        ICurrentUser user, ICompanyContext company, ICorrelationContext correlation, HttpContext http, CancellationToken ct) =>
        Command(http, user, company, correlation, 201, metadata => service.ProposeAsync(productId, request, metadata, ct));

    private static Task<IResult> DecideAsync(Guid productId, Guid proposalId, DecideProductPurposeProfileV1 request,
        IProductPurposeProfileServiceV1 service, ICurrentUser user, ICompanyContext company, ICorrelationContext correlation,
        HttpContext http, CancellationToken ct) =>
        Command(http, user, company, correlation, 200, metadata => service.DecideAsync(productId, proposalId, request, metadata, ct));

    private static Task<IResult> Command(HttpContext http, ICurrentUser user, ICompanyContext company, ICorrelationContext correlation,
        int success, Func<ProductPurposeProfileCommandMetadataV1, Task<ProductPurposeProfileMutationV1>> action)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (!company.IsResolved || !user.IsAuthenticated || user.UserId is null || !correlation.IsResolved
            || !http.Request.Headers.TryGetValue("Idempotency-Key", out var values) || values.Count != 1 || values[0] is not { } key)
            return Task.FromResult(Problem(400, ProductPurposeProfileCodesV1.InvalidRequest));
        return RespondAsync(http, success, () => action(new(company.CompanyId, user.UserId, correlation.CorrelationId,
            correlation.CausationId, key, correlation.SourceChannel, correlation.ClientIpAddress, correlation.UserAgent)));
    }

    private static async Task<IResult> RespondAsync<T>(HttpContext http, int success, Func<Task<T>> action)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        if (http.Request.Query.Count != 0) return Problem(400, ProductPurposeProfileCodesV1.InvalidRequest);
        try
        {
            var result = await action();
            if (result is ProductPurposeProfileMutationV1 mutation) ReplayHeaders(http, mutation.IsReplay, mutation.OriginalCorrelationId);
            return success == 201 ? Results.Json(result, statusCode: 201) : Results.Ok(result);
        }
        catch (UnauthorizedAccessException) { return Results.Problem(statusCode: 403); }
        catch (ProductPurposeProfileException exception)
        { ReplayHeaders(http, exception.IsReplay, exception.OriginalCorrelationId); return Problem(exception.StatusCode, exception.Code); }
        catch (Exception exception) when (exception is not OperationCanceledException)
        { return Problem(503, ProductPurposeProfileCodesV1.Unavailable); }
    }

    private static void ReplayHeaders(HttpContext http, bool replay, string? correlation)
    {
        if (!replay) return;
        http.Response.Headers[ErpOpenApiContract.IdempotencyReplayedHeaderName] = "true";
        http.Response.Headers[ErpOpenApiContract.OriginalCorrelationHeaderName] = correlation;
    }

    private static IResult Problem(int status, string code) => Results.Problem(statusCode: status,
        title: status == 503 ? "Ürün kullanım amacı şu anda kullanılamıyor." : "Ürün kullanım amacı işlemi tamamlanamadı.",
        extensions: new Dictionary<string, object?> { ["code"] = code });
}
