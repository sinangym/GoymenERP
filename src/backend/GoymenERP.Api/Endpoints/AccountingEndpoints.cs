using System.Globalization;
using GoymenERP.Api.Errors;
using GoymenERP.Api.Multitenancy;
using GoymenERP.Api.OpenApi;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using Microsoft.Net.Http.Headers;

namespace GoymenERP.Api.Endpoints;

/// <summary>
/// ACC-V0 (card approved 2026-09-19): the authorized Accounting surface for the server-resolved company —
/// periods (propose; approve by ANOTHER person, Ö4; close, Ö5), the journal read (M-04, read-only) and the
/// posting queues (M-01, read-only). Every endpoint needs the company context (<c>X-Company-Id</c>) and its
/// own narrow company-wide permission; a write also needs an <c>Idempotency-Key</c> (ADR-011: one attempt
/// per command and key, replayed with <c>Idempotency-Replayed</c> and
/// <c>Idempotency-Original-Correlation-Id</c>; another request or actor under the key is 409) and is measured
/// again against fresh authority before it is stored. Another company's period or journal is the same
/// code-less 404 as an unknown id. No voucher is created, approved or reversed here (ACC-V1).
/// </summary>
public static partial class AccountingEndpoints
{
    private const string IdempotencyHeaderName = "Idempotency-Key";
    private const int MaximumIdempotencyKeyLength = 128;
    private const int MaximumCursorLength = 512;

    private static readonly HashSet<string> ApprovedSourceCatalogFormFieldNames =
        new(StringComparer.Ordinal)
        {
            "packageId", "accountPlanSourceVersion", "expectedAccountsSourceSha256",
            "expectedPostingMappingsSourceSha256",
        };

    private static readonly HashSet<string> ApprovedSourceCatalogFormFileNames =
        new(StringComparer.Ordinal) { "accountsCsv", "postingMappingsCsv" };

    private static readonly HashSet<string> TrialBalanceQueryNames =
        new(StringComparer.Ordinal) { "fromAccountingDate", "throughAccountingDate", "currencyId" };

    private static readonly string[] BadRequestCodes = [AccountingApiCodes.RequestInvalid];

    private static readonly string[] PeriodConflictCodes =
    [
        AccountingApiCodes.IdempotencyConflict,
        AccountingApiCodes.VersionConflict,
        AccountingStoreCodes.PeriodConflict,
        AccountingStoreCodes.PeriodPreparerConflict,
        AccountingStoreCodes.PeriodOverlap,
        AccountingStoreCodes.ConcurrentChange,
        "accounting_period_reopening_exists",
    ];

    private static readonly string[] NormalJournalConflictCodes =
    [
        .. PeriodConflictCodes,
        NormalJournalDraftStoreCodesV1.ContentConflict,
        NormalJournalDraftPreparationCodesV1.VersionConflict,
        NormalJournalDraftStoreCodesV1.NotPending,
        NormalJournalDraftStoreCodesV1.PostingConflict,
        NormalJournalDraftStoreCodesV1.AwaitingGeneralManager,
        // Q-19: an opening draft's approval gate (409, nothing recorded).
        .. AccountingOpeningJournalCodesV1.ApprovalConflicts,
    ];

    private static readonly string[] JournalReversalConflictCodes =
    [
        .. PeriodConflictCodes,
        AccountingJournalReversalPolicyCodesV1.NotPending,
        AccountingJournalReversalPolicyCodesV1.VersionConflict,
        AccountingJournalReversalStoreCodesV1.ContentConflict,
        AccountingJournalReversalStoreCodesV1.PostingConflict,
    ];

    // FNS-D238 (S26b): a second Accounting Manager approval of a proposal waiting for the General Manager is refused.
    private static readonly string[] JournalReversalApproveConflictCodes =
    [
        .. JournalReversalConflictCodes,
        AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager,
        AccountingFinanceRejectionCodesV1.CorrectionLinked,
    ];

    // Route-exact 422 catalogs are owned by Accounting (AccountingJournalReversalUnprocessableCodesV1).
    private static readonly string[] JournalReversalProposeUnprocessableCodes =
        [.. AccountingJournalReversalUnprocessableCodesV1.Propose];

    private static readonly string[] JournalReversalApproveUnprocessableCodes =
        [.. AccountingJournalReversalUnprocessableCodesV1.Approve];

    private static readonly string[] ApprovedSourceCatalogConflictCodes =
    [
        AccountingApiCodes.IdempotencyConflict,
        AccountingApiCodes.VersionConflict,
        AccountingStoreCodes.ConcurrentChange,
        ApprovedAccountingSourceCatalogCodesV1.ContentConflict,
        ApprovedAccountingSourceCatalogCodesV1.DigestMismatch,
        ApprovedAccountingSourceCatalogCodesV1.NotPrepared,
        ApprovedAccountingSourceCatalogCodesV1.ActiveVersionConflict,
    ];

    private static readonly string[] ApprovedSourceCatalogUnprocessableCodes =
    [
        ApprovedAccountingSourcePackageCodesV1.TrustedContextInvalid,
        ApprovedAccountingSourcePackageCodesV1.SourceVersionInvalid,
        ApprovedAccountingSourcePackageCodesV1.FileEmpty,
        ApprovedAccountingSourcePackageCodesV1.FileTooLarge,
        ApprovedAccountingSourcePackageCodesV1.Utf8Invalid,
        ApprovedAccountingSourcePackageCodesV1.HeaderInvalid,
        ApprovedAccountingSourcePackageCodesV1.RowShapeInvalid,
        ApprovedAccountingSourcePackageCodesV1.RowLimitExceeded,
        ApprovedAccountingSourcePackageCodesV1.IdentityRequired,
        ApprovedAccountingSourcePackageCodesV1.TextInvalid,
        ApprovedAccountingSourcePackageCodesV1.DuplicateAccount,
        ApprovedAccountingSourcePackageCodesV1.SourceKindUnknown,
        ApprovedAccountingSourcePackageCodesV1.OpeningPurposeMismatch,
        ApprovedAccountingSourcePackageCodesV1.SideUnknown,
        ApprovedAccountingSourcePackageCodesV1.MappedAccountUnknown,
        ApprovedAccountingSourcePackageCodesV1.BindingAmbiguous,
        ApprovedAccountingSourcePackageCodesV1.MappingDuplicate,
        ApprovedAccountingSourcePackageCodesV1.MappingIncomplete,
        ApprovedAccountingSourcePackageCodesV1.DomainInvalid,
    ];

    private static readonly string[] PostingAccountMappingPrepareConflictCodes =
    [
        AccountingApiCodes.IdempotencyConflict,
        AccountingStoreCodes.ConcurrentChange,
        AccountingPostingAccountMappingCodesV1.SequenceConflict,
        AccountingPostingAccountMappingCodesV1.AccountPlanUnavailable,
        .. ProductAccountRuleCodes,
    ];

    private static readonly string[] PostingAccountMappingActivateConflictCodes =
    [
        AccountingApiCodes.IdempotencyConflict,
        AccountingApiCodes.VersionConflict,
        AccountingStoreCodes.ConcurrentChange,
        AccountingPostingAccountMappingCodesV1.SequenceConflict,
        AccountingPostingAccountMappingCodesV1.AccountPlanUnavailable,
        AccountingPostingAccountMappingCodesV1.AccountNotInActivePlan,
        AccountingPostingAccountMappingCodesV1.ExportScenarioNotPublished,
        .. ProductAccountRuleCodes,
        AccountingPostingAccountMappingCodesV1.NotPrepared,
    ];

    private static readonly string[] PostingAccountMappingPrepareUnprocessableCodes =
        [.. AccountingPostingAccountMappingCodesV1.PrepareUnprocessable];

    private static readonly string[] PeriodUnprocessableCodes =
    [
        AccountingErrorCodes.PeriodNotProposed,
        AccountingErrorCodes.PeriodNotOpen,
        AccountingErrorCodes.PeriodAlreadyClosed,
        AccountingErrorCodes.PeriodInvalid,
        AccountingErrorCodes.InvalidReference,
        AccountingStoreCodes.ValueDoesNotFit,
        "accounting_period_carry_target_not_open",
        "accounting_period_closure_proof_required",
        "accounting_period_not_closed",
        "accounting_period_reopening_already_approved",
    ];

    private static readonly string[] NormalJournalUnprocessableCodes =
    [
        .. PeriodUnprocessableCodes,
        NormalJournalDraftPreparationCodesV1.SourceAmountMismatch,
        AccountingErrorCodes.CompanyMismatch,
        AccountingErrorCodes.JournalTooFewLines,
        AccountingErrorCodes.JournalLineInvalid,
        AccountingErrorCodes.JournalUnbalanced,
        AccountingErrorCodes.PeriodClosed,
        AccountingErrorCodes.PeriodDoesNotCover,
        AccountingStoreCodes.AccountClosed,
        AccountingErrorCodes.ReopenedPeriodGeneralManagerPending,
        AccountingStoreCodes.TlEquivalentMissing,
    ];

    public static IEndpointRouteBuilder MapAccountingEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/accounting")
            .RequireAuthorization()
            .WithTags("Accounting");

        MapManufacturingCostDifferences(group);
        MapFinanceJournalSources(group);
        MapProductAccounts(group);
        MapCostComparison(group);
        MapPeriodLifecycle(group);

        group.MapGet("/periods", async (
                int? pageSize,
                string? cursor,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return cursor is { Length: 0 or > MaximumCursorLength }
                    ? Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "cursor")
                    : ToHttpResult(httpContext, await service.ListPeriodsAsync(pageSize, cursor, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.PeriodsRead)
            .WithName("GetAccountingPeriodsV1")
            .Produces<PeriodPageV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        group.MapGet("/periods/{periodId:guid}", async (
                Guid periodId,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.GetPeriodAsync(periodId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.PeriodsRead)
            .WithName("GetAccountingPeriodV1")
            .Produces<PeriodViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        group.MapPost("/periods", async (
                ProposePeriodRequestV1 request,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ProposePeriodAsync(request, key, cancellationToken),
                period => $"/api/v1/accounting/periods/{period.PeriodId:D}"))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.PeriodsPropose)
            .WithIdempotencyContract(StatusCodes.Status201Created)
            .WithName("ProposeAccountingPeriodV1")
            .Accepts<ProposePeriodRequestV1>("application/json")
            .Produces<PeriodViewV1>(StatusCodes.Status201Created)
            .WithWriteProblems(notFound: false);

        group.MapPost("/periods/{periodId:guid}/approval", async (
                Guid periodId,
                PeriodCommandRequestV1 request,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ApprovePeriodAsync(periodId, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.PeriodsApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingPeriodV1")
            .Accepts<PeriodCommandRequestV1>("application/json")
            .Produces<PeriodViewV1>(StatusCodes.Status200OK)
            .WithWriteProblems(notFound: true);

        group.MapPost("/periods/{periodId:guid}/close", async (
                Guid periodId,
                PeriodCommandRequestV1 request,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext, key => service.ClosePeriodAsync(periodId, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.PeriodsClose)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("CloseAccountingPeriodV1")
            .Accepts<PeriodCommandRequestV1>("application/json")
            .Produces<PeriodViewV1>(StatusCodes.Status200OK)
            .WithWriteProblems(notFound: true);

        group.MapGet("/journals", async (
                Guid? periodId,
                int? pageSize,
                string? cursor,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return cursor is { Length: 0 or > MaximumCursorLength }
                    ? Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "cursor")
                    : ToHttpResult(httpContext, await service.ListJournalsAsync(periodId, pageSize, cursor, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.JournalsRead)
            .WithName("GetAccountingJournalsV1")
            .Produces<JournalPageV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        group.MapGet("/journals/{journalId:guid}", async (
                Guid journalId,
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.GetJournalAsync(journalId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.JournalsRead)
            .WithName("GetAccountingJournalV1")
            .Produces<JournalDetailV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        group.MapGet("/trial-balance", async (
                AccountingTrialBalanceServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                if (!TryReadTrialBalanceRequest(httpContext.Request.Query, out var request, out var field))
                {
                    return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, field);
                }

                return ToHttpResult(httpContext, await service.ReadAsync(request, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.JournalsRead)
            .WithName("GetAccountingTrialBalanceV1")
            .Produces<TrialBalanceReportV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        // FIN-S16 (M-05 Hesap Planı): the active approved account plan, read-only, under its own narrow name.
        // No active catalog is a 200 with a null source and no accounts (the screen's "no active plan" state).
        group.MapGet("/account-plan", async (
                AccountPlanReadServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadActiveAsync(cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountPlanPermissionNamesV1.Read)
            .WithName("GetAccountingAccountPlanV1")
            .Produces<AccountPlanViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        group.MapPost("/approved-source-catalog/packages", PrepareApprovedSourceCatalogAsync)
            .RequireCompanyContext()
            .RequireAuthorization(ApprovedAccountingSourceCatalogPermissionNamesV1.Prepare)
            .WithIdempotencyContract(StatusCodes.Status201Created, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .WithName("PrepareAccountingApprovedSourceCatalogV1")
            .Accepts<PrepareApprovedAccountingSourceCatalogFormV1>("multipart/form-data")
            .Produces<ApprovedAccountingSourceCatalogViewV1>(StatusCodes.Status201Created)
            .WithApprovedSourceCatalogProblems(notFound: false, unsupportedMediaType: true);

        group.MapGet("/approved-source-catalog/packages/{packageId:guid}", async (
                Guid packageId,
                ApprovedAccountingSourceCatalogServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadAsync(packageId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(ApprovedAccountingSourceCatalogPermissionNamesV1.Prepare)
            .WithName("GetAccountingApprovedSourceCatalogV1")
            .Produces<ApprovedAccountingSourceCatalogViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        group.MapPost("/approved-source-catalog/packages/{packageId:guid}/activation", async (
                Guid packageId,
                ActivateApprovedAccountingSourceCatalogRequestV1 request,
                ApprovedAccountingSourceCatalogServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.ActivateAsync(packageId, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(ApprovedAccountingSourceCatalogPermissionNamesV1.Activate)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .WithName("ActivateAccountingApprovedSourceCatalogV1")
            .Accepts<ActivateApprovedAccountingSourceCatalogRequestV1>("application/json")
            .Produces<ApprovedAccountingSourceCatalogViewV1>(StatusCodes.Status200OK)
            .WithApprovedSourceCatalogProblems(notFound: true, unsupportedMediaType: true);

        // B-04a: the posting account mapping catalog (data only; the Ayarlar screen is a later slice).
        group.MapPost("/posting-account-mappings", async (
                PrepareAccountingPostingAccountMappingRequestV1 request,
                AccountingPostingAccountMappingServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.PrepareAsync(request, key, cancellationToken),
                mapping => $"/api/v1/accounting/posting-account-mappings/{mapping.MappingVersion:D}"))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Prepare)
            .WithIdempotencyContract(StatusCodes.Status201Created, StatusCodes.Status409Conflict,
                StatusCodes.Status422UnprocessableEntity)
            .WithName("PrepareAccountingPostingAccountMappingV1")
            .Accepts<PrepareAccountingPostingAccountMappingRequestV1>("application/json")
            .Produces<AccountingPostingAccountMappingViewV1>(StatusCodes.Status201Created)
            .WithPostingAccountMappingProblems(PostingAccountMappingPrepareConflictCodes,
                PostingAccountMappingPrepareUnprocessableCodes, notFound: false);

        group.MapGet("/posting-account-mappings/active", async (
                AccountingPostingAccountMappingServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadActiveAsync(cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("GetAccountingActivePostingAccountMappingV1")
            .Produces<AccountingPostingAccountMappingViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        group.MapGet("/posting-account-mappings/{mappingVersion:long}", async (
                long mappingVersion,
                AccountingPostingAccountMappingServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadAsync(mappingVersion, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Read)
            .WithName("GetAccountingPostingAccountMappingV1")
            .Produces<AccountingPostingAccountMappingViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        group.MapPost("/posting-account-mappings/{mappingVersion:long}/activation", async (
                long mappingVersion,
                ActivateAccountingPostingAccountMappingRequestV1 request,
                AccountingPostingAccountMappingServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.ActivateAsync(mappingVersion, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPostingAccountMappingPermissionNamesV1.Activate)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status403Forbidden,
                StatusCodes.Status404NotFound, StatusCodes.Status409Conflict)
            .WithName("ActivateAccountingPostingAccountMappingV1")
            .Accepts<ActivateAccountingPostingAccountMappingRequestV1>("application/json")
            .Produces<AccountingPostingAccountMappingViewV1>(StatusCodes.Status200OK)
            .WithPostingAccountMappingProblems(PostingAccountMappingActivateConflictCodes, null, notFound: true);

        group.MapGet("/normal-journal-draft-sources/{sourceId:guid}", async (
                Guid sourceId,
                NormalJournalDraftSourceReadServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadAsync(sourceId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(NormalJournalPermissionNamesV1.DraftCreate)
            .WithName("GetAccountingNormalJournalDraftSourceV1")
            .Produces<NormalJournalDraftSourcePreparationV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        group.MapPost("/normal-journal-drafts", async (
                CreateNormalJournalDraftRequestV1 request,
                NormalJournalDraftPublicServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.CreateAsync(request, key, cancellationToken),
                draft => $"/api/v1/accounting/normal-journal-drafts/{draft.DraftId:D}"))
            .RequireCompanyContext()
            .RequireAuthorization(NormalJournalPermissionNamesV1.DraftCreate)
            .WithIdempotencyContract(StatusCodes.Status201Created)
            .WithName("CreateAccountingNormalJournalDraftV1")
            .Accepts<CreateNormalJournalDraftRequestV1>("application/json")
            .Produces<NormalJournalDraftViewV1>(StatusCodes.Status201Created)
            // FNS-D264 C: a manual draft without a supporting document needs a reason (400 reason_required, field reason).
            .WithWriteProblems(notFound: false, normalJournal: true,
                extraBadRequestCodes: [NormalJournalDraftStoreCodesV1.ReasonRequired]);

        group.MapGet("/normal-journal-drafts/{draftId:guid}", async (
                Guid draftId,
                NormalJournalDraftPublicServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadAsync(draftId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .WithName("GetAccountingNormalJournalDraftV1")
            .Produces<NormalJournalDraftViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true);

        // BLG-05b: the draft's accounts named by the draft's own frozen account plan version.
        group.MapGet("/normal-journal-drafts/{draftId:guid}/accounts", async (
                Guid draftId,
                NormalJournalDraftAccountReadServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.ReadAsync(draftId, cancellationToken), null);
            })
            .RequireCompanyContext()
            .WithName("GetAccountingNormalJournalDraftAccountsV1")
            .Produces<NormalJournalDraftAccountsViewV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: true)
            .ProducesErpConflict(AccountingApiCodes.VersionConflict);

        group.MapPost("/normal-journal-drafts/{draftId:guid}/approval", async (
                Guid draftId,
                ApproveNormalJournalDraftRequestV1 request,
                NormalJournalDraftPublicServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.ApproveAsync(draftId, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(NormalJournalPermissionNamesV1.DraftApprove)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingNormalJournalDraftV1")
            .Accepts<ApproveNormalJournalDraftRequestV1>("application/json")
            .Produces<NormalJournalDraftViewV1>(StatusCodes.Status200OK)
            // FNS-D248: the virman's Finance recorder is refused with the maker/checker code (field excluded_actor:recorder).
            // FNS-D264 C: a draft that needs the General Manager step (known here: the limit, the reopened period) needs a reason.
            .WithWriteProblems(notFound: true, normalJournal: true,
                normalJournalExtraUnprocessableCodes: [NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker],
                extraBadRequestCodes: [NormalJournalDraftStoreCodesV1.ReasonRequired], openingJournalConflict: true);

        group.MapPost("/journal-reversal-proposals", async (
                ProposeAccountingJournalReversalRequestV1 request,
                AccountingJournalReversalPublicServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.ProposeAsync(request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingJournalReversalPermissionNamesV1.Propose)
            .WithIdempotencyContract(StatusCodes.Status201Created)
            .WithName("ProposeAccountingJournalReversalV1")
            .Accepts<ProposeAccountingJournalReversalRequestV1>("application/json")
            .Produces<AccountingJournalReversalProposalViewV1>(StatusCodes.Status201Created)
            .WithWriteProblems(notFound: false, journalReversal: true,
                journalReversalUnprocessableCodes: JournalReversalProposeUnprocessableCodes);

        group.MapPost("/journal-reversal-proposals/{proposalId:guid}/approval", async (
                Guid proposalId,
                ApproveAccountingJournalReversalRequestV1 request,
                AccountingJournalReversalPublicServiceV1 service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            await WriteAsync(httpContext,
                key => service.ApproveAsync(proposalId, request, key, cancellationToken)))
            .RequireCompanyContext()
            .RequireAuthorization(AccountingJournalReversalPermissionNamesV1.Approve)
            .WithIdempotencyContract(StatusCodes.Status200OK, StatusCodes.Status404NotFound,
                StatusCodes.Status409Conflict)
            .WithName("ApproveAccountingJournalReversalV1")
            .Accepts<ApproveAccountingJournalReversalRequestV1>("application/json")
            .Produces<AccountingJournalReversalProposalViewV1>(StatusCodes.Status200OK)
            .WithWriteProblems(notFound: true, journalReversal: true,
                journalReversalUnprocessableCodes: JournalReversalApproveUnprocessableCodes,
                journalReversalConflictCodes: JournalReversalApproveConflictCodes);

        group.MapGet("/posting-queues", async (
                AccountingApiService service,
                HttpContext httpContext,
                CancellationToken cancellationToken) =>
            {
                SetPrivateNoStore(httpContext.Response.Headers);
                return ToHttpResult(httpContext, await service.GetPostingQueuesAsync(cancellationToken), null);
            })
            .RequireCompanyContext()
            .RequireAuthorization(AccountingPermissionManifestV1.PostingQueuesRead)
            .WithName("GetAccountingPostingQueuesV1")
            .Produces<PostingQueuesV1>(StatusCodes.Status200OK)
            .WithReadProblems(notFound: false);

        return endpoints;
    }

    private static RouteHandlerBuilder WithReadProblems(this RouteHandlerBuilder builder, bool notFound)
    {
        builder
            .ProducesErpBadRequest(BadRequestCodes)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        return notFound ? builder.ProducesErpCodeLessNotFound() : builder;
    }

    private static RouteHandlerBuilder WithWriteProblems(this RouteHandlerBuilder builder, bool notFound,
        bool normalJournal = false, bool journalReversal = false,
        string[]? journalReversalUnprocessableCodes = null, string[]? journalReversalConflictCodes = null,
        string[]? normalJournalExtraUnprocessableCodes = null, string[]? extraBadRequestCodes = null,
        bool openingJournalConflict = false)
    {
        var conflictCodes = journalReversal
            ? journalReversalConflictCodes ?? JournalReversalConflictCodes
            : normalJournal ? NormalJournalConflictCodes : PeriodConflictCodes;
        var unprocessableCodes = journalReversal
            ? journalReversalUnprocessableCodes
                ?? throw new InvalidOperationException("A journal reversal route must name its exact 422 codes.")
            : normalJournal ? [.. NormalJournalUnprocessableCodes, .. normalJournalExtraUnprocessableCodes ?? []] : PeriodUnprocessableCodes;
        builder
            .ProducesErpBadRequest([.. BadRequestCodes, .. extraBadRequestCodes ?? []])
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType();
        // Q-19 v2: the normal draft approval's 409 may carry the optional openingJournal member (an opening draft's gate).
        if (openingJournalConflict)
        {
            builder.ProducesAccountingOpeningJournalApprovalConflict(conflictCodes);
        }
        else
        {
            builder.ProducesErpConflict(conflictCodes);
        }

        builder
            .ProducesErpUnprocessableEntity(unprocessableCodes)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        return notFound ? builder.ProducesErpCodeLessNotFound() : builder;
    }

    private static RouteHandlerBuilder WithApprovedSourceCatalogProblems(
        this RouteHandlerBuilder builder, bool notFound, bool unsupportedMediaType)
    {
        builder
            .ProducesErpBadRequest(BadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpConflict(ApprovedSourceCatalogConflictCodes)
            .ProducesErpUnprocessableEntity(ApprovedSourceCatalogUnprocessableCodes)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        if (unsupportedMediaType)
        {
            builder.ProducesErpUnsupportedMediaType();
        }

        return notFound ? builder.ProducesErpCodeLessNotFound() : builder;
    }

    private static RouteHandlerBuilder WithPostingAccountMappingProblems(
        this RouteHandlerBuilder builder, string[] conflictCodes, string[]? unprocessableCodes, bool notFound)
    {
        builder
            .ProducesErpBadRequest(BadRequestCodes)
            .AllowsCodeLessErpBadRequestBody()
            .ProducesErpUnsupportedMediaType()
            .ProducesErpConflict(conflictCodes)
            .ProducesErpServiceUnavailable()
            .ProducesErpAuthenticatedProblems();
        if (unprocessableCodes is not null)
        {
            builder.ProducesErpUnprocessableEntity(unprocessableCodes);
        }

        return notFound ? builder.ProducesErpCodeLessNotFound() : builder;
    }

    private static async Task<IResult> PrepareApprovedSourceCatalogAsync(
        ApprovedAccountingSourceCatalogServiceV1 service,
        HttpContext httpContext,
        CancellationToken cancellationToken)
    {
        SetPrivateNoStore(httpContext.Response.Headers);
        if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
        {
            return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "idempotencyKey");
        }

        if (!httpContext.Request.HasFormContentType)
        {
            return Results.StatusCode(StatusCodes.Status415UnsupportedMediaType);
        }

        IFormCollection form;
        try
        {
            form = await httpContext.Request.ReadFormAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is BadHttpRequestException or InvalidDataException or IOException)
        {
            return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
        }

        if (form.Count != ApprovedSourceCatalogFormFieldNames.Count
            || form.Keys.Any(name => !ApprovedSourceCatalogFormFieldNames.Contains(name))
            || form.Files.Count != ApprovedSourceCatalogFormFileNames.Count
            || form.Files.Any(file => !ApprovedSourceCatalogFormFileNames.Contains(file.Name))
            || !TryReadSingleFormValue(form, "packageId", out var packageIdText)
            || !Guid.TryParseExact(packageIdText, "D", out var packageId)
            || packageId == Guid.Empty
            || !TryReadSingleFormValue(form, "accountPlanSourceVersion", out var accountPlanSourceVersion)
            || !TryReadSingleFormValue(form, "expectedAccountsSourceSha256", out var expectedAccountsSourceSha256)
            || !TryReadSingleFormValue(form, "expectedPostingMappingsSourceSha256",
                out var expectedPostingMappingsSourceSha256)
            || form.Files.GetFiles("accountsCsv") is not [var accountsCsv]
            || form.Files.GetFiles("postingMappingsCsv") is not [var postingMappingsCsv])
        {
            return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "request");
        }

        var accounts = await ReadSourceFileAsync(accountsCsv, cancellationToken);
        var mappings = await ReadSourceFileAsync(postingMappingsCsv, cancellationToken);
        var result = await service.PrepareAsync(
            new PrepareApprovedAccountingSourceCatalogRequestV1(
                packageId,
                accountPlanSourceVersion,
                accounts,
                mappings,
                expectedAccountsSourceSha256,
                expectedPostingMappingsSourceSha256),
            key,
            cancellationToken);
        return ToHttpResult(httpContext, result,
            result.Resource is null
                ? null
                : $"/api/v1/accounting/approved-source-catalog/packages/{result.Resource.PackageId:D}");
    }

    private static bool TryReadSingleFormValue(IFormCollection form, string name, out string value)
    {
        value = string.Empty;
        if (!form.TryGetValue(name, out var values) || values.Count != 1 || values[0] is not { } raw)
        {
            return false;
        }

        value = raw;
        return true;
    }

    private static async Task<ReadOnlyMemory<byte>> ReadSourceFileAsync(
        IFormFile file, CancellationToken cancellationToken)
    {
        var maximum = ApprovedAccountingSourcePackageTemplateV1.MaximumBytesPerFile + 1;
        await using var input = file.OpenReadStream();
        using var output = new MemoryStream(Math.Min(maximum, (int)Math.Min(file.Length, maximum)));
        var buffer = new byte[81920];
        while (output.Length < maximum)
        {
            var remaining = maximum - (int)output.Length;
            var read = await input.ReadAsync(buffer.AsMemory(0, Math.Min(buffer.Length, remaining)), cancellationToken);
            if (read == 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return output.ToArray();
    }

    private static async Task<IResult> WriteAsync<T>(HttpContext httpContext,
        Func<string, Task<AccountingApiResult<T>>> write, Func<T, string>? location = null)
        where T : class
    {
        SetPrivateNoStore(httpContext.Response.Headers);
        if (!TryReadIdempotencyKey(httpContext.Request.Headers, out var key))
        {
            return Problem(StatusCodes.Status400BadRequest, AccountingApiCodes.RequestInvalid, "idempotencyKey");
        }

        var result = await write(key);
        return ToHttpResult(httpContext, result, result.Resource is { } resource && location is not null
            ? location(resource)
            : null);
    }

    private static bool TryReadTrialBalanceRequest(
        IQueryCollection query,
        out TrialBalanceRequestV1 request,
        out string field)
    {
        request = default!;
        field = "request";
        if (query.Any(pair => !TrialBalanceQueryNames.Contains(pair.Key) || pair.Value.Count != 1))
        {
            return false;
        }

        field = "accountingDate";
        if (!TryReadExactDate(query, "fromAccountingDate", out var fromAccountingDate)
            || !TryReadExactDate(query, "throughAccountingDate", out var throughAccountingDate)
            || throughAccountingDate < fromAccountingDate)
        {
            return false;
        }

        Guid? currencyId = null;
        if (query.TryGetValue("currencyId", out var currencyValues))
        {
            field = "currencyId";
            if (!Guid.TryParseExact(currencyValues[0], "D", out var parsedCurrencyId)
                || parsedCurrencyId == Guid.Empty)
            {
                return false;
            }

            currencyId = parsedCurrencyId;
        }

        request = new TrialBalanceRequestV1(fromAccountingDate, throughAccountingDate, currencyId);
        return true;
    }

    private static bool TryReadExactDate(IQueryCollection query, string name, out DateOnly value)
    {
        value = default;
        return query.TryGetValue(name, out var values)
               && values.Count == 1
               && DateOnly.TryParseExact(values[0], "yyyy-MM-dd", CultureInfo.InvariantCulture,
                   DateTimeStyles.None, out value);
    }

    private static IResult ToHttpResult<T>(HttpContext httpContext, AccountingApiResult<T> result, string? location)
        where T : class
    {
        if (result.IsReplay)
        {
            httpContext.Response.Headers["Idempotency-Replayed"] = "true";
        }

        if (result.OriginalCorrelationId is { } original)
        {
            // ADR-011 §4: an idempotency replay names the first attempt's correlation.
            httpContext.Response.Headers["Idempotency-Original-Correlation-Id"] = original;
        }

        return result.Status switch
        {
            AccountingApiStatus.Created => Results.Created(location, result.Resource),
            AccountingApiStatus.Ok => Results.Ok(result.Resource),
            AccountingApiStatus.Invalid => Problem(StatusCodes.Status400BadRequest,
                result.Code ?? AccountingApiCodes.RequestInvalid, result.Field),
            // One 403 shape for every denial, Ö4's self-approval included (the Finance bank-account precedent):
            // the screen offers no approval of one's own proposal, and the server refuses it regardless.
            AccountingApiStatus.Denied => Problem(StatusCodes.Status403Forbidden, ErpProblemCodes.Forbidden, null),
            AccountingApiStatus.NotFound => Results.Problem(
                title: "Kayıt bulunamadı.",
                detail: "İstenen kayıt bulunamadı veya bu bağlamda kullanılamıyor.",
                statusCode: StatusCodes.Status404NotFound),
            AccountingApiStatus.Conflict => Problem(StatusCodes.Status409Conflict, result.Code!, result.Field,
                result.ExpectedVersion, result.CurrentVersion, result.OpeningRefusal, result.OpeningCutoffDependence),
            AccountingApiStatus.Unprocessable => Problem(StatusCodes.Status422UnprocessableEntity, result.Code!,
                result.Field),
            AccountingApiStatus.Unavailable => Problem(StatusCodes.Status503ServiceUnavailable,
                ErpProblemCodes.ServiceUnavailable, null),
            _ => throw new InvalidOperationException("Tanımsız muhasebe sonucu."),
        };
    }

    private static IResult Problem(int statusCode, string code, string? field, long? expectedVersion = null,
        long? currentVersion = null, AccountingOpeningJournalRefusalV1? openingJournal = null,
        AccountingOpeningCutoffDependenceV1? openingCutoffDependence = null)
    {
        var extensions = new Dictionary<string, object?> { ["code"] = code };
        if (openingJournal is not null)
        {
            // Q-19 v2: an opening approval's 409 names what stops it (never stored or replayed).
            extensions["openingJournal"] = openingJournal;
        }

        if (openingCutoffDependence is not null)
        {
            // Q-19 küçük paket (a): the Finance invoices that stop a change of the cutoff date (never stored or replayed).
            extensions["openingCutoffDependence"] = openingCutoffDependence;
        }

        if (field is not null)
        {
            extensions["field"] = field;
        }

        if (expectedVersion is { } expected && currentVersion is { } current)
        {
            extensions["expectedVersion"] = expected.ToString(CultureInfo.InvariantCulture);
            extensions["currentVersion"] = current.ToString(CultureInfo.InvariantCulture);
        }

        return Results.Problem(statusCode: statusCode, extensions: extensions);
    }

    private static bool TryReadIdempotencyKey(IHeaderDictionary headers, out string idempotencyKey)
    {
        idempotencyKey = string.Empty;
        if (!headers.TryGetValue(IdempotencyHeaderName, out var values) || values.Count != 1
            || values[0] is not { } rawValue)
        {
            return false;
        }

        var canonical = rawValue.Trim();
        if (canonical.Length is 0 or > MaximumIdempotencyKeyLength || canonical.Contains(',', StringComparison.Ordinal))
        {
            return false;
        }

        idempotencyKey = canonical;
        return true;
    }

    private static void SetPrivateNoStore(IHeaderDictionary headers)
    {
        headers[HeaderNames.CacheControl] = "private, no-store";
        headers[HeaderNames.Pragma] = "no-cache";
    }
}

public sealed record PrepareApprovedAccountingSourceCatalogFormV1(
    Guid PackageId,
    string AccountPlanSourceVersion,
    string ExpectedAccountsSourceSha256,
    string ExpectedPostingMappingsSourceSha256,
    IFormFile AccountsCsv,
    IFormFile PostingMappingsCsv);
