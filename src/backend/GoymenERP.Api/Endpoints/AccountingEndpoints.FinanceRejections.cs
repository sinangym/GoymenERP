using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;

namespace GoymenERP.Api.Endpoints;

public static partial class AccountingEndpoints
{
    /// <summary>S9a / FNS-D235–D237: received Finance rejections and the accountant's open-period proposal. No role or grant.</summary>
    public static void MapAccountingFinanceRejectionsV1(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/accounting").RequireAuthorization();
        group.MapGet("/finance-rejections", async (AccountingFinanceRejectionServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ListAsync(token), null);
        }).RequireCompanyContext().RequireAuthorization(ErpPermissions.AccountingJournalsRead)
            .WithName("ListAccountingFinanceRejectionsV1").Produces<AccountingFinanceRejectionListV1>().WithReadProblems(notFound: false);
        group.MapGet("/finance-rejections/{eventId:guid}/reversal-candidates", async (Guid eventId,
            AccountingFinanceRejectionServiceV1 service, HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ListCandidatesAsync(eventId, token), null);
        }).RequireCompanyContext().RequireAuthorization(ErpPermissions.AccountingJournalsRead)
            .WithName("ListAccountingFinanceRejectionReversalCandidatesV1")
            .Produces<AccountingFinanceRejectionReversalCandidatesV1>().WithReadProblems(notFound: true);
        group.MapPost("/finance-rejections/{eventId:guid}/reversal-proposals", async (Guid eventId,
            ProposeAccountingFinanceRejectionReversalV1 request, AccountingFinanceRejectionServiceV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ProposeAsync(eventId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.Propose)
            .WithName("ProposeAccountingFinanceRejectionReversalV1")
            .Accepts<ProposeAccountingFinanceRejectionReversalV1>("application/json")
            .Produces<AccountingFinanceRejectionViewV1>(StatusCodes.Status201Created).WithIdempotencyContract(201, 404, 409)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(AccountingApiCodes.IdempotencyConflict, AccountingStoreCodes.ConcurrentChange,
                AccountingFinanceRejectionCodesV1.NotWaitingForPeriod, AccountingFinanceRejectionCodesV1.OriginalUnavailable,
                AccountingJournalReversalStoreCodesV1.ContentConflict)
            .ProducesErpUnprocessableEntity(AccountingFinanceRejectionCodesV1.PeriodNotOpen)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        // S26b / FNS-D238, read-only: the reversal proposals waiting for the General Manager (the decision's own permission).
        group.MapGet("/journal-reversal-proposals/awaiting-general-manager", async (AccountingFinanceRejectionServiceV1 service,
            HttpContext http, CancellationToken token) =>
        {
            SetPrivateNoStore(http.Response.Headers);
            return ToHttpResult(http, await service.ListAwaitingGeneralManagerAsync(token), null);
        }).RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove)
            .WithName("ListAccountingJournalReversalsAwaitingGeneralManagerV1")
            .Produces<AccountingJournalReversalAwaitingGeneralManagerListV1>().WithReadProblems(notFound: false);

        // S26b / FNS-D238: the General Manager step of a Finance-rejection reversal (status AwaitingGeneralManager).
        // accounting.journal.gm-approve is registered and granted to no role (human gate); approve and reject both use it.
        group.MapPost("/journal-reversal-proposals/{proposalId:guid}/general-manager-approval", async (Guid proposalId,
            ApproveAccountingJournalReversalRequestV1 request, IAccountingJournalReversalGeneralManagerV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ApproveAsGeneralManagerAsync(proposalId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingJournalReversalAsGeneralManagerV1")
            .Accepts<ApproveAccountingJournalReversalRequestV1>("application/json")
            .Produces<AccountingJournalReversalProposalViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict,
                AccountingStoreCodes.ConcurrentChange, AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager,
                AccountingJournalReversalStoreCodesV1.PostingConflict, AccountingFinanceRejectionCodesV1.CorrectionLinked)
            .ProducesErpUnprocessableEntity([.. AccountingJournalReversalUnprocessableCodesV1.Approve])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("/journal-reversal-proposals/{proposalId:guid}/general-manager-rejection", async (Guid proposalId,
            RejectAccountingJournalReversalAsGeneralManagerRequestV1 request, IAccountingJournalReversalGeneralManagerV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.RejectAsGeneralManagerAsync(proposalId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("RejectAccountingJournalReversalAsGeneralManagerV1")
            .Accepts<RejectAccountingJournalReversalAsGeneralManagerRequestV1>("application/json")
            .Produces<AccountingJournalReversalProposalViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict,
                AccountingStoreCodes.ConcurrentChange, AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager)
            .ProducesErpUnprocessableEntity([.. AccountingJournalReversalUnprocessableCodesV1.Reject])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        // S26c / FNS-D136: the General Manager step of a normal journal draft (only manual drafts and the virman journal wait;
        // status AwaitingGeneralManager). Same permission as the reversal step, granted to no role (human gate).
        group.MapPost("/normal-journal-drafts/{draftId:guid}/general-manager-approval", async (Guid draftId,
            ApproveNormalJournalDraftAsGeneralManagerRequestV1 request, NormalJournalDraftServiceV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.ApproveAsGeneralManagerAsync(draftId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingNormalJournalDraftAsGeneralManagerV1")
            .Accepts<ApproveNormalJournalDraftAsGeneralManagerRequestV1>("application/json")
            .Produces<NormalJournalDraftGeneralManagerDecisionViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            // Q-19: an opening draft's gate is judged again at this decision; its 409 may carry the openingJournal member.
            .ProducesAccountingOpeningJournalApprovalConflict([AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict,
                AccountingStoreCodes.ConcurrentChange, NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager,
                NormalJournalDraftStoreCodesV1.PostingConflict])
            .ProducesErpUnprocessableEntity([.. NormalJournalUnprocessableCodes, NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
        group.MapPost("/normal-journal-drafts/{draftId:guid}/general-manager-rejection", async (Guid draftId,
            RejectNormalJournalDraftAsGeneralManagerRequestV1 request, NormalJournalDraftServiceV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.RejectAsGeneralManagerAsync(draftId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.GeneralManagerApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("RejectAccountingNormalJournalDraftAsGeneralManagerV1")
            .Accepts<RejectNormalJournalDraftAsGeneralManagerRequestV1>("application/json")
            .Produces<NormalJournalDraftGeneralManagerDecisionViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict,
                AccountingStoreCodes.ConcurrentChange, NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager)
            .ProducesErpUnprocessableEntity(NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker)
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();

        // proje item A: the first approver (Accounting Manager) rejects a Pending reversal proposal under the existing
        // approval permission (no new name); the General Manager rejection's skeleton. No journal, no period read.
        group.MapPost("/journal-reversal-proposals/{proposalId:guid}/rejection", async (Guid proposalId,
            RejectAccountingJournalReversalRequestV1 request, IAccountingJournalReversalRejectionV1 service,
            HttpContext http, CancellationToken token) =>
            await WriteAsync(http, key => service.RejectAsync(proposalId, request, key, token)))
            .RequireCompanyContext().RequireAuthorization(AccountingJournalReversalPermissionNamesV1.Approve)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("RejectAccountingJournalReversalV1")
            .Accepts<RejectAccountingJournalReversalRequestV1>("application/json")
            .Produces<AccountingJournalReversalProposalViewV1>(StatusCodes.Status200OK)
            .ProducesErpBadRequest(AccountingApiCodes.RequestInvalid).AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType().ProducesErpCodeLessNotFound()
            .ProducesErpConflict(AccountingApiCodes.IdempotencyConflict, AccountingApiCodes.VersionConflict,
                AccountingStoreCodes.ConcurrentChange, AccountingJournalReversalPolicyCodesV1.NotPending,
                AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager)
            .ProducesErpUnprocessableEntity([.. AccountingJournalReversalUnprocessableCodesV1.Reject])
            .ProducesErpServiceUnavailable().ProducesErpAuthenticatedProblems();
    }
}
