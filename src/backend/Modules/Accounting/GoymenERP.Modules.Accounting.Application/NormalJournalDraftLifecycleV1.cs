using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>The minimum immutable owner snapshot needed by the approval policy.</summary>
public interface INormalJournalDraftApprovalSnapshotV1
{
    Guid Id { get; }
    Guid CompanyId { get; }
    long Version { get; }
    Guid PreparedByUserId { get; }
}

public enum NormalJournalDraftStatusV1
{
    Draft = 1,
    Approved = 2,

    /// <summary>S26c (FNS-D136): the General Manager rejected the draft; no journal, the reason stays on its step row.</summary>
    Rejected = 3,

    /// <summary>S26c (FNS-D136): the Accounting Manager approved; the General Manager is required; nothing is posted.</summary>
    AwaitingGeneralManager = 4,
}

/// <summary>A durable draft snapshot. It is not a posted journal; PostedJournalId exists only after approval.</summary>
public sealed record NormalJournalDraftRecordV1(
    Guid Id,
    Guid CompanyId,
    long Version,
    NormalJournalDraftStatusV1 Status,
    Guid PreparedByUserId,
    DateTimeOffset PreparedAtUtc,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    Guid? PeriodId,
    Guid? PostedJournalId,
    string AccountPlanSourceVersion,
    string AccountPlanSourceSha256,
    Guid AccountPlanApprovedByUserId,
    DateTimeOffset AccountPlanApprovedAtUtc,
    Guid PostingRuleApprovedByUserId,
    DateTimeOffset PostingRuleApprovedAtUtc,
    PostingRequest Request,
    NormalJournalSupportingDocumentV1? SupportingDocument = null,
    string? Reason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<AccountingForeignAmountV1?>? Foreign = null) : INormalJournalDraftApprovalSnapshotV1;

public sealed record NormalJournalDraftLineViewV1(
    int LineNumber, string MappingKey, string Side, Guid AccountId, string Amount,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AccountingForeignAmountViewV1? Foreign = null);

public sealed record NormalJournalDraftViewV1(
    Guid DraftId,
    Guid CompanyId,
    long Version,
    string Status,
    Guid PreparedByUserId,
    DateTimeOffset PreparedAtUtc,
    Guid? ApprovedByUserId,
    DateTimeOffset? ApprovedAtUtc,
    Guid? PeriodId,
    Guid? PostedJournalId,
    Guid SourceId,
    string PostingPurpose,
    string PostingRuleVersion,
    string AccountPlanSourceVersion,
    string AccountPlanSourceSha256,
    Guid CurrencyId,
    DateOnly TransactionDate,
    DateOnly AccountingDate,
    DateOnly? ValueDate,
    IReadOnlyList<NormalJournalDraftLineViewV1> Lines)
{
    [JsonIgnore] public NormalJournalDraftApprovalReceiptV1? ApprovalReceipt { get; init; }

    /// <summary>S26c: set instead of <see cref="ApprovalReceipt"/> when the manager's approval stored AwaitingGeneralManager.</summary>
    [JsonIgnore] public NormalJournalDraftWaitingReceiptV1? WaitingReceipt { get; init; }

    /// <summary>
    /// FNS-D264 A4: the draft's supporting document (the approver sees it before approving; the Onaylarım preview digest binds
    /// it). Omitted from the wire when the draft has none, so the earlier shape and its digests stay as they were.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public NormalJournalSupportingDocumentV1? SupportingDocument { get; init; }

    /// <summary>
    /// FNS-D264 C: the preparer's reason (Turkish: gerekçe), shown to the manager and the General Manager. Omitted from the
    /// wire when the draft has none, so the earlier shape and its digests stay as they were.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Reason { get; init; }
}

public sealed record NormalJournalPreparedCreateLineV2(Guid AccountId, PostingSide Side, decimal Amount, AccountingForeignAmountV1? Foreign = null);

public sealed record NormalJournalPreparedCreateCommandV2(
    Guid DraftId,
    Guid SourceId,
    DateOnly TransactionDate,
    DateOnly AccountingDate,
    DateOnly? ValueDate,
    string ExpectedPreparationVersion,
    IReadOnlyList<NormalJournalPreparedCreateLineV2> Lines,
    NormalJournalSupportingDocumentV1? SupportingDocument = null,
    string? Reason = null);

public static class NormalJournalCommandNamesV1
{
    public const string CreateDraft = "accounting.normal-journal-draft.create.v1";
    public const string CreatePreparedDraft = "accounting.normal-journal-draft.create.v2";
    public const string ApproveDraft = "accounting.normal-journal-draft.approve.v1";
    public const string GeneralManagerApproveDraft = "accounting.normal-journal-draft.general-manager-approve.v1";
    public const string GeneralManagerRejectDraft = "accounting.normal-journal-draft.general-manager-reject.v1";
}

public static class NormalJournalDraftPreparationCodesV1
{
    public const string VersionConflict = "accounting_normal_journal_preparation_version_conflict";
    public const string SourceAmountMismatch = "accounting_normal_journal_source_amount_mismatch";
}

public static class NormalJournalDraftStoreCodesV1
{
    public const string NotFound = "accounting_normal_journal_draft_not_found";
    public const string ContentConflict = "accounting_normal_journal_draft_content_conflict";
    public const string NotPending = "accounting_normal_journal_draft_not_pending";
    public const string PostingConflict = "accounting_normal_journal_draft_posting_conflict";
    public const string CreditSelfApproval = "accounting_credit_journal_self_approval";

    /// <summary>ROL-D14: the preparer of a normal journal draft may not approve it (403).</summary>
    public const string SelfApproval = "accounting_normal_journal_draft_self_approval";

    /// <summary>S26c: the Accounting Manager already approved; only the General Manager decides now (409).</summary>
    public const string AwaitingGeneralManager = "accounting_normal_journal_draft_awaiting_general_manager";

    /// <summary>S26c: a General Manager decision on a draft that does not wait for one (409).</summary>
    public const string NotAwaitingGeneralManager = "accounting_normal_journal_draft_not_awaiting_general_manager";

    /// <summary>
    /// FNS-D264 C: the draft needs a reason (no supporting document, or the General Manager step) and has none: a 400 on
    /// <see cref="NormalJournalDraftReasonRulesV1.Field"/>, at create or, when the need is known only then, at the manager's approval.
    /// </summary>
    public const string ReasonRequired = NormalJournalDraftReasonRulesV1.Code;

    /// <summary>S26c: Settings unreadable, no single TRY candidate or inconsistent step facts (503, fail-closed).</summary>
    public const string GeneralManagerRuleUnavailable = "accounting_normal_journal_draft_gm_rule_unavailable";

    /// <summary>S26c: the General Manager is the preparer or the Accounting Manager who approved first (403).</summary>
    public const string GeneralManagerMakerChecker = "accounting_normal_journal_draft_maker_checker_required";
}

/// <summary>
/// S26c: the General Manager the FNS-D136 maker/checker rule excludes from a normal draft's decision; <see cref="ExcludedAs"/>
/// is the fixed <c>excluded_actor:&lt;qualifier&gt;</c> code (<see cref="AccountingJournalReversalDecisionEligibilityV1"/>).
/// </summary>
public sealed class NormalJournalDraftExcludedActorException(string excludedAs)
    : Exception("Taslağı hazırlayan veya ilk onaylayan kişi Genel Müdür onayını veremez.")
{
    public string ExcludedAs { get; } = excludedAs;
}

public interface IAccountingNormalJournalDraftStore
{
    /// <summary>Only the real guarded owner supplies this boundary. Unsupported ports cannot execute an approval.</summary>
    Task<AccountingApiResult<NormalJournalDraftViewV1>> RunNormalApprovalAsync(
        Func<bool, Task<AccountingApiResult<NormalJournalDraftViewV1>>> nativeAttempt,
        Func<CancellationToken, Task> freshAuthorityFence, CancellationToken cancellationToken = default) =>
        Task.FromResult(new AccountingApiResult<NormalJournalDraftViewV1>(AccountingApiStatus.Unavailable, null, false, null));

    Task<(NormalJournalDraftRecordV1 Record, AccountingWriteOutcome Outcome)> CreateNormalDraftAsync(
        NormalJournalDraftV1 draft,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<NormalJournalDraftRecordV1?> FindNormalDraftAsync(
        Guid draftId,
        CancellationToken cancellationToken = default);

    Task<NormalJournalDraftRecordV1> ApproveAndPostNormalDraftAsync(
        Guid draftId,
        long expectedVersion,
        Guid periodId,
        Guid approvedByUserId,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

/// <summary>A lost native approval must abort before its one original-key read-only pass.</summary>
public sealed class NormalJournalApprovalRaceException(string noWinnerCode, Exception inner)
    : Exception("The owned normal approval must abort before reading its original winner.", inner)
{ public string NoWinnerCode { get; } = noWinnerCode; }

/// <summary>Signals fresh authority loss; never persisted as a successful command.</summary>
public sealed class NormalJournalAuthorityDeniedException()
    : Exception("The normal journal approval authority is no longer valid.")
{
}

public interface INormalJournalDraftLifecycleV1
{
    Task<AccountingApiResult<NormalJournalDraftViewV1>> CreateAsync(
        NormalJournalDraftV1? draft, string idempotencyKey, CancellationToken cancellationToken = default);

    Task<AccountingApiResult<NormalJournalDraftViewV1>?> TryReplayPreparedCreateAsync(
        NormalJournalPreparedCreateCommandV2 command,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<AccountingApiResult<NormalJournalDraftViewV1>> CreatePreparedAsync(
        NormalJournalDraftV1? draft,
        NormalJournalPreparedCreateCommandV2 command,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<AccountingApiResult<NormalJournalDraftViewV1>> ReadAsync(
        Guid draftId, CancellationToken cancellationToken = default);

    Task<AccountingApiResult<NormalJournalDraftViewV1>> ApproveAsync(
        Guid draftId, long expectedVersion, Guid periodId, string idempotencyKey,
        CancellationToken cancellationToken = default);
}

/// <summary>
/// The non-HTTP owner handler. A trusted adapter supplies a previously prepared draft; this service
/// binds actor, exact permission, ADR-011 replay, approval eligibility and the store's final fence.
/// It registers or grants no permission and imports no account-plan file.
/// </summary>
public sealed partial class NormalJournalDraftServiceV1(
    IAccountingNormalJournalDraftStore drafts,
    IAccountingCommandLog commands,
    NormalJournalDraftApprovalPolicyV1 approvalPolicy,
    NormalJournalPermissionBindingV1 permissions,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    INormalJournalDraftSourceHoldPortV1 sources,
    IAccountingOpeningJournalGateV1? openingGate = null,
    IAccountingOpeningStockFencePortV1? openingStockFence = null,
    IAccountingOpeningReleaseLockV1? openingRelease = null) : INormalJournalDraftLifecycleV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<AccountingApiResult<NormalJournalDraftViewV1>> CreateAsync(
        NormalJournalDraftV1? draft,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (draft is null || draft.Id == Guid.Empty || draft.Version != 1 || draft.PreparedByUserId == Guid.Empty)
        {
            return Task.FromResult(Invalid("draft"));
        }

        return RunAsync(
            permissions.CreatePermission,
            idempotencyKey,
            NormalJournalCommandNamesV1.CreateDraft,
            Canonical(draft),
            AccountingApiStatus.Created,
            async (metadata, actor) =>
            {
                if (draft.PreparedByUserId != actor)
                {
                    return Denied();
                }

                var (record, outcome) = await drafts.CreateNormalDraftAsync(
                    draft,
                    token => FenceAsync(permissions.CreatePermission, actor, token),
                    metadata,
                    cancellationToken);
                return new AccountingApiResult<NormalJournalDraftViewV1>(
                    AccountingApiStatus.Created,
                    View(record),
                    outcome == AccountingWriteOutcome.Replayed,
                    null);
            },
            stored => View((NormalJournalDraftRecordV1)stored),
            cancellationToken);
    }

    public Task<AccountingApiResult<NormalJournalDraftViewV1>?> TryReplayPreparedCreateAsync(
        NormalJournalPreparedCreateCommandV2 command,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        TryReplayAsync(command, idempotencyKey, cancellationToken);

    public Task<AccountingApiResult<NormalJournalDraftViewV1>> CreatePreparedAsync(
        NormalJournalDraftV1? draft,
        NormalJournalPreparedCreateCommandV2 command,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (draft is null || !PreparedCommandMatchesDraft(command, draft))
        {
            return Task.FromResult(Invalid("draft"));
        }

        return RunAsync(
            permissions.CreatePermission,
            idempotencyKey,
            NormalJournalCommandNamesV1.CreatePreparedDraft,
            Canonical(command),
            AccountingApiStatus.Created,
            async (metadata, actor) =>
            {
                if (draft.PreparedByUserId != actor)
                {
                    return Denied();
                }

                var (record, outcome) = await drafts.CreateNormalDraftAsync(
                    draft,
                    token => FenceAsync(permissions.CreatePermission, actor, token),
                    metadata,
                    cancellationToken);
                return new AccountingApiResult<NormalJournalDraftViewV1>(
                    AccountingApiStatus.Created,
                    View(record),
                    outcome == AccountingWriteOutcome.Replayed,
                    null);
            },
            stored => View((NormalJournalDraftRecordV1)stored),
            cancellationToken);
    }

    public Task<AccountingApiResult<NormalJournalDraftViewV1>> ApproveAsync(
        Guid draftId,
        long expectedVersion,
        Guid periodId,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (draftId == Guid.Empty || expectedVersion <= 0 || periodId == Guid.Empty)
        {
            return Task.FromResult(Invalid("draft"));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey)) return Task.FromResult(new AccountingApiResult<NormalJournalDraftViewV1>(
            AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, "idempotencyKey"));
        if (!HasContext() || ActorGuid() is not { } capturedActor) return Task.FromResult(Denied());
        var capturedCompany = companyContext.CompanyId;
        // Q-19 v2.4: an opening approval holds Inventory's stock fence from its re-read until its own transaction has
        // committed or rolled back (RunNormalApprovalAsync returns only after that); it is released here, never earlier.
        var stockFence = new ApprovalHold();
        return stockFence.WhileHeldAsync(drafts.RunNormalApprovalAsync(async replayOnly =>
        {
            var answer = await RunAsync(
            permissions.ApprovePermission,
            idempotencyKey,
            NormalJournalCommandNamesV1.ApproveDraft,
            new { draftId, expectedVersion, periodId },
            AccountingApiStatus.Ok,
            async (metadata, actor) =>
            {
                var snapshot = await drafts.FindNormalDraftAsync(draftId, cancellationToken);
                await FenceAsync(permissions.ApprovePermission, actor, cancellationToken, capturedCompany);
                var eligible = await approvalPolicy.CheckAsync(snapshot, expectedVersion, cancellationToken);
                await FenceAsync(permissions.ApprovePermission, actor, cancellationToken, capturedCompany);
                if (eligible.Status != AccountingApiStatus.Ok)
                {
                    return new AccountingApiResult<NormalJournalDraftViewV1>(eligible.Status, null, false,
                        eligible.Code, eligible.Field, eligible.ExpectedVersion, eligible.CurrentVersion);
                }

                if (NormalJournalDraftApprovalSourceV1.Applies(snapshot!))
                {
                    var refusal = await SourceRefusalAsync(snapshot!, stockFence, cancellationToken);
                    await FenceAsync(permissions.ApprovePermission, actor, cancellationToken, capturedCompany);
                    if (refusal is not null)
                    {
                        return refusal;
                    }
                }

                if (await OpeningRefusalAsync(snapshot!, permissions.ApprovePermission, actor, capturedCompany, stockFence, cancellationToken)
                    is { } closed)
                {
                    return closed;
                }

                NormalJournalDraftRecordV1 record;
                try
                {
                    record = await drafts.ApproveAndPostNormalDraftAsync(
                        draftId,
                        expectedVersion,
                        periodId,
                        actor,
                        token => FenceAsync(permissions.ApprovePermission, actor, token, capturedCompany),
                        metadata,
                        cancellationToken);
                }
                catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.JournalIdTaken)
                {
                    // The approval posts exactly one journal: the draft's own, whose id IS the draft id
                    // (NormalJournalDraftV1.Id is its request's JournalId). "Taken" therefore means that journal already
                    // exists, e.g. a racing approval committed it after this attempt read the ledger. That is the same
                    // refusal the store reports as a posting conflict when it meets the delivery or the original first,
                    // so it is answered as one (replay of this key's winner, else the route's declared 409).
                    throw new AccountingStoreException(NormalJournalDraftStoreCodesV1.PostingConflict,
                        exception.Message, exception);
                }

                return new AccountingApiResult<NormalJournalDraftViewV1>(AccountingApiStatus.Ok, View(record), false, null);
            },
            stored => View((NormalJournalDraftRecordV1)stored),
            cancellationToken, capturedCompany, replayOnly);
            return await AttachNormalApprovalReceiptAsync(answer, draftId, expectedVersion, periodId, idempotencyKey, capturedCompany, capturedActor, cancellationToken);
        },
            token => FenceAsync(permissions.ApprovePermission, capturedActor, token, capturedCompany), cancellationToken));
    }

    public async Task<AccountingApiResult<NormalJournalDraftViewV1>> ReadAsync(
        Guid draftId,
        CancellationToken cancellationToken = default)
    {
        if (draftId == Guid.Empty)
        {
            return Invalid("draftId");
        }

        if (!HasContext() || ActorGuid() is not { } actor)
        {
            return Denied();
        }

        var record = await drafts.FindNormalDraftAsync(draftId, cancellationToken);
        if (record is null || record.CompanyId != companyContext.CompanyId)
        {
            return new AccountingApiResult<NormalJournalDraftViewV1>(
                AccountingApiStatus.NotFound, null, false, null);
        }

        var mayReadOwn = record.PreparedByUserId == actor
            && await HasPermissionAsync(permissions.CreatePermission, actor, cancellationToken);
        var mayApprove = await HasPermissionAsync(permissions.ApprovePermission, actor, cancellationToken);
        return mayReadOwn || mayApprove
            ? new AccountingApiResult<NormalJournalDraftViewV1>(AccountingApiStatus.Ok, View(record), false, null)
            : Denied();
    }

    private async Task<AccountingApiResult<T>> RunAsync<T>(
        string permission,
        string idempotencyKey,
        string commandName,
        object canonicalRequest,
        AccountingApiStatus successStatus,
        Func<AccountingCommandMetadata, Guid, Task<AccountingApiResult<T>>> write,
        Func<object, T> view,
        CancellationToken cancellationToken, Guid? approvalCompany = null, bool replayOnly = false)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return new AccountingApiResult<T>(AccountingApiStatus.Invalid, null, false,
                AccountingApiCodes.RequestInvalid, "idempotencyKey");
        }

        if (!HasContext() || ActorGuid() is not { } actor)
        {
            return Denied<T>();
        }

        var company = approvalCompany ?? companyContext.CompanyId;
        if (approvalCompany is not null) cancellationToken.ThrowIfCancellationRequested();
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, cancellationToken);
        if (approvalCompany is not null) cancellationToken.ThrowIfCancellationRequested();
        if (!scope.IsGranted || !scope.IsCompanyWide || !HasContext()
            || approvalCompany is not null && (companyContext.CompanyId != company || ActorGuid() != actor))
        {
            return Denied<T>();
        }

        var actorId = currentUser.UserId!;
        var keyHash = AccountingApiService.Sha256(idempotencyKey.Trim());
        var requestHash = AccountingApiService.Sha256(commandName + "|" + JsonSerializer.Serialize(canonicalRequest, Json));
        var prior = await commands.FindCommandAsync(commandName, keyHash, cancellationToken);
        if (approvalCompany is not null && !await ApprovalRelease()) return Denied<T>();
        if (prior is not null) return Answer<T>(prior, actorId, requestHash);
        // A save loser may read only this original key after owned abort/dispose. Never invoke write or record a synthetic 409.
        if (replayOnly) return new(AccountingApiStatus.Conflict, null, false, AccountingStoreCodes.ConcurrentChange);

        var second = await authority.RevalidatePermissionScopeAsync(permission, company, cancellationToken);
        if (approvalCompany is not null) cancellationToken.ThrowIfCancellationRequested();
        if (!second.IsGranted || !second.IsCompanyWide || !HasContext()
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
            || approvalCompany is not null && companyContext.CompanyId != company)
        {
            return Denied<T>();
        }

        AccountingApiResult<T>? completed = null;
        AccountingCommandRecord Complete(object stored)
        {
            completed = new AccountingApiResult<T>(successStatus, view(stored), false, null);
            return Record(commandName, keyHash, actorId, requestHash, completed);
        }

        var metadata = new AccountingCommandMetadata(
            actorId,
            permission,
            [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            correlation.CorrelationId,
            correlation.CausationId,
            idempotencyKey,
            correlation.SourceChannel,
            correlation.ClientIpAddress,
            correlation.UserAgent,
            Complete);

        AccountingApiResult<T> result;
        try
        {
            result = await write(metadata, actor);
        }
        catch (NormalJournalAuthorityDeniedException)
        {
            return Denied<T>();
        }
        catch (AccountingVersionConflictException exception)
        {
            result = new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false,
                AccountingApiCodes.VersionConflict, "expectedVersion", exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingDomainException exception)
        {
            result = new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false, exception.Code);
        }
        catch (NormalJournalDraftExcludedActorException exception)
        {
            // S26c/S9p lockout: an excluded General Manager gets a coded 422 whose field names the excluded role.
            result = new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false,
                NormalJournalDraftStoreCodesV1.GeneralManagerMakerChecker, exception.ExcludedAs);
        }
        catch (AccountingStoreException exception) when (exception.Code is AccountingStoreCodes.ConcurrentChange
            or AccountingOpeningJournalCodesV1.AlreadyPosted)
        {
            // Q-19: losing UX_Journals_Opening to a racing opening approval is a lost race like any unique loss; the loser's
            // replay-only pass answers this key's winner, else the typed 409 already_posted.
            if (approvalCompany is not null) throw new NormalJournalApprovalRaceException(exception.Code, exception);
            return await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner
                ? Answer<T>(winner, actorId, requestHash)
                : new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException exception) when (
            exception.Code == NormalJournalDraftStoreCodesV1.PostingConflict
            && string.Equals(commandName, NormalJournalCommandNamesV1.ApproveDraft, StringComparison.Ordinal))
        {
            if (approvalCompany is not null) throw new NormalJournalApprovalRaceException(exception.Code, exception);
            // An approval that read the draft pending while a racing approval of it committed is refused by the store
            // (nothing of it is saved). When that winner answered under THIS key with the same actor and request, its
            // recorded answer is this key's replay (ADR-011), exactly as for a lost save; otherwise it stays 409.
            return await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner
                && Binds(winner, actorId, requestHash)
                ? Answer<T>(winner, actorId, requestHash)
                : new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException exception)
        {
            result = exception.Code switch
            {
                // FNS-D264 C: a required reason is missing (at create, or at the manager's approval for the General Manager step).
                NormalJournalDraftStoreCodesV1.ReasonRequired => new AccountingApiResult<T>(AccountingApiStatus.Invalid, null, false,
                    NormalJournalDraftStoreCodesV1.ReasonRequired, NormalJournalDraftReasonRulesV1.Field),
                NormalJournalDraftStoreCodesV1.NotFound or AccountingStoreCodes.PeriodNotFound =>
                    new AccountingApiResult<T>(AccountingApiStatus.NotFound, null, false, null),
                AccountingStoreCodes.CompanyContextMismatch or NormalJournalDraftStoreCodesV1.CreditSelfApproval
                    or NormalJournalDraftStoreCodesV1.SelfApproval => Denied<T>(),
                NormalJournalDraftStoreCodesV1.ContentConflict or NormalJournalDraftStoreCodesV1.NotPending
                    or NormalJournalDraftStoreCodesV1.PostingConflict or NormalJournalDraftStoreCodesV1.AwaitingGeneralManager
                    or NormalJournalDraftStoreCodesV1.NotAwaitingGeneralManager =>
                    new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, exception.Code),
                // S26c: the FNS-D136 rule could not be answered; fail-closed, never recorded as the key's answer.
                // The same for a General Manager decision whose opening gate waited too long on another session's lock.
                NormalJournalDraftStoreCodesV1.GeneralManagerRuleUnavailable or AccountingStoreCodes.ProviderUnavailable =>
                    new AccountingApiResult<T>(AccountingApiStatus.Unavailable, null, false, null),
                _ => new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false, exception.Code),
            };
        }
        catch (AccountingAmountScaleException)
        {
            // FNS-D259: the journal currency has no approved money profile (a foreign draft) or its amounts do not fit it. Nothing was
            // saved; fail-closed like an unanswerable General Manager rule, never recorded as the key's answer (was an unhandled 500).
            result = new AccountingApiResult<T>(AccountingApiStatus.Unavailable, null, false, null);
        }
        catch (ArgumentException exception)
        {
            return new AccountingApiResult<T>(AccountingApiStatus.Invalid, null, false,
                AccountingApiCodes.RequestInvalid, exception.ParamName ?? "request");
        }

        if (completed is not null && result.Status == successStatus)
        {
            if (approvalCompany is not null && !await ApprovalRelease()) return Denied<T>();
            return result;
        }

        var terminal = result.Status == AccountingApiStatus.NotFound
            || (result.Status == AccountingApiStatus.Conflict && result.Code == AccountingApiCodes.VersionConflict)
            || result.Status == successStatus;
        if (!terminal)
        {
            return result;
        }

        try
        {
            if (approvalCompany is not null && !await ApprovalRelease()) return Denied<T>();
            await commands.RecordCommandAsync(Record(commandName, keyHash, actorId, requestHash, result), cancellationToken);
            if (approvalCompany is not null && !await ApprovalRelease()) return Denied<T>();
            return result;
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            if (approvalCompany is not null) throw new NormalJournalApprovalRaceException(exception.Code, exception);
            return await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner
                ? Answer<T>(winner, actorId, requestHash)
                : result;
        }
        async Task<bool> ApprovalRelease()
        {
            try { await FenceAsync(permission, actor, cancellationToken, company); return true; }
            catch (NormalJournalAuthorityDeniedException) { return false; }
        }
    }

    private async Task<AccountingApiResult<NormalJournalDraftViewV1>?> TryReplayAsync(
        NormalJournalPreparedCreateCommandV2 command,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        if (!Valid(command) || string.IsNullOrWhiteSpace(idempotencyKey))
        {
            return Invalid("request");
        }

        if (!HasContext() || ActorGuid() is not { })
        {
            return Denied();
        }

        var company = companyContext.CompanyId;
        var first = await authority.RevalidatePermissionScopeAsync(
            permissions.CreatePermission, company, cancellationToken);
        if (!first.IsGranted || !first.IsCompanyWide || !HasContext())
        {
            return Denied();
        }

        var actorId = currentUser.UserId!;
        var keyHash = AccountingApiService.Sha256(idempotencyKey.Trim());
        var requestHash = AccountingApiService.Sha256(NormalJournalCommandNamesV1.CreatePreparedDraft
            + "|" + JsonSerializer.Serialize(Canonical(command), Json));
        var prior = await commands.FindCommandAsync(
            NormalJournalCommandNamesV1.CreatePreparedDraft, keyHash, cancellationToken);

        var second = await authority.RevalidatePermissionScopeAsync(
            permissions.CreatePermission, company, cancellationToken);
        if (!second.IsGranted || !second.IsCompanyWide || !HasContext()
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
        {
            return Denied();
        }

        return prior is null ? null : Answer<NormalJournalDraftViewV1>(prior, actorId, requestHash);
    }

    private async Task FenceAsync(string permission, Guid actor, CancellationToken cancellationToken, Guid? capturedCompany = null)
    {
        if (capturedCompany is not null) cancellationToken.ThrowIfCancellationRequested();
        var company = capturedCompany ?? companyContext.CompanyId;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, cancellationToken);
        if (capturedCompany is not null) cancellationToken.ThrowIfCancellationRequested();
        if (!scope.IsGranted || !scope.IsCompanyWide || !HasContext() || capturedCompany is not null && companyContext.CompanyId != company
            || !Guid.TryParse(currentUser.UserId, out var currentActor) || currentActor != actor)
        {
            throw new NormalJournalAuthorityDeniedException();
        }
    }

    private async Task<bool> HasPermissionAsync(string permission, Guid actor, CancellationToken cancellationToken)
    {
        var company = companyContext.CompanyId;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, company, cancellationToken);
        return scope.IsGranted && scope.IsCompanyWide && HasContext()
            && Guid.TryParse(currentUser.UserId, out var currentActor) && currentActor == actor;
    }

    private static object Canonical(NormalJournalDraftV1 draft) => new
    {
        draft.Id,
        draft.CompanyId,
        draft.Version,
        draft.PreparedByUserId,
        mirror = new
        {
            draft.Rule.Mirror.SourceVersion,
            sha256 = draft.Rule.Mirror.SourceSha256.ToUpperInvariant(),
            draft.Rule.Mirror.ApprovedByUserId,
            approvedAt = Utc(draft.Rule.Mirror.ApprovedAtUtc),
        },
        rule = new
        {
            draft.Rule.Version,
            draft.Rule.ApprovedByUserId,
            approvedAt = Utc(draft.Rule.ApprovedAtUtc),
        },
        request = new
        {
            draft.Request.Consumer,
            draft.Request.MessageId,
            draft.Request.JournalId,
            draft.Request.Source.SourceId,
            draft.Request.Source.PostingPurpose,
            draft.Request.PostingRuleVersion,
            draft.Request.CurrencyId,
            transactionDate = Date(draft.Request.Dates.TransactionDate),
            accountingDate = Date(draft.Request.Dates.AccountingDate),
            valueDate = draft.Request.Dates.ValueDate is { } valueDate ? Date(valueDate) : null,
            recordedAt = Utc(draft.Request.Dates.RecordedAtUtc),
            lines = draft.Request.Lines.Select((line, index) => new
                {
                    lineNumber = index + 1,
                    line.MappingKey,
                    accountId = line.Account!.Value.AccountId,
                    side = (int)line.Side,
                    amount = Text(line.Amount!.Value),
                })
                .ToArray(),
        },
    };

    // FNS-D264 A4: a draft without a supporting document keeps the earlier canonical form, so its stored keys still replay.
    // FNS-D264 C: a reason joins the canonical form only when present, so earlier keys keep their hash.
    // A foreign part joins it the same way: only when a line has one.
    private static object Canonical(NormalJournalPreparedCreateCommandV2 command) => command.Lines.Any(line => line.Foreign is not null)
        ? new { command = CanonicalInTl(command), foreign = command.Lines.Select(line => CanonicalForeign(line.Foreign)).ToArray() }
        : CanonicalInTl(command);

    private static object? CanonicalForeign(AccountingForeignAmountV1? part) => part is null ? null : new
    {
        part.CurrencyId,
        amount = Text(part.Amount),
        rate = Text(part.Rate),
        rateDate = Date(part.RateDate),
        part.RateType,
        part.RateSource,
    };

    private static object CanonicalInTl(NormalJournalPreparedCreateCommandV2 command) => command.Reason is { } reason
        ? new { command = CanonicalWithoutReason(command), reason }
        : CanonicalWithoutReason(command);

    private static object CanonicalWithoutReason(NormalJournalPreparedCreateCommandV2 command) => command.SupportingDocument is { } support
        ? new { command = CanonicalWithoutSupport(command), supportingDocument = CanonicalSupport(support) }
        : CanonicalWithoutSupport(command);

    private static object CanonicalSupport(NormalJournalSupportingDocumentV1 support) => new
    {
        documentType = support.DocumentType,
        documentNumber = support.DocumentNumber,
        documentDate = support.DocumentDate is { } date ? Date(date) : null,
        attachmentId = support.AttachmentId,
    };

    private static object CanonicalWithoutSupport(NormalJournalPreparedCreateCommandV2 command) => new
    {
        command.DraftId,
        command.SourceId,
        transactionDate = Date(command.TransactionDate),
        accountingDate = Date(command.AccountingDate),
        valueDate = command.ValueDate is { } valueDate ? Date(valueDate) : null,
        expectedPreparationVersion = command.ExpectedPreparationVersion.ToUpperInvariant(),
        lines = command.Lines.Select((line, index) => new
        {
            lineNumber = index + 1,
            line.AccountId,
            side = (int)line.Side,
            amount = Text(line.Amount),
        }).ToArray(),
    };

    private static bool Valid(NormalJournalPreparedCreateCommandV2? command) => command is not null
        && command.DraftId != Guid.Empty && command.SourceId != Guid.Empty
        && command.TransactionDate != default && command.AccountingDate != default
        && NormalJournalDraftSourcePreparationV1.IsPreparationVersion(command.ExpectedPreparationVersion)
        && command.Lines is { Count: >= 2 }
        && command.Lines.All(line => line is not null && line.AccountId != Guid.Empty
            && Enum.IsDefined(line.Side) && line.Amount > 0m);

    private static bool PreparedCommandMatchesDraft(
        NormalJournalPreparedCreateCommandV2 command,
        NormalJournalDraftV1 draft)
    {
        if (!Valid(command) || draft.Id != command.DraftId
            || draft.Request.Source.SourceId != command.SourceId
            || draft.Request.Dates.TransactionDate != command.TransactionDate
            || draft.Request.Dates.AccountingDate != command.AccountingDate
            || draft.Request.Dates.ValueDate != command.ValueDate
            || draft.SupportingDocument != command.SupportingDocument
            || !string.Equals(draft.Reason, command.Reason, StringComparison.Ordinal)
            || draft.Request.Lines.Count != command.Lines.Count)
        {
            return false;
        }

        return draft.Request.Lines.Zip(command.Lines).All(pair =>
            pair.First.Account == new AccountRef(draft.CompanyId, pair.Second.AccountId)
            && pair.First.Side == pair.Second.Side
            && pair.First.Amount == pair.Second.Amount)
            && (draft.Foreign ?? new AccountingForeignAmountV1?[command.Lines.Count]).SequenceEqual(command.Lines.Select(line => line.Foreign));
    }

    private static NormalJournalDraftViewV1 View(NormalJournalDraftRecordV1 record) => new(
        record.Id,
        record.CompanyId,
        record.Version,
        record.Status.ToString(),
        record.PreparedByUserId,
        record.PreparedAtUtc,
        record.ApprovedByUserId,
        record.ApprovedAtUtc,
        record.PeriodId,
        record.PostedJournalId,
        record.Request.Source.SourceId,
        record.Request.Source.PostingPurpose,
        record.Request.PostingRuleVersion,
        record.AccountPlanSourceVersion,
        record.AccountPlanSourceSha256,
        record.Request.CurrencyId,
        record.Request.Dates.TransactionDate,
        record.Request.Dates.AccountingDate,
        record.Request.Dates.ValueDate,
        [.. record.Request.Lines.Select((line, index) => new NormalJournalDraftLineViewV1(
            index + 1,
            line.MappingKey,
            line.Side.ToString(),
            line.Account!.Value.AccountId,
            Text(line.Amount!.Value),
            record.Foreign?[index] is { } part
                ? new AccountingForeignAmountViewV1(part.CurrencyId, Text(part.Amount), Text(part.Rate), part.RateDate, part.RateType,
                    part.RateSource)
                : null))])
    {
        SupportingDocument = record.SupportingDocument,
        Reason = record.Reason,
    };

    /// <summary>A recorded command answers this attempt only for the same actor and the same canonical request.</summary>
    private static bool Binds(AccountingCommandRecord prior, string actorId, string requestHash) =>
        string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
        && string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal);

    private static AccountingApiResult<T> Answer<T>(AccountingCommandRecord prior, string actorId, string requestHash)
        where T : class
    {
        if (!Binds(prior, actorId, requestHash))
        {
            return new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<AccountingApiResult<T>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored normal-journal command result could not be read.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }

    private AccountingCommandRecord Record<T>(
        string commandName,
        string keyHash,
        string actorId,
        string requestHash,
        AccountingApiResult<T> result)
        where T : class =>
        new(
            commandName,
            keyHash,
            actorId,
            requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    private bool HasContext() =>
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty && currentUser.IsAuthenticated
        && !string.IsNullOrWhiteSpace(currentUser.UserId) && currentUser.CanAccessCompany(companyContext.CompanyId)
        && correlation.IsResolved;

    private Guid? ActorGuid() =>
        Guid.TryParse(currentUser.UserId, out var actor) && actor != Guid.Empty ? actor : null;

    private static AccountingApiResult<NormalJournalDraftViewV1> Invalid(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<NormalJournalDraftViewV1> Denied() =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static AccountingApiResult<T> Denied<T>() where T : class =>
        new(AccountingApiStatus.Denied, null, false, AccountingApiCodes.AuthorityDenied);

    private static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static string Utc(DateTimeOffset value) => value.UtcDateTime.ToString("O", CultureInfo.InvariantCulture);

    private static string Text(decimal value) =>
        (value / 1.0000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}
