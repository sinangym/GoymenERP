using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class PurchasingEndpoints
{
    public const string UnorderedCommercialReviewsPath = "/api/v1/purchasing/unordered-commercial-reviews";
    private static void MapUnorderedCommercialReviews(IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(UnorderedCommercialReviewsPath).WithTags("Purchasing").RequireCompanyContext()
            .RequireAuthorization(PurchaseUnorderedCommercialReviewContractV1.Permission);
        group.MapPost("/candidates", async (HttpContext http, [FromServices] IPurchaseUnorderedCommercialReviewServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try
            {
                var request = PurchaseServiceOrderJsonV1.Read<PurchaseUnorderedCommercialCandidateRequestV1>(await ReadBodyAsync(http, token));
                var page = await service.ReadCandidatesAsync(request, token);
                return Results.Json(new PurchaseUnorderedCommercialCandidatePageViewV1(page.CompanyId, page.InvoiceId, page.InvoiceLineId,
                    page.InvoiceVersion, page.PageIndex, page.HasNext, page.Items.Select(PurchaseUnorderedCommercialWireV1.Preview).ToArray()), PurchasingJson.Options);
            }
            catch (JsonException) { return Problem(400, "validation_failed", correlation); }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
        }).WithName("GetPurchaseUnorderedCommercialCandidatesV1").Accepts<PurchaseUnorderedCommercialCandidateRequestV1>("application/json")
            .Produces<PurchaseUnorderedCommercialCandidatePageViewV1>().ProducesErpBadRequest("validation_failed").ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("purchasing_unordered_commercial_source_unavailable").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("/preview", async (HttpContext http, [FromServices] IPurchaseUnorderedCommercialReviewServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (!http.Request.HasJsonContentType()) return Results.StatusCode(415);
            if (http.Request.Query.Count != 0) return Problem(400, "validation_failed", correlation);
            try
            {
                var subject = PurchaseServiceOrderJsonV1.Read<PurchaseUnorderedCommercialReviewSubjectV1>(await ReadBodyAsync(http, token));
                return Results.Json(PurchaseUnorderedCommercialWireV1.Preview(await service.ReadPreviewAsync(subject, token)), PurchasingJson.Options);
            }
            catch (JsonException) { return Problem(400, "validation_failed", correlation); }
            catch (PurchasingServiceException error) { return Problem(http, error, correlation); }
        }).WithName("PreviewPurchaseUnorderedCommercialReviewV1").Accepts<PurchaseUnorderedCommercialReviewSubjectV1>("application/json")
            .Produces<PurchaseUnorderedCommercialPreviewV1>().ProducesErpBadRequest("validation_failed").ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("purchasing_unordered_commercial_source_unavailable").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("", (HttpContext http, [FromServices] IPurchaseUnorderedCommercialReviewServiceV1 service,
            ICorrelationContext correlation, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response);
            if (http.Request.Query.Count != 0) return Task.FromResult(Problem(400, "validation_failed", correlation));
            return MutateAsync<RecordPurchaseUnorderedCommercialReviewV1, PurchaseUnorderedCommercialWriteViewV1>(http, correlation,
                PurchaseServiceOrderJsonV1.Read<RecordPurchaseUnorderedCommercialReviewV1>, async (request, metadata) =>
                {
                    var result = await service.RecordAsync(request, metadata, token);
                    if (result.IsReplay) ApplyReplayHeaders(http, result.OriginalCorrelationId);
                    return PurchaseUnorderedCommercialWireV1.Response(result);
                }, token);
        }).WithName("RecordPurchaseUnorderedCommercialReviewV1").Accepts<RecordPurchaseUnorderedCommercialReviewV1>("application/json")
            .WithIdempotencyContract(PurchasingApiV1.MutationStatus, 409).Produces<PurchaseUnorderedCommercialWriteViewV1>(PurchasingApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", PurchasingProblemCodesV1.CommandMetadataInvalid).AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound().ProducesErpConflict("version_conflict")
            .ProducesErpUnprocessableEntity("purchasing_unordered_commercial_source_unavailable").ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
}

/// <summary>Existing invoice wire conventions: decimals and Int64 identities are exact invariant strings.
/// No projected field authorizes a general invoice/product read or creates a price benchmark.</summary>
public sealed record PurchaseUnorderedCommercialCandidatePageViewV1(Guid CompanyId, Guid InvoiceId, Guid InvoiceLineId,
    string InvoiceVersion, int PageIndex, bool HasNext, IReadOnlyList<PurchaseUnorderedCommercialPreviewV1> Items);
public sealed record PurchaseUnorderedCommercialPreviewV1(Guid CompanyId, PurchaseUnorderedCommercialInvoiceViewV1 Invoice,
    PurchaseUnorderedCommercialReceiptViewV1 Receipt,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    PurchaseUnorderedCommercialShareViewV1? Share = null);
public sealed record PurchaseUnorderedCommercialShareViewV1(string AcceptedQuantity, string MatchedQuantity);
public sealed record PurchaseUnorderedCommercialInvoiceViewV1(Guid Id, string Version, Guid LineId, Guid ProductId, string ProductVersion,
    Guid SupplierPartyId, Guid CompanyAccountId, Guid UnitId, string LinePurpose, string Quantity,
    Guid CurrencyId, Guid FunctionalCurrencyId, int MoneyScale, int FunctionalScale, string? OfficialRate,
    PurchaseInvoiceAmountsViewV1 Amounts, PurchaseInvoiceAmountsViewV1? FunctionalAmounts,
    Guid DocumentId, string DocumentVersion, string DocumentSha256, Guid Ettn, string OfficialNumber, DateOnly InvoiceDate,
    Guid UnitProfileId, string UnitProfileVersion, int QuantityScale, string PreparedBy);
public sealed record PurchaseUnorderedCommercialReceiptViewV1(Guid AcceptanceId, Guid AcceptanceLineId, string AcceptanceVersion,
    Guid ReceiptId, Guid LotId, Guid LabelId, string LabelVersion, Guid MovementId, Guid LocationId,
    Guid UnitId, Guid UnitProfileId, string UnitProfileVersion, string AcceptedQuantity, string? MeasuredQuantityKg,
    string? BaseQuantity, int? PieceCount, string OccurrencePreparedBy, string PhysicalPreparedBy);
public sealed record PurchaseUnorderedCommercialRecordViewV1(string Version, RecordPurchaseUnorderedCommercialReviewV1 Request,
    PurchaseUnorderedCommercialPreviewV1 Facts, string ReviewedBy, DateTimeOffset ReviewedAtUtc);
public sealed record PurchaseUnorderedCommercialWriteViewV1(PurchaseUnorderedCommercialRecordViewV1 Record,
    bool IsReplay, string OriginalCorrelationId);
internal static class PurchaseUnorderedCommercialWireV1
{
    public static PurchaseUnorderedCommercialPreviewV1 Preview(PurchaseUnorderedCommercialFactsV1 f)
    {
        var source = f.PhysicalReceipt.Occurrence.Source; var physical = f.PhysicalReceipt.Physical; var stock = f.PhysicalReceipt.Stock;
        var product = (PurchaseUnorderedGoodsSubjectV1)source.Subject;
        return new(f.CompanyId, new(f.InvoiceId, Text(f.InvoiceVersion), f.InvoiceLineId, f.ProductId, product.ProductVersion,
            f.SupplierPartyId, f.CompanyAccountId, f.UnitId, f.LinePurpose, Text(f.Quantity), f.CurrencyId, f.FunctionalCurrencyId,
            f.MoneyScale, f.FunctionalScale, f.OfficialRate is { } rate ? Text(rate) : null,
            Amounts(f.Amounts, f.MoneyScale), f.FunctionalAmounts is { } functional ? Amounts(functional, f.FunctionalScale) : null,
            f.OfficialSource.DocumentId, Text(f.OfficialSource.DocumentVersion), f.OfficialSource.Sha256, f.OfficialSource.Ettn,
            f.OfficialSource.OfficialNumber, f.OfficialSource.InvoiceDate, f.QuantityProof.UnitProfileId, Text(f.QuantityProof.UnitProfileVersion),
            f.QuantityProof.QuantityScale, f.InvoicePreparedBy),
            new(source.AcceptanceId, source.AcceptanceLineId, Text(source.Version), physical.ReceiptId, physical.LotId, physical.LabelId,
                stock.LabelVersion, physical.MovementId, physical.LocationId, source.UnitId, stock.UnitProfileId, Text(stock.UnitProfileVersion),
                source.AcceptedQuantity, physical.MeasuredQuantityKg, physical.BaseQuantity, physical.PieceCount,
                f.PhysicalReceipt.Occurrence.RecordedBy, f.PhysicalReceipt.RecordedBy),
            f.Share is { } share ? new(Text(share.AcceptedQuantity), Text(share.MatchedQuantity)) : null);
    }
    public static PurchaseUnorderedCommercialWriteViewV1 Response(PurchaseUnorderedCommercialReviewWriteV1 value) =>
        new(new(Text(value.Record.Version), value.Record.Request, Preview(value.Record.Facts), value.Record.ReviewedBy,
            value.Record.ReviewedAtUtc), value.IsReplay, value.OriginalCorrelationId);
    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);
    private static string Text(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    private static PurchaseInvoiceAmountsViewV1 Amounts(PurchaseInvoiceAmounts value, int scale) => new(value.Net.ToString("F" + scale, CultureInfo.InvariantCulture),
        value.Vat.ToString("F" + scale, CultureInfo.InvariantCulture), value.Withholding.ToString("F" + scale, CultureInfo.InvariantCulture),
        value.Payable.ToString("F" + scale, CultureInfo.InvariantCulture));
}
