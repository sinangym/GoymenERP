using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Api.DocumentsRuntime;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Documents.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    private static void MapSupplierConfirmations(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(OrdersPath + "/{id:guid}/supplier-confirmations").WithTags("Purchasing")
            .RequireCompanyContext().RequireAuthorization(PurchaseSupplierConfirmationV1.Permission);
        group.MapGet("", async (Guid id, HttpContext http, IPurchaseSupplierConfirmationServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Keys.Any(x => x != "page") || http.Request.Query["page"].Count > 1
                || !int.TryParse(http.Request.Query["page"].FirstOrDefault() ?? "0", NumberStyles.None, CultureInfo.InvariantCulture, out var page))
                return Problem(400, "validation_failed", correlation);
            try { var result = await service.ReadAsync(id, page, token); return Results.Json(new PurchaseSupplierConfirmationPageViewV1(result.Items.Select(ConfirmationView).ToArray(), result.HasMore), PurchasingJson.Options); }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
        }).WithName("GetPurchaseSupplierConfirmationsV1").Produces<PurchaseSupplierConfirmationPageViewV1>()
            .ProducesErpBadRequest("validation_failed").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("/preview", async (Guid id, HttpContext http, IPurchaseSupplierConfirmationServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try
            {
                var request = PurchaseServiceOrderJsonV1.Read<PurchaseSupplierConfirmationPreviewRequestV1>(await ReadBodyAsync(http, token));
                return Results.Json(await service.PreviewAsync(id, request.ExpectedOrderVersion, request.Document, request.Draft, token), PurchasingJson.Options);
            }
            catch (JsonException) { return Problem(400, "validation_failed", correlation); }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
            catch (DocumentServiceException error) { return Problem(error.Status, error.Code, correlation); }
        }).WithName("PreviewPurchaseSupplierConfirmationV1").Accepts<PurchaseSupplierConfirmationPreviewRequestV1>("application/json")
            .Produces<PurchaseSupplierConfirmationProofV1>().ProducesErpBadRequest("validation_failed").ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict").ProducesErpUnprocessableEntity("supplier_confirmation_source_unsupported")
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("", (Guid id, HttpContext http, IPurchaseSupplierConfirmationServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync<RecordPurchaseSupplierConfirmationV1, PurchaseSupplierConfirmationWriteViewV1>(http, correlation,
                PurchaseServiceOrderJsonV1.Read<RecordPurchaseSupplierConfirmationV1>, async (request, metadata) =>
                {
                    try
                    {
                        var response = await service.RecordAsync(id, request, metadata, token);
                        if (response.IsReplay) ApplyReplayHeaders(http, response.OriginalCorrelationId);
                        return new(ConfirmationView(response.Record), response.IsReplay, response.OriginalCorrelationId);
                    }
                    catch (DocumentServiceException error) { throw new PurchasingServiceException(error.Status, error.Code); }
                }, token);
        }).WithName("RecordPurchaseSupplierConfirmationV1").Accepts<RecordPurchaseSupplierConfirmationV1>("application/json")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus).Produces<PurchaseSupplierConfirmationWriteViewV1>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("supplier_confirmation_source_unsupported").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("/draft-source", (Guid id, HttpContext http, PurchaseSupplierConfirmationDocumentBridge bridge,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync<PurchaseSupplierConfirmationSourceRequestV1, DocumentUploadResponse>(http, correlation,
                PurchaseServiceOrderJsonV1.Read<PurchaseSupplierConfirmationSourceRequestV1>, async (request, metadata) =>
                {
                    try
                    {
                        var response = await bridge.AdmitAsync(id, request.Draft,
                            new(metadata.IdempotencyKey, metadata.CorrelationId, metadata.CausationId), token);
                        if (response.IsReplay) ApplyReplayHeaders(http, response.OriginalCorrelationId);
                        return response;
                    }
                    catch (DocumentServiceException error) { throw new PurchasingServiceException(error.Status, error.Code); }
                }, token);
        }).WithName("AdmitPurchaseSupplierConfirmationDraftSourceV1").Accepts<PurchaseSupplierConfirmationSourceRequestV1>("application/json")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<DocumentUploadResponse>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict("version_conflict", DocumentProblemCodesV1.SameKeyPayloadMismatch, DocumentProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("supplier_confirmation_source_unsupported", DocumentProblemCodesV1.ContentRejected, DocumentProblemCodesV1.NotScanned)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
    private static PurchaseSupplierConfirmationViewV1 ConfirmationView(PurchaseSupplierConfirmation value) => new(value.Id, value.CompanyId,
        value.OrderId, value.OrderVersion.ToString(CultureInfo.InvariantCulture), value.SupplierPartyId, value.DocumentId, value.DocumentVersion,
        value.DocumentSha256, value.DraftAnswerId, value.DraftAnswerSha256, value.RecordedBy, value.RecordedAtUtc);
}
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseSupplierConfirmationPreviewRequestV1(string ExpectedOrderVersion, PurchaseSupplierConfirmationDocumentV1 Document,
    PurchaseSupplierConfirmationDraftV1? Draft = null);
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PurchaseSupplierConfirmationSourceRequestV1(PurchaseSupplierConfirmationDraftV1 Draft);
public sealed record PurchaseSupplierConfirmationViewV1(Guid Id, Guid CompanyId, Guid OrderId, string OrderVersion, Guid SupplierPartyId,
    Guid DocumentId, int DocumentVersion, string DocumentSha256, Guid? DraftAnswerId, string? DraftAnswerSha256, string RecordedBy, DateTimeOffset RecordedAtUtc);
public sealed record PurchaseSupplierConfirmationPageViewV1(IReadOnlyList<PurchaseSupplierConfirmationViewV1> Items, bool HasMore);
public sealed record PurchaseSupplierConfirmationWriteViewV1(PurchaseSupplierConfirmationViewV1 Record, bool IsReplay, string OriginalCorrelationId);
