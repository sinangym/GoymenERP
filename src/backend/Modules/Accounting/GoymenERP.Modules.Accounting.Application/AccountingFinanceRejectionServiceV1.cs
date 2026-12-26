using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Modules.Accounting.Application;

/// <summary>
/// One received Finance rejection and where it stands (S9a, FNS-D235/D236/D237).
/// <para>
/// UX contract (S9a/S9b/S26b), read in the same list read, never stored on the rejection:
/// <c>ProposalStatus</c> is the status of the linked reversal proposal (<see cref="AccountingFinanceRejectionProposalStatusesV1"/>:
/// <c>Pending</c>, <c>AwaitingGeneralManager</c>, <c>Approved</c>, <c>Rejected</c>), or <c>ClosedBySystem</c> for a rejection back in
/// review because its proposal was closed by the approval-time correction re-check (the closed proposal row stays; the
/// rejection keeps no <c>ProposalId</c>), and null when there is no proposal. <c>ReviewReason</c> is set only for
/// <c>WaitingReview</c> and <c>ReversalRejected</c>: the system closure reason or the General Manager's rejection reason as
/// recorded on the proposal, otherwise the fixed text of the review cause that the current Accounting facts show (the same
/// text the audit recorded when the rejection entered review); null when none applies.
/// <c>ReviewReasonSource</c> (<see cref="AccountingFinanceRejectionReviewReasonSourcesV1"/>) says where <c>ReviewReason</c>
/// comes from: <c>recorded</c> (the proposal's stored <c>DecisionReason</c>: system closure, a rejection) or <c>derived</c>
/// (re-derived from the current facts; the screen shows it as "güncel kayıtlara göre"); null when <c>ReviewReason</c> is null.
/// <c>RejectedByStep</c> (<see cref="AccountingFinanceRejectionRejectedByStepsV1"/>) is set when the shown proposal is
/// <c>Rejected</c> (or <c>ClosedBySystem</c>): <c>general-manager</c> when its General Manager step row exists and is
/// Rejected, otherwise <c>manager</c>; null otherwise. Both are read from existing rows, never stored.
/// </para>
/// </summary>
public sealed record AccountingFinanceRejectionViewV1(Guid EventId, Guid CompanyId, string SourceKind, Guid SourceId,
    Guid RejectedBy, Guid RecordedBy, DateTimeOffset RejectedAtUtc, DateOnly ReversalOn, string Reason, string Status,
    Guid? ProposalId, DateTimeOffset ReceivedAtUtc, Guid? ParentEventId = null, string? ProposalStatus = null,
    string? ReviewReason = null, string? ReviewReasonSource = null, string? RejectedByStep = null);

/// <summary>The values of <see cref="AccountingFinanceRejectionViewV1.ReviewReasonSource"/>.</summary>
public static class AccountingFinanceRejectionReviewReasonSourcesV1
{
    /// <summary>The proposal's stored decision reason (system closure, manager or General Manager rejection).</summary>
    public const string Recorded = "recorded";

    /// <summary>Re-derived from the current Accounting facts; shown on screen as "güncel kayıtlara göre".</summary>
    public const string Derived = "derived";
}

/// <summary>The values of <see cref="AccountingFinanceRejectionViewV1.RejectedByStep"/>.</summary>
public static class AccountingFinanceRejectionRejectedByStepsV1
{
    public const string Manager = "manager";
    public const string GeneralManager = "general-manager";
}

/// <summary>The values of <see cref="AccountingFinanceRejectionViewV1.ProposalStatus"/>.</summary>
public static class AccountingFinanceRejectionProposalStatusesV1
{
    /// <summary>The proposal closed by the approval-time correction re-check (stored as Rejected with the fixed system reason).</summary>
    public const string ClosedBySystem = "ClosedBySystem";
}

public sealed record AccountingFinanceRejectionListV1(Guid CompanyId, IReadOnlyList<AccountingFinanceRejectionViewV1> Items);

/// <summary>
/// FNS-D235: the accountant chooses an existing open period and a date in it for a rejection whose own day's period is
/// closed or missing. The proposer then may not approve (general rule), nor may the rejecter or the recorder (FNS-D237).
/// For a rejection in review (S9a review P2-1) the accountant also names the posted journal to reverse
/// (<paramref name="JournalId"/>); it is required whenever the source has more than one posted journal. The system never
/// picks one.
/// </summary>
public sealed record ProposeAccountingFinanceRejectionReversalV1(Guid ProposalId, Guid PeriodId, DateOnly TransactionDate,
    DateOnly AccountingDate, DateOnly? ValueDate, string Reason, Guid? JournalId = null);

public static class AccountingFinanceRejectionCodesV1
{
    public const string NotFound = "finance_rejection_not_found";
    public const string NotWaitingForPeriod = "finance_rejection_not_waiting_for_period";
    public const string PeriodNotOpen = "finance_rejection_period_not_open";
    public const string OriginalUnavailable = "finance_rejection_original_unavailable";

    /// <summary>
    /// At approval (Accounting Manager or General Manager) a correction journal is linked to the journal the Finance
    /// rejection wanted reversed: no journal is written, the proposal is closed (Rejected by the system with a fixed
    /// reason) and the rejection returns to WaitingReview without a proposal (409, recorded; no amount rule).
    /// </summary>
    public const string CorrectionLinked = "finance_rejection_correction_linked";
}

public interface IAccountingFinanceRejectionStoreV1
{
    Task<IReadOnlyList<AccountingFinanceRejectionViewV1>> ListFinanceRejectionsAsync(CancellationToken cancellationToken = default);

    Task<AccountingFinanceRejectionViewV1> ProposeFinanceRejectionReversalAsync(Guid eventId,
        ProposeAccountingFinanceRejectionReversalV1 request, Guid actorId, Func<CancellationToken, Task> freshAuthorityFence,
        AccountingCommandMetadata metadata, CancellationToken cancellationToken = default);

    /// <summary>The source's posted journals an accountant may choose from; null when the rejection does not exist.</summary>
    Task<AccountingFinanceRejectionReversalCandidatesV1?> ListFinanceRejectionReversalCandidatesAsync(Guid eventId,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// FNS-D238: the reversal proposals waiting for the General Manager, with <c>CanDecide</c> answered for
    /// <paramref name="actorId"/>. Inconsistent step facts fail closed with a store refusal.
    /// </summary>
    Task<AccountingJournalReversalAwaitingGeneralManagerListV1> ListAwaitingGeneralManagerAsync(Guid actorId,
        CancellationToken cancellationToken = default);
}

public sealed partial class AccountingFinanceRejectionServiceV1(IAccountingFinanceRejectionStoreV1 store, IAccountingCommandLog commands,
    IErpAuthorityRevalidationService authority, ICompanyContext company, ICurrentUser user, ICorrelationContext correlation,
    IAccountingDecisionHolderReadV1? holders = null)
{
    private const string ProposeCommand = "accounting.finance-rejection.reversal.propose.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private sealed class DeniedException : Exception;

    public async Task<AccountingApiResult<AccountingFinanceRejectionListV1>> ListAsync(CancellationToken cancellationToken = default)
    {
        if (!Capture(out var companyId, out var actor, out var actorText)) return Denied<AccountingFinanceRejectionListV1>();
        var permission = ErpPermissions.AccountingJournalsRead;
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionListV1>();
        IReadOnlyList<AccountingFinanceRejectionViewV1> items;
        try { items = await store.ListFinanceRejectionsAsync(cancellationToken); }
        catch (AccountingStoreException) { return new(AccountingApiStatus.Unavailable, null, false, null); }
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionListV1>();
        if (items.Any(x => x.CompanyId != companyId)) return Denied<AccountingFinanceRejectionListV1>();
        return new(AccountingApiStatus.Ok, new(companyId, items), false, null);
    }

    public async Task<AccountingApiResult<AccountingFinanceRejectionViewV1>> ProposeAsync(Guid eventId,
        ProposeAccountingFinanceRejectionReversalV1? request, string key, CancellationToken cancellationToken = default)
    {
        if (eventId == Guid.Empty || request is null || request.ProposalId == Guid.Empty || request.PeriodId == Guid.Empty
            || request.JournalId == Guid.Empty
            || request.TransactionDate == default || request.AccountingDate == default
            || request.ValueDate is { } valueDate && valueDate == default || string.IsNullOrWhiteSpace(request.Reason)
            || request.Reason.Trim().Length > AccountingJournalReversalPolicyV1.ReasonMaximumLength
            || string.IsNullOrWhiteSpace(key) || key.Length > 128)
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid);
        if (!Capture(out var companyId, out var actor, out var actorText)) return Denied<AccountingFinanceRejectionViewV1>();
        var permission = AccountingJournalReversalPermissionNamesV1.Propose;
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
        var keyHash = AccountingApiService.Sha256(key.Trim());
        var requestHash = AccountingApiService.Sha256(ProposeCommand + "|" + JsonSerializer.Serialize(new { eventId, request }, Json));
        var prior = await commands.FindCommandAsync(ProposeCommand, keyHash, cancellationToken);
        if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
        if (prior is not null) return Replay(prior, actorText, requestHash);
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide || !Current(companyId, actor, actorText)) return Denied<AccountingFinanceRejectionViewV1>();
        AccountingCommandRecord Complete(object value) => new(ProposeCommand, keyHash, actorText, requestHash,
            JsonSerializer.Serialize(new AccountingApiResult<AccountingFinanceRejectionViewV1>(AccountingApiStatus.Created,
                (AccountingFinanceRejectionViewV1)value, false, null), Json), correlation.CorrelationId);
        var metadata = new AccountingCommandMetadata(actorText, permission, [.. scope.RoleCodes.Order(StringComparer.Ordinal)],
            correlation.CorrelationId, correlation.CausationId, key.Trim(), correlation.SourceChannel, correlation.ClientIpAddress,
            correlation.UserAgent, Complete);
        async Task Fence(CancellationToken token)
        {
            if (!await Allowed(permission, companyId, actor, actorText, token)) throw new DeniedException();
        }
        async Task<AccountingApiResult<AccountingFinanceRejectionViewV1>> Terminal(AccountingApiResult<AccountingFinanceRejectionViewV1> result)
        {
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            try
            {
                await commands.RecordCommandAsync(new AccountingCommandRecord(ProposeCommand, keyHash, actorText, requestHash,
                    JsonSerializer.Serialize(result, Json), correlation.CorrelationId), cancellationToken);
                return result;
            }
            catch (AccountingStoreException exception) when (exception.Code == AccountingStoreCodes.ConcurrentChange)
            {
                var winner = await commands.FindCommandAsync(ProposeCommand, keyHash, cancellationToken);
                return winner is null ? result : Replay(winner, actorText, requestHash);
            }
        }

        try
        {
            var view = await store.ProposeFinanceRejectionReversalAsync(eventId, request with { Reason = request.Reason.Trim() },
                actor, Fence, metadata, cancellationToken);
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            return new(AccountingApiStatus.Created, view, false, null);
        }
        catch (DeniedException) { return Denied<AccountingFinanceRejectionViewV1>(); }
        catch (AccountingStoreException exception)
        {
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            switch (exception.Code)
            {
                case AccountingStoreCodes.ConcurrentChange:
                    var winner = await commands.FindCommandAsync(ProposeCommand, keyHash, cancellationToken);
                    return winner is null ? new(AccountingApiStatus.Conflict, null, false, exception.Code) : Replay(winner, actorText, requestHash);
                case AccountingFinanceRejectionCodesV1.NotFound:
                    return await Terminal(new(AccountingApiStatus.NotFound, null, false, null));
                case AccountingFinanceRejectionCodesV1.NotWaitingForPeriod:
                case AccountingFinanceRejectionCodesV1.OriginalUnavailable:
                case AccountingJournalReversalStoreCodesV1.ContentConflict:
                    return await Terminal(new(AccountingApiStatus.Conflict, null, false, exception.Code));
                case AccountingStoreCodes.CompanyContextMismatch:
                    return Denied<AccountingFinanceRejectionViewV1>();
                default:
                    // Period not open/unknown: the accountant may choose another period with the same key's new request.
                    return new(AccountingApiStatus.Unprocessable, null, false, exception.Code);
            }
        }
        catch (AccountingJournalReversalPolicyExceptionV1 exception)
        {
            if (!await Allowed(permission, companyId, actor, actorText, cancellationToken)) return Denied<AccountingFinanceRejectionViewV1>();
            return new(AccountingApiStatus.Invalid, null, false, AccountingApiCodes.RequestInvalid, exception.Field);
        }
    }

    private async Task<bool> Allowed(string permission, Guid companyId, Guid actor, string actorText, CancellationToken cancellationToken)
    {
        if (!Current(companyId, actor, actorText)) return false;
        var scope = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        return scope.IsGranted && scope.IsCompanyWide && Current(companyId, actor, actorText);
    }

    private bool Capture(out Guid companyId, out Guid actor, out string actorText)
    {
        companyId = company.IsResolved ? company.CompanyId : Guid.Empty;
        actorText = user.UserId ?? "";
        return Guid.TryParse(actorText, out actor) && Current(companyId, actor, actorText);
    }

    private bool Current(Guid companyId, Guid actor, string actorText) => company.IsResolved && company.CompanyId == companyId
        && companyId != Guid.Empty && actor != Guid.Empty && user.IsAuthenticated && user.UserId == actorText
        && user.CanAccessCompany(companyId) && correlation.IsResolved;

    private static AccountingApiResult<T> Denied<T>() where T : class => new(AccountingApiStatus.Denied, null, false, null);

    private static AccountingApiResult<AccountingFinanceRejectionViewV1> Replay(AccountingCommandRecord previous, string actor, string hash) =>
        previous.ActorId != actor || previous.RequestHash != hash
            ? new(AccountingApiStatus.Conflict, null, false, AccountingApiCodes.IdempotencyConflict)
            : (JsonSerializer.Deserialize<AccountingApiResult<AccountingFinanceRejectionViewV1>>(previous.ResultJson, Json)
                ?? throw new InvalidOperationException("Finans ret komut sonucu okunamadı."))
                with { IsReplay = true, OriginalCorrelationId = previous.OriginalCorrelationId };
}
