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

/// <summary>FIN-T06/B1-B2 authorized, idempotent maker-checker reversal workflow.</summary>
public sealed partial class ReversalProposalService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceRecordPeriodRule periodRule,
    IFinanceReversalAllocationGate allocationGate,
    IAuditEventCollector auditEvents,
    FinanceReversalEnvelopes envelopes,
    TimeProvider timeProvider,
    IFinanceTreasuryBalanceGuard? balanceGuard = null,
    IAuditTransactionWriterV1? auditOwner = null) : IReversalProposalService
{
    public const string ProposeCommand = "finance.receipt-reversal.propose";
    public const string ApproveCommand = "finance.receipt-reversal.approve";
    public const string RejectCommand = "finance.receipt-reversal.reject";
    private const string EntityType = "Finance.ReversalProposal";
    private const int IdentityMaximumLength = 128;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<ReversalProposalCommandResult> ProposeAsync(
        FinanceContext context, CommandMetadata metadata, ProposeReversalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, FinanceAction.ProposeReversal, request.SourceId, cancellationToken)
            is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(ProposeCommand, request);
        if (await PriorAsync(context, metadata, FinanceAction.ProposeReversal, ProposeCommand, payloadHash,
                cancellationToken) is { } prior)
        {
            return prior;
        }

        var original = await dbContext.ReceiptDrafts.SingleOrDefaultAsync(row => row.Id == request.SourceId,
            cancellationToken);
        if (original is null)
        {
            return await TerminalAsync(context, metadata, FinanceAction.ProposeReversal, ProposeCommand, payloadHash,
                draftId: null, proposalId: null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("sourceId", "finance_source_not_found")),
                cancellationToken);
        }

        // B1 is the correction of one normal manual receipt. A generated reversal source already owns
        // the counter-event kind and must not become a fresh reversal root (R1 -> R2 -> ...).
        var sourceEventKinds = await dbContext.MoneyEvents.AsNoTracking()
            .Where(row => row.SourceId == original.Id)
            .Select(row => row.Kind)
            .ToArrayAsync(cancellationToken);
        if (sourceEventKinds.Length != 1 || sourceEventKinds[0] != MoneyEventKinds.ManualBankReceiptRecorded)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("sourceId", "finance_reversal_source_not_original_receipt"));
        }

        // E-35 / FNS-D207/D211: a cash receipt waiting for its approval is decided by approval or rejection, not by a
        // reversal proposal; a rejected one is already reversed by its rejection.
        if (original.ApprovalStatus == ReceiptApprovalStatuses.Pending)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("sourceId", ReceiptDraftService.CashApprovalPendingCode));
        }

        if (original.ApprovalStatus == ReceiptApprovalStatuses.Rejected)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("sourceId", "finance_source_already_reversed"));
        }

        // FNS-D216 / FNS-D217: a cash receipt's reversal moves the cash book, so it is not dated after today's business
        // day (not terminal: the key stays free).
        if (original.TreasuryKind == TreasuryKinds.Cash
            && FinanceCashMovementDate.Refusal(request.OccurredOn, timeProvider.GetUtcNow()) is { } cashDate)
        {
            return Refused(context, cashDate.Outcome, cashDate.Issue);
        }

        ReversalProposalRow proposal;
        try
        {
            proposal = ReversalProposalPolicy.Propose(original, request, Guid.NewGuid(), context.ActorId,
                timeProvider.GetUtcNow());
        }
        catch (ReversalPolicyException exception)
        {
            var result = PolicyRefusal(context, exception);
            return exception.Failure == ReversalPolicyFailure.VersionConflict
                ? await TerminalAsync(context, metadata, FinanceAction.ProposeReversal, ProposeCommand, payloadHash,
                    original.Id, null, result, cancellationToken)
                : result;
        }

        dbContext.ReversalProposals.Add(proposal);
        var succeeded = Succeeded(context, proposal);
        AddCommand(context, metadata, ProposeCommand, payloadHash, null, proposal.Id, succeeded, proposal.ProposedAtUtc);
        Audit(context, metadata, envelopes.Propose, proposal, "finance.receipt-reversal.proposed.v1", "Propose",
            null, proposal.Version, "{}", ProposalAudit(proposal), null,
            "Receipt reversal proposal; no money event yet");
        return await SaveAsync(context, metadata, FinanceAction.ProposeReversal, ProposeCommand, payloadHash, succeeded,
            cancellationToken);
    }

    public async Task<ReversalProposalCommandResult> ApproveAsync(
        FinanceContext context, CommandMetadata metadata, ApproveReversalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, FinanceAction.ApproveReversal, request.ProposalId, cancellationToken)
            is { } denied) return denied;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => ApproveTreasuryCoreAsync(context, metadata, request, cancellationToken),
            async () => await FenceAsync(context, FinanceAction.ApproveReversal, request.ProposalId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode)), auditOwner, cancellationToken);
    }

    private async Task<ReversalProposalCommandResult> ApproveTreasuryCoreAsync(
        FinanceContext context, CommandMetadata metadata, ApproveReversalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, FinanceAction.ApproveReversal, request.ProposalId, cancellationToken)
            is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(ApproveCommand, request);
        if (await PriorAsync(context, metadata, FinanceAction.ApproveReversal, ApproveCommand, payloadHash,
                cancellationToken) is { } prior)
        {
            return prior;
        }

        if (ownedDecision?.ReplayOnly == true)
            return Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));

        var proposal = await dbContext.ReversalProposals.SingleOrDefaultAsync(row => row.Id == request.ProposalId,
            cancellationToken);
        if (proposal is null)
        {
            return await TerminalAsync(context, metadata, FinanceAction.ApproveReversal, ApproveCommand, payloadHash,
                null, null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("proposalId", "finance_reversal_proposal_not_found")), cancellationToken);
        }

        var original = await dbContext.ReceiptDrafts.SingleOrDefaultAsync(row => row.Id == proposal.OriginalSourceId,
            cancellationToken) ?? throw new InvalidOperationException("Reversal proposal source is missing.");
        if (!string.Equals(proposal.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
                request.ExpectedVersion, StringComparison.Ordinal))
        {
            return await TerminalAsync(context, metadata, FinanceAction.ApproveReversal, ApproveCommand, payloadHash,
                null, proposal.Id, Refused(context, CommandOutcome.VersionConflict,
                    Issue("expectedVersion", "version_conflict")), cancellationToken);
        }
        if (string.Equals(proposal.ProposedBy, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.Denied, Issue("approval", "finance_approver_is_proposer"));
        }

        try { ReversalProposalPolicy.ValidateApproval(original, proposal, request, context.ActorId); }
        catch (ReversalPolicyException exception) { return PolicyRefusal(context, exception); }

        var allocation = await allocationGate.CheckAsync(context, original.Id, cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveReversal, proposal.Id, cancellationToken) is { } afterAllocation)
        {
            return afterAllocation;
        }
        if (allocation.Outcome != ReversalAllocationOutcome.NoAllocation)
        {
            return allocation.Outcome switch
            {
                ReversalAllocationOutcome.HasAllocation => Refused(context, CommandOutcome.ValidationFailed,
                    Issue("sourceId", allocation.Code ?? "finance_reversal_has_allocations")),
                ReversalAllocationOutcome.Denied => Refused(context, CommandOutcome.Denied),
                _ => Refused(context, CommandOutcome.Unavailable,
                    Issue("sourceId", allocation.Code ?? "finance_allocation_rule_unavailable")),
            };
        }

        var now = timeProvider.GetUtcNow();
        // FNS-D216 / FNS-D217: the reversal is booked now, on the proposal's date: never on a later cash book day.
        if (original.TreasuryKind == TreasuryKinds.Cash
            && FinanceCashMovementDate.Refusal(proposal.OccurredOn, now) is { } cashDate)
        {
            return Refused(context, cashDate.Outcome, cashDate.Issue);
        }

        var period = await periodRule.CheckAsync(context, proposal.OccurredOn, null, now, cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveReversal, proposal.Id, cancellationToken) is { } afterPeriod)
        {
            return afterPeriod;
        }
        if (period.Outcome != RecordPeriodOutcome.Open)
        {
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", period.Code ?? "finance_period_rule_unavailable"));
        }

        // Reversing an inflow is an outgoing treasury movement too. POS reverses its
        // bank net, not the customer's gross. FNS-D87 has no overdraft exception.
        var originalEvent = await dbContext.MoneyEvents.AsNoTracking().SingleOrDefaultAsync(
            row => row.SourceId == original.Id && row.Kind == MoneyEventKinds.ManualBankReceiptRecorded,
            cancellationToken);
        if (await FenceAsync(context, FinanceAction.ApproveReversal, proposal.Id, cancellationToken) is { } afterEvent)
            return afterEvent;
        if (originalEvent is null || originalEvent.CompanyId != context.CompanyId
            || originalEvent.TreasuryAccountId != original.TreasuryAccountId
            || originalEvent.CurrencyId != original.CurrencyId)
            return Refused(context, CommandOutcome.Unavailable,
                Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode));
        TreasuryBalanceAnswer? balance;
        try
        {
            balance = await (balanceGuard ?? new UnavailableTreasuryBalanceGuard()).CheckOutgoingAsync(context,
                // E-35 / FNS-D11: a cash receipt's reversal takes money out of the CASH book.
                original.TreasuryKind == TreasuryKinds.Cash ? ExpensePaymentSourceKind.Cash : ExpensePaymentSourceKind.Bank,
                original.TreasuryAccountId,
                new MoneyText(originalEvent.PosBankNetAmountText ?? originalEvent.AmountText, original.CurrencyId),
                cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException) { balance = null; }
        if (await FenceAsync(context, FinanceAction.ApproveReversal, proposal.Id, cancellationToken) is { } afterBalance)
            return afterBalance;
        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
            return Refused(context, CommandOutcome.Unavailable,
                Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode));
        if (balance.Outcome != TreasuryBalanceOutcome.Sufficient)
            return Refused(context, CommandOutcome.ValidationFailed,
                Issue("money.amount", TreasuryBalanceAnswer.InsufficientCode));

        var sourceAllocationState = await dbContext.SourceAllocationStates.SingleOrDefaultAsync(
            row => row.SourceId == original.Id, cancellationToken);
        FinanceSourceReversalBarrier allocationBarrier;
        try
        {
            allocationBarrier = FinanceAllocationPolicy.PrepareReversalBarrier(original, sourceAllocationState);
        }
        catch (FinanceAllocationPolicyException exception)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue(exception.Field, exception.Code));
        }

        var before = ProposalAudit(proposal);
        var versionBefore = proposal.Version;
        ApprovedReversalRows rows;
        try
        {
            rows = ReversalProposalPolicy.Approve(original, proposal, request, Guid.NewGuid(), Guid.NewGuid(),
                context.ActorId, context.CorrelationId, now);
        }
        catch (ReversalPolicyException exception)
        {
            return PolicyRefusal(context, exception);
        }

        if (sourceAllocationState is null)
        {
            dbContext.SourceAllocationStates.Add(new FinanceSourceAllocationStateRow
            {
                CompanyId = context.CompanyId,
                SourceId = original.Id,
                CurrencyId = original.CurrencyId,
                OriginalAmountText = allocationBarrier.OriginalAmount,
                UnallocatedAmountText = allocationBarrier.UnallocatedAmount,
                Version = allocationBarrier.Version,
                UpdatedBy = context.ActorId,
                UpdatedAtUtc = now,
            });
        }
        else
        {
            sourceAllocationState.UnallocatedAmountText = allocationBarrier.UnallocatedAmount;
            sourceAllocationState.Version = allocationBarrier.Version;
            sourceAllocationState.UpdatedBy = context.ActorId;
            sourceAllocationState.UpdatedAtUtc = now;
        }

        await FinancePartyBalanceAssignment.ClearAsync(dbContext, FinanceBalanceAssignmentKinds.Receipt, original.Id, cancellationToken);
        dbContext.ReceiptDrafts.Add(rows.Source);
        dbContext.MoneyEvents.Add(rows.Event);
        var revisers = await FinancePartyMovementOutboxV1.RevisersAsync(dbContext, ReceiptDraftService.SaveDraftCommand, original.Id,
            payment: false, original.CreatedBy, original.RecordedBy, cancellationToken);
        FinancePartyMovementOutboxV1.ReceiptReversed(dbContext, context, rows.Source, rows.Event, original, proposal.ProposedBy,
            revisers);
        var succeeded = Succeeded(context, proposal);
        AddCommand(context, metadata, ApproveCommand, payloadHash, null, proposal.Id, succeeded, now);
        var approval = JsonSerializer.Serialize(new
        {
            rule = "maker-checker",
            proposedBy = proposal.ProposedBy,
            approvedBy = context.ActorId,
            originalSourceId = original.Id,
            reversalSourceId = rows.Source.Id,
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Audit(context, metadata, envelopes.Approve, proposal, "finance.receipt-reversal.approved.v1", "Approve",
            versionBefore, proposal.Version, before, ProposalAudit(proposal), approval,
            "Approved reversal creates one immutable counter-event");
        return await SaveAsync(context, metadata, FinanceAction.ApproveReversal, ApproveCommand, payloadHash, succeeded,
            cancellationToken);
    }

    public async Task<ReversalProposalCommandResult> RejectAsync(
        FinanceContext context, CommandMetadata metadata, RejectReversalRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, FinanceAction.ApproveReversal, request.ProposalId, cancellationToken)
            is { } refused)
        {
            return refused;
        }

        var payloadHash = PayloadHash(RejectCommand, request);
        if (await PriorAsync(context, metadata, FinanceAction.ApproveReversal, RejectCommand, payloadHash,
                cancellationToken) is { } prior)
        {
            return prior;
        }
        if (ownedDecision?.ReplayOnly == true)
            return Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));

        var proposal = await dbContext.ReversalProposals.SingleOrDefaultAsync(row => row.Id == request.ProposalId,
            cancellationToken);
        if (proposal is null)
        {
            return await TerminalAsync(context, metadata, FinanceAction.ApproveReversal, RejectCommand, payloadHash,
                null, null, Refused(context, CommandOutcome.ValidationFailed,
                    Issue("proposalId", "finance_reversal_proposal_not_found")), cancellationToken);
        }
        var original = await dbContext.ReceiptDrafts.SingleOrDefaultAsync(row => row.Id == proposal.OriginalSourceId,
            cancellationToken) ?? throw new InvalidOperationException("Reversal proposal source is missing.");
        var before = ProposalAudit(proposal);
        var versionBefore = proposal.Version;
        try
        {
            ReversalProposalPolicy.Reject(original, proposal, request, context.ActorId, timeProvider.GetUtcNow());
        }
        catch (ReversalPolicyException exception)
        {
            return PolicyRefusal(context, exception);
        }

        var succeeded = Succeeded(context, proposal);
        AddCommand(context, metadata, RejectCommand, payloadHash, null, proposal.Id, succeeded,
            proposal.DecidedAtUtc!.Value);
        var approval = JsonSerializer.Serialize(new
        {
            rule = "maker-checker",
            proposedBy = proposal.ProposedBy,
            rejectedBy = context.ActorId,
        }, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Audit(context, metadata, envelopes.Approve, proposal, "finance.receipt-reversal.rejected.v1", "Reject",
            versionBefore, proposal.Version, before, ProposalAudit(proposal), approval,
            "Reversal proposal rejected; no money event created");
        return await SaveAsync(context, metadata, FinanceAction.ApproveReversal, RejectCommand, payloadHash, succeeded,
            cancellationToken);
    }

    public async Task<ReadResult<ReversalProposalView>> DetailAuthorizedAsync(
        FinanceContext context, Guid proposalId, CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, proposalId, cancellationToken) is { } refused)
        {
            return new ReadResult<ReversalProposalView>(refused, null);
        }
        var row = await dbContext.ReversalProposals.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == proposalId, cancellationToken);
        if (await ReadFenceAsync(context, proposalId, cancellationToken) is { } again)
        {
            return new ReadResult<ReversalProposalView>(again, null);
        }
        return row is null
            ? new ReadResult<ReversalProposalView>(ReadOutcome.NotFound, null)
            : new ReadResult<ReversalProposalView>(ReadOutcome.Found, View(row));
    }

    public async Task<ReadResult<ReversalProposalPage>> PendingAuthorizedAsync(
        FinanceContext context, CancellationToken cancellationToken)
    {
        if (await ReadFenceAsync(context, null, cancellationToken) is { } refused)
        {
            return new ReadResult<ReversalProposalPage>(refused, null);
        }
        var rows = await dbContext.ReversalProposals.AsNoTracking()
            .Where(row => row.Status == ReversalProposalStatuses.Pending)
            .OrderBy(row => row.ProposedAtUtc).ThenBy(row => row.Id)
            .ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, null, cancellationToken) is { } again)
        {
            return new ReadResult<ReversalProposalPage>(again, null);
        }
        return new ReadResult<ReversalProposalPage>(ReadOutcome.Found,
            new ReversalProposalPage(rows.Select(View).ToArray()));
    }

    internal static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    private async Task<ReversalProposalCommandResult?> StartAsync(
        FinanceContext context, CommandMetadata metadata, FinanceAction action, Guid targetId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (await FenceAsync(context, action, targetId, cancellationToken) is { } denied)
        {
            return denied;
        }
        if (targetId == Guid.Empty || !Canonical(metadata.IdempotencyKey)
            || metadata.IdempotencyKey.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("request", "identity_required"));
        }
        return context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength
            ? Refused(context, CommandOutcome.ValidationFailed, Issue("context", "finance_value_does_not_fit"))
            : null;
    }

    private async Task<ReversalProposalCommandResult?> PriorAsync(
        FinanceContext context, CommandMetadata metadata, FinanceAction action, string command, string payloadHash,
        CancellationToken cancellationToken)
    {
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.Commands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash,
                cancellationToken);
        if (prior is null)
        {
            return null;
        }
        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.IdempotencyConflict);
        }
        if (await FenceAsync(context, action, prior.ReversalProposalId ?? prior.DraftId, cancellationToken) is { } fenced)
        {
            return fenced;
        }
        var stored = JsonSerializer.Deserialize<ReversalProposalCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Stored reversal command result cannot be read.");
        return stored with { IsReplay = true };
    }

    private async Task<ReversalProposalCommandResult?> FenceAsync(
        FinanceContext context, FinanceAction action, Guid? targetId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }
        var decision = await permissions.CheckAsync(context, action, targetId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable,
                    Issue("permission", "finance_permission_mapping_unavailable"));
        }
        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    private async Task<ReadOutcome?> ReadFenceAsync(
        FinanceContext context, Guid? targetId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return ReadOutcome.Denied;
        }
        var propose = await permissions.CheckAsync(context, FinanceAction.ProposeReversal, targetId, cancellationToken);
        var approve = await permissions.CheckAsync(context, FinanceAction.ApproveReversal, targetId, cancellationToken);
        if (!SameContext(context))
        {
            return ReadOutcome.Denied;
        }
        if (propose == PermissionDecision.Allowed || approve == PermissionDecision.Allowed)
        {
            return null;
        }
        return propose == PermissionDecision.Unavailable || approve == PermissionDecision.Unavailable
            ? ReadOutcome.Unavailable
            : ReadOutcome.Denied;
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private void AddCommand(
        FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? draftId, Guid? proposalId, ReversalProposalCommandResult result, DateTimeOffset now) =>
        dbContext.Commands.Add(new FinanceCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            DraftId = draftId,
            ReversalProposalId = proposalId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private async Task<ReversalProposalCommandResult> SaveAsync(
        FinanceContext context, CommandMetadata metadata, FinanceAction action, string command, string payloadHash,
        ReversalProposalCommandResult result, CancellationToken cancellationToken)
    {
        if (ownedDecision is not null)
        {
            await SaveOwnedDecisionAsync(context, command, cancellationToken);
            return result;
        }
        // The command may have awaited proposal/source/owner reads since StartAsync. Measure the action
        // again immediately before the write; a revoked permission must not persist the business row,
        // idempotency answer or audit sidecar prepared by the stale authorization decision.
        if (await FenceAsync(context, action, result.Resource?.Id, cancellationToken) is { } fenced)
        {
            dbContext.ChangeTracker.Clear();
            return fenced;
        }

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            if (FinanceTreasuryTransaction.RequiresFullRollback(dbContext)) throw;
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, metadata, action, command, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
        return result;
    }

    private Task<ReversalProposalCommandResult> TerminalAsync(
        FinanceContext context, CommandMetadata metadata, FinanceAction action, string command, string payloadHash,
        Guid? draftId, Guid? proposalId, ReversalProposalCommandResult refusal,
        CancellationToken cancellationToken)
    {
        AddCommand(context, metadata, command, payloadHash, draftId, proposalId, refusal, timeProvider.GetUtcNow());
        return SaveAsync(context, metadata, action, command, payloadHash, refusal, cancellationToken);
    }

    private void Audit(
        FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, ReversalProposalRow proposal,
        string eventType, string operation, long? versionBefore, long? versionAfter, string before, string after,
        string? approvalContextJson, string reason) =>
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId, eventType, EntityType, proposal.Id.ToString("D"), operation,
            versionBefore, versionAfter, AuditActorTypes.User, context.ActorId,
            envelope.PermissionCode, envelope.RoleCodes, before, after, reason, approvalContextJson,
            AuditAiInvolvement.None, AiContextJson: null, envelope.SourceChannel, envelope.ClientIpAddress,
            envelope.UserAgent, context.CorrelationId, context.CausationId, metadata.IdempotencyKey));

    private static ReversalProposalView View(ReversalProposalRow row) => new ReversalProposalView(
        row.Id, row.OriginalSourceId, row.OccurredOn, row.Reason,
        (ReversalProposalStatus)row.Status, row.ProposedBy, row.ProposedAtUtc,
        row.DecidedBy, row.DecidedAtUtc, row.DecisionReason, row.ReversalSourceId,
        row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture));

    private static string ProposalAudit(ReversalProposalRow row) => JsonSerializer.Serialize(new
    {
        row.Id,
        row.OriginalSourceId,
        row.OccurredOn,
        row.Status,
        row.ProposedBy,
        row.DecidedBy,
        row.ReversalSourceId,
        version = row.Version.ToString(System.Globalization.CultureInfo.InvariantCulture),
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static ReversalProposalCommandResult Succeeded(FinanceContext context, ReversalProposalRow row) =>
        new ReversalProposalCommandResult(CommandOutcome.Succeeded, View(row), false, context.CorrelationId, []);

    private static ReversalProposalCommandResult PolicyRefusal(
        FinanceContext context, ReversalPolicyException exception) => exception.Failure switch
        {
            ReversalPolicyFailure.VersionConflict => Refused(context, CommandOutcome.VersionConflict,
                Issue("expectedVersion", "version_conflict")),
            ReversalPolicyFailure.ApproverIsProposer => Refused(context, CommandOutcome.Denied,
                Issue("approval", "finance_approver_is_proposer")),
            ReversalPolicyFailure.SourceNotRecorded => Refused(context, CommandOutcome.ValidationFailed,
                Issue("sourceId", "finance_source_not_recorded")),
            ReversalPolicyFailure.ProposalNotPending => Refused(context, CommandOutcome.ValidationFailed,
                Issue("proposalId", "finance_reversal_proposal_not_pending")),
            ReversalPolicyFailure.OccursBeforeSource => Refused(context, CommandOutcome.ValidationFailed,
                Issue("occurredOn", "finance_reversal_before_receipt")),
            _ => Refused(context, CommandOutcome.ValidationFailed, Issue("request", "invalid_request")),
        };

    private static bool Canonical(string? value) =>
        !string.IsNullOrWhiteSpace(value) && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static ReversalProposalCommandResult Refused(
        FinanceContext context, CommandOutcome outcome, params ValidationIssue[] issues) =>
        new ReversalProposalCommandResult(outcome, null, false, context.CorrelationId, issues);
}

public sealed record FinanceReversalEnvelopes(FinanceAuditEnvelope Propose, FinanceAuditEnvelope Approve);
