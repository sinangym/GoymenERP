using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-F (FNS-D157, FNS-D156, FNS-D144): the approved party offset (cari mahsup). A proposal names one receivable and one
/// payable open item of the same party account and currency and an amount no larger than either outstanding; approval
/// by someone other than the proposer lowers both items' stored outstanding by that amount in one save with the
/// command receipt and the audit event. No money event, allocation or second movement is produced.
/// FX-F1b (SINAN-CEVAP Issue #1189 7578712468, "Kur farkı kaydedilsin"): a foreign-currency offset also records, per leg,
/// the realized exchange difference between the item's invoice rate and the offset day's TCMB forex selling rate, the same
/// fact a receipt or payment allocation records (kuruş rounding per item, invoice candidate list; a missing rate stays
/// pending until completed, FNS-D170). Without a composed rate source a foreign offset is refused, never stored unmeasured.
/// </summary>
public sealed partial class FinancePartyOffsetServiceV1(
    FinanceDbContext database,
    ICompanyContext company,
    ICurrentUser user,
    IFinancePermissionPort permissions,
    IFinanceRecordPeriodRule periods,
    IFinanceTryRateSourceV1? rates,
    IAuditEventCollector audit,
    FinancePartyOffsetEnvelopes envelopes,
    TimeProvider clock,
    IAuditTransactionWriterV1? auditOwner = null,
    IFinanceSupplierReturnPendingPortV1? supplierReturns = null,
    IFinanceCustomerCashUsePortV1? customerCashUses = null) : IFinancePartyOffsetServiceV1
{
    /// <summary>The composed Settings rate source (review A P1: the host must compose it, or every offset is refused).</summary>
    internal IFinanceTryRateSourceV1? RateSource => rates;

    public const string ProposeCommand = "finance.party-offsets.propose";
    public const string ApproveCommand = "finance.party-offsets.approve";
    public const string RejectCommand = "finance.party-offsets.reject";
    private const string EntityType = "Finance.PartyOffset";
    private const int IdentityMaximumLength = 128;
    private const int ReasonMaximumLength = 1000;
    private const int AmountMaximumLength = 64;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<FinancePartyOffsetCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinancePartyOffsetV1 request, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ProposePartyOffset, cancellationToken) is { } refusal)
            return Refused(context, refusal);
        if (!Key(metadata) || request is null || request.OffsetId == Guid.Empty || request.ReceivableOpenItemId == Guid.Empty
            || request.PayableOpenItemId == Guid.Empty || request.ReceivableOpenItemId == request.PayableOpenItemId
            || !Version(request.ReceivableExpectedVersion, out _) || !Version(request.PayableExpectedVersion, out _)
            || request.Amount is null || request.Amount.Length > AmountMaximumLength
            || !FinanceExactDecimalText.TryParsePositive(request.Amount, out _)
            || request.OccurredOn == default || !Text(request.Reason, ReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => ProposeCoreAsync(context, metadata, request, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    public Task<FinancePartyOffsetCommandResultV1> ApproveAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, offsetId, request, approve: true, cancellationToken);

    public Task<FinancePartyOffsetCommandResultV1> RejectAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, DecideFinancePartyOffsetV1 request, CancellationToken cancellationToken) =>
        DecideAsync(context, metadata, offsetId, request, approve: false, cancellationToken);

    public async Task<FinancePartyOffsetReadResultV1> GetAuthorizedAsync(FinanceContext context, Guid offsetId,
        CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new FinancePartyOffsetReadResultV1(refused, null, null);
        var row = await database.PartyOffsets.AsNoTracking().SingleOrDefaultAsync(x => x.Id == offsetId, cancellationToken);
        var reversals = row is null ? [] : await database.PartyOffsetReversals.AsNoTracking().Where(x => x.OffsetId == offsetId)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new FinancePartyOffsetReadResultV1(late, null, null);
        return row is null ? new FinancePartyOffsetReadResultV1(ReadOutcome.NotFound, null, null)
            : new FinancePartyOffsetReadResultV1(ReadOutcome.Found, View(row), null, reversals.Select(ReversalView).ToArray());
    }

    public async Task<FinancePartyOffsetReadResultV1> PendingAuthorizedAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, cancellationToken) is { } refused) return new FinancePartyOffsetReadResultV1(refused, null, null);
        var rows = await database.PartyOffsets.AsNoTracking().Where(x => x.Status == FinancePartyOffsetStatuses.Proposed)
            .OrderBy(x => x.ProposedAtUtc).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, cancellationToken) is { } late) return new FinancePartyOffsetReadResultV1(late, null, null);
        return new FinancePartyOffsetReadResultV1(ReadOutcome.Found, null, new FinancePartyOffsetPageV1(rows.Select(View).ToArray()));
    }

    private async Task<FinancePartyOffsetCommandResultV1> ProposeCoreAsync(FinanceContext context, CommandMetadata metadata,
        ProposeFinancePartyOffsetV1 request, CancellationToken cancellationToken)
    {
        var payload = PayloadHash(ProposeCommand, request);
        if (await PriorAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposePartyOffset, cancellationToken)
            is { } prior) return prior;
        if (await database.PartyOffsets.AsNoTracking().AnyAsync(x => x.Id == request.OffsetId, cancellationToken))
            return Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict);
        var ids = new[] { request.ReceivableOpenItemId, request.PayableOpenItemId };
        var items = await database.OpenItems.Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);
        var receivable = items.SingleOrDefault(x => x.Id == request.ReceivableOpenItemId);
        var payable = items.SingleOrDefault(x => x.Id == request.PayableOpenItemId);
        if (receivable is null || payable is null)
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.ItemNotFound);
        Version(request.ReceivableExpectedVersion, out var receivableVersion);
        Version(request.PayableExpectedVersion, out var payableVersion);
        if (receivable.Version != receivableVersion || payable.Version != payableVersion)
            return await TerminalAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposePartyOffset,
                Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict), cancellationToken);
        FinanceExactDecimalText.TryParsePositive(request.Amount, out var amount);
        if (await RuleAsync(receivable, payable, amount, request.OccurredOn, cancellationToken) is { } rule)
            return Refused(context, CommandOutcome.ValidationFailed, rule);
        if (await database.PartyOffsets.AsNoTracking().AnyAsync(x => x.Status == FinancePartyOffsetStatuses.Proposed
                && (x.ReceivableOpenItemId == receivable.Id || x.PayableOpenItemId == payable.Id), cancellationToken))
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.AlreadyPending);
        var now = clock.GetUtcNow();
        if (await PeriodAsync(context, request.OccurredOn, now, cancellationToken) is { } period) return period;
        var row = new FinancePartyOffsetRow
        {
            Id = request.OffsetId, CompanyId = context.CompanyId, PartyId = receivable.PartyId,
            CompanyAccountId = receivable.CompanyAccountId, CurrencyId = receivable.CurrencyId,
            ReceivableOpenItemId = receivable.Id, PayableOpenItemId = payable.Id, AmountText = amount.Text,
            OccurredOn = request.OccurredOn, Reason = request.Reason, Status = FinancePartyOffsetStatuses.Proposed,
            ProposedBy = context.ActorId, ProposedAtUtc = now, Version = 1,
        };
        database.PartyOffsets.Add(row);
        var result = Succeeded(context, row);
        AddCommand(context, metadata, ProposeCommand, payload, result);
        Audit(context, metadata, envelopes.Propose, row, "finance.party-offset.proposed.v1", "Propose", null, "{}", null,
            "Cari mahsup önerildi; açık kalemler onaya kadar değişmez");
        return await SaveAsync(context, metadata, ProposeCommand, payload, FinanceAction.ProposePartyOffset, result,
            cancellationToken);
    }

    private async Task<FinancePartyOffsetCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, DecideFinancePartyOffsetV1 request, bool approve, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, FinanceAction.ApprovePartyOffset, cancellationToken) is { } refusal)
            return Refused(context, refusal);
        if (!Key(metadata) || offsetId == Guid.Empty || request is null || !Version(request.ExpectedVersion, out _)
            || (request.Reason is not null && !Text(request.Reason, ReasonMaximumLength)) || (!approve && request.Reason is null))
            return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.RequestInvalid);
        return await FinanceTreasuryTransaction.ExecuteAsync(database,
            () => DecideCoreAsync(context, metadata, offsetId, request, approve, cancellationToken),
            () => Task.FromResult(Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable)),
            auditOwner, cancellationToken);
    }

    private async Task<FinancePartyOffsetCommandResultV1> DecideCoreAsync(FinanceContext context, CommandMetadata metadata,
        Guid offsetId, DecideFinancePartyOffsetV1 request, bool approve, CancellationToken cancellationToken)
    {
        var command = approve ? ApproveCommand : RejectCommand;
        var payload = PayloadHash(command, new { offsetId, request });
        if (await PriorAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset, cancellationToken)
            is { } prior) return prior;
        var row = await database.PartyOffsets.SingleOrDefaultAsync(x => x.Id == offsetId, cancellationToken);
        if (row is null) return Refused(context, CommandOutcome.ValidationFailed, FinancePartyOffsetCodesV1.NotFound);
        Version(request.ExpectedVersion, out var expected);
        if (row.Version != expected)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset,
                Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.VersionConflict), cancellationToken);
        if (row.Status != FinancePartyOffsetStatuses.Proposed)
            return await TerminalAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset,
                Refused(context, CommandOutcome.VersionConflict, FinancePartyOffsetCodesV1.NotPending), cancellationToken);
        // FNS-D157/D144: the preparer never approves. A proposer may still reject (withdraw) their own proposal.
        if (approve && string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.Denied, FinancePartyOffsetCodesV1.ApproverIsProposer);
        var now = clock.GetUtcNow();
        var before = JsonSerializer.Serialize(View(row), Json);
        var versionBefore = row.Version;
        List<Guid>? approvedFacts = null;
        string? advanceSide = null;
        (FinanceOpenItemRow Receivable, FinanceOpenItemRow Payable)? sides = null;
        if (approve)
        {
            // S10 offset fix: an approved offset frees the shipment cash use of the invoice it closes, so it is measured under
            // the customer-account lock the refund and the shipment payment gate take (one after the other, never both).
            if (!await FinanceCustomerRefundCashUseGuard.LockAsync(database, customerCashUses, context.CompanyId, row.CompanyAccountId,
                    null, cancellationToken))
                return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
            var ids = new[] { row.ReceivableOpenItemId, row.PayableOpenItemId };
            var items = await database.OpenItems.Where(x => ids.Contains(x.Id)).ToListAsync(cancellationToken);
            var receivable = items.Single(x => x.Id == row.ReceivableOpenItemId);
            var payable = items.Single(x => x.Id == row.PayableOpenItemId);
            if (!FinanceExactDecimalText.TryParsePositive(row.AmountText, out var amount))
                return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
            if (await RuleAsync(receivable, payable, amount, row.OccurredOn, cancellationToken) is { } rule)
                return Refused(context, CommandOutcome.ValidationFailed, rule);
            if (receivable.PartyId != row.PartyId || receivable.CompanyAccountId != row.CompanyAccountId
                || receivable.CurrencyId != row.CurrencyId)
                return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable);
            if (await PeriodAsync(context, row.OccurredOn, now, cancellationToken) is { } period) return period;
            // FX-F1b: each leg's realized exchange difference at the offset day's rate (none for a lira item), in this save.
            var realized = new List<Guid>();
            foreach (var (item, kind) in new[] { (receivable, FinanceRealizedExchangeDifferenceSources.OffsetReceivable),
                (payable, FinanceRealizedExchangeDifferenceSources.OffsetPayable) })
            {
                if (await FinanceRealizedExchangeDifferences.RecordAsync(rates, kind, context.CompanyId, row.Id, item,
                        row.PartyId, row.CompanyAccountId, row.AmountText, row.OccurredOn, row.OccurredOn, context.ActorId, now,
                        cancellationToken) is { } fact)
                {
                    database.RealizedExchangeDifferences.Add(fact);
                    realized.Add(fact.Id);
                }
            }
            Reduce(receivable, amount, context.ActorId, now);
            Reduce(payable, amount, context.ActorId, now);
            row.Status = FinancePartyOffsetStatuses.Approved;
            approvedFacts = realized;
            // FNS-D150 (schema locked with Accounting): an opening advance on one side is bound by this offset.
            advanceSide = FinanceAdvanceAllocationOutboxV1.OffsetSide(receivable, payable);
            sides = (receivable, payable);
        }
        else row.Status = FinancePartyOffsetStatuses.Rejected;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.DecisionReason = request.Reason;
        row.Version = checked(row.Version + 1);
        // AG-078: an approved offset publishes its event in this same save; a rejection moved nothing and publishes none.
        if (approvedFacts is not null)
        {
            FinancePartyMovementOutboxV1.OffsetApproved(database, context, row, approvedFacts, advanceSide);
            FinanceAdvanceAllocationOutboxV1.OffsetApplied(database, context, row, sides!.Value.Receivable, sides.Value.Payable,
                advanceSide, now);
        }
        var result = Succeeded(context, row);
        AddCommand(context, metadata, command, payload, result);
        var approval = JsonSerializer.Serialize(new
        {
            rule = "maker-checker",
            proposedBy = row.ProposedBy,
            decidedBy = context.ActorId,
            decision = approve ? "approved" : "rejected",
        }, Json);
        Audit(context, metadata, envelopes.Approve, row, approve ? "finance.party-offset.approved.v1" : "finance.party-offset.rejected.v1",
            approve ? "Approve" : "Reject", versionBefore, before, approval,
            approve ? "Cari mahsup onaylandı; iki açık kalem para hareketi olmadan kapandı" : "Cari mahsup reddedildi; açık kalemler değişmedi");
        return await SaveAsync(context, metadata, command, payload, FinanceAction.ApprovePartyOffset, result, cancellationToken);
    }

    /// <summary>The state rules a proposal and an approval share; null when the offset may be stored.</summary>
    private async Task<string?> RuleAsync(FinanceOpenItemRow receivable, FinanceOpenItemRow payable,
        FinanceExactDecimalText amount, DateOnly occurredOn, CancellationToken cancellationToken)
    {
        if (receivable.Direction != FinanceOpenItemDirectionCodes.Receivable
            || payable.Direction != FinanceOpenItemDirectionCodes.Payable) return FinancePartyOffsetCodesV1.SidesInvalid;
        if (receivable.Status != FinanceOpenItemStatuses.Open || payable.Status != FinanceOpenItemStatuses.Open)
            return FinancePartyOffsetCodesV1.ItemNotOpen;
        if (receivable.PartyId != payable.PartyId || receivable.CompanyAccountId != payable.CompanyAccountId)
            return FinancePartyOffsetCodesV1.AccountMismatch;
        if (receivable.CurrencyId != payable.CurrencyId) return FinancePartyOffsetCodesV1.CurrencyMismatch;
        // Without the Settings rate source neither the lira nor a foreign offset's difference can be named (fail-closed).
        if (rates is null || rates.TryCurrencyId == Guid.Empty) return FinancePartyOffsetCodesV1.RateSourceUnavailable;
        if (!FinanceExactDecimalText.TryParseNonNegative(receivable.OutstandingAmountText, out var receivableLeft)
            || !FinanceExactDecimalText.TryParseNonNegative(payable.OutstandingAmountText, out var payableLeft)
            || amount.CompareTo(receivableLeft) > 0 || amount.CompareTo(payableLeft) > 0)
            return FinancePartyOffsetCodesV1.AmountExceedsOutstanding;
        if (receivable.EconomicDate is not { } receivableDay || payable.EconomicDate is not { } payableDay
            || occurredOn < receivableDay || occurredOn < payableDay) return FinancePartyOffsetCodesV1.BeforeItem;
        // AG-080 / Q-06: an offset may not close the part of a purchase invoice whose goods were returned and await their
        // return invoice (the same cap as a payment's allocation), at the proposal and again at the approval.
        try
        {
            await FinanceSupplierReturnPaymentCap.RequireAsync(database, supplierReturns, payable.CompanyId, payable, amount.Text,
                cancellationToken, accountWide: true);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return exception.Code;
        }
        // A transferred item's amount belongs to an assignment position (KLN-D71); an offset across that is not proven.
        var ids = new[] { receivable.Id, payable.Id };
        return await database.PartyBalanceAssignments.AsNoTracking().AnyAsync(x => x.Kind == FinanceBalanceAssignmentKinds.OpenItem
                && ids.Contains(x.SourceId), cancellationToken)
            ? FinancePartyOffsetCodesV1.ItemTransferred : null;
    }

    private static void Reduce(FinanceOpenItemRow item, FinanceExactDecimalText amount, string actor, DateTimeOffset now)
    {
        FinanceExactDecimalText.TryParseNonNegative(item.OutstandingAmountText, out var outstanding);
        var left = outstanding.Subtract(amount);
        item.OutstandingAmountText = left.Text;
        item.Status = left.IsZero ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open;
        item.Version = checked(item.Version + 1);
        item.UpdatedBy = actor;
        item.UpdatedAtUtc = now;
    }

    private async Task<FinancePartyOffsetCommandResultV1?> PeriodAsync(FinanceContext context, DateOnly occurredOn,
        DateTimeOffset now, CancellationToken cancellationToken)
    {
        var period = await periods.CheckAsync(context, occurredOn, null, now, cancellationToken);
        if (period.Outcome == RecordPeriodOutcome.Open) return null;
        return Refused(context, period.Outcome == RecordPeriodOutcome.NotOpen ? CommandOutcome.ValidationFailed
            : CommandOutcome.Unavailable, period.Code ?? "finance_period_rule_unavailable");
    }

    private async Task<FinancePartyOffsetCommandResultV1?> PriorAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, FinanceAction action, CancellationToken cancellationToken)
    {
        var key = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await database.PartyOffsetCommands.AsNoTracking()
            .SingleOrDefaultAsync(x => x.CommandName == command && x.KeyHash == key, cancellationToken);
        if (prior is null) return null;
        if (await FenceAsync(context, action, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (prior.ActorId != context.ActorId || prior.PayloadHash != payload)
            return Refused(context, CommandOutcome.IdempotencyConflict);
        try
        {
            var stored = JsonSerializer.Deserialize<FinancePartyOffsetCommandResultV1>(prior.ResultJson, Json)
                ?? throw new JsonException();
            return stored with { Replayed = true };
        }
        catch (JsonException) { return Refused(context, CommandOutcome.Unavailable, FinancePartyOffsetCodesV1.Unavailable); }
    }

    private void AddCommand(FinanceContext context, CommandMetadata metadata, string command, string payload,
        FinancePartyOffsetCommandResultV1 result) =>
        database.PartyOffsetCommands.Add(new FinancePartyOffsetCommandRow
        {
            CompanyId = context.CompanyId, CommandName = command, KeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId, PayloadHash = payload, ResultJson = JsonSerializer.Serialize(result, Json),
        });

    private async Task<FinancePartyOffsetCommandResultV1> TerminalAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, FinanceAction action, FinancePartyOffsetCommandResultV1 refusal,
        CancellationToken cancellationToken)
    {
        // A state refusal is durable: the same key replays it rather than deciding again.
        database.ChangeTracker.Clear();
        AddCommand(context, metadata, command, payload, refusal);
        return await SaveAsync(context, metadata, command, payload, action, refusal, cancellationToken);
    }

    private async Task<FinancePartyOffsetCommandResultV1> SaveAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payload, FinanceAction action, FinancePartyOffsetCommandResultV1 result,
        CancellationToken cancellationToken)
    {
        // Measure the permission again immediately before the write; a revoked grant persists nothing.
        if (await FenceAsync(context, action, cancellationToken) is { } fenced)
        {
            database.ChangeTracker.Clear();
            return Refused(context, fenced);
        }
        try
        {
            await database.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(database)) throw;
            database.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, command, payload, action, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, "concurrent_change");
        }
        return result;
    }

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope,
        FinancePartyOffsetRow row, string eventType, string operation, long? versionBefore, string before,
        string? approvalContextJson, string reason) =>
        audit.Enqueue(new AuditEventDraft(context.CompanyId, eventType, EntityType, row.Id.ToString("D"), operation,
            versionBefore, row.Version, AuditActorTypes.User, context.ActorId, envelope.PermissionCode, envelope.RoleCodes,
            before, JsonSerializer.Serialize(View(row), Json), reason, approvalContextJson, AuditAiInvolvement.None,
            AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent, context.CorrelationId,
            context.CausationId, metadata.IdempotencyKey));

    /// <summary>Every command and read needs its own name plus the party ledger amount reads (the offset shows amounts).</summary>
    private async Task<CommandOutcome?> FenceAsync(FinanceContext context, FinanceAction action, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!Same(context)) return CommandOutcome.Denied;
        foreach (var required in new[] { action, FinanceAction.ReadPartyLedger, FinanceAction.ReadPartyLedgerAmount })
        {
            var decision = await permissions.CheckAsync(context, required, null, cancellationToken);
            if (!Same(context)) return CommandOutcome.Denied;
            if (decision != PermissionDecision.Allowed)
                return decision == PermissionDecision.Denied ? CommandOutcome.Denied : CommandOutcome.Unavailable;
        }
        return null;
    }

    private async Task<ReadOutcome?> ReadFenceAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        var propose = await FenceAsync(context, FinanceAction.ProposePartyOffset, cancellationToken);
        if (propose is null) return null;
        var approve = await FenceAsync(context, FinanceAction.ApprovePartyOffset, cancellationToken);
        if (approve is null) return null;
        return propose == CommandOutcome.Unavailable || approve == CommandOutcome.Unavailable
            ? ReadOutcome.Unavailable : ReadOutcome.Denied;
    }

    private bool Same(FinanceContext context) => context is not null && company.IsResolved
        && company.CompanyId == context.CompanyId && context.CompanyId != Guid.Empty && user.IsAuthenticated
        && user.UserId == context.ActorId && user.CanAccessCompany(context.CompanyId)
        && Text(context.ActorId, IdentityMaximumLength) && Text(context.CorrelationId, IdentityMaximumLength)
        && (context.CausationId is null || Text(context.CausationId, IdentityMaximumLength));

    private static bool Key(CommandMetadata? metadata) =>
        metadata is not null && Text(metadata.IdempotencyKey, IdentityMaximumLength);

    private static bool Text(string? value, int maximum) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maximum && value == value.Trim();

    /// <summary>Canonical positive int64 text.</summary>
    private static bool Version(string? text, out long version)
    {
        version = 0;
        return text is { Length: > 0 and <= 19 } && text[0] != '0' && text.All(char.IsAsciiDigit)
            && long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out version) && version >= 1;
    }

    internal static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    internal static FinancePartyOffsetViewV1 View(FinancePartyOffsetRow row) => new FinancePartyOffsetViewV1(row.Id, row.CompanyId, row.PartyId,
        row.CompanyAccountId, row.CurrencyId, row.ReceivableOpenItemId, row.PayableOpenItemId, row.AmountText, row.OccurredOn,
        row.Reason, (FinancePartyOffsetStatusV1)row.Status, row.ProposedBy, row.ProposedAtUtc, row.DecidedBy, row.DecidedAtUtc,
        row.DecisionReason, row.Version.ToString(CultureInfo.InvariantCulture));

    private static FinancePartyOffsetCommandResultV1 Succeeded(FinanceContext context, FinancePartyOffsetRow row) =>
        new FinancePartyOffsetCommandResultV1(CommandOutcome.Succeeded, View(row), null, false, context.CorrelationId);

    private static FinancePartyOffsetCommandResultV1 Refused(FinanceContext context, CommandOutcome outcome, string? code = null) =>
        new FinancePartyOffsetCommandResultV1(outcome, null, code, false, context?.CorrelationId);
}

public sealed record FinancePartyOffsetEnvelopes(FinanceAuditEnvelope Propose, FinanceAuditEnvelope Approve);
