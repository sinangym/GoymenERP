using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// İP-15 3a-2 (Sinan #1189 7874130749): Onaylarım decides a submitted expense claim through the Finance owner's own
/// command only (<see cref="IFinanceExpenseClaimServiceV1.DecideAsync"/>). The owner keeps the maker≠checker set (employee
/// user, enterer, revisers, submitter, first approver), the Settings matrix steps and roles, the version, the receipt and
/// the audit. An approval carries no reason; a rejection carries one. Borrowed (delegated) authority is not offered.
/// </summary>
public sealed partial class WorkDecisionHostV1
{
    public const string ExpenseClaim = "finance.expense-claim.v1";
    private const string ExpenseClaimFirstRule = "finance.expense-claim-approval-required";
    private const string ExpenseClaimSecondRule = "finance.expense-claim-second-approval-required";

    private static bool ValidExpenseClaimSnapshot(string kind, WorkApprovalDecisionSnapshotV1 snapshot) =>
        kind != ExpenseClaim
        || BankAccountVersion(snapshot.SourceVersion)
            && snapshot.Item.Scope is null
            && snapshot.Item.Rules.Count == 1
            && snapshot.Item.Rules[0] is { RuleCode: ExpenseClaimFirstRule or ExpenseClaimSecondRule, Threshold: null, Deviation: null, Unit: null } rule
            && decimal.TryParse(rule.Actual, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && amount > 0
            && snapshot.Item.References.Count == 3
            && snapshot.Item.References.Count(reference => reference.Role == "expense-claim"
                && reference.RecordId == snapshot.Item.ItemId) == 1
            && new[] { "employee", "currency" }.All(role =>
                snapshot.Item.References.Count(reference => reference.Role == role
                    && reference.RecordId is { } id && id != Guid.Empty) == 1);

    private static bool ValidExpenseClaimRequest(WorkDecisionRequestV1 request) =>
        BankAccountVersion(request.ExpectedVersion)
        && (request.Approve
            ? request.Reason is null
            : !string.IsNullOrWhiteSpace(request.Reason) && request.Reason == request.Reason.Trim()
                && request.Reason.Length <= FinanceExpenseClaimLimitsV1.ReasonMaximumLength);

    private async Task<WorkDecisionResultV1> DecideExpenseClaimAsync(Guid id, WorkDecisionRequestV1 request, string key,
        WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (expenseClaims is null) throw new WorkDecisionException(503);
        FinanceExpenseClaimCommandResultV1 result;
        try
        {
            result = await expenseClaims.DecideAsync(
                new FinanceContext(snapshot.CompanyId, actor, correlation.CorrelationId, correlation.CausationId),
                new CommandMetadata(key), new(id, request.ExpectedVersion, request.Approve, request.Reason), token);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { throw new WorkDecisionException(503); }
        await RequireDecisionAuthorityAsync(ExpenseClaim, FinanceExpenseClaimPermissionsV1.Approve, snapshot.CompanyId, actor, token);
        if (result is null || !Enum.IsDefined(result.Outcome)) throw new WorkDecisionException(503);
        if (result.Outcome != CommandOutcome.Succeeded)
            // The maker ≠ checker and second-step role refusals are business rules of this claim, decided before any save: they
            // are a 422 here, so Onaylarım can explain them (a 403 of this kind is ambiguous: the post-commit fence answers it too).
            throw new WorkDecisionException(result.Outcome switch
            {
                CommandOutcome.Denied when result.Code is FinanceExpenseClaimCodesV1.DeciderExcluded
                    or FinanceExpenseClaimCodesV1.ApproverRoleMismatch => 422,
                CommandOutcome.Denied => 403, CommandOutcome.Unavailable => 503,
                CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => 409, _ => 422,
            }, result.Code, result.Replayed, result.OriginalCorrelationId);

        // The answer is the owner's claim (original on a replay); a foreign or contradictory one is never Work success.
        if (result.Resource is not { } claim || claim.Id != id
            || (request.Approve
                ? claim.Status is not (FinanceExpenseClaimStatusV1.FirstApproved or FinanceExpenseClaimStatusV1.Approved)
                : claim.Status != FinanceExpenseClaimStatusV1.Rejected)
            || claim.Version != (long.Parse(request.ExpectedVersion, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture)
            || !snapshot.Item.References.Any(reference => reference.Role == "employee" && reference.RecordId == claim.EmployeeId)
            || !snapshot.Item.References.Any(reference => reference.Role == "currency" && reference.RecordId == claim.CurrencyId)
            || !decimal.TryParse(claim.Total, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var total)
            || WorkInboxRulesV1.Decimal(total) != snapshot.Item.Rules[0].Actual
            || string.IsNullOrWhiteSpace(result.OriginalCorrelationId)
            || !result.Replayed && (!snapshot.Pending || snapshot.SourceVersion != request.ExpectedVersion
                || result.OriginalCorrelationId != correlation.CorrelationId))
            throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, ExpenseClaim, id, claim.Status.ToString(), result.Replayed, result.OriginalCorrelationId);
    }
}
