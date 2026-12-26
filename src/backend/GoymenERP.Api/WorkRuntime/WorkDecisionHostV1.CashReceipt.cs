using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// E-35 (FNS-D207, FNS-D210, FNS-D211, FNS-D212, FNS-D214): Onaylarım decides a recorded cash receipt through the Finance
/// owner's own commands only. Approve is <see cref="ICashReceiptApprovalService.ApproveAsync"/>; reject is
/// <see cref="ICashReceiptApprovalService.RejectOnDecisionDayAsync"/>, which books the reversal on the rejection day (the
/// company business day of the decision, FNS-D214): Onaylarım sends no date. The owner keeps the recorder exclusion, the
/// cash balance guard (FNS-D11), the distribution gate (FNS-D212), the period rule, the receipt, the version and the audit.
/// Borrowed (delegated) authority is not offered for this kind.
/// </summary>
public sealed partial class WorkDecisionHostV1
{
    public const string CashReceipt = "finance.cash-receipt.v1";
    private const string CashReceiptRule = "finance.cash-receipt-approval-required";
    private const int CashReceiptReasonMaximumLength = 1000;

    private static bool ValidCashReceiptSnapshot(string kind, WorkApprovalDecisionSnapshotV1 snapshot) =>
        kind != CashReceipt
        || BankAccountVersion(snapshot.SourceVersion)
            && snapshot.Item.Scope is null && snapshot.Item.ExcludedDeciders is not { Count: > 0 }
            && snapshot.Item.Rules.Count == 1
            && snapshot.Item.Rules[0] is { RuleCode: CashReceiptRule, Threshold: null, Deviation: null, Unit: null } rule
            && decimal.TryParse(rule.Actual, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && amount > 0
            // FNS-D263: besides the five, at most the chosen purpose and the open advances' total.
            && snapshot.Item.References.Count(reference => reference.Role is not ("receipt-purpose-customer"
                or "receipt-purpose-advance-refund" or "receipt-purpose-return-refund" or "open-supplier-advance")) == 5
            && snapshot.Item.References.Count(reference => reference.Role.StartsWith("receipt-purpose-", StringComparison.Ordinal)) <= 1
            && snapshot.Item.References.Count(reference => reference.Role == "open-supplier-advance") <= 1
            && snapshot.Item.References.Count(reference => reference.Role == "manual-receipt"
                && reference.RecordId == snapshot.Item.ItemId) == 1
            && new[] { "party", "company-account", "cash-account", "currency" }.All(role =>
                snapshot.Item.References.Count(reference => reference.Role == role
                    && reference.RecordId is { } id && id != Guid.Empty) == 1);

    // A rejection carries a trimmed, non-blank reason within the owner's 1000 characters; an approval carries none.
    private static bool ValidCashReceiptRequest(WorkDecisionRequestV1 request) =>
        BankAccountVersion(request.ExpectedVersion)
        && (request.Approve
            ? request.Reason is null
            : !string.IsNullOrWhiteSpace(request.Reason) && request.Reason == request.Reason.Trim()
                && request.Reason.Length <= CashReceiptReasonMaximumLength);

    private async Task<WorkDecisionResultV1> DecideCashReceiptAsync(Guid id, WorkDecisionRequestV1 request, string key,
        WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (cashReceipts is null) throw new WorkDecisionException(503);
        CommandResult result;
        try
        {
            var context = new FinanceContext(snapshot.CompanyId, actor, correlation.CorrelationId, correlation.CausationId);
            var metadata = new CommandMetadata(key);
            result = request.Approve
                ? await cashReceipts.ApproveAsync(context, metadata, new(id, request.ExpectedVersion), token)
                : await cashReceipts.RejectOnDecisionDayAsync(context, metadata,
                    new(id, request.ExpectedVersion, request.Reason!), token);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { throw new WorkDecisionException(503); }
        await RequireDecisionAuthorityAsync(CashReceipt, FinancePermissionNames.ReceiptApprove, snapshot.CompanyId, actor, token);
        if (result is null || !Enum.IsDefined(result.Outcome) || result.Issues is null) throw new WorkDecisionException(503);
        if (result.Outcome != CommandOutcome.Succeeded)
            throw new WorkDecisionException(result.Outcome switch
            {
                CommandOutcome.Denied => 403, CommandOutcome.Unavailable => 503,
                CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => 409, _ => 422,
            }, result.Issues.FirstOrDefault()?.Code, result.IsReplay, result.OriginalCorrelationId);

        var state = request.Approve ? CashReceiptApprovalStatusV1.Approved : CashReceiptApprovalStatusV1.Rejected;
        // The answer is the owner's receipt detail (original on a replay); a pending, foreign or contradictory one is never
        // Work success.
        if (result.Resource is not { Source: { } source, CashApproval: { } approval } detail || result.Issues.Count != 0
            || source.Id != id || source.CompanyId != snapshot.CompanyId
            || source.TreasuryKind != FinanceTreasuryAccountKindV1.Cash
            || approval.Status != state || approval.DecidedBy != actor
            || approval.DecidedAtUtc is not { } decidedAt || decidedAt == default || decidedAt.Offset != TimeSpan.Zero
            || decidedAt < snapshot.Item.WaitingSinceUtc
            || source.Version != (long.Parse(request.ExpectedVersion, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture)
            || (request.Approve
                ? source.Stage != SourceStage.Recorded || detail.ReversalSourceId is not null || approval.RejectionReason is not null
                : source.Stage != SourceStage.Reversed || detail.ReversalSourceId is not { } reversal || reversal == Guid.Empty
                    || reversal == id || approval.RejectionReason != request.Reason)
            || !Matches("party", source.PartyId) || !Matches("company-account", source.CompanyAccountId)
            || !Matches("cash-account", source.TreasuryAccountId) || !Matches("currency", source.CurrencyId)
            || source.Amount is { Disclosure: AmountDisclosure.Visible, Money: { } money }
                && (!decimal.TryParse(money.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
                    || WorkInboxRulesV1.Decimal(amount) != snapshot.Item.Rules[0].Actual)
            || string.IsNullOrWhiteSpace(result.OriginalCorrelationId)
            || !result.IsReplay && (!snapshot.Pending || snapshot.SourceVersion != request.ExpectedVersion
                || result.OriginalCorrelationId != correlation.CorrelationId))
            throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, CashReceipt, id, state.ToString(), result.IsReplay, result.OriginalCorrelationId);

        bool Matches(string role, Guid value) => value != Guid.Empty
            && snapshot.Item.References.Any(reference => reference.Role == role && reference.RecordId == value);
    }
}
