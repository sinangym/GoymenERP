using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Domain;

namespace GoymenERP.Modules.Accounting.Application;

public static class AccountingJournalReversalPermissionNamesV1
{
    public const string Propose = "accounting.journal.reverse.propose";
    public const string Approve = "accounting.journal.reverse.approve";

    /// <summary>
    /// FNS-D136 (S26a): the General Manager approval a journal needs beside the Accounting Manager's when no TL limit is
    /// recorded or the total debit in TL is strictly above it. Registered only; granted to no role (human gate). Used by the
    /// General Manager approval and rejection of Finance-rejection reversals (S26b, FNS-D238).
    /// </summary>
    public const string GeneralManagerApprove = "accounting.journal.gm-approve";
}

public static class AccountingJournalReversalCommandNamesV1
{
    public const string Propose = "accounting.journal-reversal.propose.v1";
    public const string Approve = "accounting.journal-reversal.approve.v1";

    /// <summary>FNS-D238 (S26b): the General Manager's approval of a reversal waiting for one.</summary>
    public const string GeneralManagerApprove = "accounting.journal-reversal.general-manager-approve.v1";

    /// <summary>FNS-D238 (S26b): the General Manager's rejection of a reversal waiting for one.</summary>
    public const string GeneralManagerReject = "accounting.journal-reversal.general-manager-reject.v1";

    /// <summary>proje item A: the first approver's (Accounting Manager's) rejection of a pending reversal proposal.</summary>
    public const string Reject = "accounting.journal-reversal.reject.v1";
}

public static class AccountingJournalReversalStoreCodesV1
{
    public const string NotFound = "accounting_journal_reversal_proposal_not_found";
    public const string SourceJournalNotFound = "accounting_journal_reversal_source_journal_not_found";
    public const string PeriodNotFound = "accounting_journal_reversal_period_not_found";
    public const string ContentConflict = "accounting_journal_reversal_proposal_content_conflict";
    public const string PostingConflict = "accounting_journal_reversal_posting_conflict";

    /// <summary>FNS-D249: a receivable already closes this expense voucher; reversing it as well would undo the expense twice.</summary>
    public const string ClosedByReceivable = "accounting_journal_reversal_closed_by_receivable";

    /// <summary>FNS-D238 (S26b): the proposal already has the Accounting Manager's approval and waits for the General Manager (409).</summary>
    public const string AwaitingGeneralManager = "accounting_journal_reversal_awaiting_general_manager";

    /// <summary>
    /// FNS-D238 (S26b): the General Manager rule cannot be answered (Settings limit or currency unreadable, no single TRY,
    /// inconsistent step facts). Fail-closed: nothing is posted or decided (503, code-less on the wire).
    /// </summary>
    public const string GeneralManagerRuleUnavailable = "accounting_journal_reversal_gm_rule_unavailable";

    /// <summary>
    /// Q-19 P2-1 (OPEN-ACF-1): the opening journal (normal journal, purpose
    /// <see cref="AccountingOpeningJournalV1.PostingPurpose"/>) is not reversed on the general reversal route while its
    /// policy waits for a decision; a correction journal corrects it.
    /// </summary>
    public const string OpeningJournalReversalClosed = "accounting_journal_reversal_opening_journal_closed";
}

/// <summary>
/// Owner catalog of the 422 codes each reversal route can actually answer. The host publishes exactly these
/// per route: propose never reaches the approval-time posting refusals; approval re-checks only the opening journal's
/// closed reversal (P3-3).
/// </summary>
public static class AccountingJournalReversalUnprocessableCodesV1
{
    /// <summary>Source journal and period are admitted under the bound company before anything is staged.</summary>
    public static IReadOnlyList<string> Propose { get; } =
    [
        AccountingJournalReversalStoreCodesV1.SourceJournalNotFound,
        AccountingJournalReversalStoreCodesV1.PeriodNotFound,
        AccountingJournalReversalStoreCodesV1.ClosedByReceivable,
        AccountingJournalReversalStoreCodesV1.OpeningJournalReversalClosed,
    ];

    /// <summary>
    /// The existing Accounting reversal/posting path refuses these while an approval is applied. A proposal's period is
    /// admitted by identity only, so at approval it can still be proposed-not-approved (PeriodNotOpen), closed or not
    /// covering the accounting date; each is a 422 that leaves the proposal Pending. Whether propose-time admission
    /// should already refuse such periods is an open policy question, not decided here.
    /// </summary>
    public static IReadOnlyList<string> Approve { get; } =
    [
        AccountingErrorCodes.InvalidReference,
        AccountingErrorCodes.ReversalOfReversal,
        AccountingErrorCodes.PeriodClosed,
        AccountingErrorCodes.PeriodDoesNotCover,
        AccountingErrorCodes.PeriodNotOpen,
        AccountingStoreCodes.PeriodNotFound,
        AccountingJournalReversalStoreCodesV1.ClosedByReceivable,
        AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired,
        // FNS-D264 A2 (safe hold): a reversal into a closed-then-reopened period is written only on a General Manager's decision.
        AccountingErrorCodes.ReopenedPeriodGeneralManagerPending,
        // Q-19 inceleme: a proposal of the opening journal staged before P2-1 is refused at approval too.
        AccountingJournalReversalStoreCodesV1.OpeningJournalReversalClosed,
        // kural: the reversed journal is not in TL and its lines state no rate.
        AccountingStoreCodes.TlEquivalentMissing,
    ];

    /// <summary>S9p lockout: the rejections (manager and General Manager) answer only the excluded actor's coded refusal.</summary>
    public static IReadOnlyList<string> Reject { get; } = [AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired];
}

public sealed record AccountingJournalReversalProposalViewV1(
    Guid ProposalId,
    Guid CompanyId,
    Guid SourceJournalId,
    Guid? ReversalJournalId,
    Guid PeriodId,
    DateOnly TransactionDate,
    DateOnly AccountingDate,
    DateOnly? ValueDate,
    string Reason,
    Guid ProposedBy,
    DateTimeOffset ProposedAtUtc,
    string Status,
    Guid? DecidedBy,
    DateTimeOffset? DecidedAtUtc,
    string? DecisionReason,
    int Version)
{
    [System.Text.Json.Serialization.JsonIgnore] public AccountingJournalReversalApprovalReceiptV1? ApprovalReceipt { get; init; }
}

public interface IAccountingJournalReversalProposalStoreV1
{
    // Only an owner implementation with a real clean transaction/audit scope may execute approval.
    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> RunApprovalAsync(
        Func<bool, Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>>> attempt,
        Func<CancellationToken, Task> freshFence, CancellationToken cancellationToken = default)
        => Task.FromResult(new AccountingApiResult<AccountingJournalReversalProposalViewV1>(
            AccountingApiStatus.Unavailable, null, false, null));

    Task<(AccountingJournalReversalProposalV1 Proposal, AccountingWriteOutcome Outcome)> CreateAsync(
        AccountingJournalReversalProposalV1 proposal,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);

    Task<AccountingJournalReversalProposalV1?> FindAsync(
        Guid proposalId,
        CancellationToken cancellationToken = default);

    Task<AccountingJournalReversalProposalV1> ApproveAndReverseAsync(
        Guid proposalId,
        int expectedVersion,
        Guid checkerId,
        Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata,
        CancellationToken cancellationToken = default);
}

public sealed class AccountingJournalReversalAuthorityDeniedException()
    : Exception("The accounting journal reversal authority is no longer valid.");

/// <summary>
/// Owner-side command handler for the two-step reversal workflow. Permission literals are bindings only;
/// registration, role grants and production activation remain central/human-owned.
/// </summary>
public interface IAccountingJournalReversalLifecycleV1
{
    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ProposeAsync(
        ProposeAccountingJournalReversalV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default);

    Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ApproveAsync(
        Guid proposalId,
        int expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default);
}

public sealed partial class AccountingJournalReversalServiceV1(
    IAccountingJournalReversalProposalStoreV1 proposals,
    IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    ICorrelationContext correlation,
    TimeProvider timeProvider,
    IAccountingJournalReversalGeneralManagerStoreV1? generalManagerSteps = null,
    IAccountingDecisionHolderReadV1? decisionHolders = null) : IAccountingJournalReversalLifecycleV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ProposeAsync(
        ProposeAccountingJournalReversalV1? request,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (request is null)
        {
            return Task.FromResult(Invalid("request"));
        }

        return RunAsync(
            AccountingJournalReversalPermissionNamesV1.Propose,
            AccountingJournalReversalCommandNamesV1.Propose,
            idempotencyKey,
            request,
            AccountingApiStatus.Created,
            async (metadata, actor, boundCompany, boundActorId) =>
            {
                var proposal = AccountingJournalReversalPolicyV1.Propose(
                    boundCompany, actor, request, timeProvider.GetUtcNow());
                var (stored, outcome) = await proposals.CreateAsync(
                    proposal,
                    token => FenceAsync(AccountingJournalReversalPermissionNamesV1.Propose,
                        boundCompany, actor, boundActorId, token),
                    metadata,
                    cancellationToken);
                return new AccountingApiResult<AccountingJournalReversalProposalViewV1>(
                    AccountingApiStatus.Created, View(stored), outcome == AccountingWriteOutcome.Replayed, null);
            },
            stored => View((AccountingJournalReversalProposalV1)stored),
            cancellationToken);
    }

    public Task<AccountingApiResult<AccountingJournalReversalProposalViewV1>> ApproveAsync(
        Guid proposalId,
        int expectedVersion,
        string idempotencyKey,
        CancellationToken cancellationToken = default)
    {
        if (proposalId == Guid.Empty)
        {
            return Task.FromResult(Invalid("proposalId"));
        }

        if (expectedVersion <= 0)
        {
            return Task.FromResult(Invalid("expectedVersion"));
        }

        if (string.IsNullOrWhiteSpace(idempotencyKey)) return Task.FromResult(Invalid("idempotencyKey"));
        if (!HasContext() || ActorGuid() is not { } capturedActor) return Task.FromResult(Denied<AccountingJournalReversalProposalViewV1>());
        var capturedCompany = companyContext.CompanyId;
        var capturedActorId = currentUser.UserId!;
        return proposals.RunApprovalAsync(async replayOnly =>
        {
            try
            {
                var answer = await RunAsync(
            AccountingJournalReversalPermissionNamesV1.Approve,
            AccountingJournalReversalCommandNamesV1.Approve,
            idempotencyKey,
            new { proposalId, expectedVersion },
            AccountingApiStatus.Ok,
            async (metadata, actor, boundCompany, boundActorId) =>
            {
                var stored = await proposals.ApproveAndReverseAsync(
                    proposalId,
                    expectedVersion,
                    actor,
                    token => FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve,
                        boundCompany, actor, boundActorId, token),
                    metadata,
                    cancellationToken);
                return ApprovalAnswer(View(stored));
            },
            stored => View((AccountingJournalReversalProposalV1)stored),
            cancellationToken, capturedCompany, capturedActor, capturedActorId, replayOnly, ApprovalAnswer);
                return await AttachJournalReversalReceiptAsync(answer, proposalId, expectedVersion, idempotencyKey,
                    capturedCompany, capturedActor, capturedActorId, cancellationToken);
            }
            catch (AccountingJournalReversalAuthorityDeniedException) { throw new NormalJournalAuthorityDeniedException(); }
        },
            async token =>
            {
                try { await FenceAsync(AccountingJournalReversalPermissionNamesV1.Approve, capturedCompany, capturedActor, capturedActorId, token); }
                catch (AccountingJournalReversalAuthorityDeniedException) { throw new NormalJournalAuthorityDeniedException(); }
            }, cancellationToken);
    }

    private async Task<AccountingApiResult<T>> RunAsync<T>(
        string permission,
        string commandName,
        string idempotencyKey,
        object canonicalRequest,
        AccountingApiStatus successStatus,
        Func<AccountingCommandMetadata, Guid, Guid, string, Task<AccountingApiResult<T>>> write,
        Func<object, T> view,
        CancellationToken cancellationToken, Guid? approvalCompany = null, Guid? approvalActor = null,
        string? approvalActorId = null, bool replayOnly = false, Func<T, AccountingApiResult<T>>? answer = null)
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

        var companyId = approvalCompany ?? companyContext.CompanyId;
        if (approvalActor is { } captured && captured != actor) return Denied<T>();
        var actorId = approvalActorId ?? currentUser.UserId!;
        if (!ContextMatches(companyId, actor, actorId))
        {
            return Denied<T>();
        }

        cancellationToken.ThrowIfCancellationRequested();
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!scope.IsGranted || !scope.IsCompanyWide || !ContextMatches(companyId, actor, actorId))
        {
            return Denied<T>();
        }

        var keyHash = AccountingApiService.Sha256(idempotencyKey.Trim());
        var requestHash = AccountingApiService.Sha256(
            commandName + "|" + JsonSerializer.Serialize(canonicalRequest, Json));
        var prior = await commands.FindCommandAsync(commandName, keyHash, cancellationToken);
        if (!ContextMatches(companyId, actor, actorId))
        {
            return Denied<T>();
        }

        if (approvalCompany is not null)
            await FenceAsync(permission, companyId, actor, actorId, cancellationToken);
        if (prior is not null)
        {
            return Answer<T>(prior, actorId, requestHash);
        }

        if (replayOnly) return new(AccountingApiStatus.Conflict, null, false, AccountingStoreCodes.ConcurrentChange);
        var second = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (approvalCompany is not null) cancellationToken.ThrowIfCancellationRequested();
        if (!second.IsGranted || !second.IsCompanyWide || !ContextMatches(companyId, actor, actorId))
        {
            return Denied<T>();
        }

        AccountingApiResult<T>? completed = null;
        AccountingCommandRecord Complete(object stored)
        {
            completed = answer?.Invoke(view(stored)) ?? new AccountingApiResult<T>(successStatus, view(stored), false, null);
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
            result = await write(metadata, actor, companyId, actorId);
            if (!ContextMatches(companyId, actor, actorId))
            {
                return Denied<T>();
            }
        }
        catch (AccountingJournalReversalAuthorityDeniedException)
        {
            if (approvalCompany is not null) throw new NormalJournalAuthorityDeniedException();
            return Denied<T>();
        }
        catch (AccountingVersionConflictException exception)
        {
            result = new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false,
                AccountingApiCodes.VersionConflict, "expectedVersion", exception.ExpectedVersion, exception.CurrentVersion);
        }
        catch (AccountingJournalReversalPolicyExceptionV1 exception)
        {
            result = exception.Code switch
            {
                // S9p lockout: an excluded actor of a Finance-rejection reversal gets a coded 422 naming the excluded role;
                // every other maker/checker refusal keeps the one code-less 403.
                AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired when exception.Field.StartsWith(
                    AccountingJournalReversalDecisionEligibilityV1.ExcludedActorPrefix, StringComparison.Ordinal) =>
                    new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false, exception.Code, exception.Field),
                AccountingJournalReversalPolicyCodesV1.MakerCheckerRequired => Denied<T>(),
                AccountingJournalReversalPolicyCodesV1.NotPending or
                    AccountingJournalReversalPolicyCodesV1.NotAwaitingGeneralManager or
                    AccountingJournalReversalPolicyCodesV1.VersionConflict =>
                    new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false,
                        exception.Code, exception.Field),
                AccountingJournalReversalPolicyCodesV1.InvalidRequest =>
                    new AccountingApiResult<T>(AccountingApiStatus.Invalid, null, false,
                        exception.Code, exception.Field),
                _ => new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false,
                    exception.Code, exception.Field),
            };
        }
        catch (AccountingDomainException exception) when (exception.Code is
            AccountingErrorCodes.InvalidReference or
            AccountingErrorCodes.ReversalOfReversal or
            AccountingErrorCodes.PeriodClosed or
            AccountingErrorCodes.PeriodDoesNotCover or
            AccountingErrorCodes.PeriodNotOpen or
            AccountingErrorCodes.ReopenedPeriodGeneralManagerPending)
        {
            result = new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false, exception.Code);
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            if (approvalCompany is not null) throw new NormalJournalApprovalRaceException(exception.Code, exception);
            return await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner
                ? Answer<T>(winner, actorId, requestHash)
                : new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException exception) when (
            exception.Code == AccountingJournalReversalStoreCodesV1.PostingConflict
            && string.Equals(commandName, AccountingJournalReversalCommandNamesV1.Approve, StringComparison.Ordinal))
        {
            if (approvalCompany is not null) throw new NormalJournalApprovalRaceException(exception.Code, exception);
            // An approval that read the proposal pending while a racing approval of it committed is refused by the
            // store (nothing of it is saved). When that winner answered under THIS key with the same actor and request,
            // its recorded answer is this key's replay (ADR-011), exactly as for a lost save; otherwise it stays 409.
            return await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner
                && Binds(winner, actorId, requestHash)
                ? Answer<T>(winner, actorId, requestHash)
                : new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, exception.Code);
        }
        catch (AccountingStoreException exception)
        {
            result = exception.Code switch
            {
                AccountingJournalReversalStoreCodesV1.NotFound =>
                    new AccountingApiResult<T>(AccountingApiStatus.NotFound, null, false, null),
                AccountingStoreCodes.CompanyContextMismatch => Denied<T>(),
                AccountingJournalReversalStoreCodesV1.ContentConflict or
                    AccountingJournalReversalStoreCodesV1.PostingConflict or
                    AccountingJournalReversalStoreCodesV1.AwaitingGeneralManager =>
                    new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false, exception.Code),
                AccountingJournalReversalStoreCodesV1.GeneralManagerRuleUnavailable =>
                    new AccountingApiResult<T>(AccountingApiStatus.Unavailable, null, false, null),
                _ => new AccountingApiResult<T>(AccountingApiStatus.Unprocessable, null, false, exception.Code),
            };
        }
        catch (ArgumentException exception)
        {
            return new AccountingApiResult<T>(AccountingApiStatus.Invalid, null, false,
                AccountingApiCodes.RequestInvalid, exception.ParamName ?? "request");
        }

        if (completed is not null && result.Status == successStatus)
        {
            return result;
        }

        // A recorded closure (the store saved the state change and this answer together) is already durable.
        if (completed is not null && result == completed)
        {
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
            await commands.RecordCommandAsync(Record(commandName, keyHash, actorId, requestHash, result), cancellationToken);
            return result;
        }
        catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
        {
            if (approvalCompany is not null) throw new NormalJournalApprovalRaceException(exception.Code, exception);
            return await commands.FindCommandAsync(commandName, keyHash, cancellationToken) is { } winner
                ? Answer<T>(winner, actorId, requestHash)
                : result;
        }
    }

    private async Task FenceAsync(
        string permission,
        Guid companyId,
        Guid actor,
        string actorId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        if (!scope.IsGranted || !scope.IsCompanyWide || !ContextMatches(companyId, actor, actorId))
        {
            throw new AccountingJournalReversalAuthorityDeniedException();
        }
    }

    private bool HasContext() =>
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty && currentUser.IsAuthenticated
        && !string.IsNullOrWhiteSpace(currentUser.UserId) && currentUser.CanAccessCompany(companyContext.CompanyId)
        && correlation.IsResolved;

    private Guid? ActorGuid() =>
        Guid.TryParse(currentUser.UserId, out var actor) && actor != Guid.Empty ? actor : null;

    private bool ContextMatches(Guid companyId, Guid actor, string actorId) =>
        HasContext()
        && companyContext.CompanyId == companyId
        && currentUser.CanAccessCompany(companyId)
        && string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal)
        && ActorGuid() == actor;

    private AccountingCommandRecord Record<T>(
        string commandName,
        string keyHash,
        string actorId,
        string requestHash,
        AccountingApiResult<T> result)
        where T : class =>
        new(commandName, keyHash, actorId, requestHash,
            JsonSerializer.Serialize(result with { IsReplay = false, OriginalCorrelationId = null }, Json),
            correlation.CorrelationId);

    /// <summary>A recorded command answers this attempt only for the same actor and the same canonical request.</summary>
    private static bool Binds(AccountingCommandRecord prior, string actorId, string requestHash) =>
        string.Equals(prior.ActorId, actorId, StringComparison.Ordinal)
        && string.Equals(prior.RequestHash, requestHash, StringComparison.Ordinal);

    private static AccountingApiResult<T> Answer<T>(AccountingCommandRecord prior, string actorId, string requestHash)
        where T : class
    {
        if (!Binds(prior, actorId, requestHash))
        {
            return new AccountingApiResult<T>(AccountingApiStatus.Conflict, null, false,
                AccountingApiCodes.IdempotencyConflict);
        }

        var stored = JsonSerializer.Deserialize<AccountingApiResult<T>>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı muhasebe ters kayıt komutu sonucu okunamadı.");
        return stored with { IsReplay = true, OriginalCorrelationId = prior.OriginalCorrelationId };
    }

    private static AccountingJournalReversalProposalViewV1 View(AccountingJournalReversalProposalV1 proposal) => new(
        proposal.ProposalId,
        proposal.CompanyId,
        proposal.SourceJournalId,
        proposal.ReversalJournalId,
        proposal.PeriodId,
        proposal.TransactionDate,
        proposal.AccountingDate,
        proposal.ValueDate,
        proposal.Reason,
        proposal.ProposedBy,
        proposal.ProposedAtUtc,
        proposal.Status.ToString(),
        proposal.DecidedBy,
        proposal.DecidedAtUtc,
        proposal.DecisionReason,
        proposal.Version);

    /// <summary>
    /// An approval (Accounting Manager or General Manager) answers 200 with the decided proposal, except when the store
    /// closed the proposal instead of posting because a correction journal is now linked to the journal a Finance rejection
    /// wanted reversed: the proposal is Rejected by the system, no journal is written, and the answer is a recorded 409.
    /// </summary>
    private static AccountingApiResult<AccountingJournalReversalProposalViewV1> ApprovalAnswer(
        AccountingJournalReversalProposalViewV1 view) =>
        view.Status == nameof(AccountingJournalReversalProposalStatusV1.Rejected)
            ? new(AccountingApiStatus.Conflict, null, false, AccountingFinanceRejectionCodesV1.CorrectionLinked, "proposalId")
            : new(AccountingApiStatus.Ok, view, false, null);

    private static AccountingApiResult<AccountingJournalReversalProposalViewV1> Invalid(string field) =>
        new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, field);

    private static AccountingApiResult<T> Denied<T>() where T : class =>
        new(AccountingApiStatus.Denied, null, false, null);
}
