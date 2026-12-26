using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>FNS-D201 (E-41): DBS lines (maker-checker), their assignments and the workspace read.</summary>
public static partial class FinanceEndpoints
{
    public static IEndpointRouteBuilder MapFinanceDbsV1(this IEndpointRouteBuilder endpoints)
    {
        const string path = "/api/v1/finance/dbs";
        endpoints.MapGet(path, async (IFinanceDbsServiceV1 service, FinancePartyDisplayHost parties, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var context = Context(company, user, correlation);
            var result = await service.WorkspaceAsync(context, token);
            if (result is not { Outcome: ReadOutcome.Found, Resource: { } workspace }) return DbsRead(result);
            // DBS-2 (UX-04 pattern): the banks and counterparties the screen names, as Cari shows them now.
            var displays = await DbsPartyDisplaysAsync(parties, context, workspace.Lines.SelectMany(x => DbsParties(x.BankPartyId,
                x.CounterpartyPartyId)).Concat(workspace.PendingProposals.SelectMany(x => DbsParties(x.BankPartyId, x.CounterpartyPartyId))), token);
            return DbsRead(result with { Resource = workspace with { PartyDisplays = displays } });
        }).WithName("GetFinanceDbsWorkspaceV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceDbsWorkspaceV1>().ProducesErpAuthenticatedProblems().ProducesErpServiceUnavailable();
        endpoints.MapGet(path + "/lines/{lineId:guid}", async (Guid lineId, IFinanceDbsServiceV1 service, FinancePartyDisplayHost parties, ICompanyContext company,
            ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var context = Context(company, user, correlation);
            var result = await service.LineAsync(context, lineId, token);
            if (result is not { Outcome: ReadOutcome.Found, Resource: { } detail }) return DbsRead(result);
            var displays = await DbsPartyDisplaysAsync(parties, context, DbsParties(detail.Line.BankPartyId, detail.Line.CounterpartyPartyId)
                .Concat(detail.AssignableItems.Select(x => x.PartyId)), token);
            return DbsRead(result with { Resource = detail with { PartyDisplays = displays } });
        }).WithName("GetFinanceDbsLineV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceDbsLineDetailV1>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        MapDbsCommand<ProposeFinanceDbsLineV1>(endpoints, path + "/proposals", "ProposeFinanceDbsLineV1",
            (service, context, metadata, _, body, token) => service.ProposeAsync(context, metadata, body, token));
        MapDbsCommand<DecideFinanceDbsProposalV1>(endpoints, path + "/proposals/{id:guid}/approval", "ApproveFinanceDbsProposalV1",
            (service, context, metadata, id, body, token) => service.ApproveAsync(context, metadata, id, body, token));
        MapDbsCommand<DecideFinanceDbsProposalV1>(endpoints, path + "/proposals/{id:guid}/rejection", "RejectFinanceDbsProposalV1",
            (service, context, metadata, id, body, token) => service.RejectAsync(context, metadata, id, body, token));
        MapDbsCommand<AssignFinanceDbsV1>(endpoints, path + "/assignments", "AssignFinanceDbsV1",
            (service, context, metadata, _, body, token) => service.AssignAsync(context, metadata, body, token));
        MapDbsCommand<SettleFinanceDbsAssignmentV1>(endpoints, path + "/assignments/{id:guid}/settlement", "SettleFinanceDbsAssignmentV1",
            (service, context, metadata, id, body, token) => service.SettleAsync(context, metadata, id, body, token));
        MapDbsCommand<CancelFinanceDbsAssignmentV1>(endpoints, path + "/assignments/{id:guid}/cancellation", "CancelFinanceDbsAssignmentV1",
            (service, context, metadata, id, body, token) => service.CancelAsync(context, metadata, id, body, token));
        return endpoints;
    }

    private static void MapDbsCommand<TBody>(IEndpointRouteBuilder endpoints, string route, string name,
        Func<IFinanceDbsServiceV1, FinanceContext, CommandMetadata, Guid, TBody, CancellationToken, Task<FinanceDbsCommandResultV1>> call)
        where TBody : class
    {
        var builder = route.Contains("{id:guid}", StringComparison.Ordinal)
            ? endpoints.MapPost(route, (Guid id, IFinanceDbsServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
                DbsCommandAsync(id, service, company, user, correlation, http, call, token))
            : endpoints.MapPost(route, (IFinanceDbsServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
                DbsCommandAsync(Guid.Empty, service, company, user, correlation, http, call, token));
        builder.WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict)
            .Accepts<TBody>("application/json").Produces<FinanceDbsCommandResultV1>()
            .Produces<FinanceDbsCommandResultV1>(409).Produces<FinanceDbsCommandResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
    }

    private static async Task<IResult> DbsCommandAsync<TBody>(Guid id, IFinanceDbsServiceV1 service, ICompanyContext company,
        ICurrentUser user, ICorrelationContext correlation, HttpContext http,
        Func<IFinanceDbsServiceV1, FinanceContext, CommandMetadata, Guid, TBody, CancellationToken, Task<FinanceDbsCommandResultV1>> call,
        CancellationToken token) where TBody : class
    {
        SetPrivateNoStore(http);
        if (!TryReadIdempotencyKey(http.Request.Headers, out var key)) return Results.Problem(statusCode: 400);
        if (await ReadBodyAsync<TBody>(http, token) is not { } body)
            return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
        return DbsCommand(http, await call(service, Context(company, user, correlation), new(key), id, body, token));
    }

    private static IResult DbsCommand(HttpContext http, FinanceDbsCommandResultV1 result)
    {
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

    private static IEnumerable<Guid> DbsParties(Guid bank, Guid? counterparty) =>
        counterparty is { } other ? [bank, other] : [bank];

    private static async Task<IReadOnlyList<FinanceDbsPartyDisplayV1>> DbsPartyDisplaysAsync(FinancePartyDisplayHost parties,
        FinanceContext context, IEnumerable<Guid> ids, CancellationToken token)
    {
        // A party Cari does not answer is absent; the screen then names it without an id fragment.
        var displays = await parties.ReadAsync(context.CompanyId, context.ActorId, ids.Distinct(), token);
        return [.. displays.OrderBy(pair => pair.Key).Select(pair =>
            new FinanceDbsPartyDisplayV1(pair.Key, pair.Value.Code, pair.Value.LegalName, pair.Value.TradeName))];
    }

    private static IResult DbsRead<T>(ReadResult<T> result) where T : class => result.Outcome switch
    {
        ReadOutcome.Found => Results.Ok(result.Resource), ReadOutcome.NotFound => Results.Problem(statusCode: 404),
        ReadOutcome.Denied => Results.Problem(statusCode: 403), _ => Results.Problem(statusCode: 503),
    };
}
