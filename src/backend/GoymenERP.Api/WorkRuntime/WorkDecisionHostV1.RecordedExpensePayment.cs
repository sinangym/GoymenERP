using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215: Onaylarım decides a record-first expense payment through the Finance owner's own
/// commands only. Approve is <see cref="IExpensePaymentRecordApprovalService.ApproveRecordedAsync"/>; reject is
/// <see cref="IExpensePaymentRecordApprovalService.RejectRecordedAsync"/>, which books the reversal on the rejection day (the
/// company business day of the decision, set by the server): Onaylarım sends no date. The owner keeps the recorder, preparer
/// and reviser exclusions, the balance guard on the rejection day (FNS-D11), the period rule, the version and the audit.
/// Borrowed (delegated) authority is not offered for this kind.
/// </summary>
public sealed partial class WorkDecisionHostV1
{
    public const string RecordedExpensePayment = "finance.recorded-expense-payment.v1";
    private const string RecordedExpensePaymentRule = "finance.recorded-expense-payment-approval-required";
    private const int RecordedExpensePaymentReasonMaximumLength = 1000;

    private static bool ValidRecordedExpensePaymentSnapshot(string kind, WorkApprovalDecisionSnapshotV1 snapshot) =>
        kind != RecordedExpensePayment
        || BankAccountVersion(snapshot.SourceVersion)
            && snapshot.Item.Scope is null
            && snapshot.Item.Rules.Count == 1
            && snapshot.Item.Rules[0] is { RuleCode: RecordedExpensePaymentRule, Threshold: null, Deviation: null, Unit: null } rule
            && decimal.TryParse(rule.Actual, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && amount > 0
            && snapshot.Item.References.Count == 4
            && snapshot.Item.References.Count(reference => reference.Role == "expense-payment"
                && reference.RecordId == snapshot.Item.ItemId) == 1
            && snapshot.Item.References.Count(reference => reference.Role is "bank-account" or "cash-account"
                && reference.RecordId is { } account && account != Guid.Empty) == 1
            && new[] { "expense-item", "currency" }.All(role =>
                snapshot.Item.References.Count(reference => reference.Role == role
                    && reference.RecordId is { } id && id != Guid.Empty) == 1);

    // A rejection carries a trimmed, non-blank reason within the owner's 1000 characters; an approval carries none.
    private static bool ValidRecordedExpensePaymentRequest(WorkDecisionRequestV1 request) =>
        BankAccountVersion(request.ExpectedVersion)
        && (request.Approve
            ? request.Reason is null
            : !string.IsNullOrWhiteSpace(request.Reason) && request.Reason == request.Reason.Trim()
                && request.Reason.Length <= RecordedExpensePaymentReasonMaximumLength);

    private async Task<WorkDecisionResultV1> DecideRecordedExpensePaymentAsync(Guid id, WorkDecisionRequestV1 request,
        string key, WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (recordedExpensePayments is null) throw new WorkDecisionException(503);
        ExpensePaymentCommandResult result;
        try
        {
            var context = new FinanceContext(snapshot.CompanyId, actor, correlation.CorrelationId, correlation.CausationId);
            var metadata = new CommandMetadata(key);
            result = request.Approve
                ? await recordedExpensePayments.ApproveRecordedAsync(context, metadata, new(id, request.ExpectedVersion), token)
                : await recordedExpensePayments.RejectRecordedAsync(context, metadata,
                    new(id, request.ExpectedVersion, request.Reason!), token);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { throw new WorkDecisionException(503); }
        await RequireDecisionAuthorityAsync(RecordedExpensePayment, FinancePermissionNames.ExpensePaymentApprove,
            snapshot.CompanyId, actor, token);
        if (result is null || !Enum.IsDefined(result.Outcome) || result.Issues is null) throw new WorkDecisionException(503);
        if (result.Outcome != CommandOutcome.Succeeded)
            throw new WorkDecisionException(result.Outcome switch
            {
                CommandOutcome.Denied => 403, CommandOutcome.Unavailable => 503,
                CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => 409, _ => 422,
            }, result.Issues.FirstOrDefault()?.Code, result.IsReplay, result.OriginalCorrelationId);

        var state = request.Approve ? ExpensePaymentRecordApprovalStatusV1.Approved : ExpensePaymentRecordApprovalStatusV1.Rejected;
        // The answer is the owner's payment view (original on a replay); a pending, foreign or contradictory one is never
        // Work success.
        if (result.Resource is not { RecordApproval: { } approval } view || result.Issues.Count != 0
            || view.Id != id || view.CompanyId != snapshot.CompanyId || view.Status != ExpensePaymentStatus.Recorded
            || approval.Status != state || approval.DecidedBy != actor
            || approval.DecidedAtUtc is not { } decidedAt || decidedAt == default || decidedAt.Offset != TimeSpan.Zero
            || decidedAt < snapshot.Item.WaitingSinceUtc
            || view.RecordedBy != snapshot.Item.PreparedBy
            // The decided payment keeps its recorded version (Accounting binds to it).
            || view.Version != request.ExpectedVersion
            || (request.Approve
                ? view.ApprovedBy != actor || approval.RejectionReason is not null || approval.ReversalOn is not null
                    || approval.ReceivableOn is not null
                // FNS-D249: a rejection names exactly one day — the receivable's (from FNS-D249 on) or, replayed from before
                // it, the reversal's.
                : view.ApprovedBy is not null || approval.RejectionReason != request.Reason
                    || (approval.ReversalOn is null) == (approval.ReceivableOn is null))
            || !Matches(view.Preparation.SourceKind == ExpensePaymentSourceKind.Bank ? "bank-account" : "cash-account",
                view.Preparation.TreasuryAccountId)
            || !Matches("expense-item", view.Preparation.ExpenseItemId) || !Matches("currency", view.Preparation.Money.CurrencyId)
            || !decimal.TryParse(view.Preparation.Money.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var amount)
            || WorkInboxRulesV1.Decimal(amount) != snapshot.Item.Rules[0].Actual
            || string.IsNullOrWhiteSpace(result.OriginalCorrelationId)
            || !result.IsReplay && (!snapshot.Pending || snapshot.SourceVersion != request.ExpectedVersion
                || result.OriginalCorrelationId != correlation.CorrelationId))
            throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, RecordedExpensePayment, id, state.ToString(), result.IsReplay, result.OriginalCorrelationId);

        bool Matches(string role, Guid value) => value != Guid.Empty
            && snapshot.Item.References.Any(reference => reference.Role == role && reference.RecordId == value);
    }
}
