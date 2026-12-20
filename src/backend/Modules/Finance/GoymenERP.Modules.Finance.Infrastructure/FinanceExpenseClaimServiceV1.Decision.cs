using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// İP-15 3a-2 (Sinan #1189 7874130749): the decision on a submitted claim, under
/// <see cref="FinanceExpenseClaimPermissionsV1.Approve"/> (company-wide, granted to no role here).
/// <list type="bullet">
/// <item><b>Maker ≠ checker</b>: the decider is never the claim employee's linked ERP user (both the one stored with the
/// draft and the one the Organization owner links now, so a later link or relink cannot approve its own claim), its
/// enterer, anyone whose draft save succeeded (a reviser), its submitter or, at the second step, the first approver.</item>
/// <item><b>First step</b> (Sinan #1189 7874130749 and the 20 December card "Hayır, herkes"): any holder of the approve
/// name who is not excluded approves or rejects; no matrix role applies. An approval reads the Settings matrix of the
/// operation <c>finance.expense-claims.approve</c> for the claim currency on the submission's business day
/// (Europe/Istanbul, <see cref="FinanceBusinessDay"/>; never the UTC date). A rule applies when the claim total reaches
/// its threshold (inclusive, GOV-D16, <see cref="FinancePolicyRulesV1.MatrixThresholdReached"/>); an applicable step-2
/// rule makes the claim first-approved. No configured matrix (<c>settings_finance_policy_not_configured</c>, which is
/// also the answer when the matrix has no rule in the claim currency) means one step; any other unavailable answer
/// refuses (503) rather than guessing.</item>
/// <item><b>Second step</b> (Sinan #1189 7886712243 and the 20 December card "Yalnız kuraldaki rol"): the approval and
/// the rejection come only from a role named by an applicable step-2 rule (matched against the decider's approval
/// grant). Both are taken only while the matrix read for the submission day is still the very policy and version the
/// first approval recorded and still asks for step 2 by that total. Otherwise the claim waits first-approved with
/// <c>finance_expense_claim_second_step_unverifiable</c>, its first basis (approver, policy id and version) untouched
/// and nothing written; which matrix should then apply is not decided here.</item>
/// <item><b>Result</b>: <c>Approved</c> is "ready for payment"; <c>Rejected</c> carries a reason and is terminal.</item>
/// </list>
/// </summary>
public sealed partial class FinanceExpenseClaimServiceV1
{
    internal const string DecideCommand = "finance.expense-claim.decide.v1";
    internal const string SaveDraftCommandName = SaveCommand;
    internal const string SubmitCommandName = SubmitCommand;
    internal const string ReturnCommandName = ReturnCommand;

    public async Task<FinanceExpenseClaimCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceExpenseClaimV1 request, CancellationToken cancellationToken)
    {
        if (await ApproverAsync(context, cancellationToken) is { } refusal) return Refused(refusal);
        var reason = request?.Reason?.Trim();
        if (!KeyValid(metadata) || request is null || request.ClaimId == Guid.Empty
            || !TryVersion(request.ExpectedVersion, out var expected)
            || (request.Approve
                ? request.Reason is not null
                : reason is null || reason.Length is 0 or > FinanceExpenseClaimLimitsV1.ReasonMaximumLength
                    || reason.Any(char.IsControl)))
            return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.RequestInvalid);
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var payload = Hash(new { Command = DecideCommand, request.ClaimId, Expected = expected, request.Approve, Reason = reason });
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => DecideCoreAsync(context, metadata, request, expected, reason, keyHash, payload, cancellationToken),
            () => Task.FromResult(Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private async Task<FinanceExpenseClaimCommandResultV1> DecideCoreAsync(FinanceContext context, CommandMetadata metadata,
        DecideFinanceExpenseClaimV1 request, long expected, string? reason, string keyHash, string payload,
        CancellationToken cancellationToken)
    {
        var prior = await database.ExpenseClaimCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == DecideCommand && x.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is not null)
        {
            if (await ApproverAsync(context, cancellationToken) is { } late) return Refused(late);
            if (prior.ActorId != context.ActorId || prior.PayloadHash != payload) return Refused(CommandOutcome.IdempotencyConflict);
            try
            {
                return (JsonSerializer.Deserialize<FinanceExpenseClaimCommandResultV1>(prior.ResultJson, Json)
                    ?? throw new JsonException()) with { Replayed = true };
            }
            catch (JsonException)
            {
                return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
            }
        }

        var row = await database.ExpenseClaims.SingleOrDefaultAsync(x => x.Id == request.ClaimId, cancellationToken);
        if (row is null) return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.NotFound);
        if (row.Version != expected) return Refused(CommandOutcome.VersionConflict);
        var step = row.Status switch
        {
            FinanceExpenseClaimStatuses.Submitted => 1,
            FinanceExpenseClaimStatuses.FirstApproved => 2,
            _ => 0,
        };
        if (step == 0) return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.StatusInvalid);
        // The employee's current user link is read before the maker ≠ checker fence: a link made after the draft counts.
        var employee = await employees.GetAsync(context.CompanyId, row.EmployeeId, cancellationToken);
        if (employee.Employee is null) return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
        var excluded = await ExcludedDecidersAsync(database, row, employee.Employee.UserId, cancellationToken);
        if (excluded.Any(actor => WorkInboxRulesV1.SameUser(actor, context.ActorId)))
            return Refused(CommandOutcome.Denied, FinanceExpenseClaimCodesV1.DeciderExcluded);

        var next = FinanceExpenseClaimStatuses.Rejected;
        Guid? policyId = row.ApprovalPolicyId;
        long? policyVersion = row.ApprovalPolicyVersion;
        IReadOnlyList<SettingsFinanceApprovalRuleV1>? secondRules = null;
        if (request.Approve || step == 2)
        {
            var matrix = await MatrixAsync(context.CompanyId, row, cancellationToken);
            if (matrix is null) return Refused(CommandOutcome.Unavailable, FinanceExpenseClaimCodesV1.Unavailable);
            if (step == 2)
            {
                secondRules = SecondStepRules(matrix, row);
                if (secondRules is null)
                    return Refused(CommandOutcome.ValidationFailed, FinanceExpenseClaimCodesV1.SecondStepUnverifiable);
                if (!HoldsRuleRole(secondRules))
                    return Refused(CommandOutcome.Denied, FinanceExpenseClaimCodesV1.ApproverRoleMismatch);
            }

            if (request.Approve)
            {
                next = step == 1 && matrix.Applicable(2).Count > 0
                    ? FinanceExpenseClaimStatuses.FirstApproved
                    : FinanceExpenseClaimStatuses.Approved;
                policyId = matrix.PolicyId;
                policyVersion = matrix.PolicyVersion;
            }
        }

        var lines = await database.ExpenseClaimLines.AsNoTracking()
            .Where(x => x.ClaimId == row.Id && x.Revision == row.LinesRevision).OrderBy(x => x.LineNo)
            .ToListAsync(cancellationToken);
        if (await ApproverAsync(context, cancellationToken) is { } lateRefusal) return Refused(lateRefusal);
        // The late measurement may carry other roles: the second step's rule role is matched again right before the save.
        if (secondRules is not null && !HoldsRuleRole(secondRules))
            return Refused(CommandOutcome.Denied, FinanceExpenseClaimCodesV1.ApproverRoleMismatch);

        var before = JsonSerializer.Serialize(Image(row), Json);
        var now = clock.GetUtcNow();
        row.Version = checked(row.Version + 1);
        row.Status = next;
        row.ApprovalPolicyId = policyId;
        row.ApprovalPolicyVersion = policyVersion;
        switch (next)
        {
            case FinanceExpenseClaimStatuses.FirstApproved:
                row.FirstApprovedBy = context.ActorId;
                row.FirstApprovedAtUtc = now;
                break;
            case FinanceExpenseClaimStatuses.Approved:
                row.ApprovedBy = context.ActorId;
                row.ApprovedAtUtc = now;
                break;
            default:
                row.RejectedBy = context.ActorId;
                row.RejectedAtUtc = now;
                row.RejectionReason = reason;
                break;
        }

        var (eventName, action) = next switch
        {
            FinanceExpenseClaimStatuses.FirstApproved => ("finance.expense-claim.first-approved.v1", "FirstApprove"),
            FinanceExpenseClaimStatuses.Approved => ("finance.expense-claim.approved.v1", "Approve"),
            _ => ("finance.expense-claim.rejected.v1", "Reject"),
        };
        return await CompleteAsync(context,
            (FinanceExpenseClaimPermissionsV1.Approve, permissions.RoleCodesOf(FinanceAction.ApproveExpenseClaim)), metadata,
            DecideCommand, keyHash, payload, row, eventName, action, row.Version - 1, before,
            Present(row, lines, employee.Employee), reason ?? (step == 1 ? "Masraf beyanı onaylandı" : "Masraf beyanı ikinci onayı"),
            cancellationToken);
    }

    public async Task<FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>> GetForDecisionAsync(FinanceContext context,
        Guid claimId, CancellationToken cancellationToken)
    {
        if (await ApproverAsync(context, cancellationToken) is { } refusal)
            return DecisionRead(refusal == CommandOutcome.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied, null);
        var row = await database.ExpenseClaims.AsNoTracking().SingleOrDefaultAsync(x => x.Id == claimId, cancellationToken);
        if (row is null || row.Status is not (FinanceExpenseClaimStatuses.Submitted or FinanceExpenseClaimStatuses.FirstApproved))
            return DecisionRead(ReadOutcome.NotFound, null);
        var employee = await employees.GetAsync(context.CompanyId, row.EmployeeId, cancellationToken);
        if (employee.Employee is null) return DecisionRead(ReadOutcome.Unavailable, null);
        var excluded = await ExcludedDecidersAsync(database, row, employee.Employee.UserId, cancellationToken);
        // Maker ≠ checker: a person who may not decide the claim does not get the decision view either (NotFound).
        if (excluded.Any(actor => WorkInboxRulesV1.SameUser(actor, context.ActorId))) return DecisionRead(ReadOutcome.NotFound, null);
        // The second step is the rule role's only (Sinan, 20 December 2026, KARARLAR.md eki ~14.02 UTC): the view of a
        // first-approved claim opens to the role of a step-2 rule of the very matrix the first approval recorded, as the
        // Onaylarım item does; a changed matrix opens it to nobody (the claim waits; the owner returns it to draft).
        IReadOnlyList<SettingsFinanceApprovalRuleV1>? secondRules = null;
        if (row.Status == FinanceExpenseClaimStatuses.FirstApproved)
        {
            var matrix = await MatrixAsync(context.CompanyId, row, cancellationToken);
            if (matrix is null) return DecisionRead(ReadOutcome.Unavailable, null);
            secondRules = SecondStepRules(matrix, row);
            if (secondRules is null || !HoldsRuleRole(secondRules)) return DecisionRead(ReadOutcome.NotFound, null);
        }

        var view = await ViewAsync(context, row, cancellationToken);
        if (view is null) return DecisionRead(ReadOutcome.Unavailable, null);

        var items = await expenseItems.ReadAsync(context, cancellationToken);
        if (items.Outcome != ReadOutcome.Found || items.Resource is not { } catalog) return DecisionRead(ReadOutcome.Unavailable, null);
        var itemIds = view.Lines.Select(line => line.ExpenseItemId).ToHashSet();
        var itemNames = catalog.Items.Where(item => itemIds.Contains(item.Id))
            .Select(item => new FinanceExpenseClaimChoiceV1(item.Id, item.Code, item.DisplayName ?? item.Code)).ToArray();
        var centers = new List<FinanceExpenseClaimChoiceV1>();
        foreach (var centerId in view.Lines.Select(line => line.CostCenterId).Distinct())
        {
            SettingsCostCenterLookupV1 lookup;
            try
            {
                lookup = await costCenters.GetAsync(context.CompanyId, centerId, cancellationToken);
            }
            catch (SettingsPrerequisiteException)
            {
                return DecisionRead(ReadOutcome.Unavailable, null);
            }

            if (lookup.Outcome == SettingsCostCenterLookupOutcomeV1.Unavailable) return DecisionRead(ReadOutcome.Unavailable, null);
            if (lookup.CostCenter is { } center && center.Id == centerId)
                centers.Add(new FinanceExpenseClaimChoiceV1(center.Id, center.Code, center.Name));
        }

        if (await ApproverAsync(context, cancellationToken) is { } late)
            return DecisionRead(late == CommandOutcome.Unavailable ? ReadOutcome.Unavailable : ReadOutcome.Denied, null);
        if (secondRules is not null && !HoldsRuleRole(secondRules)) return DecisionRead(ReadOutcome.NotFound, null);
        return DecisionRead(ReadOutcome.Found, new FinanceExpenseClaimDecisionViewV1(view, itemNames, centers));
    }

    private static FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1> DecisionRead(ReadOutcome outcome,
        FinanceExpenseClaimDecisionViewV1? view) => new FinanceExpenseClaimReadResultV1<FinanceExpenseClaimDecisionViewV1>(outcome, view);

    /// <summary>
    /// The applicable step-2 rules of the matrix the first approval recorded, or null when that matrix no longer holds
    /// (another policy or version, not configured, or no applicable step-2 rule): the second step cannot be verified.
    /// </summary>
    internal static IReadOnlyList<SettingsFinanceApprovalRuleV1>? SecondStepRules(ApprovalMatrix matrix, FinanceExpenseClaimRow row)
    {
        var rules = matrix.Applicable(2);
        return matrix.PolicyId is null || matrix.PolicyId != row.ApprovalPolicyId || matrix.PolicyVersion != row.ApprovalPolicyVersion
            || rules.Count == 0 ? null : rules;
    }

    /// <summary>Whether the last measurement of the approve name carries a role named by one of <paramref name="rules"/>.</summary>
    private bool HoldsRuleRole(IReadOnlyList<SettingsFinanceApprovalRuleV1> rules)
    {
        var roles = permissions.RoleCodesOf(FinanceAction.ApproveExpenseClaim);
        return rules.Any(rule => roles.Contains(rule.ApproverRoleCode, StringComparer.Ordinal));
    }

    /// <summary>Fresh measurement of the approve name in the request's own company and actor.</summary>
    private async Task<CommandOutcome?> ApproverAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return CommandOutcome.Denied;
        var decision = await permissions.CheckAsync(context, FinanceAction.ApproveExpenseClaim, null, cancellationToken);
        if (!Same(context)) return CommandOutcome.Denied;
        return decision switch
        {
            PermissionDecision.Allowed => null,
            PermissionDecision.Unavailable => CommandOutcome.Unavailable,
            _ => CommandOutcome.Denied,
        };
    }

    /// <summary>
    /// The people who may not decide this claim: the employee's linked user (stored with the draft and
    /// <paramref name="currentEmployeeUser"/>, the link the Organization owner answers now), the enterer, and, from the
    /// claim's whole history (so a return to draft never clears them), every successful draft saver, submitter and
    /// returner, plus the current submitter and (once given) the first approver of this round. Ordinal and distinct.
    /// </summary>
    internal static async Task<IReadOnlyList<string>> ExcludedDecidersAsync(FinanceDbContext db, FinanceExpenseClaimRow row,
        Guid? currentEmployeeUser, CancellationToken cancellationToken)
    {
        var revisers = await db.ExpenseClaimCommands.AsNoTracking()
            .Where(x => x.CompanyId == row.CompanyId && x.ClaimId == row.Id
                && (x.CommandName == SaveCommand || x.CommandName == SubmitCommandName || x.CommandName == ReturnCommandName))
            .Select(x => x.ActorId)
            .ToListAsync(cancellationToken);
        return new[]
            {
                row.PreparedBy, row.SubmittedBy, row.FirstApprovedBy, row.EmployeeUserId?.ToString("D"),
                currentEmployeeUser?.ToString("D"),
            }
            .Concat(revisers)
            .Where(actor => !string.IsNullOrWhiteSpace(actor))
            .Select(actor => actor!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    internal sealed record ApprovalMatrix(Guid? PolicyId, long? PolicyVersion, string Total,
        IReadOnlyList<SettingsFinanceApprovalRuleV1> Rules)
    {
        public IReadOnlyList<SettingsFinanceApprovalRuleV1> Applicable(int step) => Rules
            .Where(rule => rule.ApprovalStep == step && FinancePolicyRulesV1.MatrixThresholdReached(Total, rule.AmountThreshold))
            .ToArray();
    }

    /// <summary>
    /// The Settings matrix for this claim: rules of the approve operation in the claim currency on the submission's business
    /// day. Null when the zone or the owner cannot answer (other than "not configured") or a stored threshold is not a plain
    /// decimal.
    /// </summary>
    internal Task<ApprovalMatrix?> MatrixAsync(Guid companyId, FinanceExpenseClaimRow row, CancellationToken cancellationToken) =>
        ResolveMatrixAsync(approvals, companyId, row, cancellationToken);

    /// <summary>The same matrix read for the owner's command, its decision view and its Onaylarım source.</summary>
    internal static async Task<ApprovalMatrix?> ResolveMatrixAsync(ISettingsFinanceApprovalPolicyProviderV1 approvals,
        Guid companyId, FinanceExpenseClaimRow row, CancellationToken cancellationToken)
    {
        if (row.SubmittedAtUtc is not { } submittedAt || !FinanceBusinessDay.TryDateOf(submittedAt, out var submissionDay)
            || !FinancePolicyRulesV1.TryAmount(row.TotalText, out var total))
            return null;
        SettingsFinanceApprovalPolicyReadV1 read;
        try
        {
            read = await approvals.GetAsync(companyId, FinanceExpenseClaimPermissionsV1.Approve, row.CurrencyId,
                submissionDay, cancellationToken);
        }
        catch (SettingsPrerequisiteException)
        {
            return null;
        }

        if (read is null) return null;
        if (read.Outcome == SettingsFinancePolicyReadOutcomeV1.Unavailable)
            return read.Reason == SettingsFinancePolicyCodesV1.NotConfigured ? new ApprovalMatrix(null, null, total, []) : null;
        if (read.Outcome != SettingsFinancePolicyReadOutcomeV1.Available || read.Policy is null || read.Rules is null) return null;
        var rules = read.Rules.Where(rule => rule.OperationPermission == FinanceExpenseClaimPermissionsV1.Approve
            && rule.CurrencyId == row.CurrencyId).ToArray();
        if (rules.Any(rule => rule.ApprovalStep is not (1 or 2) || string.IsNullOrWhiteSpace(rule.ApproverRoleCode)
                || !FinancePolicyRulesV1.TryAmount(rule.AmountThreshold, out _)))
            return null;
        return new ApprovalMatrix(read.Policy.PolicyId, read.Policy.Version, total, rules);
    }
}
