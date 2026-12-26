using GoymenERP.Api.Contracts;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-046 responsible person of a Cari card's company account:
/// <list type="bullet">
/// <item><c>GET …/{partyId}/company-account/responsible</c> — the recorded person and whether this reader may assign.</item>
/// <item><c>PUT …/{partyId}/company-account/responsible</c> — assign an active member of the company, or clear with an
/// explicit null (204).</item>
/// <item><c>GET …/responsible-candidates?q=</c> — the people an assigner may choose from.</item>
/// </list>
/// </summary>
public static partial class CounterpartyEndpoints
{
    private const string AccountResponsiblePath = "/{partyId:guid}/company-account/responsible";

    private static void MapAccountResponsibleEndpoints(RouteGroupBuilder group)
    {
        group.MapGet(AccountResponsiblePath, async (
            Guid partyId, ICounterpartyAccountResponsibleService service, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Count != 0)
            {
                return ResponsibleQueryRefused();
            }

            return await ReadResponsibleAsync(async () =>
                await service.GetAccountResponsibleAsync(partyId, cancellationToken) is { } view
                    ? Results.Ok(view)
                    : NotFound());
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("GetCounterpartyAccountResponsibleV1")
            .Produces<CounterpartyAccountResponsibleView>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/responsible-candidates", async (
            string? q, ICounterpartyAccountResponsibleService service, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Any(item => item.Key != "q" || item.Value.Count != 1))
            {
                return ResponsibleQueryRefused();
            }

            return await ReadResponsibleAsync(async () =>
                Results.Ok(await service.SearchResponsibleCandidatesAsync(q, cancellationToken)));
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyAccountResponsiblePermissionsV1.Assign)
            .WithName("SearchCounterpartyResponsibleCandidatesV1")
            .Produces<CounterpartyResponsibleCandidateList>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpAuthenticatedProblems();

        group.MapPut(AccountResponsiblePath, async (
            Guid partyId, AssignCounterpartyAccountResponsible command, ICounterpartyAccountResponsibleService service,
            ICurrentUser user, ICompanyContext company, ICorrelationContext correlation, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            if (context.Request.Query.Count != 0)
            {
                return ResponsibleQueryRefused();
            }

            if (!TryReadCommandMetadata(context, user, company, correlation, out var metadata))
            {
                return InvalidCommandMetadata();
            }

            return await ReadResponsibleAsync(async () =>
            {
                var execution = await service.AssignAccountResponsibleAsync(partyId, command, metadata, cancellationToken);
                ApplyReplayHeaders(context, execution);
                return ToResponsibleHttpResult(execution.Response);
            });
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyAccountResponsiblePermissionsV1.Assign)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("AssignCounterpartyAccountResponsibleV1")
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
            .Accepts<AssignCounterpartyAccountResponsible>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed,
                CounterpartyProblemCodesV1.CommandMetadataInvalid)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(CounterpartyProblemCodesV1.IdempotencyConflict,
                CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode,
                CounterpartyProblemCodesV1.VersionConflict)
            .ProducesErpUnprocessableEntity(CounterpartyProblemCodesV1.ResponsibleUserNotEligible)
            .ProducesErpAuthenticatedProblems();
    }

    private static IResult ResponsibleQueryRefused() => ValidationProblem("Sorumlu temsilci isteği geçersiz.",
        "Bilinmeyen sorgu parametresi kabul edilmez; şirket kapsamı sunucu tarafından belirlenir.");

    private static async Task<IResult> ReadResponsibleAsync(Func<Task<IResult>> execute)
    {
        try
        {
            return await execute();
        }
        catch (UnauthorizedAccessException)
        {
            return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
        }
        catch (CounterpartyUserDirectoryUnavailableException)
        {
            return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (ArgumentException exception)
        {
            return ValidationProblem("Sorumlu temsilci isteği geçersiz.", exception.Message);
        }
    }

    private static IResult ToResponsibleHttpResult(CounterpartyCommandResponse response)
    {
        if (response is { Result: CounterpartyCommandResult.Succeeded, StatusCode: StatusCodes.Status204NoContent })
        {
            return Results.NoContent();
        }

        var expectedStatus = response.Result switch
        {
            CounterpartyCommandResult.NotFound => StatusCodes.Status404NotFound,
            CounterpartyCommandResult.VersionConflict
                or CounterpartyCommandResult.IdempotencyConflict => StatusCodes.Status409Conflict,
            CounterpartyCommandResult.ResponsibleUserNotEligible => StatusCodes.Status422UnprocessableEntity,
            _ => throw new InvalidOperationException($"Sorumlu temsilci komutu bu sonucu üretmez: {response.Result}."),
        };
        if (response.StatusCode != expectedStatus)
        {
            throw new InvalidOperationException("Sorumlu temsilci terminal sonucu HTTP durumuyla eşleşmiyor.");
        }

        return CounterpartyProblem(response.StatusCode, CounterpartyProblemCodesV1.RequiredForProblem(response.Result),
            response.Title, response.Detail);
    }
}
