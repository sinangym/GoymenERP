using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-F3: the reversal (ters kayıt) of an approved party offset. The approved offset row never changes; a reversal is its
/// own maker-checker record under the same two permissions (the offset's preparer and approver roles). Approval by someone
/// other than the proposer, in one save with the command receipt and the audit event:
/// <list type="bullet">
/// <item>restores both open items' stored outstanding by the offset amount (Open again, one version step each);</item>
/// <item>reverses each leg's realized exchange difference fact (the completed one if any, else the recorded one), dated by
/// the reversal day, the same append-only reversal an allocation release writes;</item>
/// <item>produces no money event, allocation or second movement.</item>
/// </list>
/// A reversal is dated on or after its offset and in an open record period; one offset has at most one proposed or
/// approved reversal (a rejected one leaves room for another).
/// </summary>
public sealed partial class FinancePartyOffsetServiceV1
{
    public const string ProposeReversalCommand = "finance.party-offsets.reversal.propose";
    public const string ApproveReversalCommand = "finance.party-offsets.reversal.approve";
    public const string RejectReversalCommand = "finance.party-offsets.reversal.reject";
    private const string ReversalEntityType = "Finance.PartyOffsetReversal";

    public async Task<FinancePartyOffsetCommandResultV1> ProposeReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, ProposeFinancePartyOffsetReversalV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposePartyOffset, cancellationToken) is { } refusal)
            return Refused(context, refusal);
        if (!Key(metadata) || offsetId == Guid.Empty || request is null || request.ReversalId == Guid.Empty
            || !Version(request.OffsetExpectedVersion, out _) || request.OccurredOn == default
            || !Text(request.Reason, ReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => ProposeReversalCoreAsync(context, metadata, offsetId, request, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public Task<FinancePartyOffsetCommandResultV1> ApproveReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, Guid reversalId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken) =>
        DecideReversalAsync(context, metadata, offsetId, reversalId, request, approve: true, cancellationToken);

    public Task<FinancePartyOffsetCommandResultV1> RejectReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, Guid reversalId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken) =>
        DecideReversalAsync(context, metadata, offsetId, reversalId, request, approve: false, cancellationToken);

    public async Task<FinancePartyOffsetReadResultV1> PendingReversalsAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new FinancePartyOffsetReadResultV1(refused, null, null);
        var rows = await database.PartyOffsetReversals.AsNoTracking().Where(x => x.Status == FinancePartyOffsetStatuses.Proposed)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new FinancePartyOffsetReadResultV1(late, null, null);
        return new FinancePartyOffsetReadResultV1(ReadOutcome.Found, null, null, rows.Select(ReversalView).ToArray());
    }

    private async Task<FinancePartyOffsetCommandResultV1> ProposeReversalCoreAsync(FinanceContext context,
        CommandMetadata metadata, Guid offsetId, ProposeFinancePartyOffsetReversalV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(ProposeReversalCommand, new { offsetId, request });
        if (await PriorAsync(context, metadata, ProposeReversalCommand, payload, FinanceAction.ProposePartyOffset,
                cancellationToken) is { } prior) return prior;
        if (await database.PartyOffsetReversals.AsNoTracking().AnyAsync(x => x.Id == request.ReversalId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict);
        var offset = await database.PartyOffsets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == offsetId, cancellationToken);
        if (offset is null) return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.NotFound);
        Version(request.OffsetExpectedVersion, out var expected);
        if (offset.Version != expected)
            return await TerminalAsync(context, metadata, ProposeReversalCommand, payload, FinanceAction.ProposePartyOffset,
                Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict), cancellationToken);
        if (offset.Status != FinancePartyOffsetStatuses.Approved)
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.NotApproved);
        if (await LiveReversalAsync(offset.Id, cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.AlreadyReversed);
        if (request.OccurredOn < offset.OccurredOn)
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ReversalBeforeOffset);
        var now = clock.GetUtcNow();
        if (await PeriodAsync(context, request.OccurredOn, now, cancellationToken) is { } period) return period;
        var row = new FinancePartyOffsetReversalRow
        {
            Id = request.ReversalId, CompanyId = context.CompanyId, OffsetId = offset.Id, OccurredOn = request.OccurredOn,
            Reason = request.Reason, Status = FinancePartyOffsetStatuses.Proposed, ProposedBy = context.ActorId,
            ProposedAtUtc = now, Version = 1,
        };
        database.PartyOffsetReversals.Add(row);
        var result = Succeeded(context, offset) with { Reversal = ReversalView(row) };
        AddCommand(context, metadata, ProposeReversalCommand, payload, result);
        AuditReversal(context, metadata, envelopes.Propose, row, "finance.party-offset.reversal-proposed.v1", "Propose", null,
            "{}", null, "Cari mahsup ters kaydı önerildi; açık kalemler onaya kadar değişmez");
        return await SaveAsync(context, metadata, ProposeReversalCommand, payload, FinanceAction.ProposePartyOffset, result,
            cancellationToken);
    }

    private async Task<FinancePartyOffsetCommandResultV1> DecideReversalAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, Guid reversalId, DecideFinancePartyOffsetV1 request, bool approve, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ApprovePartyOffset, cancellationToken) is { } refusal)
            return Refused(context, refusal);
        if (!Key(metadata) || offsetId == Guid.Empty || reversalId == Guid.Empty || request is null
            || !Version(request.ExpectedVersion, out _)
            || (request.Reason is not null && !Text(request.Reason, ReasonMaximumLength)) || (!approve && request.Reason is null))
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => DecideReversalCoreAsync(context, metadata, offsetId, reversalId, request, approve, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private async Task<FinancePartyOffsetCommandResultV1> DecideReversalCoreAsync(FinanceContext context,
        CommandMetadata metadata, Guid offsetId, Guid reversalId, DecideFinancePartyOffsetV1 request, bool approve,
        CancellationToken cancellationToken)
    {
        var command = approve ? ApproveReversalCommand : RejectReversalCommand;
        var payload = PayloadHash(command, new { offsetId, reversalId, request });
        if (await PriorAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset, cancellationToken)
            is { } prior) return prior;
        var row = await database.PartyOffsetReversals.SingleOrDefaultAsync(x => x.Id == reversalId && x.OffsetId == offsetId,
            cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ReversalNotFound);
        Version(request.ExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset,
                Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict), cancellationToken);
        if (row.Status != FinancePartyOffsetStatuses.Proposed)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset,
                Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.NotPending), cancellationToken);
        // FNS-D157/D144: the preparer never approves; a proposer may still reject (withdraw) their own proposal.
        if (approve && string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.Denied, FinancePartyOffsetCodesV1.ApproverIsProposer);
        var offset = await database.PartyOffsets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == offsetId, cancellationToken);
        if (offset is null || offset.Status != FinancePartyOffsetStatuses.Approved)
            return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
        var now = clock.GetUtcNow();
        var before = JsonSerializer.Serialize(ReversalView(row), Json);
        var versionBefore = row.Version;
        List<Guid>? approvedFacts = null;
        (FinanceOpenItemRow Receivable, FinanceOpenItemRow Payable)? sides = null;
        if (approve)
        {
            // S10 offset fix: an approved reversal holds the shipment cash use again, so it is measured under the customer-account
            // lock a refund takes: a refund can never spend money the reversal takes back.
            if (!await FinanceCustomerRefundCashUseGuard.LockAsync(database, customerCashUses, context.CompanyId,
                    offset.CompanyAccountId, null, cancellationToken))
                return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
            if (!FinanceExactDecimalText.TryParsePositive(offset.AmountText, out var amount))
                return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
            var ids = new[] { offset.ReceivableOpenItemId, offset.PayableOpenItemId };
            var items = await database.OpenItems.Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);
            var receivable = items.SingleOrDefault(x => x.Id == offset.ReceivableOpenItemId);
            var payable = items.SingleOrDefault(x => x.Id == offset.PayableOpenItemId);
            // The offset lowered both items once; restoring it must stay within each original (fail-closed otherwise).
            if (receivable is null || payable is null || !Restorable(receivable, amount) || !Restorable(payable, amount))
                return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
            if (row.OccurredOn < offset.OccurredOn)
                return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ReversalBeforeOffset);
            if (await PeriodAsync(context, row.OccurredOn, now, cancellationToken) is { } period) return period;
            var realized = new List<Guid>();
            foreach (var kind in new[] { FinanceRealizedExchangeDifferenceSources.OffsetReceivable,
                FinanceRealizedExchangeDifferenceSources.OffsetPayable })
            {
                if (await FinanceRealizedExchangeDifferences.ReverseAsync(database, kind, offset.Id, row.OccurredOn,
                        context.ActorId, now, cancellationToken) is { } reversed)
                {
                    database.RealizedExchangeDifferences.Add(reversed);
                    realized.Add(reversed.Id);
                }
            }
            approvedFacts = realized;
            Restore(receivable, amount, context.ActorId, now);
            Restore(payable, amount, context.ActorId, now);
            row.Status = FinancePartyOffsetStatuses.Approved;
            sides = (receivable, payable);
        }
        else row.Status = FinancePartyOffsetStatuses.Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = request.Reason;
        row.Version = checked(row.Version + 1);
        // AG-078: an approved reversal publishes its counter event in this same save; a rejection publishes none.
        if (approvedFacts is not null)
        {
            FinancePartyMovementOutboxV1.OffsetReversalApproved(database, context, row, offset, approvedFacts);
            // FNS-D150: an opening advance the offset bound goes back to the advance (released).
            FinanceAdvanceAllocationOutboxV1.OffsetApplied(database, context, offset, sides!.Value.Receivable,
                sides.Value.Payable, FinanceAdvanceAllocationOutboxV1.OffsetSide(sides.Value.Receivable, sides.Value.Payable),
                now, releasedOn: row.OccurredOn);
        }
        var result = Succeeded(context, offset) with { Reversal = ReversalView(row) };
        AddCommand(context, metadata, command, payload, result);
        var approval = JsonSerializer.Serialize(new
        {
            rule = "maker-checker",
            proposedBy = row.ProposedBy,
            decidedBy = context.ActorId,
            decision = approve ? "approved" : "rejected",
        }, Json);
        AuditReversal(context, metadata, envelopes.Approve, row,
            approve ? "finance.party-offset.reversal-approved.v1" : "finance.party-offset.reversal-rejected.v1",
            approve ? "Approve" : "Reject", versionBefore, before, approval,
            approve ? "Cari mahsup ters kaydı onaylandı; iki açık kalemin bakiyesi para hareketi olmadan geri geldi"
                : "Cari mahsup ters kaydı reddedildi; mahsup yürürlükte");
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset, result, cancellationToken);
    }

    private Task<bool> LiveReversalAsync(Guid offsetId, CancellationToken cancellationToken) =>
        database.PartyOffsetReversals.AsNoTracking().AnyAsync(x => x.OffsetId == offsetId
            && (x.Status == FinancePartyOffsetStatuses.Proposed || x.Status == FinancePartyOffsetStatuses.Approved),
            cancellationToken);

    private static bool Restorable(FinanceOpenItemRow item, FinanceExactDecimalText amount) =>
        item.Status is FinanceOpenItemStatuses.Open or FinanceOpenItemStatuses.Closed
        && FinanceExactDecimalText.TryParsePositive(item.OriginalAmountText, out var original)
        && FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding)
        && outstanding.Add(amount).CompareTo(original) <= 0;

    private static void Restore(FinanceOpenItemRow item, FinanceExactDecimalText amount, string actor, DateTimeOffset now)
    {
        FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding);
        item.OutstandingAmountText = outstanding.Add(amount).Text;
        item.Status = FinanceOpenItemStatuses.Open;
        item.Version = checked(item.Version + 1);
        item.UpdatedBy = actor;
        item.UpdatedAtUtc = now;
    }

    private void AuditReversal(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope,
        FinancePartyOffsetReversalRow row, string eventType, string operation, long? versionBefore, string before,
        string? approvalContextJson, string reason) =>
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventType, ReversalEntityType, row.Id.ToString("D"), operation,
            versionBefore, row.Version, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes,
            before, JsonSerializer.Serialize(ReversalView(row), Json), reason, approvalContextJson, AuditAiInvolvement.None,
            AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, context.CorrelationId,
            context.CausationId, metadata.IdempotencyKey));

    internal static FinancePartyOffsetReversalViewV1 ReversalView(FinancePartyOffsetReversalRow row) => new FinancePartyOffsetReversalViewV1(row.Id,
        row.CompanyId, row.OffsetId, row.OccurredOn, row.Reason, (FinancePartyOffsetStatusV1)row.Status, row.ProposedBy,
        row.ProposedAtUtc, row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.Version.ToString(CultureInfo.InvariantCulture));
}
