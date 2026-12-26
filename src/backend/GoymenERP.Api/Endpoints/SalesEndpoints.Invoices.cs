using System.Text;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Api.SalesRuntime;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Localization;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// S5 API-32 (Satış hazırlık planı v1 §3.3; Fatura çekirdeği 1): the sales invoice draft routes over
/// <see cref="ISalesInvoiceService"/>. The route binds only the server context and the strict body; the service decides
/// (authority first, replay, owners, calculator, one save). The draft routes' wire rules apply unchanged: exactly one canonical
/// <c>Idempotency-Key</c> (else 400 <c>command_metadata_invalid</c>), JSON only (415), the strict body (400
/// <c>validation_failed</c>), 201 + <c>Location</c>, the replay headers on the same key again (ADR-011 §4), another company's
/// invoice 404, and every 401/403/404/503 code-less. A share set that cannot be invoiced now is 409 <c>invoice_not_ready</c>
/// with one field error per reason.
/// </summary>
public static partial class SalesEndpoints
{
    public const string InvoicesPath = SalesInvoiceApiV1.InvoicesPath;
    private static readonly HashSet<string> InvoiceListQueryNames = new(["pageSize", "cursor"], StringComparer.Ordinal);
    private static readonly HashSet<string> ServiceLineCandidateQueryNames = new(["companyAccountId", "cursor"], StringComparer.Ordinal);
    private static readonly HashSet<string> InvoiceExportQueryNames = new(["format", "from", "to"], StringComparer.Ordinal);

    private static void MapInvoiceEndpoints(IEndpointRouteBuilder endpoints)
    {
        var invoices = endpoints.MapGroup(InvoicesPath)
            .WithTags("Sales")
            .RequireAuthorization()
            .RequireCompanyContext();

        invoices.MapPost("/", async (
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, SalesDraftProblemCodesV1.CommandMetadataInvalid, correlation);
            }

            if (!httpContext.Request.HasJsonContentType())
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            CreateSalesInvoiceRequest request;
            try
            {
                using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
                request = SalesInvoiceJson.ReadCreate(await reader.ReadToEndAsync(cancellationToken));
            }
            catch (JsonException)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                var result = await service.CreateInvoiceAsync(request,
                    new SalesCommandMetadata(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow),
                    cancellationToken);
                if (result.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                }

                httpContext.Response.Headers.Location =
                    $"{httpContext.Request.Scheme}://{httpContext.Request.Host}{httpContext.Request.PathBase}{InvoicesPath}/{result.Invoice.Id:D}";
                return Results.Json(result.Invoice, SalesDraftJson.Options, statusCode: SalesInvoiceApiV1.CreatedStatus);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }
        })
            .WithName("CreateSalesInvoiceV1")
            .WithIdempotencyContract(SalesInvoiceApiV1.CreatedStatus)
            .Accepts<CreateSalesInvoiceRequest>("application/json")
            .Produces<SalesInvoiceDetailView>(SalesInvoiceApiV1.CreatedStatus)
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(SalesInvoiceProblemCodesV1.InvoiceNotReady, SalesDraftProblemCodesV1.SameKeyPayloadMismatch,
                SalesDraftProblemCodesV1.ConcurrentChange, SalesInvoiceProblemCodesV1.ServiceLineOverInvoiced)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // B2c-3 (SINAN-CEVAP #1189 7592231410): the service (HZM) order lines of one customer account ready to invoice without a
        // dispatch note. A read under `sales.invoices.read`; exactly one `companyAccountId` and at most one `cursor` (the previous
        // page's `nextCursor`), else 400 (a foreign or stale cursor: 400 `invalid_cursor`); no amount is answered.
        invoices.MapGet("/service-line-candidates", async (
            [FromQuery] string? companyAccountId,
            [FromQuery] string? cursor,
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!HasOnlySingleQuery(httpContext.Request.Query, ServiceLineCandidateQueryNames, ["companyAccountId"])
                || !Guid.TryParseExact(companyAccountId, "D", out var accountId) || accountId == Guid.Empty
                || cursor is { Length: 0 or > MaximumCursorLength })
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetServiceLineCandidatesAsync(accountId, cursor, cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }
        })
            .WithName("GetSalesInvoiceServiceLineCandidatesV1")
            .Produces<SalesInvoiceServiceLineCandidatesResponse>()
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        invoices.MapSalesInvoiceListExport();
        invoices.MapGet("/", async (
            [FromQuery] int? pageSize,
            [FromQuery] string? cursor,
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!HasOnlySingleQuery(httpContext.Request.Query, InvoiceListQueryNames, Array.Empty<string>())
                || pageSize is < 1 or > SalesInvoiceApiV1.MaximumPageSize || cursor is { Length: 0 or > MaximumCursorLength })
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetInvoicesAsync(
                    new SalesInvoiceListQuery(pageSize ?? SalesInvoiceApiV1.DefaultPageSize, cursor), cancellationToken),
                    SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }
        })
            .WithName("GetSalesInvoicesV1")
            .Produces<SalesInvoiceListResponse>()
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // API-34 (SAT-D236, SAT-D244, SAT-D248): the finalised invoices of a business-day range as one workbook for Accounting.
        // A read (no Idempotency-Key, nothing written, stored nowhere); exactly one `format`, `from` and `to` (yyyy-MM-dd), else 400.
        // Under `sales.invoices.export` AND the price read (the file is prices; SAT-D238 (3): without it 403, never a price-less
        // file). More than the technical bound is 422 `sales_invoice_export_too_large` (nothing is cut). A missing text or an
        // answer the composer cannot write faithfully is a code-less 503.
        invoices.MapGet("/export", async (
            [FromQuery] string? format,
            [FromQuery] string? from,
            [FromQuery] string? to,
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            [FromServices] IStringLocalizer<SalesInvoiceExportWorkbookComposer> texts,
            [FromServices] ILogger<SalesInvoiceExportWorkbookComposer> logger,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!HasOnlySingleQuery(httpContext.Request.Query, InvoiceExportQueryNames, ["format", "from", "to"])
                || !TryReportDate(from, out var fromDate) || !TryReportDate(to, out var toDate)
                || fromDate is null || toDate is null)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            SalesInvoiceExportV1 export;
            try
            {
                export = await service.ExportInvoicesAsync(new SalesInvoiceExportQuery(format, fromDate.Value, toDate.Value),
                    cancellationToken);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }

            byte[] content;
            string fileName;
            try
            {
                (content, fileName) = new SalesInvoiceExportWorkbookComposer(texts).Compose(export);
            }
            catch (Exception exception) when (exception is InvalidOperationException or ArgumentException or FormatException)
            {
                // The log names the composer's own rule text only; a framework message could carry a cell value, so it is not logged.
                logger.LogWarning(
                    "Sales invoice export was not written. Reason={Reason} CorrelationId={CorrelationId}",
                    exception is InvalidOperationException ? exception.Message : "value_not_writable",
                    correlation.IsResolved ? correlation.CorrelationId : null);
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            // An attachment of the stated type only, never sniffed or rendered as a page of this origin.
            var headers = httpContext.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers.ContentSecurityPolicy = "default-src 'none'; sandbox";
            return Results.File(content, SalesInvoiceApiV1.XlsxMediaType, fileName);
        })
            .WithName("ExportSalesInvoicesV1")
            .Produces<Stream>(StatusCodes.Status200OK, SalesInvoiceApiV1.XlsxMediaType)
            .ProducesErpBadRequest("validation_failed")
            .ProducesErpUnprocessableEntity(SalesInvoiceProblemCodesV1.ExportTooLarge)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        invoices.MapGet("/{id:guid}", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetInvoiceAsync(id, cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }
        })
            .WithName("GetSalesInvoiceV1")
            .Produces<SalesInvoiceDetailView>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // API-33: the state commands. The strict body `{expectedVersion}` (+ `reason` on the rejection, + `reason` and
        // `acknowledgePaymentAllocationLift` on the cancellation); 200 with the invoice after the command, and 200 + replay headers
        // for the same key again (ADR-011 §4); a stale version, a wrong state or a self-approval is the key's recorded 409 (§7).
        MapInvoiceCommand<SalesDraftStateCommandRequest>(invoices, "submission", "SubmitSalesInvoiceV1", SalesInvoiceStateJson.ReadVersionOnly,
            (service, id, body, metadata, cancellationToken) => service.SubmitInvoiceAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [], extraConflictCodes: [SalesInvoiceProblemCodesV1.ExportCustomerBlocked, SalesInvoiceProblemCodesV1.CustomerCountryMissing,
                SalesInvoiceProblemCodesV1.CustomerCountryUnreadable]);
        MapInvoiceCommand<SalesDraftStateCommandRequest>(invoices, "approval", "ApproveSalesInvoiceV1", SalesInvoiceStateJson.ReadVersionOnly,
            (service, id, body, metadata, cancellationToken) => service.ApproveInvoiceAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [], extraConflictCodes: [SalesInvoiceProblemCodesV1.SelfApproval, SalesInvoiceProblemCodesV1.ExportCustomerBlocked, SalesInvoiceProblemCodesV1.CustomerCountryMissing,
                SalesInvoiceProblemCodesV1.CustomerCountryUnreadable]);
        MapInvoiceCommand<SalesDraftStateCommandRequest>(invoices, "rejection", "RejectSalesInvoiceV1", SalesInvoiceStateJson.ReadWithReason,
            (service, id, body, metadata, cancellationToken) => service.RejectInvoiceAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [SalesRuleCodes.ApprovalReasonTooLong], extraConflictCodes: [SalesInvoiceProblemCodesV1.SelfApproval]);
        MapInvoiceCommand<CancelSalesInvoiceRequest>(invoices, "cancellation", "CancelSalesInvoiceV1", SalesInvoiceStateJson.ReadCancel,
            (service, id, body, metadata, cancellationToken) => service.CancelInvoiceAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [SalesRuleCodes.ApprovalReasonTooLong], extraConflictCodes: []);
        // API-35: the official match of an approved invoice. The strict body `{expectedVersion, officialInvoiceNo, ettn,
        // approveDifference?, differenceReason?}`; 200 with the invoice and its match. A document the provider does not know, a
        // customer/currency mismatch and a TL difference beyond the tolerance without an approval are 409s that are NOT recorded under
        // the key (the data may change); the rest of the 409s are the key's recorded answer. 503 while the provider is unavailable.
        MapInvoiceCommand<MatchSalesInvoiceRequest>(invoices, "external-match", "MatchSalesInvoiceV1", SalesInvoiceStateJson.ReadMatch,
            (service, id, body, metadata, cancellationToken) => service.MatchInvoiceAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [SalesInvoiceProblemCodesV1.DifferenceReasonRequired, SalesInvoiceProblemCodesV1.DifferenceNotApplicable],
            extraConflictCodes:
            [
                SalesInvoiceProblemCodesV1.SelfApproval, SalesInvoiceProblemCodesV1.OfficialDocumentNotFound,
                SalesInvoiceProblemCodesV1.OfficialMatchMismatch, SalesInvoiceProblemCodesV1.DifferenceApprovalRequired,
                SalesInvoiceProblemCodesV1.OfficialDocumentAlreadyMatched,
            ]);
        // API-36: the finalisation of a matched invoice (permission `sales.invoices.finalize`). The strict body `{expectedVersion}`; 200 with
        // the invoice, its finalisation ledger and the instalment plan. The Finance hand-off follows the commit (SAT-D208): a refused or
        // unavailable Finance leaves the ledger waiting, never the invoice un-finalised. A missing match is a 409 that is NOT recorded under
        // the key; the rest of the 409s are the key's recorded answer. The re-drive is its own command with its own key.
        MapInvoiceCommand<SalesDraftStateCommandRequest>(invoices, "finalization", "FinalizeSalesInvoiceV1", SalesInvoiceStateJson.ReadVersionOnly,
            (service, id, body, metadata, cancellationToken) => service.FinalizeInvoiceAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [SalesInvoiceProblemCodesV1.InstalmentFunctionalInvalid],
            extraConflictCodes: [SalesInvoiceProblemCodesV1.MatchRequired, SalesInvoiceProblemCodesV1.MatchDifferenceOpen,
                SalesInvoiceProblemCodesV1.MatchSourceProofRequired]);
        MapInvoiceCommand<SalesDraftStateCommandRequest>(invoices, "finance-admission", "ResendSalesInvoiceFinanceAdmissionV1",
            SalesInvoiceStateJson.ReadVersionOnly,
            (service, id, body, metadata, cancellationToken) => service.ResendFinanceAdmissionAsync(id, body, metadata, cancellationToken),
            unprocessableCodes: [], extraConflictCodes: []);
    }

    /// <summary>
    /// API-09: <c>GET /api/v1/sales/drafts/{id}/invoices</c> — the order's "Faturalar" tab under <c>sales.drafts.read</c>; no amount
    /// is answered. Another company's order is code-less 404.
    /// </summary>
    private static void MapDraftInvoices(RouteGroupBuilder drafts)
    {
        drafts.MapGet("/{id:guid}/invoices", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetDraftInvoicesAsync(id, cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return DraftProblem(exception, correlation);
            }
        })
            .WithName("GetSalesOrderDraftInvoicesV1")
            .Produces<SalesDraftInvoicesResponse>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static void MapInvoiceCommand<TBody>(RouteGroupBuilder invoices, string segment, string name, Func<string, TBody> read,
        Func<ISalesInvoiceService, Guid, TBody, SalesCommandMetadata, CancellationToken, Task<SalesInvoiceCommandResult>> command,
        string[] unprocessableCodes, string[] extraConflictCodes)
        where TBody : notnull
    {
        var route = invoices.MapPost($"/{{id:guid}}/{segment}", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesInvoiceService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, SalesDraftProblemCodesV1.CommandMetadataInvalid, correlation);
            }

            if (!httpContext.Request.HasJsonContentType())
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            TBody body;
            try
            {
                using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
                body = read(await reader.ReadToEndAsync(cancellationToken));
            }
            catch (JsonException)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                var result = await command(service, id, body,
                    new SalesCommandMetadata(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow),
                    cancellationToken);
                if (result.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                }

                return Results.Json(result.Invoice, SalesDraftJson.Options, statusCode: SalesInvoiceApiV1.CommandStatus);
            }
            catch (SalesDraftServiceException exception)
            {
                return RequestProblem(httpContext, exception, correlation);
            }
        })
            .WithName(name)
            .WithIdempotencyContract(SalesInvoiceApiV1.CommandStatus, StatusCodes.Status409Conflict)
            .Accepts<TBody>("application/json")
            .Produces<SalesInvoiceDetailView>(SalesInvoiceApiV1.CommandStatus)
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict([SalesDraftProblemCodesV1.VersionConflict, SalesDraftProblemCodesV1.StateConflict,
                SalesDraftProblemCodesV1.SameKeyPayloadMismatch, SalesDraftProblemCodesV1.ConcurrentChange, .. extraConflictCodes])
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        if (unprocessableCodes.Length > 0)
        {
            route.ProducesErpUnprocessableEntity(unprocessableCodes);
        }
    }
}
