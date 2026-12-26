using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// kural + YOL-D152 + YOL-D264: the gate state and the last day, read once per command for both opening batches. A port that
/// throws (or answers nothing) is Unavailable, never "not posted" and never a day. The outcome for one approval instant comes
/// from <see cref="FinanceOpeningLateTransferRulesV1.Evaluate"/> with the approval's Europe/Istanbul day.
/// </summary>
internal static class FinanceOpeningLateTransfer
{
    internal sealed record State(FinanceOpeningJournalGateAnswerV1 Gate, FinanceOpeningLateTransferDeadlineAnswerV1 Deadline)
    {
        /// <summary>The outcome of an approval at <paramref name="approvedAtUtc"/> (the batch's stored decision instant or now).</summary>
        public FinanceOpeningLateTransferOutcomeV1 At(DateTimeOffset approvedAtUtc) =>
            FinanceOpeningLateTransferRulesV1.Evaluate(Gate, Deadline, approvedAtUtc,
                FinanceBusinessDay.TryDateOf(approvedAtUtc, out var day) ? day : null);
    }

    public static async Task<State> ReadAsync(IFinanceOpeningJournalGateReadPortV1 gate,
        IFinanceOpeningLateTransferDeadlineReadPortV1 deadline, Guid companyId, CancellationToken cancellationToken)
    {
        FinanceOpeningJournalGateAnswerV1 gateAnswer;
        try
        {
            gateAnswer = await gate.ReadAsync(companyId, cancellationToken)
                ?? FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            gateAnswer = FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
        }

        FinanceOpeningLateTransferDeadlineAnswerV1 deadlineAnswer;
        try
        {
            deadlineAnswer = await deadline.ReadAsync(companyId, cancellationToken)
                ?? new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable, null,
                    FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            deadlineAnswer = new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable,
                null, FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
        }

        return new State(gateAnswer, deadlineAnswer);
    }

    /// <summary>
    /// The one decision for a line after the last day (FNS-D310): which of these pending lines hold an approved
    /// late-day decision of their own for the present content, by the cut-off guard's own rule. The guard reads it again when the line is written.
    /// </summary>
    public static async Task<IReadOnlySet<int>> DecidedLinesAsync(FinanceDbContext database, int batchKind, Guid batchId,
        string contentSha256, IEnumerable<int> lineNumbers, CancellationToken cancellationToken)
    {
        var decided = new HashSet<int>();
        foreach (var line in lineNumbers)
            if (await FinanceOpeningCutoffOpenings.HasApprovedLateDayAsync(database, new FinanceOpeningCutoffOpenings.Link(
                    FinanceOpeningCutoffOpenings.Kind.LateEligibleBatch, Guid.Empty, true, null, (batchKind, batchId, contentSha256, line)), cancellationToken))
                decided.Add(line);
        return decided;
    }

    /// <summary>
    /// The line block a late outcome puts on a pending line (null: no block). A late batch without its decision reason
    /// records nothing (ASSUMPTION-GECDEVIR-6: the approval raced the opening journal); then a line after the last day needs
    /// its own approved late-day decision (FNS-D310); a closed period makes it wait.
    /// </summary>
    public static string? LineBlock(FinanceOpeningLateTransferOutcomeV1 outcome, bool lateDayApproved, bool hasReason) =>
        FinanceOpeningLateTransferRulesV1.IsLate(outcome) && !hasReason ? FinanceOpeningLateTransferCodesV1.ReasonRequired
        : outcome switch
    {
        FinanceOpeningLateTransferOutcomeV1.NotLate or FinanceOpeningLateTransferOutcomeV1.Late => null,
        FinanceOpeningLateTransferOutcomeV1.LateAfterLastDay => lateDayApproved ? null : FinanceOpeningLateTransferCodesV1.AfterLastDay,
        FinanceOpeningLateTransferOutcomeV1.LateAwaitingPeriodDecision => FinanceOpeningLateTransferCodesV1.PeriodDecisionPending,
        _ => FinanceOpeningLateTransferCodesV1.Unavailable,
    };
}

/// <summary>
/// The screens' read of the late-transfer state (the preparer's route under propose, the approver's under approve). It
/// writes nothing and answers the outcome of an approval made now.
/// </summary>
internal sealed class FinanceOpeningLateTransferService(
    IFinanceOpeningJournalGateReadPortV1 gate,
    IFinanceOpeningLateTransferDeadlineReadPortV1 deadline,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IErpAuthorityRevalidationService authority,
    TimeProvider timeProvider) : IFinanceOpeningLateTransferServiceV1
{
    public async Task<FinanceOpeningLateTransferViewV1> ReadAsync(bool forDecision, CancellationToken cancellationToken)
    {
        var permission = forDecision ? ErpPermissions.FinanceOpeningBalancesApprove : ErpPermissions.FinanceOpeningBalancesPropose;
        var (companyId, actorId) = await RequireAsync(permission, cancellationToken);
        var state = await FinanceOpeningLateTransfer.ReadAsync(gate, deadline, companyId, cancellationToken);
        var outcome = state.At(timeProvider.GetUtcNow());
        var (again, actor) = await RequireAsync(permission, cancellationToken);
        if (again != companyId || !string.Equals(actor, actorId, StringComparison.Ordinal))
            throw new FinanceOpeningLateTransferException(403, "forbidden");
        var posted = state.Gate.Status == FinanceOpeningJournalGateStatusV1.Posted;
        return new FinanceOpeningLateTransferViewV1(outcome.ToString(), FinanceOpeningLateTransferRulesV1.IsLate(outcome),
            state.Deadline.Status == FinanceOpeningLateTransferDeadlineStatusV1.Found ? state.Deadline.LastDay : null,
            posted && state.Gate.PeriodState != FinanceOpeningJournalPeriodStateV1.Unknown
                ? state.Gate.PeriodState == FinanceOpeningJournalPeriodStateV1.Open : null,
            posted ? state.Gate.OpeningDate : null);
    }

    private async Task<(Guid CompanyId, string ActorId)> RequireAsync(string permission, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated || string.IsNullOrWhiteSpace(currentUser.UserId))
            throw new FinanceOpeningLateTransferException(401, "unauthenticated");
        if (!companyContext.IsResolved || companyContext.CompanyId == Guid.Empty || !currentUser.CanAccessCompany(companyContext.CompanyId))
            throw new FinanceOpeningLateTransferException(403, "forbidden");
        if (!ErpPermissions.IsKnown(permission))
            throw new FinanceOpeningLateTransferException(503, FinanceOpeningLateTransferHttpV1.Unavailable);
        var companyId = companyContext.CompanyId;
        var actorId = currentUser.UserId;
        var granted = await authority.RevalidatePermissionScopeAsync(permission, companyId, cancellationToken);
        if (!granted.IsGranted || !granted.IsCompanyWide || !companyContext.IsResolved || companyContext.CompanyId != companyId
            || !string.Equals(currentUser.UserId, actorId, StringComparison.Ordinal))
            throw new FinanceOpeningLateTransferException(403, "forbidden");
        return (companyId, actorId);
    }
}

/// <summary>
/// kural: the default until the host answers from Accounting's opening journal. It never assumes "not posted":
/// Unavailable + <see cref="FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered"/> (every opening batch is refused).
/// </summary>
internal sealed class UnregisteredFinanceOpeningJournalGateReadPortV1 : IFinanceOpeningJournalGateReadPortV1
{
    public Task<FinanceOpeningJournalGateAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("A company is required.", nameof(companyId));
        }

        return Task.FromResult(FinanceOpeningJournalGateAnswerV1.Unavailable(FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered));
    }
}
