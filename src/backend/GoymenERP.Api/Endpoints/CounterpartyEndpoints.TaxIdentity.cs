using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Api.Contracts;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AT-009 VKN/TCKN on the Cari card (user decision 2026-09-30). Under the Counterparty group, so the client-contract
/// filter, company context and private no-store apply as for every Cari route.
/// <list type="bullet">
/// <item><c>POST …/tax-identity/duplicates</c> — the same active-company warning before a party exists;
/// no party, account, tax entry, merge or selection is produced.</item>
/// <item><c>GET …/{partyId}/tax-identity</c> — the number, its kind, the duplicate WARNING (other cards of the active
/// company with the same number), the pending change and the last decided one, and what this reader may do.</item>
/// <item><c>POST …/{partyId}/tax-identity/duplicates</c> — the same warning for a candidate before saving; the number
/// travels only in the JSON body and an invalid number is 400 <c>tax_identity_invalid</c>.</item>
/// <item><c>PUT …/{partyId}/tax-identity</c> — first entry (204). A party that already has a number answers 409
/// <c>tax_identity_change_requires_approval</c>; KIM-D79: a party with a foreign tax identity answers 409
/// <c>tax_identity_kind_conflict</c>.</item>
/// <item><c>PUT …/{partyId}/tax-identity/change-request</c> — propose a change (204); it stays pending.</item>
/// <item><c>PUT …/{partyId}/tax-identity/change-request/decision</c> — another person approves or rejects (204); the
/// proposer is refused 409 <c>tax_identity_self_decision</c> (maker-checker).</item>
/// <item><c>POST …/foreign-tax-identity/duplicates</c> — KIM-D73: the same active-company warning for a foreign country +
/// number (before saving on the card, or before a party exists); one side blank, TR, too long or a placeholder is
/// 400.</item>
/// <item><c>PUT …/{partyId}/foreign-tax-identity</c> — KIM-D73 first entry of the foreign identity; KIM-D77: the country
/// is required and the number optional (null or blank when unknown, a placeholder is 400), and the number may later be
/// added to the stored country (204, audited with the number masked; KIM-D78). Replacing a stored country or number
/// answers 409 <c>foreign_tax_identity_change_requires_approval</c>; KIM-D79: a party with a VKN/TCKN answers 409
/// <c>tax_identity_kind_conflict</c>.</item>
/// <item><c>PUT …/{partyId}/foreign-tax-identity/change-request</c> — KIM-D80: propose a change (<c>operation</c>
/// <c>change</c>: a new country with an optional number) or the removal (<c>remove</c>) of the stored foreign identity,
/// with a required reason (204); it stays pending. No stored foreign identity answers 409 <c>tax_identity_not_set</c>, a
/// VKN/TCKN 409 <c>tax_identity_kind_conflict</c>; KIM-D84: a number added to the stored lone country answers 409
/// <c>foreign_tax_number_entry_is_direct</c> (it is the direct first entry).</item>
/// <item><c>PUT …/{partyId}/foreign-tax-identity/change-request/decision</c> — KIM-D76/D80: another person with the
/// approve permission approves or rejects (204); the requester is refused 409 <c>tax_identity_self_decision</c>.</item>
/// <item><c>PUT …/{partyId}/tax-office</c> — KIM-D62: set, change or clear the tax office directly with the update
/// permission (204, audited); without a VKN/TCKN a tax office is refused 409 <c>tax_office_requires_tax_identity</c>.</item>
/// </list>
/// Commands carry one Idempotency-Key and the PARTY version as decimal text; the stored terminal answers (204, 404,
/// 409) replay for the same key and body.
/// </summary>
public static partial class CounterpartyEndpoints
{
    private static readonly string[] TaxIdentityCommon409Codes =
    [
        CounterpartyProblemCodesV1.VersionConflict,
        CounterpartyProblemCodesV1.IdempotencyConflict,
        CounterpartyClientContract.RequiredCode,
        CounterpartyClientContract.UnsupportedCode,
    ];

    private static void MapTaxIdentityEndpoints(RouteGroupBuilder group)
    {
        group.MapPost("/tax-identity/duplicates", async (
            CheckCounterpartyTaxIdentityDuplicates command, ICounterpartyTaxIdentityService service,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari vergi/kimlik kontrolü geçersiz.",
                    "Vergi/kimlik numarası yalnız JSON gövdesinde kabul edilir; sorgu parametresi kabul edilmez.");
            }

            try
            {
                return Results.Ok(await service.CheckCreateTaxIdentityDuplicatesAsync(command.TaxIdentityNumber, cancellationToken));
            }
            catch (CounterpartyTaxIdentityInvalidException exception)
            {
                return TaxIdentityInvalid(exception.Message);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyTaxIdentityPermissionsV1.Update)
            .WithName("CheckCreateCounterpartyTaxIdentityDuplicatesV1")
            .Accepts<CheckCounterpartyTaxIdentityDuplicates>("application/json")
            .Produces<CounterpartyTaxIdentityDuplicateCheck>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed, CounterpartyProblemCodesV1.TaxIdentityInvalid)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{partyId:guid}/tax-identity", async (
            Guid partyId, ICounterpartyTaxIdentityService service,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari vergi/kimlik isteği geçersiz.",
                    "Şirket kapsamı yalnız X-Company-Id başlığından belirlenir; sorgu parametresi kabul edilmez.");
            }

            try
            {
                var view = await service.GetTaxIdentityAsync(partyId, cancellationToken);
                return view is null ? NotFound() : Results.Ok(view);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("GetCounterpartyTaxIdentityV1")
            .Produces<CounterpartyTaxIdentityView>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{partyId:guid}/tax-identity/duplicates", async (
            Guid partyId, CheckCounterpartyTaxIdentityDuplicates command, ICounterpartyTaxIdentityService service,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari vergi/kimlik kontrolü geçersiz.",
                    "Vergi/kimlik numarası yalnız JSON gövdesinde kabul edilir; sorgu parametresi kabul edilmez.");
            }

            try
            {
                var check = await service.CheckDuplicatesAsync(partyId, command.TaxIdentityNumber, cancellationToken);
                return check is null ? NotFound() : Results.Ok(check);
            }
            catch (CounterpartyTaxIdentityInvalidException exception)
            {
                return TaxIdentityInvalid(exception.Message);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyTaxIdentityPermissionsV1.Update)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName("CheckCounterpartyTaxIdentityDuplicatesV1")
            .Accepts<CheckCounterpartyTaxIdentityDuplicates>("application/json")
            .Produces<CounterpartyTaxIdentityDuplicateCheck>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed, CounterpartyProblemCodesV1.TaxIdentityInvalid)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpAuthenticatedProblems();

        MapTaxIdentityCommand<EnterCounterpartyTaxIdentity>(group, "/{partyId:guid}/tax-identity",
            "EnterCounterpartyTaxIdentityV1", CounterpartyTaxIdentityPermissionsV1.Update, takesNumber: true,
            [CounterpartyProblemCodesV1.TaxIdentityChangeRequiresApproval, CounterpartyProblemCodesV1.TaxIdentityKindConflict],
            (service, partyId, command, metadata, cancellationToken) =>
                service.EnterTaxIdentityAsync(partyId, command, metadata, cancellationToken));
        MapTaxIdentityCommand<RequestCounterpartyTaxIdentityChange>(group, "/{partyId:guid}/tax-identity/change-request",
            "RequestCounterpartyTaxIdentityChangeV1", CounterpartyTaxIdentityPermissionsV1.Update, takesNumber: true,
            [
                CounterpartyProblemCodesV1.TaxIdentityNotSet,
                CounterpartyProblemCodesV1.TaxIdentityUnchanged,
                CounterpartyProblemCodesV1.TaxIdentityChangePending,
            ],
            (service, partyId, command, metadata, cancellationToken) =>
                service.RequestTaxIdentityChangeAsync(partyId, command, metadata, cancellationToken));
        MapTaxIdentityCommand<DecideCounterpartyTaxIdentityChange>(group,
            "/{partyId:guid}/tax-identity/change-request/decision",
            "DecideCounterpartyTaxIdentityChangeV1", CounterpartyTaxIdentityPermissionsV1.Approve, takesNumber: false,
            [
                CounterpartyProblemCodesV1.TaxIdentityChangeNotPending,
                CounterpartyProblemCodesV1.TaxIdentityChangeStale,
                CounterpartyProblemCodesV1.TaxIdentitySelfDecision,
            ],
            (service, partyId, command, metadata, cancellationToken) =>
                service.DecideTaxIdentityChangeAsync(partyId, command, metadata, cancellationToken));
        group.MapPost("/foreign-tax-identity/duplicates", async (
            CheckCounterpartyForeignTaxIdentityDuplicates command, ICounterpartyTaxIdentityService service,
            HttpContext context, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(context.Response.Headers);
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari yurt dışı vergi kimliği kontrolü geçersiz.",
                    "Ülke ve numara yalnız JSON gövdesinde kabul edilir; sorgu parametresi kabul edilmez.");
            }

            try
            {
                return Results.Ok(await service.CheckForeignTaxIdentityDuplicatesAsync(
                    command.CountryCode, command.TaxNumber, cancellationToken));
            }
            catch (ArgumentException exception)
            {
                return ValidationProblem("Cari yurt dışı vergi kimliği kontrolü geçersiz.", exception.Message);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(CounterpartyTaxIdentityPermissionsV1.Update)
            .WithName("CheckCounterpartyForeignTaxIdentityDuplicatesV1")
            .Accepts<CheckCounterpartyForeignTaxIdentityDuplicates>("application/json")
            .Produces<CounterpartyForeignTaxIdentityDuplicateCheck>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(CounterpartyProblemCodesV1.ValidationFailed)
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(CounterpartyClientContract.RequiredCode, CounterpartyClientContract.UnsupportedCode)
            .ProducesErpAuthenticatedProblems();

        MapTaxIdentityCommand<EnterCounterpartyForeignTaxIdentity>(group, "/{partyId:guid}/foreign-tax-identity",
            "EnterCounterpartyForeignTaxIdentityV1", CounterpartyTaxIdentityPermissionsV1.Update, takesNumber: false,
            [CounterpartyProblemCodesV1.ForeignTaxIdentityChangeRequiresApproval,
                CounterpartyProblemCodesV1.TaxIdentityKindConflict],
            (service, partyId, command, metadata, cancellationToken) =>
                service.EnterForeignTaxIdentityAsync(partyId, command, metadata, cancellationToken));
        MapTaxIdentityCommand<RequestCounterpartyForeignTaxIdentityChange>(group,
            "/{partyId:guid}/foreign-tax-identity/change-request",
            "RequestCounterpartyForeignTaxIdentityChangeV1", CounterpartyTaxIdentityPermissionsV1.Update,
            takesNumber: false,
            [
                CounterpartyProblemCodesV1.TaxIdentityNotSet,
                CounterpartyProblemCodesV1.TaxIdentityKindConflict,
                CounterpartyProblemCodesV1.TaxIdentityUnchanged,
                CounterpartyProblemCodesV1.TaxIdentityChangePending,
                CounterpartyProblemCodesV1.ForeignTaxNumberEntryIsDirect,
            ],
            (service, partyId, command, metadata, cancellationToken) =>
                service.RequestForeignTaxIdentityChangeAsync(partyId, command, metadata, cancellationToken));
        MapTaxIdentityCommand<DecideCounterpartyTaxIdentityChange>(group,
            "/{partyId:guid}/foreign-tax-identity/change-request/decision",
            "DecideCounterpartyForeignTaxIdentityChangeV1", CounterpartyTaxIdentityPermissionsV1.Approve,
            takesNumber: false,
            [
                CounterpartyProblemCodesV1.TaxIdentityChangeNotPending,
                CounterpartyProblemCodesV1.TaxIdentityChangeStale,
                CounterpartyProblemCodesV1.TaxIdentitySelfDecision,
            ],
            (service, partyId, command, metadata, cancellationToken) =>
                service.DecideForeignTaxIdentityChangeAsync(partyId, command, metadata, cancellationToken));
        MapTaxIdentityCommand<UpdateCounterpartyTaxOffice>(group, "/{partyId:guid}/tax-office",
            "UpdateCounterpartyTaxOfficeV1", CounterpartyTaxIdentityPermissionsV1.Update, takesNumber: false,
            [CounterpartyProblemCodesV1.TaxOfficeRequiresTaxIdentity],
            (service, partyId, command, metadata, cancellationToken) =>
                service.UpdateTaxOfficeAsync(partyId, command, metadata, cancellationToken));
    }

    private static void MapTaxIdentityCommand<TCommand>(
        RouteGroupBuilder group,
        string pattern,
        string name,
        string permission,
        bool takesNumber,
        string[] own409Codes,
        Func<ICounterpartyTaxIdentityService, Guid, TCommand, CounterpartyCommandMetadata, CancellationToken,
            Task<CounterpartyCommandExecution>> execute)
        where TCommand : class
    {
        group.MapPut(pattern, async (
            Guid partyId, TCommand command,
            ICounterpartyTaxIdentityService service, ICurrentUser user,
            ICompanyContext company, ICorrelationContext correlation, HttpContext context,
            CancellationToken cancellationToken) =>
        {
            if (context.Request.Query.Count != 0)
            {
                return ValidationProblem("Cari vergi/kimlik isteği geçersiz.",
                    "Sorgu parametresi kabul edilmez; şirket kapsamı sunucu tarafından belirlenir.");
            }

            if (!TryReadCommandMetadata(context, user, company, correlation, out var metadata))
            {
                return InvalidCommandMetadata();
            }

            CounterpartyCommandExecution execution;
            try
            {
                execution = await execute(service, partyId, command, metadata, cancellationToken);
            }
            catch (CounterpartyTaxIdentityInvalidException exception)
            {
                return TaxIdentityInvalid(exception.Message);
            }
            catch (ArgumentException exception)
            {
                return ValidationProblem("Cari vergi/kimlik isteği geçersiz.", exception.Message);
            }
            catch (UnauthorizedAccessException)
            {
                return Results.Problem(statusCode: StatusCodes.Status403Forbidden);
            }

            ApplyReplayHeaders(context, execution);
            return ToTaxIdentityHttpResult(execution.Response);
        })
            .RequireCompanyContext()
            .RequireAuthorization(ErpPermissions.CounterpartyPartiesRead)
            .RequireAuthorization(permission)
            .RequiresNonEmptyGuidPathParameter("partyId")
            .WithName(name)
            .WithIdempotencyContract(StatusCodes.Status204NoContent, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .Accepts<TCommand>("application/json")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesErpBadRequest(takesNumber
                ? [CounterpartyProblemCodesV1.ValidationFailed, CounterpartyProblemCodesV1.CommandMetadataInvalid,
                    CounterpartyProblemCodesV1.TaxIdentityInvalid]
                : [CounterpartyProblemCodesV1.ValidationFailed, CounterpartyProblemCodesV1.CommandMetadataInvalid])
            .ProducesErpUnsupportedMediaType()
            .ProducesErpNotFound(CounterpartyProblemCodesV1.NotFound)
            .ProducesErpConflict([.. TaxIdentityCommon409Codes, .. own409Codes])
            .ProducesErpAuthenticatedProblems();
    }

    /// <summary>
    /// The stored answer as HTTP. The version conflict carries no <c>conflict</c> member: an Int64 version must not
    /// travel as a JavaScript number, and the fresh GET supplies the current version as text.
    /// </summary>
    private static IResult ToTaxIdentityHttpResult(CounterpartyCommandResponse response)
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
            CounterpartyCommandResult.AlreadyLinked => throw new InvalidOperationException(
                "Vergi/kimlik komutu bağlama sonucu üretmez."),
            _ => StatusCodes.Status409Conflict,
        };
        if (response.StatusCode != expectedStatus)
        {
            throw new InvalidOperationException("Cari vergi/kimlik terminal sonucu HTTP durumuyla eşleşmiyor.");
        }

        return CounterpartyProblem(response.StatusCode, code, response.Title, response.Detail);
    }

    private static IResult TaxIdentityInvalid(string detail) => CounterpartyProblem(
        StatusCodes.Status400BadRequest,
        CounterpartyProblemCodesV1.TaxIdentityInvalid,
        "Vergi/kimlik numarası geçersiz.",
        detail);
}
