using System.Globalization;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// FI04 reads Finance-owned admitted open items, and B-05 / M-03 reads the party accounts over them; no write,
/// allocation or money command.
/// </summary>
public static class FinanceOpenItemReadEndpoints
{
    public const string Path = "/api/v1/finance/open-items";
    public const string PartyAccountsPath = "/api/v1/finance/party-accounts";
    public const string FxValuationPath = "/api/v1/finance/fx-valuation";
    private const int MaximumCursorLength = 8192;

    public static IEndpointRouteBuilder MapFinanceOpenItemReadEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(Path)
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceOpenItemsRead)
            .RequireCompanyContext();

        group.MapGet("", async (string? cursor, HttpContext http, IFinanceOpenItemReadServiceV1 service,
            ICompanyContext company, ICurrentUser actor, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            PrivateNoStore(http);
            if (http.Request.Query.Any(pair => pair.Key != "cursor" || pair.Value.Count != 1)
                || (http.Request.Query.TryGetValue("cursor", out var raw)
                    && (string.IsNullOrWhiteSpace(raw[0]) || raw[0]!.Length > MaximumCursorLength)))
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var result = await service.ListAuthorizedAsync(Context(company, actor, correlation),
                new SourceListRequest(cursor), cancellationToken);
            return Read(result, list: true);
        })
            .WithName("ListFinanceOpenItemsV1")
            .Produces<FinanceOpenItemPageV1>()
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{openItemId:guid}", async (Guid openItemId, HttpContext http,
            IFinanceOpenItemReadServiceV1 service, ICompanyContext company, ICurrentUser actor,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            PrivateNoStore(http);
            if (http.Request.Query.Count != 0)
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            return Read(await service.DetailAuthorizedAsync(Context(company, actor, correlation),
                openItemId, cancellationToken), list: false);
        })
            .WithName("GetFinanceOpenItemV1")
            .Produces<FinanceOpenItemViewV1>()
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        MapPartyAccountEndpoints(endpoints);
        MapFxValuationEndpoint(endpoints);
        endpoints.MapRealizedExchangeDifferenceReportEndpoints();
        return endpoints;
    }

    /// <summary>
    /// FX-B (FNS-D158, FNS-D161): the unrealized exchange difference report of the company's open foreign-currency
    /// items — today's ("anlık", no <c>rateDay</c>) or a past day's (<c>rateDay=yyyy-MM-dd</c>, recomputed on request).
    /// A report only: nothing is written or posted. Authenticated and company-bound here; the
    /// party ledger's two authorities are measured by the service.
    /// </summary>
    private static void MapFxValuationEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGroup(FxValuationPath)
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .MapGet("", async ([FromQuery] string? rateDay, HttpContext http, IFinanceFxValuationServiceV1 service,
                ICompanyContext company, ICurrentUser actor, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                PrivateNoStore(http);
                DateOnly? day = null;
                if (http.Request.Query.Any(pair => pair.Key != "rateDay" || pair.Value.Count != 1))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (rateDay is not null)
                {
                    if (!DateOnly.TryParseExact(rateDay, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
                            out var parsed) || parsed == default)
                        return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                    day = parsed;
                }

                var result = await service.ValueAuthorizedAsync(Context(company, actor, correlation), day,
                    cancellationToken);
                return result.Outcome switch
                {
                    FxValuationOutcome.Found when result.Report is not null =>
                        Results.Json(result.Report, FinanceJson.CreateOptions()),
                    FxValuationOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                    FxValuationOutcome.Unavailable =>
                        Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                    FxValuationOutcome.TooManyOpenItems => Unprocessable(FxValuationRules.TooManyOpenItemsCode),
                    FxValuationOutcome.Invalid => Unprocessable(FxValuationRules.FutureDayCode),
                    _ => throw new InvalidOperationException(
                        "FX valuation returned an invalid outcome/resource combination."),
                };
            })
            .WithName("GetFinanceFxValuationV1")
            .Produces<FxValuationReportV1>()
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(FxValuationRules.FutureDayCode, FxValuationRules.TooManyOpenItemsCode)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    /// <summary>
    /// B-05 / M-03 (FNS-D14, KLN-D3): the party-account reads over the same open-item sub-ledger — the Cari Hesaplar
    /// list (each party account's open receivable / payable per currency) and one account's API-04 summary with its
    /// open items. Authenticated and company-bound here; the party ledger's two authorities are measured by the
    /// service. Nothing is written.
    /// </summary>
    private static void MapPartyAccountEndpoints(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(PartyAccountsPath)
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext();

        group.MapGet("", async (HttpContext http, IPartyLedgerReadServiceV1 service, ICompanyContext company,
            ICurrentUser actor, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            PrivateNoStore(http);
            if (http.Request.Query.Count != 0)
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var result = await service.ListAuthorizedAsync(Context(company, actor, correlation), cancellationToken);
            return result.Outcome switch
            {
                PartyAccountListOutcome.Found when result.List is not null =>
                    Results.Json(result.List, FinanceJson.CreateOptions()),
                PartyAccountListOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                PartyAccountListOutcome.Unavailable =>
                    Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                PartyAccountListOutcome.TooManyOpenItems => Unprocessable(PartyAccountReadRules.TooManyOpenItemsCode),
                _ => throw new InvalidOperationException(
                    "Party account list returned an invalid outcome/resource combination."),
            };
        })
            .WithName("ListFinancePartyAccountsV1")
            .Produces<PartyAccountListV1>()
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(PartyAccountReadRules.TooManyOpenItemsCode)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{partyId:guid}/{companyAccountId:guid}", async (Guid partyId, Guid companyAccountId,
            HttpContext http, IPartyLedgerReadServiceV1 service, ICompanyContext company, ICurrentUser actor,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            PrivateNoStore(http);
            if (http.Request.Query.Count != 0)
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            var result = await service.GetAuthorizedAsync(Context(company, actor, correlation),
                new PartyAccountRequestV1(partyId, companyAccountId), cancellationToken);
            return result.Outcome switch
            {
                PartyAccountReadOutcome.Found when result.Account is not null =>
                    Results.Json(result.Account, FinanceJson.CreateOptions()),
                PartyAccountReadOutcome.Invalid => Results.Problem(statusCode: StatusCodes.Status400BadRequest),
                PartyAccountReadOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                PartyAccountReadOutcome.Unavailable =>
                    Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                PartyAccountReadOutcome.TooManyFacts => Unprocessable(PartyBalanceRules.TooManyFactsCode),
                PartyAccountReadOutcome.TooManyOpenItems =>
                    Unprocessable(PartyAccountReadRules.TooManyAccountOpenItemsCode),
                _ => throw new InvalidOperationException(
                    "Party account read returned an invalid outcome/resource combination."),
            };
        })
            .WithName("GetFinancePartyAccountV1")
            .Produces<PartyAccountViewV1>()
            .ProducesErpBadRequest()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(PartyBalanceRules.TooManyFactsCode,
                PartyAccountReadRules.TooManyAccountOpenItemsCode)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static IResult Unprocessable(string code) => Results.Problem(
        statusCode: StatusCodes.Status422UnprocessableEntity,
        extensions: new Dictionary<string, object?> { ["code"] = code });

    private static FinanceContext Context(ICompanyContext company, ICurrentUser actor, ICorrelationContext correlation) =>
        new(company.CompanyId, actor.UserId ?? string.Empty, correlation.CorrelationId, correlation.CausationId);

    private static IResult Read<T>(ReadResult<T> result, bool list) where T : class => result.Outcome switch
    {
        ReadOutcome.Found when result.Resource is not null => Results.Json(result.Resource, FinanceJson.CreateOptions()),
        ReadOutcome.NotFound => Results.Problem(statusCode: list ? StatusCodes.Status400BadRequest : StatusCodes.Status404NotFound),
        ReadOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
        ReadOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => throw new InvalidOperationException("FI04 returned an invalid read outcome/resource combination."),
    };

    private static void PrivateNoStore(HttpContext http)
    {
        http.Response.Headers.CacheControl = "private, no-store";
        http.Response.Headers.Pragma = "no-cache";
    }
}
