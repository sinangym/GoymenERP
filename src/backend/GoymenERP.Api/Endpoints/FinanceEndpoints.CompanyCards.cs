using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>FNS-D201 (E-42): company credit cards (maker-checker), spends, statements and statement payments.</summary>
public static partial class FinanceEndpoints
{
    public static IEndpointRouteBuilder MapFinanceCompanyCardsV1(this IEndpointRouteBuilder endpoints)
    {
        const string path = "/api/v1/finance/company-cards";
        endpoints.MapGet(path, async (IFinanceCompanyCardServiceV1 service, FinancePartyDisplayHost parties, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var context = Context(company, user, correlation);
            var result = await service.WorkspaceAsync(context, token);
            if (result is not { Outcome: ReadOutcome.Found, Resource: { } workspace }) return DbsRead(result);
            // KK-2 (UX-04 pattern): the issuing banks as Cari shows them now.
            var displays = await CardPartyDisplaysAsync(parties, context, workspace.Cards.Select(x => x.BankPartyId)
                .Concat(workspace.PendingProposals.Select(x => x.BankPartyId)), token);
            return DbsRead(result with { Resource = workspace with { PartyDisplays = displays } });
        }).WithName("GetFinanceCompanyCardWorkspaceV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceCompanyCardWorkspaceV1>().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        endpoints.MapGet(path + "/{cardId:guid}", async (Guid cardId, IFinanceCompanyCardServiceV1 service,
            FinancePartyDisplayHost parties, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var context = Context(company, user, correlation);
            var result = await service.CardAsync(context, cardId, token);
            if (result is not { Outcome: ReadOutcome.Found, Resource: { } detail }) return DbsRead(result);
            var displays = await CardPartyDisplaysAsync(parties, context, detail.PayableItems.Select(x => x.PartyId)
                .Append(detail.Card.BankPartyId), token);
            return DbsRead(result with { Resource = detail with { PartyDisplays = displays } });
        }).WithName("GetFinanceCompanyCardV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceCompanyCardDetailV1>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        MapCardCommand<ProposeFinanceCompanyCardV1>(endpoints, path + "/proposals", "ProposeFinanceCompanyCardV1",
            (service, context, metadata, _, body, token) => service.ProposeAsync(context, metadata, body, token));
        MapCardCommand<DecideFinanceCompanyCardProposalV1>(endpoints, path + "/proposals/{id:guid}/approval",
            "ApproveFinanceCompanyCardProposalV1", (service, context, metadata, id, body, token) => service.ApproveAsync(context, metadata, id, body, token));
        MapCardCommand<DecideFinanceCompanyCardProposalV1>(endpoints, path + "/proposals/{id:guid}/rejection",
            "RejectFinanceCompanyCardProposalV1", (service, context, metadata, id, body, token) => service.RejectAsync(context, metadata, id, body, token));
        MapCardCommand<RecordFinanceCompanyCardSpendV1>(endpoints, path + "/spends", "RecordFinanceCompanyCardSpendV1",
            (service, context, metadata, _, body, token) => service.RecordSpendAsync(context, metadata, body, token));
        MapCardCommand<RecordFinanceCompanyCardPayableSpendV1>(endpoints, path + "/payable-spends",
            "RecordFinanceCompanyCardPayableSpendV1",
            (service, context, metadata, _, body, token) => service.RecordPayableSpendAsync(context, metadata, body, token));
        MapCardCommand<CancelFinanceCompanyCardSpendV1>(endpoints, path + "/spends/{id:guid}/cancellation",
            "CancelFinanceCompanyCardSpendV1", (service, context, metadata, id, body, token) => service.CancelSpendAsync(context, metadata, id, body, token));
        MapCardCommand<CreateFinanceCompanyCardStatementV1>(endpoints, path + "/statements", "CreateFinanceCompanyCardStatementV1",
            (service, context, metadata, _, body, token) => service.CreateStatementAsync(context, metadata, body, token));
        MapCardCommand<PayFinanceCompanyCardStatementV1>(endpoints, path + "/statement-payments", "PayFinanceCompanyCardStatementV1",
            (service, context, metadata, _, body, token) => service.PayStatementAsync(context, metadata, body, token));
        return endpoints;
    }

    private static void MapCardCommand<TBody>(IEndpointRouteBuilder endpoints, string route, string name,
        Func<IFinanceCompanyCardServiceV1, FinanceContext, CommandMetadata, Guid, TBody, CancellationToken, Task<FinanceCompanyCardCommandResultV1>> call)
        where TBody : class
    {
        var builder = route.Contains("{id:guid}", StringComparison.Ordinal)
            ? endpoints.MapPost(route, (Guid id, IFinanceCompanyCardServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
                CardCommandAsync(id, service, company, user, correlation, http, call, token))
            : endpoints.MapPost(route, (IFinanceCompanyCardServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
                CardCommandAsync(Guid.Empty, service, company, user, correlation, http, call, token));
        builder.WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<TBody>("application/json").Produces<FinanceCompanyCardCommandResultV1>()
            .Produces<FinanceCompanyCardCommandResultV1>(409).Produces<FinanceCompanyCardCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
    }

    private static async Task<IReadOnlyList<FinanceCompanyCardPartyDisplayV1>> CardPartyDisplaysAsync(FinancePartyDisplayHost parties,
        FinanceContext context, IEnumerable<Guid> ids, CancellationToken token)
    {
        var displays = await parties.ReadAsync(context.CompanyId, context.ActorId, ids.Distinct(), token);
        return [.. displays.OrderBy(pair => pair.Key).Select(pair =>
            new FinanceCompanyCardPartyDisplayV1(pair.Key, pair.Value.Code, pair.Value.LegalName, pair.Value.TradeName))];
    }

    private static async Task<IResult> CardCommandAsync<TBody>(Guid id, IFinanceCompanyCardServiceV1 service, ICompanyContext company,
        ICurrentUser user, ICorrelationContext correlation, HttpContext http,
        Func<IFinanceCompanyCardServiceV1, FinanceContext, CommandMetadata, Guid, TBody, CancellationToken, Task<FinanceCompanyCardCommandResultV1>> call,
        CancellationToken token) where TBody : class
    {
        SetPrivateNoStore(http);
        if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
        if (await ReadBodyAsync<TBody>(http, token) is not { } body)
            return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
        var result = await call(service, Context(company, user, correlation), new(key), id, body, token);
        if (result.Replayed)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            if (!string.IsNullOrWhiteSpace(result.OriginalCorrelationId))
                http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
        }
        return result.Outcome switch
        {
            CommandOutcome.Succeeded => Results.Ok(result),
            CommandOutcome.Denied => Results.Problem(statusCode: 403),
            CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => Results.Json(result, statusCode: 409),
            CommandOutcome.ValidationFailed => Results.Json(result, statusCode: 422),
            _ => Results.Problem(statusCode: 503),
        };
    }
}
