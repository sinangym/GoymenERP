using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// S02: the bank confirmation of a source's bank leg — the recorder enters the bank's number, another
/// person confirms "seen on the bank account" (or rejects), the bank's reuse of a number is opened by a second person with a
/// reason, and a confirmed number whose source took no bank effect is revoked by another person with a reason. Every command takes an Idempotency-Key; a refusal is 403/409/422/503, never a partial write.
/// </summary>
public static partial class FinanceEndpoints
{
    public const string BankConfirmationsPath = "/api/v1/finance/bank-confirmations";

    public static IEndpointRouteBuilder MapFinanceBankConfirmationsV1(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(BankConfirmationsPath, async (FinanceBankSourceV1? sourceKind, Guid? sourceId, IFinanceBankConfirmationServiceV1 service,
            ICompanyContext company, ICurrentUser user, ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var read = await service.ListAsync(Context(company, user, correlation), sourceKind, sourceId, token);
            return read.Outcome switch
            {
                ReadOutcome.Found => Results.Ok(read.Value),
                ReadOutcome.Denied => Results.Problem(statusCode: 403),
                ReadOutcome.NotFound => Results.Problem(statusCode: 404),
                _ => Results.Problem(statusCode: 503),
            };
        }).WithName("ListFinanceBankConfirmationsV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<IReadOnlyList<FinanceBankConfirmationViewV1>>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        // S02 item 4: the intraday reconciliation lists of one bank account (unmatched / missing / duplicate); read only.
        endpoints.MapGet(BankConfirmationsPath + "/reconciliation", async (Guid bankAccountId, DateOnly from, DateOnly to,
            IFinanceBankConfirmationServiceV1 service, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
            HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http);
            var read = await service.ReconcileAsync(Context(company, user, correlation), bankAccountId, from, to, token);
            return read.Outcome switch
            {
                ReadOutcome.Found => Results.Ok(read.Value),
                ReadOutcome.Denied => Results.Problem(statusCode: 403),
                ReadOutcome.NotFound => Results.Problem(statusCode: 404),
                _ => Results.Problem(statusCode: 503),
            };
        }).WithName("GetFinanceBankReconciliationV1").WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<FinanceBankReconciliationV1>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(BankConfirmationsPath, (IFinanceBankConfirmationServiceV1 service, ICompanyContext company, ICurrentUser user,
                ICorrelationContext correlation, HttpContext http, CancellationToken token) =>
            BankConfirmationCommandAsync<RecordFinanceBankConfirmationV1>(http, (_, _) => true, body =>
                service.RecordAsync(Context(company, user, correlation), new(KeyOf(http)), body, token), token))
            .BankConfirmationContract<RecordFinanceBankConfirmationV1>("RecordFinanceBankConfirmationV1");
        endpoints.MapPost(BankConfirmationsPath + "/{confirmationId:guid}/decision", (Guid confirmationId,
                IFinanceBankConfirmationServiceV1 service, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
                HttpContext http, CancellationToken token) =>
            BankConfirmationCommandAsync<DecideFinanceBankConfirmationV1>(http, (_, body) => body.ConfirmationId == confirmationId, body =>
                service.DecideAsync(Context(company, user, correlation), new(KeyOf(http)), body, token), token))
            .BankConfirmationContract<DecideFinanceBankConfirmationV1>("DecideFinanceBankConfirmationV1");
        endpoints.MapPost(BankConfirmationsPath + "/{confirmationId:guid}/reuse-opening", (Guid confirmationId,
                IFinanceBankConfirmationServiceV1 service, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
                HttpContext http, CancellationToken token) =>
            BankConfirmationCommandAsync<ReopenFinanceBankConfirmationForReuseV1>(http, (_, body) => body.ConfirmationId == confirmationId,
                body => service.ReopenForReuseAsync(Context(company, user, correlation), new(KeyOf(http)), body, token), token))
            .BankConfirmationContract<ReopenFinanceBankConfirmationForReuseV1>("ReopenFinanceBankConfirmationForReuseV1");
        // inceleme: a confirmed number whose source never took its bank effect is revoked by another person with a reason.
        endpoints.MapPost(BankConfirmationsPath + "/{confirmationId:guid}/revocation", (Guid confirmationId,
                IFinanceBankConfirmationServiceV1 service, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
                HttpContext http, CancellationToken token) =>
            BankConfirmationCommandAsync<RevokeFinanceBankConfirmationV1>(http, (_, body) => body.ConfirmationId == confirmationId,
                body => service.RevokeAsync(Context(company, user, correlation), new(KeyOf(http)), body, token), token))
            .BankConfirmationContract<RevokeFinanceBankConfirmationV1>("RevokeFinanceBankConfirmationV1");
        return endpoints;
    }

    private static string KeyOf(HttpContext http) => TryReadIdempotencyKey(http.Request.Headers, out var key) ? key : string.Empty;

    private static async Task<IResult> BankConfirmationCommandAsync<TBody>(HttpContext http, Func<HttpContext, TBody, bool> matches,
        Func<TBody, Task<FinanceBankConfirmationResultV1>> run, CancellationToken token)
        where TBody : class
    {
        SetPrivateNoStore(http);
        if (!TryReadIdempotencyKey(http.Request.Headers, out _)) return Results.Problem(statusCode: 400);
        if (await ReadBodyAsync<TBody>(http, token) is not { } body)
            return http.Request.HasJsonContentType() ? Results.Problem(statusCode: 400) : Results.StatusCode(415);
        if (!matches(http, body)) return Results.Problem(statusCode: 400);
        var result = await run(body);
        if (result.Replayed)
        {
            http.Response.Headers["Idempotency-Replayed"] = "true";
            if (!string.IsNullOrWhiteSpace(result.OriginalCorrelationId))
                http.Response.Headers["Idempotency-Original-Correlation-Id"] = result.OriginalCorrelationId;
        }

        return result.Outcome switch
        {
            CommandOutcome.Succeeded => Results.Ok(result),
            // proje kuralı (S02 final head): a person the two-person rule excludes gets 422 with the result (outcome Denied and the
            // rule's code), so the screen can say why; a missing permission keeps the platform 403 (whose code is always "forbidden").
            CommandOutcome.Denied when result.Code == FinanceBankConfirmationCodesV1.ActorExcluded => Results.Json(result, statusCode: 422),
            CommandOutcome.Denied => Results.Problem(statusCode: 403),
            CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => Results.Json(result, statusCode: 409),
            CommandOutcome.ValidationFailed => Results.Json(result, statusCode: 422),
            _ => Results.Problem(statusCode: 503),
        };
    }

    private static RouteHandlerBuilder BankConfirmationContract<TBody>(this RouteHandlerBuilder route, string name) where TBody : class =>
        route.WithName(name).WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<TBody>("application/json").Produces<FinanceBankConfirmationResultV1>()
            .Produces<FinanceBankConfirmationResultV1>(409)
            .Produces<FinanceBankConfirmationResultV1>(422)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest().AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpServiceUnavailable();
}
