using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    public const string UnorderedServiceControlsPath = "/api/v1/purchasing/unordered-service-controls";
    public static IEndpointRouteBuilder MapPurchaseUnorderedServiceControlEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(UnorderedServiceControlsPath).WithTags("Purchasing").RequireCompanyContext()
            .RequireAuthorization(PurchaseUnorderedServiceControlContractV1.Permission);
        group.MapGet("/{acceptanceId:guid}/{lineId:guid}", async (Guid acceptanceId, Guid lineId, HttpContext http,
            [FromServices] IPurchaseUnorderedServiceControlV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try
            {
                var value = await service.ReadRecordedAsync(acceptanceId, lineId, token);
                return value is null ? Results.NoContent() : Results.Json(PurchaseUnorderedServiceControlWireV1.Record(value), PurchasingJson.Options);
            }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
        }).WithName("GetPurchaseUnorderedServiceControlV1").Produces<PurchaseUnorderedServiceControlRecordViewV1>().Produces(204)
            .ProducesErpBadRequest("validation_failed").ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("purchasing_unordered_service_source_unavailable").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("/preview", async (HttpContext http, [FromServices] IPurchaseUnorderedServiceControlV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try
            {
                var subject = ReadServiceControlSubject(await ReadBodyAsync(http, token));
                return Results.Json(PurchaseUnorderedServiceControlWireV1.Preview(await service.ReadPreviewAsync(subject, token)), PurchasingJson.Options);
            }
            catch (JsonException) { return Problem(400, "validation_failed", correlation); }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
        }).WithName("PreviewPurchaseUnorderedServiceControlV1").Accepts<PurchaseUnorderedServiceControlSubjectV1>("application/json")
            .Produces<PurchaseUnorderedServiceControlPreviewV1>().ProducesErpBadRequest("validation_failed").ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("purchasing_unordered_service_source_unavailable").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("", (HttpContext http, [FromServices] IPurchaseUnorderedServiceControlV1 service, ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync<RecordPurchaseUnorderedServiceControlV1, PurchaseUnorderedServiceControlWriteViewV1>(http, correlation,
                ReadServiceControlRequest, async (request, metadata) =>
                {
                    var result = await service.RecordAsync(request, metadata, token);
                    if (result.IsReplay) ApplyReplayHeaders(http, result.OriginalCorrelationId);
                    return new(PurchaseUnorderedServiceControlWireV1.Record(result.Record), result.IsReplay, result.OriginalCorrelationId);
                }, token);
        }).WithName("RecordPurchaseUnorderedServiceControlV1").Accepts<RecordPurchaseUnorderedServiceControlV1>("application/json")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseUnorderedServiceControlWriteViewV1>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("purchasing_unordered_service_source_unavailable").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        return endpoints;
    }
    private static PurchaseUnorderedServiceControlSubjectV1 ReadServiceControlSubject(string text)
    {
        var value = PurchaseServiceOrderJsonV1.Read<PurchaseUnorderedServiceControlSubjectV1>(text);
        if (!PurchaseUnorderedServiceControlContractV1.Valid(value)) throw new JsonException(); return value;
    }
    private static RecordPurchaseUnorderedServiceControlV1 ReadServiceControlRequest(string text)
    {
        var value = PurchaseServiceOrderJsonV1.Read<RecordPurchaseUnorderedServiceControlV1>(text);
        if (!PurchaseUnorderedServiceControlContractV1.Valid(value)) throw new JsonException(); return value;
    }

}

public sealed record PurchaseUnorderedServiceControlPreviewV1(Guid CompanyId, Guid AcceptanceId, Guid AcceptanceLineId,
    string AcceptanceVersion, Guid ServiceTypeId, string ServiceTypeVersion, Guid UnitId, string UnitCode,
    Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string Quantity, DateOnly BusinessDate,
    DateTimeOffset OccurredAtUtc, string RecordedBy, Guid DocumentId, string DocumentVersion, string DocumentSha256,
    string SourceLineId, string? OccurrenceReason);
public sealed record PurchaseUnorderedServiceControlRecordViewV1(string Version, RecordPurchaseUnorderedServiceControlV1 Request,
    PurchaseUnorderedServiceControlPreviewV1 Facts, string ControlledBy, DateTimeOffset ControlledAtUtc);
public sealed record PurchaseUnorderedServiceControlWriteViewV1(PurchaseUnorderedServiceControlRecordViewV1 Record, bool IsReplay, string OriginalCorrelationId);
internal static class PurchaseUnorderedServiceControlWireV1
{
    public static PurchaseUnorderedServiceControlPreviewV1 Preview(PurchaseUnorderedServiceControlFactsV1 value)
    {
        var occurrence = value.Occurrence; var source = occurrence.Source;
        var service = (PurchaseUnorderedServiceSubjectV1)source.Subject;
        return new(source.CompanyId, source.AcceptanceId, source.AcceptanceLineId, Text(source.Version), service.ServiceTypeId,
            service.ServiceTypeVersion, source.UnitId, value.UnitProfile.UnitCode, occurrence.UnitProfile.ProfileId,
            Text(occurrence.UnitProfile.Version), value.UnitProfile.Scale, source.AcceptedQuantity, source.Declaration!.BusinessDate,
            source.OccurredAtUtc, occurrence.RecordedBy, source.Evidence.DocumentId, Text(source.Evidence.DocumentVersion), source.Evidence.Sha256,
            source.Evidence.SourceLineId, source.Declaration.Reason);
    }
    public static PurchaseUnorderedServiceControlRecordViewV1 Record(PurchaseUnorderedServiceControlRecordV1 value) =>
        new(Text(value.Version), value.Request, Preview(value.Facts), value.ControlledBy, value.ControlledAtUtc);
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
}
