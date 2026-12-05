using GoymenERP.Api.Contracts;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// KIM-D72 (Sinan, 2026-12-03): <c>PUT …/{partyId}/integration-code</c> sets, changes or clears the accounting program
/// (Mikro) Cari code of the party's account in the active company, directly and audited, under
/// <c>counterparty.accounts.integration-code.update</c> plus Cari read (204). A code another account of the company holds
/// is refused 409 <c>integration_code_taken</c>. Under the Counterparty group, so the client-contract filter, company
/// context and private no-store apply as for every Cari route. One Idempotency-Key and the ACCOUNT version as decimal
/// text; the stored terminal answers (204, 404, 409) replay for the same key and body.
/// KIM-D92 (Sinan, 2026-12-04): this code is the account's Mikro sales (customer) code;
/// <c>PUT …/{partyId}/purchase-integration-code</c> edits the Mikro purchase (supplier) code the same way, under the same
/// permissions, with the same answers.
/// </summary>
public static partial class CounterpartyEndpoints
{
    private static void MapIntegrationCodeEndpoints(RouteGroupBuilder group)
    {
        group.MapPut("/{partyId:guid}/integration-code", async (
            Guid partyId, UpdateCounterpartyIntegrationCode command, ICounterpartyCommandService service,
            ICurrentUser user, ICompanyContext company, ICorrelationContext correlation, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari kodu isteği geçersiz.",
                    "Sorgu parametresi kabul edilmez; şirket kapsamı sunucu tarafından belirlenir.");
            }

            if (!TryReadCommandMetadata(context, user, company, correlation, out var metadata))
            {
                return InvalidCommandMetadata();
            }

            CounterpartyCommandExecution execution;
            try
            {
                execution = await service.UpdateIntegrationCodeAsync(partyId, command, metadata, cancellationToken);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }
            catch (ArgumentException exception)
            {
                return ValidationProblem("Cari kodu isteği geçersiz.", exception.Message);
            }

            ApplyReplayHeaders(context, execution);
            return ToIntegrationCodeHttpResult(execution.Response);
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyIntegrationCodePermissionsV1.Update)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("UpdateCounterpartyIntegrationCodeV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .Accepts<UpdateCounterpartyIntegrationCode>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed,
                CounterpartyProblemCodesV1.CommandMetadataInvalid)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(
                CounterpartyProblemCodesV1.IdempotencyConflict,
                CounterpartyClientContract.RequiredCode,
                CounterpartyClientContract.UnsupportedCode,
                CounterpartyProblemCodesV1.VersionConflict,
                CounterpartyProblemCodesV1.IntegrationCodeTaken)
            .ProducesErpAuthenticatedProblems();

        group.MapPut("/{partyId:guid}/purchase-integration-code", async (
            Guid partyId, UpdateCounterpartyPurchaseIntegrationCode command, ICounterpartyCommandService service,
            ICurrentUser user, ICompanyContext company, ICorrelationContext correlation, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari kodu isteği geçersiz.",
                    "Sorgu parametresi kabul edilmez; şirket kapsamı sunucu tarafından belirlenir.");
            }

            if (!TryReadCommandMetadata(context, user, company, correlation, out var metadata))
            {
                return InvalidCommandMetadata();
            }

            CounterpartyCommandExecution execution;
            try
            {
                execution = await service.UpdatePurchaseIntegrationCodeAsync(partyId, command, metadata, cancellationToken);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }
            catch (ArgumentException exception)
            {
                return ValidationProblem("Cari kodu isteği geçersiz.", exception.Message);
            }

            ApplyReplayHeaders(context, execution);
            return ToIntegrationCodeHttpResult(execution.Response);
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyIntegrationCodePermissionsV1.Update)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("UpdateCounterpartyPurchaseIntegrationCodeV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .Accepts<UpdateCounterpartyPurchaseIntegrationCode>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed,
                CounterpartyProblemCodesV1.CommandMetadataInvalid)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(
                CounterpartyProblemCodesV1.IdempotencyConflict,
                CounterpartyClientContract.RequiredCode,
                CounterpartyClientContract.UnsupportedCode,
                CounterpartyProblemCodesV1.VersionConflict,
                CounterpartyProblemCodesV1.IntegrationCodeTaken)
            .ProducesErpAuthenticatedProblems();
    }

    /// <summary>
    /// The stored answer as HTTP. The version conflict carries no <c>conflict</c> member: an Int64 version must not
    /// travel as a JavaScript number, and the fresh detail read supplies the current account version as text.
    /// </summary>
    private static IResult ToIntegrationCodeHttpResult(CounterpartyCommandResponse response)
    {
        if (response.Result == CounterpartyCommandResult.Succeeded
            && response.StatusCode == StatusCodes.Status204NoContent)
        {
            return Results.NoContent();
        }

        var code = CounterpartyProblemCodesV1.RequiredForProblem(response.Result);
        var expectedStatus = response.Result switch
        {
            CounterpartyCommandResult.NotFound => StatusCodes.Status404NotFound,
            CounterpartyCommandResult.VersionConflict
                or CounterpartyCommandResult.IdempotencyConflict
                or CounterpartyCommandResult.IntegrationCodeTaken => StatusCodes.Status409Conflict,
            _ => throw new InvalidOperationException($"Cari kodu komutu bu sonucu üretmez: {response.Result}."),
        };
        if (response.StatusCode != expectedStatus)
        {
            throw new InvalidOperationException("Cari kodu terminal sonucu HTTP durumuyla eşleşmiyor.");
        }

        return CounterpartyProblem(response.StatusCode, code, response.Title, response.Detail);
    }
}
