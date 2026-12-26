using System.Text;
using System.Text.Json;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>FNS-D254: the two-person declaration that an official invoice was cancelled.</summary>
public static partial class SalesEndpoints
{
    private static void MapCancellationDeclaration(RouteGroupBuilder group, string path, SalesOfficialInvoiceKindV1 kind, string name)
    {
        var route = "/" + path + "/{id:guid}/official-cancellation-declaration";
        group.MapGet(route, async (Guid id, HttpContext context,
            [FromServices] ISalesOfficialCancellationDeclarationServiceV1 service, ICorrelationContext correlation, CancellationToken ct) =>
        {
            SetPrivateNoStore(context.Response);
            try { return Results.Json(await service.GetAsync(kind, id, ct), SalesDraftJson.Options); }
            catch (SalesDraftServiceException ex) { return DraftProblem(ex, correlation); }
        }).WithName("Get" + name + "CancellationDeclarationV1").Produces<SalesOfficialCancellationDeclarationViewV1>()
            .ProducesErpCodeLessNotFound().ProducesErpServiceUnavailable("official_cancellation_source_unavailable")
            .ProducesErpAuthenticatedProblems();

        group.MapPost(route, (Guid id, HttpContext context, [FromServices] ISalesOfficialCancellationDeclarationServiceV1 service,
                ICorrelationContext correlation, CancellationToken ct) =>
            DeclarationCommandAsync<EnterSalesOfficialCancellationDeclarationV1>(context, correlation,
                (body, metadata) => service.EnterAsync(kind, id, body, metadata, ct), ct))
            .WithName("Enter" + name + "CancellationDeclarationV1").WithIdempotencyContract(200)
            .Accepts<EnterSalesOfficialCancellationDeclarationV1>("application/json").Produces<SalesOfficialCancellationDeclarationViewV1>()
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody().ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(SalesOfficialCancellationDeclarationCodesV1.AlreadyDeclared,
                SalesOfficialCancellationDeclarationCodesV1.DateInFuture, SalesDraftProblemCodesV1.StateConflict,
                SalesDraftProblemCodesV1.SameKeyPayloadMismatch, SalesDraftProblemCodesV1.ConcurrentChange)
            .ProducesErpServiceUnavailable("official_cancellation_source_unavailable")
            .ProducesErpAuthenticatedProblems();
    }

    private static void MapCancellationDeclarationDecisions(RouteGroupBuilder group)
    {
        group.MapPost("/official-cancellation-declarations/{id:guid}/confirmation", (Guid id, HttpContext context,
                [FromServices] ISalesOfficialCancellationDeclarationServiceV1 service, ICorrelationContext correlation, CancellationToken ct) =>
            DeclarationCommandAsync<ConfirmSalesOfficialCancellationDeclarationV1>(context, correlation,
                (body, metadata) => service.ConfirmAsync(id, body, metadata, ct), ct))
            .WithName("ConfirmSalesOfficialCancellationDeclarationV1").WithIdempotencyContract(200)
            .Accepts<ConfirmSalesOfficialCancellationDeclarationV1>("application/json").Produces<SalesOfficialCancellationDeclarationViewV1>()
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody().ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(SalesInvoiceProblemCodesV1.SelfApproval, SalesDraftProblemCodesV1.VersionConflict,
                SalesDraftProblemCodesV1.StateConflict, SalesDraftProblemCodesV1.SameKeyPayloadMismatch,
                SalesDraftProblemCodesV1.ConcurrentChange)
            .ProducesErpServiceUnavailable("official_cancellation_source_unavailable")
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/official-cancellation-declarations/{id:guid}/withdrawal", (Guid id, HttpContext context,
                [FromServices] ISalesOfficialCancellationDeclarationServiceV1 service, ICorrelationContext correlation, CancellationToken ct) =>
            DeclarationCommandAsync<WithdrawSalesOfficialCancellationDeclarationV1>(context, correlation,
                (body, metadata) => service.WithdrawAsync(id, body, metadata, ct), ct))
            .WithName("WithdrawSalesOfficialCancellationDeclarationV1").WithIdempotencyContract(200)
            .Accepts<WithdrawSalesOfficialCancellationDeclarationV1>("application/json").Produces<SalesOfficialCancellationDeclarationViewV1>()
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody().ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(SalesDraftProblemCodesV1.VersionConflict, SalesDraftProblemCodesV1.StateConflict,
                SalesDraftProblemCodesV1.SameKeyPayloadMismatch, SalesDraftProblemCodesV1.ConcurrentChange)
            .ProducesErpServiceUnavailable("official_cancellation_source_unavailable")
            .ProducesErpAuthenticatedProblems();
    }

    private static readonly JsonSerializerOptions DeclarationBody = new(JsonSerializerDefaults.Web)
    {
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
    };

    private static async Task<IResult> DeclarationCommandAsync<T>(HttpContext context, ICorrelationContext correlation,
        Func<T, SalesCommandMetadata, Task<SalesOfficialCancellationDeclarationResultV1>> command, CancellationToken ct)
        where T : class
    {
        SetPrivateNoStore(context.Response);
        if (!TryReadIdempotencyKey(context.Request.Headers, out var key) || !correlation.IsResolved)
            return DraftProblem(400, SalesDraftProblemCodesV1.CommandMetadataInvalid, correlation);
        if (!context.Request.HasJsonContentType()) return Results.StatusCode(415);
        try
        {
            using var reader = new StreamReader(context.Request.Body, Encoding.UTF8);
            var body = JsonSerializer.Deserialize<T>(await reader.ReadToEndAsync(ct), DeclarationBody) ?? throw new JsonException();
            var answer = await command(body, new(key, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow));
            if (answer.IsReplay) ApplyReplayHeaders(context, answer.OriginalCorrelationId);
            return Results.Json(answer.Declaration, SalesDraftJson.Options);
        }
        catch (JsonException) { return DraftProblem(400, "validation_failed", correlation); }
        catch (SalesDraftServiceException ex) { return DraftProblem(ex, correlation); }
    }
}
