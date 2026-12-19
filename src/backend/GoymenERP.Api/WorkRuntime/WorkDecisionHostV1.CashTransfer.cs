using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.WorkRuntime;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215, FNS-D221: Onaylarım decides a recorded virman (same currency or currency exchange)
/// through the Finance owner's own commands only.
/// Approve is <see cref="ICashTransferApprovalService.ApproveAsync"/>; reject is
/// <see cref="ICashTransferApprovalService.RejectAsync"/>, which books the virman's reversal on the rejection day (the company
/// business day of the decision, FNS-D215): Onaylarım sends no date. The owner keeps the recorder exclusion (FNS-D204), the
/// treasury balance guard on the rejection day (FNS-D11), the period rule, the version and the audit. Borrowed (delegated)
/// authority is not offered for this kind.
/// </summary>
public sealed partial class WorkDecisionHostV1
{
    public const string CashTransfer = "finance.cash-transfer.v1";
    private const string CashTransferRule = "finance.cash-transfer-approval-required";
    private const int CashTransferReasonMaximumLength = 1000;

    private static bool ValidCashTransferSnapshot(string kind, WorkApprovalDecisionSnapshotV1 snapshot) =>
        kind != CashTransfer
        || snapshot.SourceVersion == (snapshot.Pending ? "1" : "2")
            && snapshot.Item.Scope is null && snapshot.Item.ExcludedDeciders is not { Count: > 0 }
            && snapshot.Item.Rules.Count == 1
            && snapshot.Item.Rules[0] is { RuleCode: CashTransferRule, Threshold: null, Deviation: null, Unit: null } rule
            && decimal.TryParse(rule.Actual, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount)
            && amount > 0
            // FNS-D221: a currency exchange adds its target currency as a fifth reference.
            && (snapshot.Item.References.Count == 4
                || snapshot.Item.References.Count == 5 && snapshot.Item.References.Count(reference =>
                    reference.Role == "target-currency" && reference.RecordId is { } target && target != Guid.Empty) == 1)
            && snapshot.Item.References.Count(reference => reference.Role == "cash-transfer"
                && reference.RecordId == snapshot.Item.ItemId) == 1
            && new[] { "source-account", "target-account", "currency" }.All(role =>
                snapshot.Item.References.Count(reference => reference.Role == role
                    && reference.RecordId is { } id && id != Guid.Empty) == 1);

    // A waiting virman is version 1; a rejection carries a trimmed, non-blank reason within the owner's 1000 characters; an
    // approval carries none.
    private static bool ValidCashTransferRequest(WorkDecisionRequestV1 request) =>
        request.ExpectedVersion == "1"
        && (request.Approve
            ? request.Reason is null
            : !string.IsNullOrWhiteSpace(request.Reason) && request.Reason == request.Reason.Trim()
                && request.Reason.Length <= CashTransferReasonMaximumLength);

    private async Task<WorkDecisionResultV1> DecideCashTransferAsync(Guid id, WorkDecisionRequestV1 request, string key,
        WorkApprovalDecisionSnapshotV1 snapshot, string actor, CancellationToken token)
    {
        if (cashTransfers is null) throw new WorkDecisionException(503);
        CashTransferCommandResult result;
        try
        {
            var context = new FinanceContext(snapshot.CompanyId, actor, correlation.CorrelationId, correlation.CausationId);
            var metadata = new CommandMetadata(key);
            result = request.Approve
                ? await cashTransfers.ApproveAsync(context, metadata, new(id, request.ExpectedVersion), token)
                : await cashTransfers.RejectAsync(context, metadata, new(id, request.ExpectedVersion, request.Reason!), token);
        }
        catch (Exception error) when (error is InvalidOperationException or JsonException) { throw new WorkDecisionException(503); }
        await RequireDecisionAuthorityAsync(CashTransfer, FinancePermissionNames.CashTransferApprove, snapshot.CompanyId, actor,
            token);
        if (result is null || !Enum.IsDefined(result.Outcome) || result.Issues is null) throw new WorkDecisionException(503);
        if (result.Outcome != CommandOutcome.Succeeded)
            throw new WorkDecisionException(result.Outcome switch
            {
                CommandOutcome.Denied => 403, CommandOutcome.Unavailable => 503,
                CommandOutcome.VersionConflict or CommandOutcome.IdempotencyConflict => 409, _ => 422,
            }, result.Issues.FirstOrDefault()?.Code, result.IsReplay, result.OriginalCorrelationId);

        var state = request.Approve ? CashTransferApprovalStatusV1.Approved : CashTransferApprovalStatusV1.Rejected;
        // The answer is the owner's transfer view (original on a replay); a waiting, foreign or contradictory one is never
        // Work success.
        if (result.Resource is not { Approval: { } approval } view || result.Issues.Count != 0
            || view.Id != id || view.CompanyId != snapshot.CompanyId
            || view.Preparation is not { } preparation
            || !CashTransferShapeMatches(preparation)
            || view.Version != "1" || view.RecordedBy == actor
            || approval.Status != state || approval.DecidedBy != actor
            || approval.DecidedAtUtc is not { } decidedAt || decidedAt == default || decidedAt.Offset != TimeSpan.Zero
            || decidedAt < snapshot.Item.WaitingSinceUtc
            || (request.Approve
                ? approval.RejectionReason is not null || approval.ReversalOccurredOn is not null
                : approval.RejectionReason != request.Reason || approval.ReversalOccurredOn is not { } reversedOn
                    || reversedOn < preparation.OccurredOn)
            || !Matches("source-account", preparation.SourceAccountId) || !Matches("target-account", preparation.TargetAccountId)
            || !decimal.TryParse(preparation.SourceMoney.Amount, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var amount)
            || WorkInboxRulesV1.Decimal(amount) != snapshot.Item.Rules[0].Actual
            || string.IsNullOrWhiteSpace(result.OriginalCorrelationId)
            || !result.IsReplay && (!snapshot.Pending || snapshot.SourceVersion != request.ExpectedVersion
                || result.OriginalCorrelationId != correlation.CorrelationId))
            throw new WorkDecisionException(503);
        return new(snapshot.CompanyId, CashTransfer, id, state.ToString(), result.IsReplay, result.OriginalCorrelationId);

        bool Matches(string role, Guid value) => value != Guid.Empty
            && snapshot.Item.References.Any(reference => reference.Role == role && reference.RecordId == value);

        // The owner's legs agree with the item: the source currency is the "currency" reference; an exchange (FNS-D221) names
        // its different target currency, a same-currency virman names none.
        bool CashTransferShapeMatches(CashTransferPreparation preparation) =>
            Matches("currency", preparation.SourceMoney.CurrencyId)
            && (preparation.Kind switch
            {
                CashTransferKind.SameCurrency => preparation.TargetMoney.CurrencyId == preparation.SourceMoney.CurrencyId
                    && snapshot.Item.References.All(reference => reference.Role != "target-currency"),
                CashTransferKind.CurrencyExchange => preparation.TargetMoney.CurrencyId != preparation.SourceMoney.CurrencyId
                    && Matches("target-currency", preparation.TargetMoney.CurrencyId),
                _ => false,
            });
    }
}
