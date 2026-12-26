using System.Text;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// AG-079 / AG-108 (SAT-D524, K-04): the bağlantı routes over <see cref="ISalesContractCommitmentService"/>. The contract routes'
/// wire rules apply unchanged: exactly one canonical <c>Idempotency-Key</c> (else 400 <c>command_metadata_invalid</c>), JSON only
/// (415), the strict body (400 <c>validation_failed</c>), the replay headers on the same key again (ADR-011 §4), another company's
/// contract 404, and every 401/403/404/503 code-less. A bind or revision above the bağlantı is the recorded 422
/// <c>sales_contract_commitment_exceeded</c> (a separate commercial revision is needed; no tolerance).
/// </summary>
public static partial class SalesEndpoints
{
    private static void MapContractCommitmentEndpoints(IEndpointRouteBuilder endpoints)
    {
        var contracts = endpoints.MapGroup(ContractsPath)
            .WithTags("Sales")
            .RequireAuthorization()
            .RequireCompanyContext();

        MapCommitmentCommand(contracts, "/{id:guid}/commitment", "RecordSalesContractCommitmentV1",
            SalesContractCommitmentApiV1.CreatedStatus,
            async (service, id, _, json, metadata, cancellationToken) =>
                await service.RecordCommitmentAsync(id, SalesContractCommitmentJson.ReadRecord(json), metadata, cancellationToken))
            .Accepts<RecordSalesContractCommitmentRequest>("application/json");

        MapCommitmentCommand(contracts, "/{id:guid}/commitment/allocations", "BindSalesContractAllocationV1",
            SalesContractCommitmentApiV1.CommandStatus,
            async (service, id, _, json, metadata, cancellationToken) =>
                await service.BindAllocationAsync(id, SalesContractCommitmentJson.ReadBind(json), metadata, cancellationToken))
            .Accepts<BindSalesContractAllocationRequest>("application/json");

        MapCommitmentCommand(contracts, "/{id:guid}/commitment/allocations/{allocationId:guid}/revisions",
            "ReviseSalesContractAllocationV1", SalesContractCommitmentApiV1.CommandStatus,
            async (service, id, allocationId, json, metadata, cancellationToken) =>
                await service.ReviseAllocationAsync(id, allocationId, SalesContractCommitmentJson.ReadRevise(json), metadata,
                    cancellationToken))
            .Accepts<ReviseSalesContractAllocationRequest>("application/json");

        MapCommitmentCommand(contracts, "/{id:guid}/commitment/allocations/{allocationId:guid}/withdrawal",
            "WithdrawSalesContractAllocationV1", SalesContractCommitmentApiV1.CommandStatus,
            async (service, id, allocationId, json, metadata, cancellationToken) =>
                await service.WithdrawAllocationAsync(id, allocationId, SalesContractCommitmentJson.ReadWithdraw(json), metadata,
                    cancellationToken))
            .Accepts<WithdrawSalesContractAllocationRequest>("application/json");

        // R6: the bağlantı increase is a commercial revision proposal; the ceiling stays until a decider who is not the proposer
        // approves it (the decision permission sales.contracts.commitment.increase.approve is registered and granted to no role).
        MapCommitmentCommand(contracts, "/{id:guid}/commitment/increases", "ProposeSalesContractCommitmentIncreaseV1",
            SalesContractCommitmentApiV1.CommandStatus,
            async (service, id, _, json, metadata, cancellationToken) =>
                await service.ProposeIncreaseAsync(id, SalesContractCommitmentJson.ReadProposeIncrease(json), metadata, cancellationToken))
            .Accepts<ProposeSalesContractCommitmentIncreaseRequest>("application/json");

        MapCommitmentCommand(contracts, "/{id:guid}/commitment/increases/{proposalId:guid}/approval",
            "ApproveSalesContractCommitmentIncreaseV1", SalesContractCommitmentApiV1.CommandStatus,
            async (service, id, proposalId, json, metadata, cancellationToken) =>
                await service.ApproveIncreaseAsync(id, proposalId, SalesContractJson.ReadApproval(json), metadata, cancellationToken))
            .Accepts<SalesDraftStateCommandRequest>("application/json");

        MapCommitmentCommand(contracts, "/{id:guid}/commitment/increases/{proposalId:guid}/rejection",
            "RejectSalesContractCommitmentIncreaseV1", SalesContractCommitmentApiV1.CommandStatus,
            async (service, id, proposalId, json, metadata, cancellationToken) =>
                await service.RejectIncreaseAsync(id, proposalId, SalesContractJson.ReadRejection(json), metadata, cancellationToken))
            .Accepts<SalesDraftStateCommandRequest>("application/json");

        contracts.MapGet("/{id:guid}/commitment", async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesContractCommitmentService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            try
            {
                return Results.Json(await service.GetCommitmentAsync(id, cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return RequestProblem(httpContext, exception, correlation);
            }
        })
            .WithName("GetSalesContractCommitmentV1")
            .Produces<SalesContractCommitmentView>()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();

        // "Bağlantı kalan" report: the same numbers the commitment read gives (committed − bound), no query parameter.
        endpoints.MapGet(SalesContractCommitmentApiV1.RemainingReportPath, async (
            HttpContext httpContext,
            [FromServices] ISalesContractCommitmentService service,
            ICorrelationContext correlation,
            CancellationToken cancellationToken) =>
        {
            SetPrivateNoStore(httpContext.Response);
            if (httpContext.Request.Query.Count > 0)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }

            try
            {
                return Results.Json(await service.GetRemainingReportAsync(cancellationToken), SalesDraftJson.Options);
            }
            catch (SalesDraftServiceException exception)
            {
                return RequestProblem(httpContext, exception, correlation);
            }
        })
            .WithTags("Sales")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithName("GetSalesContractCommitmentReportV1")
            .Produces<SalesContractCommitmentListResponse>()
            .ProducesErpBadRequest("validation_failed")
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
    }

    private static RouteHandlerBuilder MapCommitmentCommand(RouteGroupBuilder contracts, string pattern, string name, int status,
        Func<ISalesContractCommitmentService, Guid, Guid, string, SalesCommandMetadata, CancellationToken,
            Task<SalesContractCommitmentCommandResult>> command)
    {
        var route = contracts.MapPost(pattern, async (
            Guid id,
            HttpContext httpContext,
            [FromServices] ISalesContractCommitmentService service,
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

            // The second route id is the allocation's or (R6) the increase proposal's.
            var allocationId = (httpContext.Request.RouteValues.TryGetValue("allocationId", out var raw)
                    || httpContext.Request.RouteValues.TryGetValue("proposalId", out raw))
                && Guid.TryParse(raw?.ToString(), out var parsed) ? parsed : Guid.Empty;
            string json;
            using (var reader = new StreamReader(httpContext.Request.Body, Encoding.UTF8))
            {
                json = await reader.ReadToEndAsync(cancellationToken);
            }

            try
            {
                var result = await command(service, id, allocationId, json,
                    new SalesCommandMetadata(idempotencyKey, correlation.CorrelationId, correlation.CausationId, DateTimeOffset.UtcNow),
                    cancellationToken);
                if (result.IsReplay)
                {
                    ApplyReplayHeaders(httpContext, result.OriginalCorrelationId);
                }

                if (status == SalesContractCommitmentApiV1.CreatedStatus)
                {
                    httpContext.Response.Headers.Location =
                        $"{httpContext.Request.Scheme}://{httpContext.Request.Host}{httpContext.Request.PathBase}{ContractsPath}/{id:D}/commitment";
                }

                return Results.Json(result.Commitment, SalesDraftJson.Options, statusCode: status);
            }
            catch (JsonException)
            {
                return DraftProblem(StatusCodes.Status400BadRequest, "validation_failed", correlation);
            }
            catch (SalesDraftServiceException exception)
            {
                return RequestProblem(httpContext, exception, correlation);
            }
        })
            .WithName(name)
            .WithIdempotencyContract(status, StatusCodes.Status409Conflict, StatusCodes.Status422UnprocessableEntity)
            .Produces<SalesContractCommitmentView>(status)
            .ProducesErpBadRequest("validation_failed", SalesDraftProblemCodesV1.CommandMetadataInvalid)
            .AllowsEmptyErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(SalesDraftProblemCodesV1.VersionConflict, SalesDraftProblemCodesV1.StateConflict,
                SalesContractCommitmentProblemCodesV1.LineAlreadyBound, SalesContractCommitmentProblemCodesV1.AlreadyRecorded,
                SalesContractCommitmentProblemCodesV1.Missing, SalesContractProblemCodesV1.SelfDecision,
                SalesContractCommitmentProblemCodesV1.IncreaseRecheckUnavailable,
                SalesDraftProblemCodesV1.SameKeyPayloadMismatch,
                SalesDraftProblemCodesV1.ConcurrentChange)
            .ProducesErpUnprocessableEntity("validation_failed", SalesContractCommitmentProblemCodesV1.Exceeded,
                SalesContractCommitmentProblemCodesV1.QuantityInvalid, SalesContractCommitmentProblemCodesV1.CustomerMismatch,
                SalesContractCommitmentProblemCodesV1.AboveLine, SalesContractCommitmentProblemCodesV1.Unchanged,
                SalesContractCommitmentProblemCodesV1.NeedsIndependentApproval,
                SalesContractCommitmentProblemCodesV1.UnitMismatch)
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
        route.ProducesErpAuthenticatedProblems();
        return route;
    }
}
