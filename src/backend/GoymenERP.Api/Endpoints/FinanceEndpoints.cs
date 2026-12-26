using System.Globalization;
using System.Text.Json;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Endpoints;

public static partial class FinanceEndpoints
{
    public const string DraftContextPath = "/api/v1/finance/manual-receipts/draft-context";
    public const string ManualReceiptsPath = "/api/v1/finance/manual-receipts";
    public const string DraftsPath = "/api/v1/finance/manual-receipts/drafts";
    public const string ReversalProposalsPath = "/api/v1/finance/manual-receipts/reversal-proposals";
    public const string BankAccountsPath = "/api/v1/finance/bank-accounts";
    public const string BankAccountMasterPath = "/api/v1/finance/bank-accounts/master";
    public const string BankAccountCurrencyCandidatesPath = "/api/v1/finance/bank-accounts/currency-candidates";
    public const string CashAccountsPath = "/api/v1/finance/cash-accounts";
    public const string CashAccountCurrencyCandidatesPath = "/api/v1/finance/cash-accounts/currency-candidates";
    public const string CreditLimitsPath = "/api/v1/finance/credit-limits";
    public const string CollateralsPath = "/api/v1/finance/collaterals";
    public const string OpeningBalancesPath = "/api/v1/finance/opening-balances";
    public const string CreditAccountsPath = "/api/v1/finance/credit-accounts";
    public const string PartyCreditPanelPath = "/api/v1/finance/party-credit-panel";
    public const string ManualBankPaymentsPath = "/api/v1/finance/manual-bank-payments";
    public const string PaymentReversalProposalsPath = "/api/v1/finance/manual-bank-payments/reversal-proposals";
    public const string ExpensePaymentsPath = "/api/v1/finance/expense-payments";
    public const string ExpenseItemsPath = "/api/v1/finance/expense-payments/expense-items";
    public const string ExpensePaymentDraftContextPath = "/api/v1/finance/expense-payments/draft-context";
    public const string CashTransfersPath = "/api/v1/finance/cash-transfers";
    public const string CashTransferPreviewPath = "/api/v1/finance/cash-transfers/preview";
    public const string CashTransferAccountContextPath = "/api/v1/finance/cash-transfers/account-context";
    public const string AllocationsPath = "/api/v1/finance/allocations";
    public const string PaymentAllocationsPath = "/api/v1/finance/payment-allocations";
    public const string RealizedExchangeCompletionsPath = "/api/v1/finance/realized-exchange-differences/completions";
    public const string CustomerInstrumentsPath = "/api/v1/finance/customer-instruments";
    public const string PartyLedgerPath = "/api/v1/finance/party-ledger";
    public const string PartyBalancePath = "/api/v1/finance/party-balance";
    public const string OfficialInvoiceImportsPath = "/api/v1/finance/official-invoice-imports";
    public const string OfficialInvoiceImportBatchesPath = "/api/v1/finance/official-invoice-import-batches";
    public const string OfficialSalesInvoicesPath = "/api/v1/finance/official-sales-invoices";
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int MaximumIdempotencyKeyLength = 128;
    private static readonly JsonSerializerOptions ContractJson = FinanceJson.CreateOptions();

    public static IEndpointRouteBuilder MapFinanceEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapFinanceCollateralPolicyEndpoints();
        var handler = endpoints.MapGet(DraftContextPath, async (
            [FromQuery] Guid treasuryAccountId,
            [FromQuery] Guid partyId,
            [FromQuery] Guid companyAccountId,
            [FromQuery] DateOnly occurredOn,
            [FromQuery] string? treasuryKind,
            IFinanceDraftContextEndpointService service,
            ICorrelationContext correlationContext,
            HttpContext httpContext,
            CancellationToken cancellationToken) =>
        {
            httpContext.Response.Headers.CacheControl = "private, no-store";
            httpContext.Response.Headers.Pragma = "no-cache";
            // The binder above already refused a missing, repeated or impossible date. It also
            // accepts lenient forms (month-first, unpadded, a dropped time part); only the exact
            // ISO text may reach the reader, as the contract's format: date says.
            var rawOccurredOn = httpContext.Request.Query["occurredOn"];
            if (rawOccurredOn.Count != 1 || !FinanceIsoDate.TryParse(rawOccurredOn[0], out var isoOccurredOn)
                || isoOccurredOn != occurredOn)
            {
                return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
            }

            // E-35: absent is the bank context of V1; only the exact contract names Bank and Cash are accepted.
            FinanceTreasuryAccountKindV1? kind = null;
            if (treasuryKind is not null || httpContext.Request.Query.ContainsKey("treasuryKind"))
            {
                var rawKind = httpContext.Request.Query["treasuryKind"];
                if (rawKind.Count != 1 || rawKind[0] is not (nameof(FinanceTreasuryAccountKindV1.Bank)
                        or nameof(FinanceTreasuryAccountKindV1.Cash)))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                kind = Enum.Parse<FinanceTreasuryAccountKindV1>(rawKind[0]!, ignoreCase: false);
            }

            var result = await service.GetAsync(
                new(treasuryAccountId, partyId, companyAccountId, occurredOn, kind),
                correlationContext.CorrelationId,
                cancellationToken);
            return result.Outcome switch
            {
                DraftReadOutcome.Found when result.Resource is not null => Results.Ok(result.Resource),
                DraftReadOutcome.InvalidRequest => Results.Problem(statusCode: StatusCodes.Status400BadRequest),
                DraftReadOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                DraftReadOutcome.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound),
                DraftReadOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                _ => throw new InvalidOperationException(
                    "Finance draft context returned an invalid outcome/resource combination."),
            };
        });

        handler.WithName("GetFinanceManualReceiptDraftContextV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<DraftReadContextView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        MapManualReceiptEndpoints(endpoints);
        MapManualBankPaymentEndpoints(endpoints);
        MapExpensePaymentEndpoints(endpoints);
        MapCashTransferEndpoints(endpoints);
        MapFinanceAllocationEndpoints(endpoints);
        MapFinancePaymentAllocationEndpoints(endpoints);
        MapRealizedExchangeCompletionEndpoint(endpoints);
        MapCustomerInstrumentEndpoints(endpoints);
        MapGivenInstrumentEndpoints(endpoints);
        MapBankAccountEndpoints(endpoints);
        MapCashAccountEndpoints(endpoints);
        MapTreasuryBalanceEndpoints(endpoints);
        MapCreditLimitEndpoints(endpoints);
        MapWorkingTermsEndpoints(endpoints);
        MapCollateralEndpoints(endpoints);
        MapOpeningBalanceEndpoints(endpoints);
        MapCreditAccountEndpoints(endpoints);
        MapCreditMovementEndpoints(endpoints);
        MapBankCreditLimitEndpoints(endpoints);
        MapPartyCreditPanelEndpoints(endpoints);
        MapOfficialInvoiceImportEndpoints(endpoints);
        MapOfficialSalesInvoiceEndpoints(endpoints);
        MapOfficialInvoiceCandidates(endpoints);
        endpoints.MapFinanceCreditLimitOpeningBatchEndpoints();
        endpoints.MapFinanceOpenItemOpeningBatchEndpoints();
        endpoints.MapFinanceInstrumentOpeningBatchEndpoints();
        endpoints.MapFinanceOpeningLateTransferEndpoints();
        endpoints.MapFinanceOpeningLateLedgerEndpoints();
        endpoints.MapFinanceTreasuryOpeningBatchEndpoints();
        return endpoints;
    }

    private static void MapOfficialInvoiceImportEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost($"{OfficialInvoiceImportsPath}/preview", async (
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportApplicationServiceV1 application,
                IFinanceOfficialInvoiceImportApprovalAuthorityV1 authority,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (await ReadBodyAsync<FinanceOfficialInvoiceImportPreviewRequestV1>(httpContext, cancellationToken)
                    is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var context = Context(companyContext, currentUser, correlation);
                var permission = await CheckOfficialInvoicePreviewAuthorityAsync(
                    authority, context, request.BatchId, cancellationToken);
                if (permission != PermissionDecision.Allowed)
                {
                    return Results.Problem(statusCode: permission == PermissionDecision.Denied
                        ? StatusCodes.Status403Forbidden
                        : StatusCodes.Status503ServiceUnavailable);
                }

                return Results.Json(application.Preview(context, request), ContractJson);
            })
            .WithName("PreviewFinanceOfficialInvoiceImportV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Accepts<FinanceOfficialInvoiceImportPreviewRequestV1>("application/json")
            .Produces<FinanceOfficialInvoiceImportPreviewV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OfficialInvoiceImportBatchesPath, async (
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportApprovalServiceV1 approval,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialInvoiceImportPreviewRequestV1>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await approval.UploadAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("UploadFinanceOfficialInvoiceImportBatchV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<FinanceOfficialInvoiceImportPreviewRequestV1>("application/json")
            .Produces<FinanceOfficialInvoiceImportApprovalResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialInvoiceImportApprovalResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialInvoiceImportApprovalResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet($"{OfficialInvoiceImportBatchesPath}/pending", async (
                [FromQuery] string? cursor,
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportPendingApprovalReadServiceV1 pending,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await pending.ListAsync(Context(companyContext, currentUser, correlation), cursor,
                    cancellationToken));
            })
            .WithName("GetPendingFinanceOfficialInvoiceImportBatchesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceOfficialInvoiceImportPendingBatchPageV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet($"{OfficialInvoiceImportBatchesPath}/{{batchId:guid}}", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportPendingApprovalReadServiceV1 pending,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await pending.GetAsync(Context(companyContext, currentUser, correlation), batchId,
                    cancellationToken));
            })
            .WithName("GetFinanceOfficialInvoiceImportPendingBatchV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceOfficialInvoiceImportPendingBatchDetailV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost($"{OfficialInvoiceImportBatchesPath}/{{batchId:guid}}/approval", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportApprovalServiceV1 approval,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialInvoiceImportApproveRequestV1>(httpContext, cancellationToken)
                    is not { } request || request.BatchId != batchId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await approval.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceOfficialInvoiceImportBatchV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<FinanceOfficialInvoiceImportApproveRequestV1>("application/json")
            .Produces<FinanceOfficialInvoiceImportApprovalResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialInvoiceImportApprovalResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialInvoiceImportApprovalResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet($"{OfficialInvoiceImportsPath}/approved-sources", async (
                [FromQuery] string? cursor,
                HttpContext httpContext,
                IFinanceOpenItemSourceSelectionService selection,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await selection.ListApprovedAsync(Context(companyContext, currentUser, correlation), cursor,
                    cancellationToken));
            })
            .WithName("GetFinanceApprovedOfficialInvoiceImportSourcesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<ApprovedFinanceOpenItemSourcePage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost($"{OfficialInvoiceImportsPath}/apply", async (
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportApplicationServiceV1 application,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialInvoiceImportPreviewRequestV1>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await application.ApplyAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return OfficialInvoiceApply(httpContext, result);
            })
            .WithName("ApplyFinanceOfficialInvoiceImportV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<FinanceOfficialInvoiceImportPreviewRequestV1>("application/json")
            .Produces<FinanceOfficialInvoiceImportApplyResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialInvoiceImportApplyResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialInvoiceImportApplyResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet($"{OfficialInvoiceImportsPath}/{{batchId:guid}}", async (
                Guid batchId,
                HttpContext httpContext,
                IFinanceOfficialInvoiceImportApplicationServiceV1 application,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await application.ReopenAsync(Context(companyContext, currentUser, correlation), batchId,
                    cancellationToken));
            })
            .WithName("GetFinanceOfficialInvoiceImportV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceOfficialInvoiceAppliedBatchV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    internal static async Task<PermissionDecision> CheckOfficialInvoicePreviewAuthorityAsync(
        IFinanceOfficialInvoiceImportApprovalAuthorityV1 authority,
        FinanceContext context,
        Guid batchId,
        CancellationToken cancellationToken)
    {
        var upload = await authority.CheckAsync(context,
            FinanceOfficialInvoiceImportAuthorityActionV1.Upload, batchId, cancellationToken);
        if (upload == PermissionDecision.Allowed)
        {
            return PermissionDecision.Allowed;
        }

        var approve = await authority.CheckAsync(context,
            FinanceOfficialInvoiceImportAuthorityActionV1.Approve, batchId, cancellationToken);
        if (approve == PermissionDecision.Allowed)
        {
            return PermissionDecision.Allowed;
        }

        return upload == PermissionDecision.Unavailable || approve == PermissionDecision.Unavailable
            ? PermissionDecision.Unavailable
            : PermissionDecision.Denied;
    }

    // F-005 D1 (FNS-D17…FNS-D21, FNS-D26, FNS-D39): manual official sales invoice record. Reserve (#66 6860586175: the
    // id the PDF is uploaded to first), record, approve, and for a pending record only reject (approver, with a reason)
    // or withdraw (recorder); there is no edit or cancel route.
    private static void MapOfficialSalesInvoiceEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost($"{OfficialSalesInvoicesPath}/reservations", async (
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialSalesInvoiceReservationRequestV1>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.ReserveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ReserveFinanceOfficialSalesInvoiceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<FinanceOfficialSalesInvoiceReservationRequestV1>("application/json")
            .Produces<FinanceOfficialSalesInvoiceReservationResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialSalesInvoiceReservationResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialSalesInvoiceReservationResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OfficialSalesInvoicesPath, async (
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialSalesInvoiceRecordRequestV1>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.RecordAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RecordFinanceOfficialSalesInvoiceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<FinanceOfficialSalesInvoiceRecordRequestV1>("application/json")
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(OfficialSalesInvoicesPath, async (
                [FromQuery] bool? pendingOnly,
                [FromQuery] string? cursor,
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.ListAsync(Context(companyContext, currentUser, correlation),
                    pendingOnly ?? false, cursor, cancellationToken));
            })
            .WithName("ListFinanceOfficialSalesInvoicesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceOfficialSalesInvoicePageV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet($"{OfficialSalesInvoicesPath}/{{invoiceId:guid}}", async (
                Guid invoiceId,
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.GetAsync(Context(companyContext, currentUser, correlation), invoiceId,
                    cancellationToken));
            })
            .WithName("GetFinanceOfficialSalesInvoiceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<FinanceOfficialSalesInvoiceViewV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost($"{OfficialSalesInvoicesPath}/{{invoiceId:guid}}/approval", async (
                Guid invoiceId,
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialSalesInvoiceApproveRequestV1>(httpContext, cancellationToken)
                    is not { } request || request.InvoiceId != invoiceId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceOfficialSalesInvoiceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored approval (200) and the recorded terminal refusals (ADR-011 §7):
            // a stale version (409) and an unknown record (422).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<FinanceOfficialSalesInvoiceApproveRequestV1>("application/json")
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost($"{OfficialSalesInvoicesPath}/{{invoiceId:guid}}/rejection", async (
                Guid invoiceId,
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialSalesInvoiceRejectRequestV1>(httpContext, cancellationToken)
                    is not { } request || request.InvoiceId != invoiceId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceOfficialSalesInvoiceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // FNS-D39. The replayable results: the stored rejection (200) and the recorded terminal refusals
            // (ADR-011 §7): a stale version or a record no longer pending (409) and an unknown record (422).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<FinanceOfficialSalesInvoiceRejectRequestV1>("application/json")
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost($"{OfficialSalesInvoicesPath}/{{invoiceId:guid}}/withdrawal", async (
                Guid invoiceId,
                HttpContext httpContext,
                IFinanceOfficialSalesInvoiceServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<FinanceOfficialSalesInvoiceWithdrawRequestV1>(httpContext, cancellationToken)
                    is not { } request || request.InvoiceId != invoiceId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.WithdrawAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("WithdrawFinanceOfficialSalesInvoiceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // FNS-D39. The replayable results: the stored withdrawal (200) and the recorded terminal refusals
            // (ADR-011 §7): a stale version or a record no longer pending (409) and an unknown record (422).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<FinanceOfficialSalesInvoiceWithdrawRequestV1>("application/json")
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status200OK)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status409Conflict)
            .Produces<FinanceOfficialSalesInvoiceResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// DEC-FIN-016 first release: the customer cheque / note portfolio. Receive (no money effect), a status change
    /// without a money effect, and the collection — the only money effect (one recorded receipt source, one money
    /// event). Each command needs an <c>Idempotency-Key</c> and answers like every Finance command (200 / 422 / 409;
    /// 403 / 503 code-less); the route's instrument id and the body's must agree, else 400.
    /// </summary>
    private static void MapCustomerInstrumentEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(CustomerInstrumentsPath, async (
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CustomerInstrumentReceiveRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ReceiveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ReceiveFinanceCustomerInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CustomerInstrumentReceiveRequest>("application/json")
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CustomerInstrumentsPath + "/{instrumentId:guid}/status-changes", async (
                Guid instrumentId,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CustomerInstrumentStatusChangeRequest>(httpContext, cancellationToken)
                    is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.InstrumentId != instrumentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.ChangeStatusAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ChangeFinanceCustomerInstrumentStatusV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CustomerInstrumentStatusChangeRequest>("application/json")
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // The one money effect of the portfolio: the period follows collectedOn (K1); a closed period is a 422
        // finance_period_not_open and an undecidable rule a 422 finance_period_rule_unavailable, both before any write.
        endpoints.MapPost(CustomerInstrumentsPath + "/{instrumentId:guid}/collection", async (
                Guid instrumentId,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CustomerInstrumentCollectRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.InstrumentId != instrumentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.CollectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("CollectFinanceCustomerInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CustomerInstrumentCollectRequest>("application/json")
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // P2-f1a (SINAN-CEVAP 7555933914 item 1): endorse to a supplier — one party fact closes the customer's receivable
        // and the supplier's debt, no bank movement; the period follows endorsedOn (a closed period is a 422).
        endpoints.MapPost(CustomerInstrumentsPath + "/{instrumentId:guid}/endorse", async (
                Guid instrumentId,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CustomerInstrumentEndorseRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.InstrumentId != instrumentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.EndorseAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("EndorseFinanceCustomerInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CustomerInstrumentEndorseRequest>("application/json")
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CustomerInstrumentCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // P2-f1c (SINAN-CEVAP 7568133617 item 1): mark endorsed instruments paid in bulk. Each item is its own
        // SettleEndorsement status change (own expected version, command record, audit and save) under a key derived from
        // this request's key; the 200 answer reports every item's own outcome (per item, not all-or-nothing).
        endpoints.MapPost(CustomerInstrumentsPath + "/endorsement-settlements", async (
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CustomerInstrumentBulkSettleRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.SettleEndorsementsAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("SettleFinanceCustomerInstrumentEndorsementsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CustomerInstrumentBulkSettleRequest>("application/json")
            .Produces<CustomerInstrumentBulkSettleResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentBulkSettleResult>(StatusCodes.Status409Conflict)
            .Produces<CustomerInstrumentBulkSettleResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // P2-f1c (item 1): the endorsed, not settled instruments due before an exact ISO date (optionally of one endorsee
        // account: both ids or neither), oldest due first, in a bounded window.
        endpoints.MapGet(CustomerInstrumentsPath + "/overdue-endorsements", async (
                [FromQuery] DateOnly asOf,
                [FromQuery] Guid? endorseePartyId,
                [FromQuery] Guid? endorseeCompanyAccountId,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var rawAsOf = httpContext.Request.Query["asOf"];
                if (rawAsOf.Count != 1 || !FinanceIsoDate.TryParse(rawAsOf[0], out var isoAsOf) || isoAsOf != asOf)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.OverdueEndorsementsAuthorizedAsync(
                    Context(companyContext, currentUser, correlation),
                    new CustomerInstrumentOverdueEndorsementRequest(asOf, endorseePartyId, endorseeCompanyAccountId),
                    cancellationToken);
                // The list has no "not found": the service answers NotFound only for a half-named endorsee.
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceCustomerInstrumentOverdueEndorsementsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CustomerInstrumentOverdueEndorsementPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // FNS-D276: the Finance review list of revoked endorsement settlements (open reviews of the company, newest first,
        // bounded window; amounts only with the instrument amount grant).
        endpoints.MapGet(CustomerInstrumentsPath + "/settlement-reviews", async (
                HttpContext httpContext,
                ICustomerInstrumentSettlementReviewService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken);
                return Read(result);
            })
            .WithName("GetFinanceCustomerInstrumentSettlementReviewsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CustomerInstrumentSettlementReviewPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        // P2-f1c (SINAN-CEVAP 7568133617 item 2): the endorsement as an F-03 source — its allocations to the customer's
        // open invoice items, behind the allocation permissions (as for a receipt).
        endpoints.MapGet(CustomerInstrumentsPath + "/{instrumentId:guid}/allocations", async (
                Guid instrumentId,
                HttpContext httpContext,
                ICustomerInstrumentAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation), instrumentId,
                    cancellationToken));
            })
            .WithName("GetFinanceCustomerInstrumentAllocationsV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationRead)
            .RequireCompanyContext()
            .Produces<CustomerInstrumentAllocationPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CustomerInstrumentsPath + "/{instrumentId:guid}/allocations", async (
                Guid instrumentId,
                HttpContext httpContext,
                ICustomerInstrumentAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CreateCustomerInstrumentAllocationRequest>(httpContext, cancellationToken)
                    is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.InstrumentId != instrumentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.CreateAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("CreateFinanceCustomerInstrumentAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CreateCustomerInstrumentAllocationRequest>("application/json")
            .Produces<CustomerInstrumentAllocationCommandResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentAllocationCommandResult>(StatusCodes.Status409Conflict)
            .Produces<CustomerInstrumentAllocationCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CustomerInstrumentsPath + "/allocations/{allocationId:guid}/release", async (
                Guid allocationId,
                HttpContext httpContext,
                ICustomerInstrumentAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<ReleaseCustomerInstrumentAllocationRequest>(httpContext, cancellationToken)
                    is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                if (request.AllocationId != allocationId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.ReleaseAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ReleaseFinanceCustomerInstrumentAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ReleaseCustomerInstrumentAllocationRequest>("application/json")
            .Produces<CustomerInstrumentAllocationCommandResult>(StatusCodes.Status200OK)
            .Produces<CustomerInstrumentAllocationCommandResult>(StatusCodes.Status409Conflict)
            .Produces<CustomerInstrumentAllocationCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CustomerInstrumentsPath, async (
                [FromQuery] string? cursor,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation), cursor,
                    cancellationToken);
                // The list has no "not found": the service answers NotFound only for a malformed or foreign cursor.
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceCustomerInstrumentsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CustomerInstrumentPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // DEC-FIN-016 risk tracking (user decision 2026-09-27): read-only facts per customer account and currency as of
        // an exact ISO date; one customer account needs both ids. No money effect, no limit (OPEN-010).
        endpoints.MapGet(CustomerInstrumentsPath + "/risk", async (
                [FromQuery] DateOnly asOf,
                [FromQuery] Guid? partyId,
                [FromQuery] Guid? companyAccountId,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var rawAsOf = httpContext.Request.Query["asOf"];
                if (rawAsOf.Count != 1 || !FinanceIsoDate.TryParse(rawAsOf[0], out var isoAsOf) || isoAsOf != asOf)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.RiskAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    new CustomerInstrumentRiskRequest(asOf, partyId, companyAccountId), cancellationToken);
                // The view has no "not found": the service answers NotFound only for a half-named customer scope.
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceCustomerInstrumentRiskV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CustomerInstrumentRiskView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // First-release party ledger (cari hesap ekstresi): one party account's recorded Finance facts in an inclusive
        // range of exact ISO dates, per currency, with a running balance from zero (OPEN-018: no carry-forward).
        endpoints.MapGet(PartyLedgerPath, async (
                [FromQuery] Guid partyId,
                [FromQuery] Guid companyAccountId,
                [FromQuery] DateOnly from,
                [FromQuery] DateOnly to,
                [FromQuery] DateOnly? rateDay,
                HttpContext httpContext,
                IPartyLedgerService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var rawFrom = httpContext.Request.Query["from"];
                var rawTo = httpContext.Request.Query["to"];
                if (rawFrom.Count != 1 || !FinanceIsoDate.TryParse(rawFrom[0], out var isoFrom) || isoFrom != from
                    || rawTo.Count != 1 || !FinanceIsoDate.TryParse(rawTo[0], out var isoTo) || isoTo != to)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                // AG-029: the optional rate day of the informational TL equivalents, an exact ISO date when present.
                var rawRateDay = httpContext.Request.Query["rateDay"];
                if (rawRateDay.Count > 1 || rawRateDay.Count == 1
                    && (!FinanceIsoDate.TryParse(rawRateDay[0], out var isoRateDay) || isoRateDay != rateDay))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.ReadAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    new PartyLedgerRequest(partyId, companyAccountId, from, to, rateDay), cancellationToken);
                return result.Outcome switch
                {
                    PartyLedgerOutcome.Found when result.Ledger is not null => Results.Json(result.Ledger, ContractJson),
                    PartyLedgerOutcome.Invalid => Results.Problem(statusCode: StatusCodes.Status400BadRequest),
                    PartyLedgerOutcome.TooManyEntries => Results.Problem(
                        statusCode: StatusCodes.Status422UnprocessableEntity,
                        extensions: new Dictionary<string, object?> { ["code"] = PartyLedgerRules.TooManyEntriesCode }),
                    PartyLedgerOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                    PartyLedgerOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                    _ => throw new InvalidOperationException("Party ledger read returned an invalid outcome/resource combination."),
                };
            })
            .WithName("GetFinancePartyLedgerV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyLedgerView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(PartyLedgerRules.TooManyEntriesCode)
            .ProducesErpServiceUnavailable();

        // F1b / API-04 (FNS-D6, MOD-15): one party account's all-time balance summary per currency — debit / credit totals,
        // the balance, and the still-open receivable and payable. The ledger's two authorities; nothing is written.
        endpoints.MapGet(PartyBalancePath, async (
                [FromQuery] Guid partyId,
                [FromQuery] Guid companyAccountId,
                HttpContext httpContext,
                IPartyLedgerService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.SummarizeAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    new PartyBalanceRequest(partyId, companyAccountId), cancellationToken);
                return result.Outcome switch
                {
                    PartyBalanceOutcome.Found when result.Balance is not null => Results.Json(result.Balance, ContractJson),
                    PartyBalanceOutcome.Invalid => Results.Problem(statusCode: StatusCodes.Status400BadRequest),
                    PartyBalanceOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                    PartyBalanceOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                    PartyBalanceOutcome.TooManyFacts => Results.Problem(
                        statusCode: StatusCodes.Status422UnprocessableEntity,
                        extensions: new Dictionary<string, object?> { ["code"] = PartyBalanceRules.TooManyFactsCode }),
                    _ => throw new InvalidOperationException("Party balance read returned an invalid outcome/resource combination."),
                };
            })
            .WithName("GetFinancePartyBalanceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyBalanceView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnprocessableEntity(PartyBalanceRules.TooManyFactsCode)
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CustomerInstrumentsPath + "/{instrumentId:guid}", async (
                Guid instrumentId,
                HttpContext httpContext,
                ICustomerInstrumentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    instrumentId, cancellationToken));
            })
            .WithName("GetFinanceCustomerInstrumentV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CustomerInstrumentDetail>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    private static void MapFinanceAllocationEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(AllocationsPath, async (
                HttpContext httpContext,
                IFinanceAllocationReadService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.ListAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinanceAllocationsV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationRead)
            .RequireCompanyContext()
            .Produces<FinanceAllocationPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(AllocationsPath + "/{allocationId:guid}", async (
                Guid allocationId,
                HttpContext httpContext,
                IFinanceAllocationReadService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.GetAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), allocationId, cancellationToken));
            })
            .WithName("GetFinanceAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationRead)
            .RequireCompanyContext()
            .Produces<FinanceAllocationDetail>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(AllocationsPath, async (
                HttpContext httpContext,
                IFinanceAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<CreateFinanceAllocationRequest>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.CreateAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("CreateFinanceAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CreateFinanceAllocationRequest>("application/json")
            .Produces<FinanceAllocationCommandResult>(StatusCodes.Status200OK)
            .Produces<FinanceAllocationCommandResult>(StatusCodes.Status409Conflict)
            .Produces<FinanceAllocationCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(AllocationsPath + "/{allocationId:guid}/release", async (
                Guid allocationId,
                HttpContext httpContext,
                IFinanceAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ReleaseFinanceAllocationRequest>(httpContext, cancellationToken)
                    is not { } request || request.AllocationId != allocationId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.ReleaseAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ReleaseFinanceAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ReleaseFinanceAllocationRequest>("application/json")
            .Produces<FinanceAllocationCommandResult>(StatusCodes.Status200OK)
            .Produces<FinanceAllocationCommandResult>(StatusCodes.Status409Conflict)
            .Produces<FinanceAllocationCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// FX-C (SINAN-CEVAP 2026-12-09): completes the pending realized exchange differences of one settlement day at that
    /// day's TCMB forex selling rate once it is in the Settings record. Behind the allocation write authority; no money moves.
    /// </summary>
    private static void MapRealizedExchangeCompletionEndpoint(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(RealizedExchangeCompletionsPath, async (
                HttpContext httpContext,
                IFinanceRealizedExchangeCompletionServiceV1 service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<CompleteRealizedExchangeDifferencesRequestV1>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.CompleteAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("CompleteFinanceRealizedExchangeDifferencesV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CompleteRealizedExchangeDifferencesRequestV1>("application/json")
            .Produces<RealizedExchangeCompletionResultV1>(StatusCodes.Status200OK)
            .Produces<RealizedExchangeCompletionResultV1>(StatusCodes.Status409Conflict)
            .Produces<RealizedExchangeCompletionResultV1>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>F3a / API-20: a recorded manual bank payment applied to payable items, behind the allocation permissions.</summary>
    private static void MapFinancePaymentAllocationEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(PaymentAllocationsPath, async (
                HttpContext httpContext,
                IFinancePaymentAllocationReadService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.ListAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinancePaymentAllocationsV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationRead)
            .RequireCompanyContext()
            .Produces<FinancePaymentAllocationPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(PaymentAllocationsPath + "/{allocationId:guid}", async (
                Guid allocationId,
                HttpContext httpContext,
                IFinancePaymentAllocationReadService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.GetAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), allocationId, cancellationToken));
            })
            .WithName("GetFinancePaymentAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationRead)
            .RequireCompanyContext()
            .Produces<FinancePaymentAllocationDetail>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(PaymentAllocationsPath, async (
                HttpContext httpContext,
                IFinancePaymentAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<CreateFinancePaymentAllocationRequest>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.CreateAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("CreateFinancePaymentAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CreateFinancePaymentAllocationRequest>("application/json")
            .Produces<FinancePaymentAllocationCommandResult>(StatusCodes.Status200OK)
            .Produces<FinancePaymentAllocationCommandResult>(StatusCodes.Status409Conflict)
            .Produces<FinancePaymentAllocationCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(PaymentAllocationsPath + "/{allocationId:guid}/release", async (
                Guid allocationId,
                HttpContext httpContext,
                IFinancePaymentAllocationService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ReleaseFinanceAllocationRequest>(httpContext, cancellationToken)
                    is not { } request || request.AllocationId != allocationId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);

                var result = await service.ReleaseAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ReleaseFinancePaymentAllocationV1")
            .WithTags("Finance")
            .RequireAuthorization(ErpPermissions.FinanceAllocationWrite)
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ReleaseFinanceAllocationRequest>("application/json")
            .Produces<FinancePaymentAllocationCommandResult>(StatusCodes.Status200OK)
            .Produces<FinancePaymentAllocationCommandResult>(StatusCodes.Status409Conflict)
            .Produces<FinancePaymentAllocationCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    private static void MapManualBankPaymentEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(ManualBankPaymentsPath, async (
                HttpContext httpContext,
                IManualBankPaymentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ManualBankPaymentDraftSaveRequest>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.DraftSaveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return ManualBankPaymentCommand(httpContext, result, correlation);
            })
            .WithName("SaveFinanceManualBankPaymentDraftV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ManualBankPaymentDraftSaveRequest>("application/json")
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);

        endpoints.MapPost(ManualBankPaymentsPath + "/{paymentId:guid}/approval", async (
                Guid paymentId, HttpContext httpContext, IManualBankPaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ApproveManualBankPaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return ManualBankPaymentCommand(httpContext, result, correlation);
            })
            .WithName("ApproveFinanceManualBankPaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApproveManualBankPaymentRequest>("application/json")
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);

        endpoints.MapPost(ManualBankPaymentsPath + "/{paymentId:guid}/record", async (
                Guid paymentId, HttpContext httpContext, IManualBankPaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<RecordManualBankPaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.RecordAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return ManualBankPaymentCommand(httpContext, result, correlation);
            })
            .WithName("RecordFinanceManualBankPaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RecordManualBankPaymentRequest>("application/json")
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);

        // Refund cancel/reject slice (S10 tren): status change only, under the payment's lock; reservation released.
        endpoints.MapPost(ManualBankPaymentsPath + "/{paymentId:guid}/cancellation", async (
                Guid paymentId, HttpContext httpContext, IManualBankPaymentClosureServiceV1 service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<CancelManualBankPaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.CancelAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return ManualBankPaymentCommand(httpContext, result, correlation);
            })
            .WithName("CancelFinanceManualBankPaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CancelManualBankPaymentRequest>("application/json")
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);

        // Refund cancel/reject slice (S10 tren): status change only, under the payment's lock; reservation released.
        endpoints.MapPost(ManualBankPaymentsPath + "/{paymentId:guid}/rejection", async (
                Guid paymentId, HttpContext httpContext, IManualBankPaymentClosureServiceV1 service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<RejectManualBankPaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return ManualBankPaymentCommand(httpContext, result, correlation);
            })
            .WithName("RejectFinanceManualBankPaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RejectManualBankPaymentRequest>("application/json")
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ManualBankPaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable(FinanceCustomerRefundProblemCodesV1.CashUseUnavailable);

        endpoints.MapGet(ManualBankPaymentsPath, async (
                [FromQuery] string? cursor, HttpContext httpContext, IManualBankPaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    cursor, cancellationToken);
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceManualBankPaymentsV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<ManualBankPaymentPage>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // KIM-D64 (AG-034): the party's payments not yet recorded, listed beside a pending cari IBAN change. Read only.
        endpoints.MapGet(ManualBankPaymentsPath + "/unrecorded-for-party/{partyId:guid}", async (
                Guid partyId, [FromQuery] string? cursor, HttpContext httpContext, IManualBankPaymentPartyPendingReadV1 service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListUnrecordedForPartyAsync(Context(companyContext, currentUser, correlation),
                    partyId, cursor, cancellationToken);
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceManualBankPaymentsUnrecordedForPartyV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .RequiresNonEmptyGuidPathParameter("partyId")
            .Produces<ManualBankPaymentPage>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ManualBankPaymentsPath + "/{paymentId:guid}", async (
                Guid paymentId, HttpContext httpContext, IManualBankPaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), paymentId, cancellationToken));
            })
            .WithName("GetFinanceManualBankPaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<ManualBankPaymentView>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// FNS-D25 (API-25): the payment not tied to a party over HTTP, shaped like the manual bank payment: strict body,
    /// the route id equal to the body id, the module's (A) idempotency reader, code-less 400/401/403/404/503.
    /// </summary>
    private static void MapExpensePaymentEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(ExpensePaymentsPath, async (
                HttpContext httpContext,
                IExpensePaymentService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ExpensePaymentDraftSaveRequest>(httpContext, cancellationToken)
                    is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.DraftSaveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("SaveFinanceExpensePaymentDraftV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ExpensePaymentDraftSaveRequest>("application/json")
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(ExpensePaymentsPath + "/{paymentId:guid}/approval", async (
                Guid paymentId, HttpContext httpContext, IExpensePaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ApproveExpensePaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceExpensePaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApproveExpensePaymentRequest>("application/json")
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(ExpensePaymentsPath + "/{paymentId:guid}/record", async (
                Guid paymentId, HttpContext httpContext, IExpensePaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<RecordExpensePaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.RecordAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RecordFinanceExpensePaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RecordExpensePaymentRequest>("application/json")
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // FNS-D208/D210: a record-first expense payment is approved after its record by a holder of
        // finance.expense-payment.approve who neither recorded, prepared nor revised it. The approval moves no money.
        endpoints.MapPost(ExpensePaymentsPath + "/{paymentId:guid}/recorded-approval", async (
                Guid paymentId, HttpContext httpContext, IExpensePaymentRecordApprovalService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ApproveRecordedExpensePaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.ApproveRecordedAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceRecordedExpensePaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApproveRecordedExpensePaymentRequest>("application/json")
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // FNS-D213/D215: the rejection of a recorded expense payment writes its own reversal on the company business day of
        // the decision (the request carries no date), under the balance guard of that day (FNS-D11).
        endpoints.MapPost(ExpensePaymentsPath + "/{paymentId:guid}/recorded-rejection", async (
                Guid paymentId, HttpContext httpContext, IExpensePaymentRecordApprovalService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<RejectRecordedExpensePaymentRequest>(httpContext, cancellationToken)
                    is not { } request || request.PaymentId != paymentId)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.RejectRecordedAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceRecordedExpensePaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RejectRecordedExpensePaymentRequest>("application/json")
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status200OK)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status409Conflict)
            .Produces<ExpensePaymentCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ExpensePaymentsPath, async (
                [FromQuery] string? cursor, HttpContext httpContext, IExpensePaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    cursor, cancellationToken);
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceExpensePaymentsV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<ExpensePaymentPage>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // Registered before the {paymentId:guid} detail route; the literal segment is not a guid, so the two never meet.
        endpoints.MapGet(ExpenseItemsPath, async (
                HttpContext httpContext, IExpensePaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.ExpenseItemsAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinanceExpenseItemsV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<ExpenseItemCatalogView>().ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        // The source account's currency and money profile for a new draft; registered before the detail route.
        endpoints.MapGet(ExpensePaymentDraftContextPath, async (
                [FromQuery] string? sourceKind, [FromQuery] string? treasuryAccountId, [FromQuery] string? occurredOn,
                HttpContext httpContext, IExpensePaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadExpenseSourceKind(sourceKind, out var kind)
                    || !Guid.TryParseExact(treasuryAccountId, "D", out var accountId) || accountId == Guid.Empty
                    || !DateOnly.TryParseExact(occurredOn, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                return Read(await service.DraftContextAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), kind, accountId, date, cancellationToken));
            })
            .WithName("GetFinanceExpensePaymentDraftContextV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<ExpensePaymentDraftContextView>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ExpensePaymentsPath + "/{paymentId:guid}", async (
                Guid paymentId, HttpContext httpContext, IExpensePaymentService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), paymentId, cancellationToken));
            })
            .WithName("GetFinanceExpensePaymentV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<ExpensePaymentView>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// FIN-T04b: the manual-receipt draft over HTTP, faithful to the #258 bodies. The company is only
    /// the server context (<c>X-Company-Id</c> + access); the actor and correlation are the host's.
    /// <list type="bullet">
    /// <item><b>Save</b> returns the #258 <c>CommandResult</c> for the outcomes a client acts on: Succeeded
    /// 200, ValidationFailed 422 (its issues), VersionConflict / IdempotencyConflict 409. Denied and
    /// Unavailable are the platform problems 403 <c>forbidden</c> and 503 <c>service_unavailable</c>. A replay
    /// (ADR-011) carries <c>Idempotency-Replayed</c> and <c>Idempotency-Original-Correlation-Id</c>: a stored
    /// success, or a recorded terminal refusal (§7, FIN-UI-1: draft not found 422, stale version 409).</item>
    /// <item><b>Reads</b> return the resource on 200; NotFound 404, Denied 403 and Unavailable 503 are
    /// platform problems. A malformed or foreign list cursor is 400.</item>
    /// </list>
    /// Permission is not a route policy: the services ask the Finance permission port afresh at every
    /// fence (#276), so a revocation in flight is seen. Record exists since FIN-T05a and decides its period from occurredOn (K1, #66 5748258299); Reverse has no route (FIN-T06).
    /// </summary>
    private static void MapManualReceiptEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(DraftsPath, async (
                HttpContext httpContext,
                IManualReceiptService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (!httpContext.Request.HasJsonContentType())
                {
                    return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                DraftSaveRequest? request;
                try
                {
                    request = await JsonSerializer.DeserializeAsync<DraftSaveRequest>(httpContext.Request.Body, ContractJson,
                        cancellationToken);
                }
                catch (JsonException)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (request is null)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.DraftSaveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("SaveFinanceManualReceiptDraftV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored success (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<DraftSaveRequest>("application/json")
            .Produces<CommandResult>(StatusCodes.Status200OK)
            .Produces<CommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // FIN-T05a: the Record of a realized manual bank receipt (card #66 5743678389): one money event, exactly once,
        // under the narrow Record name (Ö4). The route's source id and the body's draftId name the same source. The
        // period follows occurredOn (K1, #66 5748258299); a closed period is a 422 finance_period_not_open and a rule
        // that could not decide is a 422 finance_period_rule_unavailable — different answers, both before any write.
        endpoints.MapPost(ManualReceiptsPath + "/{sourceId:guid}/record", async (
                Guid sourceId,
                HttpContext httpContext,
                IManualReceiptService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (!httpContext.Request.HasJsonContentType())
                {
                    return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var request = await ReadBodyAsync<RecordRequest>(httpContext, cancellationToken);
                if (request is null || request.DraftId != sourceId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                var result = await service.RecordAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RecordFinanceManualReceiptV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored success (200) and the recorded terminal refusals (§7: a missing source
            // is a 422, a stale version a 409).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RecordRequest>("application/json")
            .Produces<CommandResult>(StatusCodes.Status200OK)
            .Produces<CommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(ManualReceiptsPath + "/{sourceId:guid}/reversal-proposals", async (
                Guid sourceId,
                HttpContext httpContext,
                IReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<ProposeReversalRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.SourceId != sourceId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceManualReceiptReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ProposeReversalRequest>("application/json")
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status200OK)
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // E-35 (FNS-D207, FNS-D210): a recorded cash receipt is approved by a holder of finance.manual-receipt.approve who did
        // not record it (the recorder is a 403). The approval moves no money.
        endpoints.MapPost(ManualReceiptsPath + "/{sourceId:guid}/cash-approval", async (
                Guid sourceId,
                HttpContext httpContext,
                ICashReceiptApprovalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<ApproveCashReceiptRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.SourceId != sourceId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceCashReceiptV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApproveCashReceiptRequest>("application/json")
            .Produces<CommandResult>(StatusCodes.Status200OK)
            .Produces<CommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // E-35 (FNS-D211, FNS-D212, FNS-D214): the rejection of a recorded cash receipt writes its own reversal in the cash book on
        // the company business day of the decision (a request date other than that day is a 422), under the cash balance guard of
        // that day (FNS-D11); a distributed receipt is refused until it is unallocated.
        endpoints.MapPost(ManualReceiptsPath + "/{sourceId:guid}/cash-rejection", async (
                Guid sourceId,
                HttpContext httpContext,
                ICashReceiptApprovalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<RejectCashReceiptRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.SourceId != sourceId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceCashReceiptV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RejectCashReceiptRequest>("application/json")
            .Produces<CommandResult>(StatusCodes.Status200OK)
            .Produces<CommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(ReversalProposalsPath + "/{proposalId:guid}/approval", async (
                Guid proposalId,
                HttpContext httpContext,
                IReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<ApproveReversalRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.ProposalId != proposalId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceManualReceiptReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApproveReversalRequest>("application/json")
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status200OK)
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(ReversalProposalsPath + "/{proposalId:guid}/rejection", async (
                Guid proposalId,
                HttpContext httpContext,
                IReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<RejectReversalRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.ProposalId != proposalId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceManualReceiptReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RejectReversalRequest>("application/json")
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status200OK)
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<ReversalProposalCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ReversalProposalsPath + "/pending", async (
                HttpContext httpContext,
                IReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.PendingAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetPendingFinanceManualReceiptReversalsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<ReversalProposalPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ReversalProposalsPath + "/{proposalId:guid}", async (
                Guid proposalId,
                HttpContext httpContext,
                IReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), proposalId, cancellationToken));
            })
            .WithName("GetFinanceManualReceiptReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<ReversalProposalView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        // API-23: maker-checker reversal of a recorded manual bank payment (an appended counter-event).
        endpoints.MapPost(ManualBankPaymentsPath + "/{paymentId:guid}/reversal-proposals", async (
                Guid paymentId,
                HttpContext httpContext,
                IPaymentReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<ProposePaymentReversalRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.PaymentId != paymentId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceManualBankPaymentReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ProposePaymentReversalRequest>("application/json")
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status200OK)
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(PaymentReversalProposalsPath + "/{proposalId:guid}/approval", async (
                Guid proposalId,
                HttpContext httpContext,
                IPaymentReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<ApprovePaymentReversalRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.ProposalId != proposalId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceManualBankPaymentReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApprovePaymentReversalRequest>("application/json")
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status200OK)
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(PaymentReversalProposalsPath + "/{proposalId:guid}/rejection", async (
                Guid proposalId,
                HttpContext httpContext,
                IPaymentReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                if (await ReadBodyAsync<RejectPaymentReversalRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }
                if (request.ProposalId != proposalId)
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }
                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceManualBankPaymentReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RejectPaymentReversalRequest>("application/json")
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status200OK)
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PaymentReversalProposalCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(PaymentReversalProposalsPath + "/pending", async (
                HttpContext httpContext,
                IPaymentReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.PendingAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetPendingFinanceManualBankPaymentReversalsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PaymentReversalProposalPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(PaymentReversalProposalsPath + "/{proposalId:guid}", async (
                Guid proposalId,
                HttpContext httpContext,
                IPaymentReversalProposalService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), proposalId, cancellationToken));
            })
            .WithName("GetFinanceManualBankPaymentReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PaymentReversalProposalView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ManualReceiptsPath, async (
                [FromQuery] string? cursor,
                HttpContext httpContext,
                IManualReceiptService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    new SourceListRequest(cursor), cancellationToken);
                // The list has no "not found": the service answers NotFound only for a malformed or foreign cursor.
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceManualReceiptsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<SourcePage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // FNS-D263: the supplier account's open advances, for the receipt form (draft-save permission; amounts by their own).
        endpoints.MapGet(ManualReceiptsPath + "/open-advances", async (
                Guid partyId,
                Guid companyAccountId,
                Guid currencyId,
                HttpContext httpContext,
                IReceiptOpenAdvanceReader reader,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await reader.OpenAdvancesAsync(Context(companyContext, currentUser, correlation), partyId,
                    companyAccountId, currencyId, cancellationToken));
            })
            .WithName("GetFinanceReceiptOpenAdvancesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<ReceiptOpenAdvancesV1>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(ManualReceiptsPath + "/{sourceId:guid}", async (
                Guid sourceId,
                HttpContext httpContext,
                IManualReceiptService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    new SourceDetailRequest(sourceId), cancellationToken));
            })
            .WithName("GetFinanceManualReceiptV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<SourceDetail>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(BankAccountsPath, async (
                HttpContext httpContext,
                IFinanceBankAccountReader banks,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await banks.ListAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken));
            })
            .WithName("GetFinanceBankAccountsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<BankAccountPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// FIN-UI-1: the bank-account master (FS0) over HTTP, for F-04. The company is only the server
    /// context; the proposer and approver are the authenticated actors.
    /// <list type="bullet">
    /// <item><b>Propose / approve</b> answer the <c>BankAccountCommandResult</c> with the save's mapping:
    /// Succeeded 200, ValidationFailed 422, VersionConflict / IdempotencyConflict 409, Denied 403 and
    /// Unavailable 503 as the platform problems, the ADR-011 replay headers on a replay. Ö4 holds in the
    /// service and the database: the proposer's own approval is Denied (403).</item>
    /// <item><b>Master list</b> (read authority): the company's accounts, proposals included, each with
    /// whether the caller proposed it.</item>
    /// <item><b>Currency candidates</b> (propose authority): Settings' candidates as given; empty is
    /// "no candidates", never a default.</item>
    /// </list>
    /// </summary>
    private static void MapBankAccountEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(BankAccountsPath, async (
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<BankAccountProposeRequest>(httpContext, cancellationToken) is not { } request)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceBankAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<BankAccountProposeRequest>("application/json")
            .Produces<BankAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<BankAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<BankAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(BankAccountsPath + "/{accountId:guid}/approval", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<BankAccountApprovalBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new BankAccountApproveRequest(accountId, body.ExpectedVersion), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceBankAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored approval (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<BankAccountApprovalBody>("application/json")
            .Produces<BankAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<BankAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<BankAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // D4 (#66 5749046401): the IBAN change's own Ö4 pair. Two routes rather than one PATCH, because
        // proposing and approving are two decisions by two people — the same reason the card itself has
        // two. They carry the EXISTING propose/approve permission names; nothing new is granted here.
        endpoints.MapPost(BankAccountsPath + "/{accountId:guid}/iban-change", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<BankAccountIbanChangeBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ProposeIbanChangeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key),
                    new BankAccountIbanChangeProposeRequest(accountId, body.ExpectedVersion, body.Iban, body.Reason),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceBankAccountIbanChangeV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<BankAccountIbanChangeBody>("application/json")
            .Produces<BankAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<BankAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<BankAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(BankAccountsPath + "/{accountId:guid}/iban-change/approval", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<BankAccountApprovalBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ApproveIbanChangeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new BankAccountIbanChangeApproveRequest(accountId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceBankAccountIbanChangeV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<BankAccountApprovalBody>("application/json")
            .Produces<BankAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<BankAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<BankAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // YOL-D118 (SINAN-CEVAP #1189 7660186861 item 3, "Tek adımda"): give or change an account's short code in
        // one step on the EXISTING propose name; no approval route, because the decision chose no Ö4 for it.
        endpoints.MapPost(BankAccountsPath + "/{accountId:guid}/code", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<BankAccountCodeBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.SetCodeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new BankAccountCodeSetRequest(accountId, body.ExpectedVersion, body.Code),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("SetFinanceBankAccountCodeV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<BankAccountCodeBody>("application/json")
            .Produces<BankAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<BankAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<BankAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(BankAccountMasterPath, async (
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.ListMasterAsync(Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinanceBankAccountMasterV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<BankAccountMasterPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(BankAccountCurrencyCandidatesPath, async (
                HttpContext httpContext,
                IFinanceBankAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.CurrencyCandidatesAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken));
            })
            .WithName("GetFinanceBankAccountCurrencyCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<BankAccountCurrencyCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// API-30: the cash account (kasa) master over HTTP. A definition only — no balance, no money. The
    /// company is only the server context; proposer and decider are the authenticated actors.
    /// <list type="bullet">
    /// <item><b>Propose / approve / reject</b> answer <c>CashAccountCommandResult</c>: Succeeded 200,
    /// ValidationFailed 422, VersionConflict / IdempotencyConflict 409, Denied 403, Unavailable 503, the
    /// ADR-011 replay headers on a replay. The proposer's own decision is Denied (403), in the service and
    /// the database.</item>
    /// <item><b>Passivation / reactivation</b> (each its own propose/approve authority): proposal, approval
    /// and rejection with the same answers; the account moves only on approval by a different actor.</item>
    /// <item><b>List / detail</b> (read authority): proposals and rejections only to a proposer or
    /// approver; approved and passive accounts to every reader; a hidden or foreign account is 404.</item>
    /// <item><b>Currency candidates</b> (propose authority): Settings' candidates as given.</item>
    /// </list>
    /// </summary>
    private static void MapCashAccountEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(CashAccountsPath, async (
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CashAccountProposeRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceCashAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<CashAccountProposeRequest>("application/json")
            .Produces<CashAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CashAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CashAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CashAccountsPath + "/{accountId:guid}/approval", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CashAccountApprovalBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new CashAccountApproveRequest(accountId, body.ExpectedVersion), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceCashAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored decision (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CashAccountApprovalBody>("application/json")
            .Produces<CashAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CashAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CashAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CashAccountsPath + "/{accountId:guid}/rejection", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CashAccountRejectionBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new CashAccountRejectRequest(accountId, body.ExpectedVersion, body.Reason), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceCashAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored decision (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CashAccountRejectionBody>("application/json")
            .Produces<CashAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CashAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CashAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CashAccountsPath, async (
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.ListAsync(Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinanceCashAccountsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CashAccountMasterPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CashAccountsPath + "/{accountId:guid}", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.GetAsync(Context(companyContext, currentUser, correlation), accountId,
                    cancellationToken));
            })
            .WithName("GetFinanceCashAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CashAccountView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CashAccountCurrencyCandidatesPath, async (
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.CurrencyCandidatesAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken));
            })
            .WithName("GetFinanceCashAccountCurrencyCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CashAccountCurrencyCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        MapCashAccountStateChangeEndpoints(endpoints, CashAccountStateChange.Passivation, "passivation", "Passivation");
        MapCashAccountStateChangeEndpoints(endpoints, CashAccountStateChange.Reactivation, "reactivation", "Reactivation");
    }

    /// <summary>
    /// API-85a (F018 §L1; FNS-D27/D27a, FNS-D56/D57(3)): the party credit limit master. A holder of the approve authority
    /// sets (<c>POST /</c>) or removes (<c>POST /removals</c>) an account's limit in one step; a holder of the
    /// propose authority proposes (<c>POST /proposals</c>) and a different approver approves or rejects it. Every
    /// write names the account's limit revision (or the proposal's version): a stale one is a recorded 409. The
    /// proposer's own decision is Denied (403). Reads: the list, one account, its history and Settings' money
    /// currency candidates. 401/403/404/503 are code-less.
    /// </summary>
    private static void MapCreditLimitEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(CreditLimitsPath, async (
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCreditLimitSetRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.SetAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("SetFinancePartyCreditLimitV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitSetRequest>("application/json")
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditLimitsPath + "/removals", async (
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCreditLimitRemoveRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.RemoveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RemoveFinancePartyCreditLimitV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitRemoveRequest>("application/json")
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditLimitsPath + "/proposals", async (
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCreditLimitProposeRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinancePartyCreditLimitV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitProposeRequest>("application/json")
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditLimitsPath + "/proposals/{proposalId:guid}/approval", async (
                Guid proposalId,
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCreditLimitApprovalBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new PartyCreditLimitApproveRequest(proposalId, body.ExpectedVersion), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinancePartyCreditLimitV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitApprovalBody>("application/json")
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditLimitsPath + "/proposals/{proposalId:guid}/rejection", async (
                Guid proposalId,
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCreditLimitRejectionBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new PartyCreditLimitRejectRequest(proposalId, body.ExpectedVersion, body.Reason), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinancePartyCreditLimitV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCreditLimitRejectionBody>("application/json")
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCreditLimitCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CreditLimitsPath, async (
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                FinancePartyDisplayHost partyDisplays,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var context = Context(companyContext, currentUser, correlation);
                var result = await master.ListAsync(context, cancellationToken);
                if (result is not { Outcome: ReadOutcome.Found, Resource: { } page })
                    return Read(result);
                // UX-04: Cari's current presentation of each account's party; null where Cari does not answer it.
                var displays = await partyDisplays.ReadAsync(context.CompanyId, context.ActorId,
                    page.Items.Select(item => item.Account.PartyId), cancellationToken);
                return Read(result with
                {
                    Resource = page with
                    {
                        Items = [.. page.Items.Select(item => item with { PartyDisplay = displays.GetValueOrDefault(item.Account.PartyId) })],
                    },
                });
            })
            .WithName("GetFinancePartyCreditLimitsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCreditLimitListPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CreditLimitsPath + "/accounts/{companyAccountId:guid}", async (
                Guid companyAccountId,
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.GetAccountAsync(Context(companyContext, currentUser, correlation), companyAccountId,
                    cancellationToken));
            })
            .WithName("GetFinancePartyCreditLimitAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCreditLimitAccountView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CreditLimitsPath + "/accounts/{companyAccountId:guid}/history", async (
                Guid companyAccountId,
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.HistoryAsync(Context(companyContext, currentUser, correlation), companyAccountId,
                    cancellationToken));
            })
            .WithName("GetFinancePartyCreditLimitHistoryV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCreditLimitHistoryPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CreditLimitsPath + "/currency-candidates", async (
                HttpContext httpContext,
                IFinancePartyCreditLimitMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.CurrencyCandidatesAsync(Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinancePartyCreditLimitCurrencyCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCreditLimitCurrencyCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// F018 §L3: the Cari card's Finance panel — one company account's credit limit, open receivables, held and weighted
    /// collateral, collateral utilization and documentary risk, each with its own state (Withheld when the caller may not
    /// read it, Unavailable when Finance cannot compute it). Under the credit limit read or the collateral read; neither
    /// is 403, an account the caller cannot see is 404, an authority that cannot be measured is 503. Gross risk and the
    /// limit headroom are the Sales risk read's, not this one's.
    /// </summary>
    private static void MapPartyCreditPanelEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(PartyCreditPanelPath + "/parties/{partyId:guid}/accounts/{companyAccountId:guid}", async (
                Guid partyId,
                Guid companyAccountId,
                HttpContext httpContext,
                IFinancePartyCreditPanelReader reader,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await reader.GetAsync(Context(companyContext, currentUser, correlation), partyId,
                    companyAccountId, cancellationToken));
            })
            .WithName("GetFinancePartyCreditPanelV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCreditPanelView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// API-85b (F018 §L2; FNS-D57/D31/D58): the customer collateral master. A record, a change or a release is one step
    /// (no proposal, no approval), effective at once; a change or a release names the collateral's current revision. A
    /// stale revision is 409 <c>version_conflict</c>; a type that is not a Settings candidate is 422
    /// <c>collateral_type_not_a_candidate</c>, a cheque/note class 422 <c>collateral_type_is_instrument</c>; a Settings
    /// type catalog that cannot answer is 503. The account read shows the weighted collateral and the documentary risk
    /// separately.
    /// </summary>
    private static void MapCollateralEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(CollateralsPath, async (
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCollateralRecordRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.RecordAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RecordFinancePartyCollateralV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCollateralRecordRequest>("application/json")
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CollateralsPath + "/{collateralId:guid}/changes", async (
                Guid collateralId,
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCollateralChangeBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ChangeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new PartyCollateralChangeRequest(collateralId, body.ExpectedRevision,
                        body.CollateralTypeId, body.CurrencyId, body.Amount, body.ValidFrom, body.ValidUntil,
                        body.DocumentReference, body.BankInstitutionId, body.BankSourceVersion), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ChangeFinancePartyCollateralV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCollateralChangeBody>("application/json")
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CollateralsPath + "/{collateralId:guid}/release", async (
                Guid collateralId,
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<PartyCollateralReleaseBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ReleaseAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new PartyCollateralReleaseRequest(collateralId, body.ExpectedRevision,
                        body.Reason), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ReleaseFinancePartyCollateralV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<PartyCollateralReleaseBody>("application/json")
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status200OK)
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<PartyCollateralCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CollateralsPath + "/accounts/{companyAccountId:guid}", async (
                Guid companyAccountId,
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.GetAccountAsync(Context(companyContext, currentUser, correlation), companyAccountId,
                    cancellationToken));
            })
            .WithName("GetFinancePartyCollateralAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCollateralAccountView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CollateralsPath + "/accounts/{companyAccountId:guid}/history", async (
                Guid companyAccountId,
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.HistoryAsync(Context(companyContext, currentUser, correlation), companyAccountId,
                    cancellationToken));
            })
            .WithName("GetFinancePartyCollateralHistoryV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCollateralHistoryPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CollateralsPath + "/type-candidates", async (
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.TypeCandidatesAsync(Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinancePartyCollateralTypeCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCollateralTypeCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CollateralsPath + "/currency-candidates", async (
                HttpContext httpContext,
                IFinancePartyCollateralMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await master.CurrencyCandidatesAsync(Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("GetFinancePartyCollateralCurrencyCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<PartyCollateralCurrencyCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// FIN-S9 (FNS-D23): the cash, bank and party opening balances, only while the Settings opening period is open. A
    /// specialist proposes; a manager other than the proposer approves or rejects with the expected version. A closed
    /// period is 422 <c>opening_period_closed</c> on a command and 404 on the list; a period Settings cannot answer is 503
    /// <c>opening_period_unavailable</c>. The proposer's own decision is 403 <c>finance_approver_is_proposer</c>; a stale
    /// version is 409 <c>version_conflict</c>; a second live opening for the same target and currency is 422
    /// <c>opening_balance_exists</c>; a party account and currency already held by a P2-e open item opening (a live batch
    /// line or a recorded opening open item) is 422 <c>opening_open_items_exist</c> on approve; a cash or bank account and
    /// currency held by a pending line of a Q-04 B cash/bank opening batch is 422 <c>opening_balance_in_batch</c> on
    /// propose. A new party account target
    /// proposal is 422 <c>opening_balance_party_target_closed</c> on <c>targetKind</c> and records nothing (SINAN-CEVAP
    /// 7560779188, YOL-D52: party openings are entered only as open item openings). An approved opening moves no money
    /// (FNS-D23 limits).
    /// </summary>
    // FIN-SC47 (FNS-D87, FNS-D88, FNS-D93, FNS-D94): the credit account with its imported bank repayment plan.
    // The screen, the FNS-D95 limit warning and the FNS-D97 voucher proposal are W6.
    private static void MapCreditAccountEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(CreditAccountsPath, async (
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.ListAsync(Context(companyContext, currentUser, correlation), cancellationToken));
            })
            .WithName("ListFinanceCreditAccountsV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CreditAccountListPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CreditAccountsPath + "/currency-candidates", async (
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.CurrencyCandidatesAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken));
            })
            .WithName("GetFinanceCreditAccountCurrencyCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CreditAccountCurrencyCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CreditAccountsPath + "/{creditAccountId:guid}", async (
                Guid creditAccountId,
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.GetAsync(Context(companyContext, currentUser, correlation), creditAccountId,
                    cancellationToken));
            })
            .WithName("GetFinanceCreditAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<CreditAccountView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        // FNS-D94: the side-effect-free plan check (no idempotency key; nothing is stored).
        endpoints.MapPost(CreditAccountsPath + "/plan-validation", async (
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (await ReadBodyAsync<CreditPlanValidationRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                return Read(await service.ValidatePlanAsync(Context(companyContext, currentUser, correlation), body,
                    cancellationToken));
            })
            .WithName("ValidateFinanceCreditPlanV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Accepts<CreditPlanValidationRequest>("application/json")
            .Produces<CreditPlanValidationView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditAccountsPath, async (
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CreditAccountProposeRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceCreditAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable result: the stored answer (200); a proposal records no terminal refusal.
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<CreditAccountProposeRequest>("application/json")
            .Produces<CreditAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CreditAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CreditAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditAccountsPath + "/{creditAccountId:guid}/approve", async (
                Guid creditAccountId,
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CreditAccountApproveBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new CreditAccountApproveRequest(creditAccountId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceCreditAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CreditAccountApproveBody>("application/json")
            .Produces<CreditAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CreditAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CreditAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CreditAccountsPath + "/{creditAccountId:guid}/reject", async (
                Guid creditAccountId,
                HttpContext httpContext,
                IFinanceCreditAccountService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CreditAccountRejectBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key),
                    new CreditAccountRejectRequest(creditAccountId, body.ExpectedVersion, body.Reason),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceCreditAccountV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CreditAccountRejectBody>("application/json")
            .Produces<CreditAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CreditAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CreditAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    private static void MapOpeningBalanceEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet(OpeningBalancesPath + "/period", async (
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.GetPeriodAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken));
            })
            .WithName("GetFinanceOpeningPeriodV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<OpeningPeriodView>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(OpeningBalancesPath, async (
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                FinancePartyDisplayHost partyDisplays,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var context = Context(companyContext, currentUser, correlation);
                var result = await service.ListAsync(context, cancellationToken);
                if (result is not { Outcome: ReadOutcome.Found, Resource: { } page })
                    return Read(result);
                // UX-04: one display per listed party target's party; a party Cari does not answer is absent.
                var displays = await partyDisplays.ReadAsync(context.CompanyId, context.ActorId,
                    page.Items.Where(item => item.TargetKind == OpeningBalanceTargetKind.PartyAccount && item.PartyId is not null)
                        .Select(item => item.PartyId!.Value), cancellationToken);
                return Read(result with
                {
                    Resource = page with
                    {
                        PartyDisplays = [.. displays.OrderBy(pair => pair.Key).Select(pair =>
                            new OpeningBalancePartyDisplay(pair.Key, pair.Value.Code, pair.Value.LegalName, pair.Value.TradeName))],
                    },
                });
            })
            .WithName("ListFinanceOpeningBalancesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<OpeningBalanceListPage>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(OpeningBalancesPath + "/currency-candidates", async (
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.CurrencyCandidatesAsync(Context(companyContext, currentUser, correlation),
                    cancellationToken));
            })
            .WithName("GetFinanceOpeningBalanceCurrencyCandidatesV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            .Produces<OpeningBalanceCurrencyCandidates>()
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OpeningBalancesPath, async (
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<OpeningBalanceProposeRequest>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ProposeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), body, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceOpeningBalanceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable result: the stored answer (200); a proposal records no terminal refusal.
            .WithIdempotencyContract(StatusCodes.Status200OK)
            .Accepts<OpeningBalanceProposeRequest>("application/json")
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status200OK)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OpeningBalancesPath + "/{openingBalanceId:guid}/approve", async (
                Guid openingBalanceId,
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<OpeningBalanceApproveBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), new OpeningBalanceApproveRequest(openingBalanceId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceOpeningBalanceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<OpeningBalanceApproveBody>("application/json")
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status200OK)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OpeningBalancesPath + "/{openingBalanceId:guid}/reject", async (
                Guid openingBalanceId,
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<OpeningBalanceRejectBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key),
                    new OpeningBalanceRejectRequest(openingBalanceId, body.ExpectedVersion, body.Reason),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceOpeningBalanceV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<OpeningBalanceRejectBody>("application/json")
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status200OK)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // FNS-D85: the correction of an approved opening is a reversal (proposed, then decided by another person).
        endpoints.MapPost(OpeningBalancesPath + "/{openingBalanceId:guid}/reversal", async (
                Guid openingBalanceId,
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<OpeningBalanceReversalProposeBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ProposeReversalAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key),
                    new OpeningBalanceReversalProposeRequest(openingBalanceId, body.ExpectedVersion, body.Reason),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceOpeningBalanceReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<OpeningBalanceReversalProposeBody>("application/json")
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status200OK)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OpeningBalancesPath + "/{openingBalanceId:guid}/reversal/approve", async (
                Guid openingBalanceId,
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<OpeningBalanceApproveBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.ApproveReversalAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key),
                    new OpeningBalanceReversalApproveRequest(openingBalanceId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceOpeningBalanceReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<OpeningBalanceApproveBody>("application/json")
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status200OK)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(OpeningBalancesPath + "/{openingBalanceId:guid}/reversal/reject", async (
                Guid openingBalanceId,
                HttpContext httpContext,
                IFinanceOpeningBalanceService service,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<OpeningBalanceRejectBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await service.RejectReversalAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key),
                    new OpeningBalanceReversalRejectRequest(openingBalanceId, body.ExpectedVersion, body.Reason),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceOpeningBalanceReversalV1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored answer (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<OpeningBalanceRejectBody>("application/json")
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status200OK)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<OpeningBalanceCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// Passivation or reactivation of a cash account: the proposal, its approval and its rejection, each
    /// with the account's expected version. Same answers as the opening commands; the proposer's own
    /// decision is Denied (403). A passivation whose balance is not zero is 422
    /// <c>cash_account_balance_not_zero</c>; a reactivation whose currency Settings no longer allows is 422
    /// <c>cash_account_currency_not_a_candidate</c> (FNS-D41).
    /// </summary>
    private static void MapCashAccountStateChangeEndpoints(IEndpointRouteBuilder endpoints, CashAccountStateChange change,
        string segment, string name)
    {
        var path = CashAccountsPath + "/{accountId:guid}/" + segment;
        endpoints.MapPost(path, async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CashAccountStateChangeBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ProposeStateChangeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), change, new CashAccountStateChangeRequest(accountId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ProposeFinanceCashAccount" + name + "V1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored proposal (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CashAccountStateChangeBody>("application/json")
            .Produces<CashAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CashAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CashAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(path + "/approval", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CashAccountStateChangeBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.ApproveStateChangeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), change, new CashAccountStateChangeRequest(accountId, body.ExpectedVersion),
                    cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceCashAccount" + name + "V1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored decision (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CashAccountStateChangeBody>("application/json")
            .Produces<CashAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CashAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CashAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(path + "/rejection", async (
                Guid accountId,
                HttpContext httpContext,
                IFinanceCashAccountMaster master,
                ICompanyContext companyContext,
                ICurrentUser currentUser,
                ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                {
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                }

                if (await ReadBodyAsync<CashAccountRejectionBody>(httpContext, cancellationToken) is not { } body)
                {
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                }

                var result = await master.RejectStateChangeAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), change,
                    new CashAccountStateChangeRejectRequest(accountId, body.ExpectedVersion, body.Reason), cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceCashAccount" + name + "V1")
            .WithTags("Finance")
            .RequireAuthorization()
            .RequireCompanyContext()
            // The replayable results: the stored decision (200) and the recorded terminal refusals (§7).
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CashAccountRejectionBody>("application/json")
            .Produces<CashAccountCommandResult>(StatusCodes.Status200OK)
            .Produces<CashAccountCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .Produces<CashAccountCommandResult>(StatusCodes.Status409Conflict)
            .ProducesErpAuthenticatedProblems()
            .ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody()
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>
    /// A command's answer: the outcomes a client acts on carry the result (Succeeded 200,
    /// ValidationFailed 422, VersionConflict / IdempotencyConflict 409); Denied and Unavailable are the
    /// platform's problems (403 <c>forbidden</c>, 503 <c>service_unavailable</c>), as on every route. A
    /// replay (ADR-011 §4) carries <c>Idempotency-Replayed</c> and <c>Idempotency-Original-Correlation-Id</c>.
    /// </summary>
    /// <summary>
    /// S10 / FNS-D270: a manual payment command answer. The customer refund cash-use 503 carries its code in a body written here
    /// (the platform problem writer replaces the code of every Results.Problem 503 with service_unavailable); every other
    /// answer is <see cref="Command{T}"/>'s. The passive refund line's writer (UnavailableProblem) was folded in here: ONE writer.
    /// </summary>
    private static IResult ManualBankPaymentCommand(HttpContext httpContext, ManualBankPaymentCommandResult result,
        ICorrelationContext correlation)
    {
        if (result.Outcome == CommandOutcome.Unavailable && result.Issues.FirstOrDefault(issue => string.Equals(issue.Code,
                FinanceCustomerRefundProblemCodesV1.CashUseUnavailable, StringComparison.Ordinal)) is { } refusal)
        {
            // The ErpProblemDetailsContract shape (type, title, status, detail, code, correlationId), the platform 503 texts.
            return Results.Json(new
            {
                type = "https://www.rfc-editor.org/rfc/rfc9110#section-15.6.4",
                title = "Hizmet geçici olarak kullanılamıyor.",
                status = StatusCodes.Status503ServiceUnavailable,
                detail = "Lütfen daha sonra yeniden deneyin.",
                code = FinanceCustomerRefundProblemCodesV1.CashUseUnavailable,
                // The passive party gate's refusal names its issue field (money.amount); the opening lane's carries one too.
                field = refusal.Field,
                correlationId = correlation.IsResolved ? correlation.CorrelationId : null,
            }, (JsonSerializerOptions?)null, "application/problem+json", StatusCodes.Status503ServiceUnavailable);
        }

        return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
    }

    private static IResult Command<T>(HttpContext httpContext, T result, CommandOutcome outcome, bool isReplay,
        string originalCorrelationId)
    {
        if (isReplay)
        {
            httpContext.Response.Headers["Idempotency-Replayed"] = "true";
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = originalCorrelationId;
        }

        return outcome switch
        {
            CommandOutcome.Succeeded => Results.Json(result, ContractJson, statusCode: StatusCodes.Status200OK),
            CommandOutcome.ValidationFailed =>
                Results.Json(result, ContractJson, statusCode: StatusCodes.Status422UnprocessableEntity),
            CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict =>
                Results.Json(result, ContractJson, statusCode: StatusCodes.Status409Conflict),
            CommandOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
            CommandOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => throw new InvalidOperationException("Finance command returned an undefined outcome."),
        };
    }

    private static IResult OfficialInvoiceApply(HttpContext httpContext,
        FinanceOfficialInvoiceImportApplyResultV1 result)
    {
        if (result.Admission is { IsReplay: true } admission)
        {
            httpContext.Response.Headers["Idempotency-Replayed"] = "true";
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = admission.OriginalCorrelationId;
        }

        if (!result.Preview.IsValid) return Results.Json(result, ContractJson,
            statusCode: StatusCodes.Status422UnprocessableEntity);
        if (result.ApprovedSource is { Outcome: not ReadOutcome.Found } source)
            return OfficialInvoiceReadFailure(source.Outcome);
        if (result.Admission is { Outcome: not CommandOutcome.Succeeded } command)
            return command.Outcome switch
            {
                CommandOutcome.ValidationFailed => Results.Json(result, ContractJson,
                    statusCode: StatusCodes.Status422UnprocessableEntity),
                CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => Results.Json(result, ContractJson,
                    statusCode: StatusCodes.Status409Conflict),
                CommandOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                CommandOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                _ => throw new InvalidOperationException("Finance official invoice admission returned an invalid outcome."),
            };
        if (result.FreshRead is { Outcome: not ReadOutcome.Found } read)
            return OfficialInvoiceReadFailure(read.Outcome);
        if (!result.IsSucceeded)
            throw new InvalidOperationException("Finance official invoice import returned an incomplete success graph.");
        return Results.Json(result, ContractJson);
    }

    private static IResult OfficialInvoiceReadFailure(ReadOutcome outcome) => outcome switch
    {
        ReadOutcome.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound),
        ReadOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
        ReadOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => throw new InvalidOperationException("Finance official invoice read returned an invalid outcome."),
    };

    /// <summary>The strict contract body (FinanceJson: unknown members and missing required ones refused); null when absent, not JSON, or malformed.</summary>
    private static async Task<T?> ReadBodyAsync<T>(HttpContext httpContext, CancellationToken cancellationToken) where T : class
    {
        if (!httpContext.Request.HasJsonContentType())
        {
            return null;
        }

        try
        {
            return await JsonSerializer.DeserializeAsync<T>(httpContext.Request.Body, ContractJson, cancellationToken);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>The request's server context: company, actor and correlation are never request data.</summary>
    private static FinanceContext Context(ICompanyContext companyContext, ICurrentUser currentUser,
        ICorrelationContext correlation) =>
        new FinanceContext(companyContext.CompanyId, currentUser.UserId ?? string.Empty, correlation.CorrelationId,
            correlation.CausationId);

    private static IResult Read<T>(ReadResult<T> result) where T : class => result.Outcome switch
    {
        ReadOutcome.Found when result.Resource is not null => Results.Json(result.Resource, ContractJson),
        ReadOutcome.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound),
        ReadOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
        ReadOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
        _ => throw new InvalidOperationException("Finance read returned an invalid outcome/resource combination."),
    };

    private static void SetPrivateNoStore(HttpContext httpContext)
    {
        httpContext.Response.Headers.CacheControl = "private, no-store";
        httpContext.Response.Headers.Pragma = "no-cache";
    }

    /// <summary>
    /// FNS-D24 (API-32/34): one transfer between two treasury accounts, same currency or a currency exchange at one rate,
    /// recorded as a single transaction. Preview runs the commit's checks and writes nothing; commit carries an
    /// Idempotency-Key.
    /// </summary>
    private static void MapCashTransferEndpoints(IEndpointRouteBuilder endpoints)
    {
        endpoints.MapPost(CashTransferPreviewPath, async (
                HttpContext httpContext, ICashTransferService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (await ReadBodyAsync<CashTransferPreparation>(httpContext, cancellationToken) is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.PreviewAsync(Context(companyContext, currentUser, correlation), request,
                    cancellationToken);
                return result.Outcome switch
                {
                    CommandOutcome.Succeeded => Results.Json(result, ContractJson, statusCode: StatusCodes.Status200OK),
                    CommandOutcome.ValidationFailed =>
                        Results.Json(result, ContractJson, statusCode: StatusCodes.Status422UnprocessableEntity),
                    CommandOutcome.Denied => Results.Problem(statusCode: StatusCodes.Status403Forbidden),
                    CommandOutcome.Unavailable => Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
                    _ => throw new InvalidOperationException("Finance cash transfer preview returned an undefined outcome."),
                };
            })
            .WithName("PreviewFinanceCashTransferV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Accepts<CashTransferPreparation>("application/json")
            .Produces<CashTransferPreviewResult>(StatusCodes.Status200OK)
            .Produces<CashTransferPreviewResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapPost(CashTransfersPath, async (
                HttpContext httpContext, ICashTransferService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<CommitCashTransferRequest>(httpContext, cancellationToken) is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                var result = await service.CommitAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("CommitFinanceCashTransferV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<CommitCashTransferRequest>("application/json")
            .Produces<CashTransferCommandResult>(StatusCodes.Status200OK)
            .Produces<CashTransferCommandResult>(StatusCodes.Status409Conflict)
            .Produces<CashTransferCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // FNS-D208/D210: a recorded virman is approved by a holder of finance.cash-transfers.approve who did not record it
        // (the recorder is a 403). The approval moves no money.
        endpoints.MapPost(CashTransfersPath + "/{transferId:guid}/approval", async (
                Guid transferId, HttpContext httpContext, ICashTransferApprovalService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<ApproveCashTransferRequest>(httpContext, cancellationToken) is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (request.TransferId != transferId) return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                var result = await service.ApproveAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("ApproveFinanceCashTransferV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<ApproveCashTransferRequest>("application/json")
            .Produces<CashTransferCommandResult>(StatusCodes.Status200OK)
            .Produces<CashTransferCommandResult>(StatusCodes.Status409Conflict)
            .Produces<CashTransferCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        // FNS-D213/D215: the rejection of a recorded virman writes its own reversal on the rejection day — the company
        // business day of the server clock; the body carries no date — under the target account's balance guard of that day
        // (FNS-D11). The recorder is a 403.
        endpoints.MapPost(CashTransfersPath + "/{transferId:guid}/rejection", async (
                Guid transferId, HttpContext httpContext, ICashTransferApprovalService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                if (await ReadBodyAsync<RejectCashTransferRequest>(httpContext, cancellationToken) is not { } request)
                    return httpContext.Request.HasJsonContentType()
                        ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                        : Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
                if (request.TransferId != transferId) return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                var result = await service.RejectAsync(Context(companyContext, currentUser, correlation),
                    new CommandMetadata(key), request, cancellationToken);
                return Command(httpContext, result, result.Outcome, result.IsReplay, result.OriginalCorrelationId);
            })
            .WithName("RejectFinanceCashTransferV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .Accepts<RejectCashTransferRequest>("application/json")
            .Produces<CashTransferCommandResult>(StatusCodes.Status200OK)
            .Produces<CashTransferCommandResult>(StatusCodes.Status409Conflict)
            .Produces<CashTransferCommandResult>(StatusCodes.Status422UnprocessableEntity)
            .ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CashTransfersPath, async (
                [FromQuery] string? cursor, HttpContext httpContext, ICashTransferService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                var result = await service.ListAuthorizedAsync(Context(companyContext, currentUser, correlation),
                    cursor, cancellationToken);
                return result.Outcome == ReadOutcome.NotFound
                    ? Results.Problem(statusCode: StatusCodes.Status400BadRequest)
                    : Read(result);
            })
            .WithName("GetFinanceCashTransfersV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<CashTransferPage>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody()
            .ProducesErpServiceUnavailable();

        // A leg's currency and money profile for an eligible account; registered before the {transferId:guid} route.
        endpoints.MapGet(CashTransferAccountContextPath, async (
                [FromQuery] string? accountKind, [FromQuery] string? accountId, [FromQuery] string? occurredOn,
                HttpContext httpContext, ICashTransferService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                if (!TryReadCashTransferAccountKind(accountKind, out var kind)
                    || !Guid.TryParseExact(accountId, "D", out var id) || id == Guid.Empty
                    || !DateOnly.TryParseExact(occurredOn, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                        DateTimeStyles.None, out var date))
                    return Results.Problem(statusCode: StatusCodes.Status400BadRequest);
                return Read(await service.AccountContextAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), kind, id, date, cancellationToken));
            })
            .WithName("GetFinanceCashTransferAccountContextV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<CashTransferAccountContextView>().ProducesErpAuthenticatedProblems().ProducesErpBadRequest()
            .AllowsEmptyErpBadRequestBody().AllowsCodeLessErpBadRequestBody().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();

        endpoints.MapGet(CashTransfersPath + "/{transferId:guid}", async (
                Guid transferId, HttpContext httpContext, ICashTransferService service,
                ICompanyContext companyContext, ICurrentUser currentUser, ICorrelationContext correlation,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext);
                return Read(await service.DetailAuthorizedAsync(
                    Context(companyContext, currentUser, correlation), transferId, cancellationToken));
            })
            .WithName("GetFinanceCashTransferV1")
            .WithTags("Finance").RequireAuthorization().RequireCompanyContext()
            .Produces<CashTransferView>().ProducesErpAuthenticatedProblems().ProducesErpCodeLessNotFound()
            .ProducesErpServiceUnavailable();
    }

    /// <summary>Only the two exact account kind names; a number or another casing is a bad request.</summary>
    private static bool TryReadCashTransferAccountKind(string? value, out CashTransferAccountKind kind)
    {
        kind = value switch
        {
            nameof(CashTransferAccountKind.Bank) => CashTransferAccountKind.Bank,
            nameof(CashTransferAccountKind.Cash) => CashTransferAccountKind.Cash,
            _ => (CashTransferAccountKind)(-1),
        };
        return Enum.IsDefined(kind);
    }

    /// <summary>Exactly one Idempotency-Key: non-blank, canonical (no surrounding whitespace), at most 128 characters.</summary>
    /// <summary>Only the two exact enum names; a number or another casing is a bad request.</summary>
    private static bool TryReadExpenseSourceKind(string? value, out ExpensePaymentSourceKind kind)
    {
        kind = value switch
        {
            nameof(ExpensePaymentSourceKind.Bank) => ExpensePaymentSourceKind.Bank,
            nameof(ExpensePaymentSourceKind.Cash) => ExpensePaymentSourceKind.Cash,
            _ => (ExpensePaymentSourceKind)(-1),
        };
        return Enum.IsDefined(kind);
    }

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
}

public interface IFinanceDraftReadBinding
{
    string? MoneyOperation { get; }
}

public sealed class ManualReceiptDraftReadBinding : IFinanceDraftReadBinding
{
    public string? MoneyOperation => FinanceMoneyOperations.ManualBankReceiptV1;
}

public interface IFinanceDraftContextEndpointService
{
    Task<DraftReadContextResult> GetAsync(DraftReadContextRequest request, string correlationId,
        CancellationToken cancellationToken = default);
}

public sealed class FinanceDraftContextEndpointService(DraftReadContextReader reader,
    IFinanceDraftReadBinding binding) : IFinanceDraftContextEndpointService
{
    public Task<DraftReadContextResult> GetAsync(DraftReadContextRequest request, string correlationId,
        CancellationToken cancellationToken = default) =>
        reader.GetAsync(request, binding.MoneyOperation, correlationId, cancellationToken);
}

public sealed class CounterpartyFinancePartyAccountPort(ICompanyContext companyContext,
    ICurrentUser currentUser, ICounterpartyReadService counterparties) : IFinancePartyAccountPort
{
    public async Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context,
        Guid partyId, Guid companyAccountId, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsCurrent(context))
        {
            return new(ReadOutcome.Denied, null);
        }

        CounterpartyDetailView? party;
        try
        {
            party = await counterparties.GetAuthorizedPartyAsync(partyId, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            return new(ReadOutcome.Denied, null);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (!IsCurrent(context)) return new(ReadOutcome.Denied, null);
            throw;
        }

        // The owner answered for the context captured before the await. If company or actor
        // changed meanwhile, neither its data nor its NotFound may be released.
        if (!IsCurrent(context))
        {
            return new(ReadOutcome.Denied, null);
        }

        if (party is null || party.Id != partyId)
        {
            return new(ReadOutcome.NotFound, null);
        }

        var accounts = party.CompanyAccounts.Where(account => account.Id == companyAccountId
            && account.CompanyId == context.CompanyId).ToArray();
        if (accounts.Length != 1)
        {
            return new(ReadOutcome.NotFound, null);
        }

        var account = accounts[0];
        return new(ReadOutcome.Found, new(
            party.Id,
            account.Id,
            account.CompanyId,
            account.IsActive,
            new(party.Id, account.Id, party.Code, party.LegalName, party.TradeName,
                party.Version, account.Version),
            party.IsActive));
    }

    private bool IsCurrent(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && currentUser.UserId == context.ActorId && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);
}
