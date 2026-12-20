using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// İP-17 / K1 (FNS-D138, FNS-D200): the Mikro export core over HTTP. Format-independent: the batch answers the canonical
/// document and its SHA-256; the Mikro file writer comes in a later slice. Every write is an idempotent K3 command
/// (Idempotency-Key, replay headers, 409 refusals recorded under the key); 401/403/404/503 are code-less.
/// </summary>
public static partial class AccountingEndpoints
{
    private const string MikroExportPath = "/api/v1/accounting/mikro-export";

    private static readonly string[] MikroExportConflictCodes =
    [
        AccountingStoreCodes.ConcurrentChange, AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict,
    ];

    public static IEndpointRouteBuilder MapAccountingMikroExportV1(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(MikroExportPath).RequireCompanyContext().WithTags("Accounting");

        group.MapGet("/owners", async (HttpContext http, AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Count != 0) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, await service.ListOwnersAsync(token), null);
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Read).WithName("ListAccountingMikroExportOwnersV1")
            .Produces<AccountingMikroExportOwnerListV1>().WithMikroExportProblems();

        group.MapPost("/owners", async (HttpContext http, AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<SetAccountingMikroExportOwnerRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.SetOwnerAsync(input, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.OwnersManage).WithName("SetAccountingMikroExportOwnerV1")
            .Accepts<SetAccountingMikroExportOwnerRequestV1>("application/json").Produces<AccountingMikroExportOwnerViewV1>()
            .WithIdempotencyContract(200, 409).WithMikroExportProblems(conflicts: MikroExportConflictCodes);

        group.MapGet("/rows", async (string? status, int? offset, HttpContext http, AccountingMikroExportServiceV1 service,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Keys.Any(name => name is not ("status" or "offset"))
                || http.Request.Query["status"].Count > 1 || http.Request.Query["offset"].Count > 1)
                return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, await service.ListRowsAsync(status, offset ?? 0, token), null);
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Read).WithName("ListAccountingMikroExportRowsV1")
            .Produces<AccountingMikroExportRowPageV1>().WithMikroExportProblems();

        // İP-17 K1c: rows of one status with what is missing and who completes it (read only; the Cari and the accounts are
        // shown only to holders of their own read permissions).
        group.MapGet("/row-details", async (string? status, int? offset, HttpContext http, AccountingMikroExportServiceV1 service,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Keys.Any(name => name is not ("status" or "offset"))
                || http.Request.Query["status"].Count > 1 || http.Request.Query["offset"].Count > 1)
                return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, await service.ListRowDetailsAsync(status, offset ?? 0, token), null);
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Read).WithName("ListAccountingMikroExportRowDetailsV1")
            .Produces<AccountingMikroExportRowDetailPageV1>().WithMikroExportProblems();

        // İP-17 K1c: one row by its journal, wherever it is in the list (the return from the source lands on it).
        group.MapGet("/rows/{journalId:guid}", async (Guid journalId, HttpContext http, AccountingMikroExportServiceV1 service,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Count != 0) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, await service.ReadRowDetailAsync(journalId, token), null);
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Read).WithName("GetAccountingMikroExportRowV1")
            .Produces<AccountingMikroExportRowDetailV1>().WithMikroExportProblems(notFound: true);

        // İP-17 K1c: evaluate one open (Ready/Queued) row again after its missing data was completed at the source.
        group.MapPost("/rows/{journalId:guid}/reevaluation", async (Guid journalId, HttpContext http,
            AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<ReevaluateAccountingMikroExportRowRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.ReevaluateAsync(journalId, input, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("ReevaluateAccountingMikroExportRowV1")
            .Accepts<ReevaluateAccountingMikroExportRowRequestV1>("application/json").Produces<AccountingMikroExportRowViewV1>()
            .WithIdempotencyContract(200, 409).WithMikroExportProblems(notFound: true,
                conflicts: [.. MikroExportConflictCodes, AccountingMikroExportCodesV1.StateConflict]);

        // One preparation step; afterJournalId is the previous step's nextAfterJournalId (keyset cursor, in the key's hash).
        group.MapPost("/rows/preparation", async (Guid? afterJournalId, HttpContext http, AccountingMikroExportServiceV1 service,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Keys.Any(name => name != "afterJournalId") || http.Request.Query["afterJournalId"].Count > 1
                || http.Request.ContentLength is > 0)
                return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.PrepareAsync(afterJournalId, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("PrepareAccountingMikroExportRowsV1")
            .Produces<AccountingMikroExportPrepareResultV1>().WithIdempotencyContract(200, 409)
            .WithMikroExportProblems(conflicts: [AccountingStoreCodes.ConcurrentChange, AccountingApiCodes.IdempotencyConflict]);

        group.MapPost("/rows/mikro-numbers", async (HttpContext http, AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<RecordAccountingMikroExportNumbersRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.RecordNumbersAsync(input, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("RecordAccountingMikroExportNumbersV1")
            .Accepts<RecordAccountingMikroExportNumbersRequestV1>("application/json").Produces<AccountingMikroExportRowListV1>()
            .WithIdempotencyContract(200, 409).WithMikroExportProblems(notFound: true,
                conflicts: [.. MikroExportConflictCodes, AccountingMikroExportCodesV1.NumberTaken, AccountingMikroExportCodesV1.StateConflict]);

        group.MapPost("/rows/{journalId:guid}/mikro-number-correction", async (Guid journalId, HttpContext http,
            AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<CorrectAccountingMikroExportNumberRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.CorrectNumberAsync(journalId, input, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("CorrectAccountingMikroExportNumberV1")
            .Accepts<CorrectAccountingMikroExportNumberRequestV1>("application/json").Produces<AccountingMikroExportRowViewV1>()
            .WithIdempotencyContract(200, 409).WithMikroExportProblems(notFound: true,
                conflicts: [.. MikroExportConflictCodes, AccountingMikroExportCodesV1.NumberTaken, AccountingMikroExportCodesV1.StateConflict]);

        group.MapPost("/rows/{journalId:guid}/rejection", async (Guid journalId, HttpContext http,
            AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<RejectAccountingMikroExportRowRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.RejectAsync(journalId, input, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("RejectAccountingMikroExportRowV1")
            .Accepts<RejectAccountingMikroExportRowRequestV1>("application/json").Produces<AccountingMikroExportRowViewV1>()
            .WithIdempotencyContract(200, 409).WithMikroExportProblems(notFound: true,
                conflicts: [.. MikroExportConflictCodes, AccountingMikroExportCodesV1.StateConflict]);

        group.MapPost("/rows/{journalId:guid}/repreparation", async (Guid journalId, HttpContext http,
            AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<ReprepareAccountingMikroExportRowRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.ReprepareAsync(journalId, input, key, token));
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("ReprepareAccountingMikroExportRowV1")
            .Accepts<ReprepareAccountingMikroExportRowRequestV1>("application/json").Produces<AccountingMikroExportRowViewV1>()
            .WithIdempotencyContract(200, 409).WithMikroExportProblems(notFound: true,
                conflicts: [.. MikroExportConflictCodes, AccountingMikroExportCodesV1.StateConflict]);

        group.MapPost("/batches", async (HttpContext http, AccountingMikroExportServiceV1 service, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            var input = await CorrectionBody<CreateAccountingMikroExportBatchRequestV1>(http, token);
            if (input is null) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return await WriteAsync(http, key => service.CreateBatchAsync(input, key, token),
                batch => $"{MikroExportPath}/batches/{batch.BatchId:D}");
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Manage).WithName("CreateAccountingMikroExportBatchV1")
            .Accepts<CreateAccountingMikroExportBatchRequestV1>("application/json")
            .Produces<AccountingMikroExportBatchViewV1>(StatusCodes.Status201Created)
            .WithIdempotencyContract(201, 409).WithMikroExportProblems(notFound: true,
                conflicts: [.. MikroExportConflictCodes, AccountingMikroExportCodesV1.BatchExists, AccountingMikroExportCodesV1.RowNotReady,
                    AccountingMikroExportCodesV1.StateConflict]);

        group.MapGet("/batches/{batchId:guid}", async (Guid batchId, HttpContext http, AccountingMikroExportServiceV1 service,
            CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            if (http.Request.Query.Count != 0) return Problem(400, AccountingApiCodes.RequestInvalid, "request");
            return ToHttpResult(http, await service.ReadBatchAsync(batchId, token), null);
        }).RequireAuthorization(AccountingMikroExportPermissionNamesV1.Read).WithName("GetAccountingMikroExportBatchV1")
            .Produces<AccountingMikroExportBatchViewV1>().WithMikroExportProblems(notFound: true);

        return endpoints;
    }

    private static RouteHandlerBuilder WithMikroExportProblems(this RouteHandlerBuilder builder, bool notFound = false,
        string[]? conflicts = null)
    {
        builder.ProducesErpBadRequest(BadRequestCodes).AllowsCodeLessErpBadRequestBody().ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();
        if (conflicts is not null) builder.ProducesErpConflict([.. conflicts.Distinct().Order(StringComparer.Ordinal)]);
        return notFound ? builder.ProducesErpCodeLessNotFound() : builder;
    }
}
