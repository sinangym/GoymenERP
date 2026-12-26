using GoymenERP.Modules.Settings.Application.Contracts.V1;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Concurrency;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Logistics.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// The loading-instruction routes (LOG-4a; the Sales draft routes' shape). The route reads nothing but
/// the server context and the wire body; <see cref="ILogisticsInstructionService"/> decides, with a
/// fresh central measurement of the Logistics permission at every fence (#276). POST create → 201 +
/// Location (and again on the same attempt, with the replay headers, ADR-011 §4); POST issue and POST
/// load → 200 with the instruction after the transition; a recorded terminal refusal (409) replays with
/// the same headers (§7). Problems carry <c>code</c>, <c>correlationId</c> and field <c>errors</c>;
/// platform 401/403/404 and every 503 stay code-less. Definite shipment and delivery use the line-scoped routes mapped below (D3, LOG-5).
/// </summary>
public static partial class LogisticsEndpoints
{
    public const string InstructionsPath = LogisticsApiV1.InstructionsPath;
    private const string IdempotencyHeaderName = LogisticsApiV1.IdempotencyHeader;
    private const int MaximumIdempotencyKeyLength = 128;
    private const int MaximumCursorLength = 8192;
    private const int MaximumStatusLength = 32;
    private static readonly HashSet<string> ListQueryNames = new(["pageSize", "cursor", "status"], StringComparer.Ordinal);
    private static readonly HashSet<string> ApprovedLinesQueryNames = new(["pageSize", "cursor"], StringComparer.Ordinal);

    public static IEndpointRouteBuilder MapLogisticsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup(InstructionsPath)
            .WithTags("Logistics")
            .RequireAuthorization()
            .RequireCompanyContext();
        group.MapLoadingInstructionListExport();

        group.MapPost("/", async (HttpContext httpContext, [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
            {
                return Problem(StatusCodes.Status400BadRequest, LogisticsProblemCodesV1.CommandMetadataInvalid, correlation);
            }

            if (!httpContext.Request.HasJsonContentType())
            {
                return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
            }

            CreateLoadingInstructionRequest request;
            try
            {
                request = LogisticsJson.ReadCreate(await ReadBodyAsync(httpContext, cancellationToken));
            }
            catch (JsonException)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                var response = await service.CreateInstructionAsync(request, Metadata(idempotencyKey, correlation), cancellationToken);
                if (response.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, response.OriginalCorrelationId);
                }

                httpContext.Response.Headers.Location =
                    $"{httpContext.Request.Scheme}://{httpContext.Request.Host}{httpContext.Request.PathBase}{InstructionsPath}/{response.Detail.Instruction.Id:D}";
                return Results.Json(response, LogisticsJson.Options, statusCode: LogisticsApiV1.CreatedStatus);
            }
            catch (LogisticsInstructionServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("CreateLoadingInstructionV1")
            .WithIdempotencyContract(LogisticsApiV1.CreatedStatus, StatusCodes.Status409Conflict)
            .Accepts<CreateLoadingInstructionRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.CreatedStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(LogisticsProblemCodesV1.AccountState, LogisticsProblemCodesV1.OrderLineState,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange,
                SalesOrderLineSerializationLockContractV1.BusyCode)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/", async ([FromQuery] int? pageSize, [FromQuery] string? cursor, [FromQuery] string? status, HttpContext httpContext,
            [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!httpContext.Request.Query.All(pair => ListQueryNames.Contains(pair.Key) && pair.Value.Count == 1)
                || pageSize is < 1 or > 100 || cursor?.Length > MaximumCursorLength || status is { Length: 0 or > MaximumStatusLength })
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetInstructionListAsync(new LoadingInstructionListQuery(pageSize ?? 50, cursor, status), cancellationToken),
                    LogisticsJson.Options);
            }
            catch (LogisticsInstructionServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetLoadingInstructionsV1")
            .Produces<LoadingInstructionListResponse>()
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // LOG-4b: the price-free picker read (Sinan §4 #66 5738113623 — the Sevkiyatçı sees orders, never prices): the APPROVED
        // sales order lines as the Sales owner projects them for loading, under the create name. No price, discount, currency or
        // payment member exists on the wire type (pinned by a contract test); a static segment, so it never reads as an instruction id.
        group.MapGet("/approved-order-lines", async ([FromQuery] int? pageSize, [FromQuery] string? cursor, HttpContext httpContext,
            [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (!httpContext.Request.Query.All(pair => ApprovedLinesQueryNames.Contains(pair.Key) && pair.Value.Count == 1)
                || pageSize is < 1 or > 100 || cursor?.Length > MaximumCursorLength)
            {
                return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetApprovedOrderLinesAsync(new LogisticsApprovedOrderLinesQuery(pageSize ?? 50, cursor), cancellationToken),
                    LogisticsJson.Options);
            }
            catch (LogisticsInstructionServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetLogisticsApprovedOrderLinesV1")
            .Produces<LogisticsApprovedOrderLinePage>()
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapGet("/{id:guid}", async (Guid id, HttpContext httpContext, [FromServices] ILogisticsInstructionService service,
            ICorrelationContext correlation, CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetInstructionDetailAsync(id, cancellationToken), LogisticsJson.Options);
            }
            catch (LogisticsInstructionServiceException exception)
            {
                return Problem(httpContext, exception, correlation);
            }
        })
            .WithName("GetLoadingInstructionV1")
            .Produces<LoadingInstructionDetailView>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // The mutations: the issue (Draft → Issued) and the load share; one canonical Idempotency-Key each, the strict
        // body, 200 with the instruction after the transition, 200 + replay headers for the same key again.
        group.MapPost("/{id:guid}/issue", (Guid id, HttpContext httpContext, [FromServices] ILogisticsInstructionService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadIssue,
                (body, metadata) => service.IssueInstructionAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("IssueLoadingInstructionV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<IssueLoadingInstructionRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange,
                LogisticsProblemCodesV1.OrderLineState, SalesOrderLineSerializationLockContractV1.BusyCode)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/loads", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadRecordLoad,
                (body, metadata) => service.RecordLoadAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("RecordLoadingInstructionLoadV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RecordLoadRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.LoadExceedsInstructed, LogisticsProblemCodesV1.LineBlocked, LogisticsProblemCodesV1.DuplicateShare,
                LogisticsPlanExcessV1.ApprovalRequired, LogisticsPlanExcessV1.Conflict,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // AT-053: the vehicle's manual weighbridge record on an issued instruction — one per instruction; the backend calculates the
        // net (WGT-001) and the signed difference to the loaded kilograms (WGT-002) as facts, with no tolerance verdict (OPEN-004).
        group.MapPost("/{id:guid}/weighings", (Guid id, HttpContext httpContext, [FromServices] ILogisticsInstructionService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadRecordWeighing,
                (body, metadata) => service.RecordWeighingAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("RecordLoadingInstructionWeighingV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RecordWeighingRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.WeighingAlreadyRecorded, LogisticsProblemCodesV1.SameKeyPayloadMismatch,
                LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.WeighingDirectionInconsistent,
                LogisticsProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // AT-055: a dispatch-note (irsaliye) DRAFT from the issued instruction's definite shipments — each line is a shipment's recorded
        // shipped quantity; a shipment already on a non-cancelled dispatch note is a recorded terminal 409.
        group.MapPost("/{id:guid}/dispatch-notes", (Guid id, HttpContext httpContext, [FromServices] ILogisticsInstructionService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadCreateDispatchNote,
                (body, metadata) => service.CreateDispatchNoteAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("CreateLoadingInstructionDispatchNoteV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<CreateDispatchNoteRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.ShipmentAlreadyDispatched, LogisticsProblemCodesV1.DuplicateDispatchNote,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.ShipmentNotFound)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // AT-055 lifecycle (user decision 2026-09-30): approve a draft (the company's next system number, in the same save), cancel a
        // draft or an approved note with a reason (never a delete; its shipments are released), and the official e-İrsaliye number
        // of an approved note (once, unique per company). Each: its own name, the instruction version, one key, one audit event.
        group.MapPost("/{id:guid}/dispatch-notes/{dispatchNoteId:guid}/approve", (Guid id, Guid dispatchNoteId, HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadApproveDispatchNote,
                (body, metadata) => service.ApproveDispatchNoteAsync(id, dispatchNoteId, body, metadata, cancellationToken), cancellationToken))
            .WithName("ApproveLoadingInstructionDispatchNoteV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<ApproveDispatchNoteRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.DispatchNoteState, LogisticsProblemCodesV1.DispatchNoteSelfApproval,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/cancel", (Guid id, HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadCancelInstruction,
                (body, metadata) => service.CancelInstructionAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("CancelLoadingInstructionV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<CancelInstructionRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.InstructionShipped, LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // LOJ-D17: the manual unload weighing (indirme tartısı) of a cancelled instruction with loaded goods — one per instruction; the
        // backend calculates the net and the signed difference to the kilograms loaded at the cancel. A difference is a warning in the
        // response and the audit record, never a refusal; no stock movement is booked. No weighbridge hardware is integrated.
        group.MapPost("/{id:guid}/close-remainder", (Guid id, HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadCancelInstruction,
                (body, metadata) => service.CloseRemainderAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("CloseLoadingInstructionRemainderV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<CancelInstructionRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // LOJ-D17: the manual unload weighing (indirme tartısı) of a cancelled instruction with loaded goods — one per instruction; the
        // backend calculates the net and the signed difference to the kilograms loaded at the cancel. A difference is a warning in the
        // response and the audit record, never a refusal; no stock movement is booked. No weighbridge hardware is integrated.
        group.MapPost("/{id:guid}/unload-weighings", (Guid id, HttpContext httpContext, [FromServices] ILogisticsInstructionService service,
                ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadRecordUnloadWeighing,
                (body, metadata) => service.RecordUnloadWeighingAsync(id, body, metadata, cancellationToken), cancellationToken))
            .WithName("RecordLoadingInstructionUnloadWeighingV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RecordUnloadWeighingRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.UnloadWeighingAlreadyRecorded, LogisticsProblemCodesV1.SameKeyPayloadMismatch,
                LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.WeighingDirectionInconsistent,
                LogisticsProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/dispatch-notes/{dispatchNoteId:guid}/cancel", (Guid id, Guid dispatchNoteId, HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadCancelDispatchNote,
                (body, metadata) => service.CancelDispatchNoteAsync(id, dispatchNoteId, body, metadata, cancellationToken), cancellationToken))
            .WithName("CancelLoadingInstructionDispatchNoteV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<CancelDispatchNoteRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.DispatchNoteState, LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/dispatch-notes/{dispatchNoteId:guid}/e-dispatch-number", (Guid id, Guid dispatchNoteId, HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsJson.ReadSetEDispatchNumber,
                (body, metadata) => service.SetEDispatchNumberAsync(id, dispatchNoteId, body, metadata, cancellationToken), cancellationToken))
            .WithName("SetLoadingInstructionDispatchNoteEDispatchNumberV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<SetEDispatchNumberRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.DispatchNoteState, LogisticsProblemCodesV1.EDispatchNumberInUse, LogisticsProblemCodesV1.SameKeyPayloadMismatch,
                LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed")
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/shipments", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] ILogisticsRealizationServiceV1 service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsRealizationJson.ReadShipment,
                (body, metadata) => service.RecordShipmentAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("RecordLoadingInstructionShipmentV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RecordShipmentRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid,
                InventoryDefiniteShipmentCodesV1.InvalidRequest, InventoryDefiniteShipmentCodesV1.InvalidVersion,
                InventoryDefiniteShipmentCodesV1.InvalidQuantity)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.LineBlocked, LogisticsProblemCodesV1.DuplicateShare,
                LogisticsRealizationCodesV1.AllocationSourceMismatch, LogisticsRealizationCodesV1.ShipmentExceedsLoaded,
                LogisticsPlanExcessV1.ApprovalRequired, LogisticsPlanExcessV1.Conflict,
                // SAT-D103 / SAT-D111 (K3-REVIEW-A P1-1 b): the Sales order line is no longer approved / no longer this source,
                // or the shipment would take the line's total shipped above the Sales owner's current loading limit.
                LogisticsProblemCodesV1.OrderLineState, LogisticsProblemCodesV1.OrderLineAggregateLimitExceeded,
                LogisticsProblemCodesV1.SameKeyPayloadMismatch, LogisticsProblemCodesV1.ConcurrentChange,
                InventoryDefiniteShipmentCodesV1.AllocationVersionConflict, InventoryDefiniteShipmentCodesV1.LabelVersionConflict,
                InventoryDefiniteShipmentCodesV1.AllocationState, InventoryDefiniteShipmentCodesV1.AllocationLabelMismatch,
                InventoryDefiniteShipmentCodesV1.AllocationInsufficient, InventoryDefiniteShipmentCodesV1.LabelNotReleasable,
                InventoryDefiniteShipmentCodesV1.PhysicalStockInsufficient, InventoryDefiniteShipmentCodesV1.OwnerNotCompany,
                InventoryDefiniteShipmentCodesV1.IdempotencyConflict, InventoryDefiniteShipmentCodesV1.ConcurrentChange,
                // STK-S27 (L-1..L-7, FNS-D30, SAT-D310, SAT-D285): the customer risk gate's terminal stops; a gate that
                // cannot be read is a code-less 503 that records nothing.
                LogisticsShipmentRiskGateCodesV1.OverLimit, LogisticsShipmentRiskGateCodesV1.CreditLimitNotSet,
                LogisticsShipmentRiskGateCodesV1.RiskUnavailable, LogisticsShipmentRiskGateCodesV1.ExceptionUsed,
                LogisticsOverDeliveryGateCodesV1.ApprovalPending, LogisticsOverDeliveryGateCodesV1.Blocked)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        group.MapPost("/{id:guid}/lines/{lineId:guid}/deliveries", (Guid id, Guid lineId, HttpContext httpContext,
                [FromServices] ILogisticsRealizationServiceV1 service, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            MutateAsync(httpContext, correlation, LogisticsRealizationJson.ReadDelivery,
                (body, metadata) => service.RecordDeliveryAsync(id, lineId, body, metadata, cancellationToken), cancellationToken))
            .WithName("RecordLoadingInstructionDeliveryV1")
            .WithIdempotencyContract(LogisticsApiV1.MutationStatus, StatusCodes.Status409Conflict)
            .Accepts<RecordDeliveryRequest>("application/json")
            .Produces<LoadingInstructionResponse>(LogisticsApiV1.MutationStatus)
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpConflict(LogisticsProblemCodesV1.VersionConflict, LogisticsProblemCodesV1.InstructionState,
                LogisticsProblemCodesV1.DuplicateShare, LogisticsRealizationCodesV1.DeliveryExceedsShipment,
                LogisticsRealizationCodesV1.ShipmentSourceInvalid, LogisticsProblemCodesV1.SameKeyPayloadMismatch,
                LogisticsProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", LogisticsProblemCodesV1.UnsupportedUnit)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        MapOperationsWork(endpoints);
        MapSalesOrderDispatchNotes(endpoints);
        return endpoints;
    }

    /// <summary>
    /// AT-055, the Sales order view's link (S-04): GET /api/v1/logistics/dispatch-notes?salesOrderId=… — the dispatch-note drafts that
    /// document shipments of that order, with only its lines, under the instruction read (the drafts are Logistics's; Sales reads
    /// none of its tables). Exactly one <c>salesOrderId</c>; any other query member is 400. Company-bound, creating nothing.
    /// </summary>
    private static void MapSalesOrderDispatchNotes(IEndpointRouteBuilder endpoints)
    {
        // The query is read by hand (not bound), so the contract's one REQUIRED uuid parameter is declared by the OpenAPI operation
        // transformer (ErpOpenApiContract, GetSalesOrderDispatchNotesV1) — never an optional string (#518 P2).
        endpoints.MapGet(LogisticsApiV1.SalesOrderDispatchNotesPath, async (HttpContext httpContext,
                [FromServices] ILogisticsInstructionService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response);
                var query = httpContext.Request.Query;
                if (query.Count != 1 || !query.TryGetValue("salesOrderId", out var values) || values.Count != 1
                    || !Guid.TryParseExact(values[0], "D", out var orderId) || orderId == Guid.Empty)
                {
                    return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
                }

                try
                {
                    return Results.Json(await service.GetSalesOrderDispatchNotesAsync(orderId, cancellationToken), LogisticsJson.Options);
                }
                catch (LogisticsInstructionServiceException exception)
                {
                    return Problem(httpContext, exception, correlation);
                }
            })
            .WithTags("Logistics")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithName("GetSalesOrderDispatchNotesV1")
            .Produces<SalesOrderDispatchNotesView>()
            .ProducesErpBadRequest("validation_failed")
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    /// <summary>
    /// AT-025: the operations work list's two SEPARATE sections — two routes, two names, two wire types (never one mixed list
    /// with a filter). GET only, price-free, company-bound (the committed company context; another company's rows are never
    /// read), creating nothing. <c>pageSize</c> 1–100 and the owner's opaque, company-bound <c>cursor</c>; any other query
    /// member is 400. The service measures each section's own name afresh (#276); platform 401/403 and every 503 are code-less.
    /// </summary>
    private static void MapOperationsWork(IEndpointRouteBuilder endpoints)
    {
        var work = endpoints.MapGroup(LogisticsOperationsWorkApiV1.BasePath)
            .WithTags("Logistics")
            .RequireAuthorization()
            .RequireCompanyContext();

        work.MapGet("/sales", ([FromQuery] int? pageSize, [FromQuery] string? cursor, HttpContext httpContext,
                [FromServices] ILogisticsOperationsWorkService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            ReadWorkAsync(httpContext, correlation, pageSize, cursor,
                query => service.GetSalesWorkAsync(query, cancellationToken)))
            .WithName("GetLogisticsSalesWorkV1")
            .Produces<LogisticsSalesWorkPage>()
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        work.MapGet("/purchase", ([FromQuery] int? pageSize, [FromQuery] string? cursor, HttpContext httpContext,
                [FromServices] ILogisticsOperationsWorkService service, ICorrelationContext correlation, CancellationToken cancellationToken) =>
            ReadWorkAsync(httpContext, correlation, pageSize, cursor,
                query => service.GetPurchaseWorkAsync(query, cancellationToken)))
            .WithName("GetLogisticsPurchaseWorkV1")
            .Produces<LogisticsPurchaseWorkPage>()
            .ProducesErpBadRequest("validation_failed", LogisticsProblemCodesV1.InvalidCursor)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static async Task<IResult> ReadWorkAsync<TPage>(HttpContext httpContext, ICorrelationContext correlation, int? pageSize, string? cursor,
        Func<LogisticsOperationsWorkQuery, Task<TPage>> read)
    {
        SetPrivateNoStore(httpContext.Response);
        if (!httpContext.Request.Query.All(pair => ApprovedLinesQueryNames.Contains(pair.Key) && pair.Value.Count == 1)
            || pageSize is < 1 or > 100 || cursor?.Length > MaximumCursorLength)
        {
            return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
        }

        try
        {
            return Results.Json(await read(new LogisticsOperationsWorkQuery(pageSize ?? 50, cursor)), LogisticsJson.Options);
        }
        catch (LogisticsInstructionServiceException exception)
        {
            return Problem(httpContext, exception, correlation);
        }
    }

    private static async Task<IResult> MutateAsync<TBody>(HttpContext httpContext, ICorrelationContext correlation,
        Func<string, TBody> read, Func<TBody, LogisticsCommandMetadata, Task<LoadingInstructionResponse>> command, CancellationToken cancellationToken)
        where TBody : class
    {
        SetPrivateNoStore(httpContext.Response);
        if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var idempotencyKey) || !correlation.IsResolved)
        {
            return Problem(StatusCodes.Status400BadRequest, LogisticsProblemCodesV1.CommandMetadataInvalid, correlation);
        }

        if (!httpContext.Request.HasJsonContentType())
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        TBody body;
        try
        {
            body = read(await ReadBodyAsync(httpContext, cancellationToken));
        }
        catch (JsonException)
        {
            return Problem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
        }

        try
        {
            var response = await command(body, Metadata(idempotencyKey, correlation));
            if (response.IsReplay)
            {
                ApplyReplayHeaders(httpContext, response.OriginalCorrelationId);
            }

            return Results.Json(response, LogisticsJson.Options, statusCode: LogisticsApiV1.MutationStatus);
        }
        catch (LogisticsInstructionServiceException exception)
        {
            return Problem(httpContext, exception, correlation);
        }
    }

    private static async Task<string> ReadBodyAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8);
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static LogisticsCommandMetadata Metadata(string idempotencyKey, ICorrelationContext correlation) =>
        new(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow);

    /// <summary>Exactly one Idempotency-Key: non-blank, canonical, at most 128 characters, no comma.</summary>
    private static bool TryReadIdempotencyKey(IHeaderDictionary headers, out string idempotencyKey)
    {
        idempotencyKey = string.Empty;
        if (!headers.TryGetValue(IdempotencyHeaderName, out var values) || values.Count != 1 || values[0] is not { } value
            || string.IsNullOrWhiteSpace(value) || !string.Equals(value, value.Trim(), StringComparison.Ordinal)
            || value.Length > MaximumIdempotencyKeyLength || value.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        idempotencyKey = value;
        return true;
    }

    private static void ApplyReplayHeaders(HttpContext httpContext, string originalCorrelationId)
    {
        httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
    }

    /// <summary>Platform 401/403/404 and every 503 stay code-less (the platform writer's public code); every other status carries its code and errors.</summary>
    private static IResult Problem(HttpContext httpContext, LogisticsInstructionServiceException exception, ICorrelationContext correlation)
    {
        if (exception.IsReplay)
        {
            ApplyReplayHeaders(httpContext, exception.OriginalCorrelationId
                ?? throw new InvalidOperationException("Replayed refusal without its original correlation."));
        }

        if (exception.Status is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden or StatusCodes.Status404NotFound
            or StatusCodes.Status503ServiceUnavailable)
        {
            return Results.Problem(statusCode: exception.Status);
        }

        var extensions = new Dictionary<string, object?>
        {
            ["code"] = exception.Code,
            ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null,
        };
        if (exception.Errors.Count > 0)
        {
            extensions["errors"] = exception.Errors;
        }

        var detail = InventoryRuntime.InventoryPhysicalStockRefusalProblem.Apply(exception.Status, exception, extensions, exception.Detail);
        return Results.Problem(statusCode: exception.Status, detail: detail, extensions: extensions);
    }

    private static IResult Problem(int statusCode, string code, ICorrelationContext correlation) => Results.Problem(statusCode: statusCode,
        extensions: new Dictionary<string, object?> { ["code"] = code, ["correlationId"] = correlation.IsResolved ? correlation.CorrelationId : null });

    private static void SetPrivateNoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "private, no-store";
        response.Headers.Pragma = "no-cache";
    }
}

/// <summary>
/// The Cari owner's answer for the instruction's customer (<see cref="ILogisticsPartyAccountPortV1"/>), over
/// the authorized Counterparty party read, exactly as the Sales party port: Denied when the server context
/// is not the request's, NotFound when the party or the account is not the owner's in this company.
/// </summary>
public sealed class CounterpartyLogisticsPartyAccountPortV1(ICompanyContext companyContext, ICurrentUser currentUser,
    ICounterpartyReadService counterparties, ICounterpartyPartyMergeService? merges = null,
    ICounterpartyIdentityHistoryService? histories = null) : ILogisticsPartyAccountPortV1
{
    public async Task<LogisticsPartyAccountAnswerV1> GetAuthorizedAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent() || partyId == Guid.Empty || companyAccountId == Guid.Empty)
        {
            return new(LogisticsPartyAccountOutcomeV1.Denied, null);
        }

        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        CounterpartyDetailView? party;
        try
        {
            party = await counterparties.GetAuthorizedPartyAsync(partyId, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            return new(LogisticsPartyAccountOutcomeV1.Denied, null);
        }

        // The owner answered for the context captured before the await — the company AND the actor;
        // a changed context releases nothing. IsCurrent() alone is not enough: it re-checks the
        // CURRENT actor, so a swap to another actor with access to the same company would pass it.
        if (!IsCurrent() || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
        {
            return new(LogisticsPartyAccountOutcomeV1.Denied, null);
        }

        if (party is null || party.Id != partyId)
        {
            return new(LogisticsPartyAccountOutcomeV1.NotFound, null);
        }

        var accounts = party.CompanyAccounts.Where(account => account.Id == companyAccountId && account.CompanyId == companyId).ToArray();
        if (accounts.Length != 1)
        {
            return new(LogisticsPartyAccountOutcomeV1.NotFound, null);
        }

        var account = accounts[0];
        string? successor = null;
        if (!party.IsActive || !account.IsActive)
        {
            // SAT-D359: only a merge or a succession gives a passive card a successor; both are read by the same owner.
            try
            {
                successor = merges is null ? null
                    : (await merges.GetMergeAsync(party.Id, cancellationToken))?.MergedInto is { } target ? target.Code ?? "başka bir cari" : null;
                successor ??= histories is null ? null
                    : (await histories.GetIdentityHistoryAsync(party.Id, cancellationToken))?.Successor?.OtherPartyLegalName;
            }
            catch (UnauthorizedAccessException)
            {
                return new(LogisticsPartyAccountOutcomeV1.Denied, null);
            }

            if (!IsCurrent() || companyContext.CompanyId != companyId
                || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            {
                return new(LogisticsPartyAccountOutcomeV1.Denied, null);
            }
        }

        // LOG-4b (Business 5745076917): the party's names travel with the answer so the loading screens show the customer by
        // name, never by a technical id; still nothing of price or finance.
        return new(LogisticsPartyAccountOutcomeV1.Found, new LogisticsPartyAccountV1(party.Id, account.Id, account.CompanyId,
            party.IsActive, account.IsActive, party.Version, account.Version, party.LegalName, party.TradeName, successor));
    }

    private bool IsCurrent() =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId) && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty && currentUser.CanAccessCompany(companyContext.CompanyId);
}

/// <summary>SAT-D319: the Settings delivery tolerance in force on the date; anything unreadable means no tolerance.</summary>
public sealed class SettingsLogisticsWeighingTolerancePortV1(ISettingsSalesPolicyProviderV1? settings = null) : ILogisticsWeighingTolerancePortV1
{
    public async Task<LogisticsWeighingToleranceV1?> ReadToleranceAsync(Guid companyId, DateOnly effectiveOn, CancellationToken cancellationToken = default)
    {
        if (settings is null)
        {
            return null;
        }

        try
        {
            var policy = await settings.GetSalesDeliveryToleranceAsync(effectiveOn, cancellationToken);
            return policy is { IsActive: true } && policy.CompanyId == companyId && policy.EffectiveFrom <= effectiveOn
                && (policy.EffectiveThrough is not { } through || through >= effectiveOn)
                && policy.WarnPercent >= 0m && policy.WarnPercent <= policy.ApprovalPercent && policy.ApprovalPercent <= policy.BlockPercent
                ? new(policy.WarnPercent, policy.ApprovalPercent, policy.BlockPercent)
                : null;
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return null;
        }
    }
}
