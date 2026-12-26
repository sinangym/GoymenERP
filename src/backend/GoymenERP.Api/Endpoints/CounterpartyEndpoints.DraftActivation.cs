using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// KIM-D63: the card's completeness for one purpose (read) and the activation of a draft cari (closed permission
/// counterparty.parties.activate, granted to no one by default). Under the Counterparty group like every Cari route.
/// <list type="bullet">
/// <item><c>GET …/{partyId}/completeness/{purpose}</c> — order | official-document | supplier-payment: outcome, state, missing.</item>
/// <item><c>POST …/{partyId}/draft-activation</c> — 200 with the new party version; 422 with the missing list; 409 not a
/// draft or version conflict; one Idempotency-Key.</item>
/// </list>
/// </summary>
public static partial class CounterpartyEndpoints
{
    private static void MapDraftActivationEndpoints(RouteGroupBuilder group)
    {
        group.MapGet("/{partyId:guid}/completeness/{purpose}", async (Guid partyId, string purpose,
            ICounterpartyCompletenessReadPortV1 port, ICompanyContext company, HttpContext context, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            var parsed = purpose switch
            {
                "order" => CounterpartyCompletenessPurposeV1.Order,
                "official-document" => CounterpartyCompletenessPurposeV1.OfficialDocument,
                "supplier-payment" => CounterpartyCompletenessPurposeV1.SupplierPayment,
                _ => (CounterpartyCompletenessPurposeV1?)null,
            };
            if (context.Request.Query.Count != 0 || parsed is null || !company.IsResolved)
                return ValidationProblem("Cari tamamlık isteği geçersiz.", "Amaç order, official-document ya da supplier-payment olmalıdır.");
            try
            {
                var result = await port.ReadAsync(company.CompanyId, partyId, parsed.Value, cancellationToken);
                return result.Outcome switch
                {
                    CounterpartyCompletenessOutcomeV1.NotFound => NotFound(),
                    // inceleme: the unavailable answer is coded and in the contract; it is never "complete".
                    CounterpartyCompletenessOutcomeV1.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                        title: "Cari tamamlık bilgisi şu anda okunamadı.",
                        extensions: new Dictionary<string, object?> { ["code"] = CounterpartyDraftActivationCodesV1.CompletenessUnavailable }),
                    _ => Results.Ok(result),
                };
            }
            catch (UnauthorizedAccessException) { return Results.Problem(statusCode: StatusCodes.Status403Forbidden); }
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("GetCounterpartyCompletenessV1")
            .Produces<CounterpartyCompletenessV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpServiceUnavailable(CounterpartyDraftActivationCodesV1.CompletenessUnavailable)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{partyId:guid}/draft-activation", async (Guid partyId, ActivateCounterpartyDraftV1 command,
            ICounterpartyDraftActivationServiceV1 service, ICurrentUser user, ICompanyContext company, ICorrelationContext correlation,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Count != 0)
                return ValidationProblem("Cari aktivasyon isteği geçersiz.", "Sorgu parametresi kabul edilmez.");
            if (!TryReadCommandMetadata(context, user, company, correlation, out var metadata)) return InvalidCommandMetadata();
            CounterpartyDraftActivationResultV1 result;
            try { result = await service.ActivateDraftAsync(partyId, command, metadata, cancellationToken); }
            catch (UnauthorizedAccessException) { return Results.Problem(statusCode: StatusCodes.Status403Forbidden); }
            catch (ArgumentException exception) { return ValidationProblem("Cari aktivasyon isteği geçersiz.", exception.Message); }
            if (result.IsReplay)
            {
                context.Response.Headers[ErpOpenApiContract.IdempotencyReplayedHeaderName] = "true";
                context.Response.Headers[ErpOpenApiContract.OriginalCorrelationHeaderName] = result.OriginalCorrelationId;
            }
            return result.Outcome switch
            {
                CounterpartyDraftActivationOutcomeV1.Activated => Results.Ok(new { partyVersion = result.PartyVersion }),
                CounterpartyDraftActivationOutcomeV1.NotFound => NotFound(),
                CounterpartyDraftActivationOutcomeV1.Incomplete => Results.Problem(statusCode: StatusCodes.Status422UnprocessableEntity,
                    title: "Cari eksik bilgili; aktive edilemez.",
                    extensions: new Dictionary<string, object?> { ["code"] = CounterpartyDraftActivationCodesV1.Incomplete, ["missing"] = result.Missing }),
                CounterpartyDraftActivationOutcomeV1.NotADraft => Results.Problem(statusCode: StatusCodes.Status409Conflict,
                    title: "Cari taslak değil.", extensions: new Dictionary<string, object?> { ["code"] = CounterpartyDraftActivationCodesV1.NotADraft }),
                CounterpartyDraftActivationOutcomeV1.IdempotencyConflict => CounterpartyProblem(StatusCodes.Status409Conflict,
                    CounterpartyProblemCodesV1.IdempotencyConflict, null, null),
                _ => CounterpartyProblem(StatusCodes.Status409Conflict, CounterpartyProblemCodesV1.VersionConflict, null, null),
            };
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesActivate)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("ActivateCounterpartyDraftV1")
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .Accepts<ActivateCounterpartyDraftV1>("application/json")
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed, CounterpartyProblemCodesV1.CommandMetadataInvalid)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(CounterpartyProblemCodesV1.VersionConflict, CounterpartyProblemCodesV1.IdempotencyConflict,
                CounterpartyDraftActivationCodesV1.NotADraft)
            .ProducesErpUnprocessableEntity(CounterpartyDraftActivationCodesV1.Incomplete)
            .ProducesErpAuthenticatedProblems();
    }
}
