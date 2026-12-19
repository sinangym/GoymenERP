using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FNS-D208, FNS-D210, FNS-D213, FNS-D215 (Sinan, 14 December 2026), FNS-D220…D223, FNS-D226 (15 December 2026): the decision after a
/// virman — same currency or currency exchange — is recorded.
/// The virman is already in the treasury ledger (both balances changed at record, FNS-D11 checked then); another person
/// (never the recorder, FNS-D204) approves it or rejects it under <c>finance.cash-transfers.approve</c>.
/// <para>
/// An approval moves no money and publishes nothing: the virman's recorded event went to Accounting when it was recorded
/// (FNS-D220). A rejection is ONE person's decision that writes, in the same SERIALIZABLE save, its own reversal ("ret
/// ters kaydı", <see cref="CashTransferDecisionRow"/>): dated the rejection day — the company business day (Europe/Istanbul)
/// of the server clock at the decision (<see cref="FinanceBusinessDay"/>), never a client date — it brings the source leg back
/// to the source account and takes the target leg out of the target account, with the recorded amounts (an exchange's
/// amounts, rate and TL references turned around exactly: no new rate, no exchange difference, FNS-D221) and publishes its
/// counter event (FNS-D220: <c>finance.cash-transfer.rejection-reversed.v1</c>, or for an exchange
/// <c>finance.cash-exchange.rejection-reversed.v1</c>). A rejected exchange's book value is settled in the same save: an
/// approved one gets its counter record (FNS-D223; it is never changed or deleted) and a pending proposal is closed with
/// "işlem reddedildi" (FNS-D226). An approved journal or book value never blocks the rejection. Past days do not change. FNS-D11 is checked on
/// the target account's balance of the rejection day and its latest balance (<see cref="IFinanceTreasuryBalanceGuard.CheckOutgoingOnAsync"/>):
/// when the money already left the target account the rejection is refused and the virman keeps waiting.
/// </para>
/// <para>
/// Both commands carry an expected version, an idempotency key (ADR-011, the transfer's own command receipts), the
/// correlation and an audit event that names the recorder and the decider separately. The authority is fenced after every
/// owner read, right before the save and, for the rejection, again before its transaction commits (canCommit), so a
/// permission lost during the save rolls the whole decision back.
/// </para>
/// </summary>
public sealed class CashTransferApprovalService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    IFinanceTreasuryBalanceGuard balanceGuard,
    IFinanceRecordPeriodRule periodRule,
    IAuditEventCollector auditEvents,
    FinanceAuditEnvelope envelope,
    TimeProvider timeProvider,
    IAuditTransactionWriterV1? auditOwner = null) : ICashTransferApprovalService
{
    public const string ApproveCommand = "finance.cash-transfer.approve";
    public const string RejectCommand = "finance.cash-transfer.reject";
    public const string NotFoundCode = "cash_transfer_not_found";
    public const string NotPendingCode = "cash_transfer_not_pending";
    public const string DeciderIsRecorderCode = "finance_approver_is_recorder";
    public const string RejectionBeforeTransferCode = "cash_transfer_rejection_before_transfer";
    public const string ReasonInvalidCode = "finance_reason_invalid";
    /// <summary>FNS-D50: the reversal would pay out of a cash account whose passivation waits for its decision.</summary>
    public const string TargetPassivationPendingCode = "cash_transfer_target_passivation_pending";
    public const int ReasonMaximumLength = 1000;

    private const FinanceAction Action = FinanceAction.ApproveRecordedCashTransfer;
    private const string EntityType = "Finance.CashTransfer";
    private const int IdentityMaximumLength = 128;
    private const int ApprovedTreasuryAccountStatus = 2;
    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public Task<CashTransferCommandResult> ApproveAsync(
        FinanceContext context,
        CommandMetadata metadata,
        ApproveCashTransferRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        return DecideAsync(context, metadata, ApproveCommand, request.TransferId, request.ExpectedVersion,
            CashTransferService.Hash(request), rejectionReason: null, cancellationToken);
    }

    public async Task<CashTransferCommandResult> RejectAsync(
        FinanceContext context,
        CommandMetadata metadata,
        RejectCashTransferRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, cancellationToken) is { } denied) return Refused(context, denied);
        // The balance guard reads under SERIALIZABLE: the rejection takes money out of the target account. The authority is
        // fenced once more before the commit, so a permission lost during the save rolls back the reversal and the stored
        // Succeeded answer together (FinanceCashAccountService's and the cash receipt rejection's pattern).
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => DecideAsync(context, metadata, RejectCommand, request.TransferId, request.ExpectedVersion,
                CashTransferService.Hash(request), request.Reason ?? string.Empty, cancellationToken),
            async () => Refused(context, await FenceAsync(context, cancellationToken)
                ?? new Refusal(CommandOutcome.Unavailable, [Issue("treasuryAccountId", TreasuryBalanceAnswer.UnavailableCode)])),
            auditOwner, cancellationToken,
            result => result.Outcome == CommandOutcome.Succeeded,
            canCommit: async result => result.Outcome != CommandOutcome.Succeeded
                || await FenceAsync(context, cancellationToken) is null);
    }

    private async Task<CashTransferCommandResult> DecideAsync(
        FinanceContext context,
        CommandMetadata metadata,
        string commandName,
        Guid transferId,
        string? expectedVersion,
        string payloadHash,
        string? rejectionReason,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!SameContext(context)) return Refused(context, CommandOutcome.Denied);
        if (await FenceAsync(context, cancellationToken) is { } denied) return Refused(context, denied);
        var key = metadata.IdempotencyKey;
        if (string.IsNullOrWhiteSpace(key) || key != key.Trim() || key.Length > IdentityMaximumLength)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        if (context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("context", "finance_value_does_not_fit"));
        if (transferId == Guid.Empty)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("transferId", "identity_required"));
        if (rejectionReason is not null && (string.IsNullOrWhiteSpace(rejectionReason)
            || rejectionReason.Trim().Length > ReasonMaximumLength))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", ReasonInvalidCode));

        var keyHash = FinanceCommandKeys.Hash(key);
        if (await PriorAsync(context, commandName, keyHash, payloadHash, cancellationToken) is { } prior) return prior;

        var row = await dbContext.CashTransfers.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == transferId, cancellationToken);
        var existing = row is { RequiresApproval: true }
            ? await dbContext.CashTransferDecisions.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.TransferId == row.Id, cancellationToken)
            : null;
        if (await FenceAsync(context, cancellationToken) is { } afterRow) return Refused(context, afterRow);
        if (row is null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("transferId", NotFoundCode));
        var current = CashTransferService.View(row, existing);
        if (!string.Equals(current.Version, expectedVersion, StringComparison.Ordinal))
            return await TerminalAsync(context, commandName, keyHash, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken);
        if (!row.RequiresApproval || existing is not null || current.Approval?.Status != CashTransferApprovalStatusV1.Pending)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("transferId", NotPendingCode));
        // FNS-D204 / FNS-D208 / FNS-D213: the decider is never the recorder (ordinal, as the database's BIN2 check).
        if (string.Equals(row.RecordedBy, context.ActorId, StringComparison.Ordinal))
            return Refused(context, CommandOutcome.Denied, Issue("approval", DeciderIsRecorderCode));

        var now = timeProvider.GetUtcNow();
        var decision = new CashTransferDecisionRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            TransferId = row.Id,
            Decision = rejectionReason is null ? CashTransferDecisions.Approved : CashTransferDecisions.Rejected,
            RecordedBy = row.RecordedBy,
            DecidedBy = context.ActorId,
            DecidedAtUtc = now,
            CorrelationId = context.CorrelationId,
        };
        if (rejectionReason is not null)
        {
            if (await RejectionRefusalAsync(context, row, now, cancellationToken) is { } refused) return refused;
            // RejectionRefusalAsync proved the zone resolves for the same instant.
            FinanceBusinessDay.TryDateOf(now, out var rejectionDay);
            decision.ReversalOccurredOn = rejectionDay;
            decision.Reason = rejectionReason.Trim();
        }

        var decided = CashTransferService.View(row, decision);
        dbContext.CashTransferDecisions.Add(decision);
        var result = new CashTransferCommandResult(CommandOutcome.Succeeded, decided, IsReplay: false,
            context.CorrelationId, []);
        AddCommand(context, commandName, keyHash, payloadHash, row.Id, result, now);
        (string Outcome, Guid ProposalId)? bookValueOutcome = null;
        // FNS-D220/D221/D223/D226: the recorded event was published when the virman was recorded; an approval publishes
        // nothing new. A rejection publishes its counter event in this same save, dated the decision (the reversal's day is
        // in the source). For a rejected exchange the same save also settles its book value: an approved one gets its
        // counter record (the original stays) and the counter event names it; a pending proposal is closed with
        // "işlem reddedildi" and can no longer be approved.
        if (rejectionReason is not null)
        {
            if (decided.Preparation.Kind == CashTransferKind.SameCurrency)
                FinanceFinancialMovementOutboxV1.TransferRejectionReversed(dbContext, context, decided);
            else
            {
                var (approvedBookValue, pendingProposal) = await BookValueAsync(row.Id, cancellationToken);
                if (await FenceAsync(context, cancellationToken) is { } afterBookValue)
                {
                    dbContext.ChangeTracker.Clear();
                    return Refused(context, afterBookValue);
                }
                if (approvedBookValue is not null)
                {
                    AddBookValueOutcome(context, decision, approvedBookValue.Id, true, now);
                    bookValueOutcome = ("Countered", approvedBookValue.Id);
                }
                if (pendingProposal is not null)
                {
                    dbContext.CashExchangeBookValueDecisions.Add(new CashExchangeBookValueDecisionRow
                    {
                        CompanyId = context.CompanyId, ProposalId = pendingProposal.Id, TransferId = row.Id, Approved = false,
                        PreparedBy = pendingProposal.PreparedBy, DecidedBy = context.ActorId, DecidedAtUtc = now,
                        Reason = FinanceDbContext.TransferRejectedClosureReason,
                    });
                    AddBookValueOutcome(context, decision, pendingProposal.Id, false, now);
                    bookValueOutcome = ("Closed", pendingProposal.Id);
                }
                FinanceFinancialMovementOutboxV1.ExchangeRejectionReversed(dbContext, context, decided, approvedBookValue);
            }
        }
        Audit(context, metadata, current, decided, decision, bookValueOutcome);

        // The last fence that can still prevent the write.
        if (await FenceAsync(context, cancellationToken) is { } beforeSave)
        {
            dbContext.ChangeTracker.Clear();
            return Refused(context, beforeSave);
        }

        return await SaveAsync(context, commandName, keyHash, payloadHash, cancellationToken) ?? result;
    }

    /// <summary>
    /// FNS-D223/D226: the exchange's approved book value (at most one per transfer) and its pending proposal (at most one,
    /// and never beside an approved one: the proposal command refuses both cases).
    /// </summary>
    private async Task<(CashExchangeBookValueViewV1? Approved, CashExchangeBookValueProposalRow? Pending)> BookValueAsync(
        Guid transferId, CancellationToken cancellationToken)
    {
        var proposals = await dbContext.CashExchangeBookValueProposals.AsNoTracking()
            .Where(candidate => candidate.TransferId == transferId).ToListAsync(cancellationToken);
        var decisions = await dbContext.CashExchangeBookValueDecisions.AsNoTracking()
            .Where(candidate => candidate.TransferId == transferId).ToListAsync(cancellationToken);
        var approved = decisions.SingleOrDefault(candidate => candidate.Approved);
        var pending = proposals.Where(proposal => decisions.All(decision => decision.ProposalId != proposal.Id)).ToList();
        if (pending.Count > 1 || approved is not null && pending.Count > 0)
            throw new InvalidOperationException("Döviz bozdurmanın defter değeri durumu okunamadı.");
        return (approved is null ? null
                : CashExchangeBookValueServiceV1.View(proposals.Single(proposal => proposal.Id == approved.ProposalId), approved),
            pending.SingleOrDefault());
    }

    private void AddBookValueOutcome(FinanceContext context, CashTransferDecisionRow decision, Guid proposalId, bool approved,
        DateTimeOffset now) =>
        dbContext.CashExchangeBookValueReversals.Add(new CashExchangeBookValueReversalRow
        {
            CompanyId = context.CompanyId, ProposalId = proposalId, TransferId = decision.TransferId,
            TransferDecisionId = decision.Id, BookValueApproved = approved, ReversalOccurredOn = decision.ReversalOccurredOn!.Value,
            ReversedBy = context.ActorId, ReversedAtUtc = now, CorrelationId = context.CorrelationId,
        });

    /// <summary>
    /// FNS-D213/D215 + FNS-D11/D34/D50: why the rejection cannot write its reversal now (null when it can). The day is the
    /// server's business day; it may not precede the virman (a reversal before its own transfer is not a correction); its
    /// period must be open; both accounts must still take a movement (the source receives, the target pays: an approved bank
    /// account eligible for money movement, or an approved cash account whose passivation does not wait when it pays); and the
    /// target account must cover the outflow on that day and at its latest balance.
    /// </summary>
    private async Task<CashTransferCommandResult?> RejectionRefusalAsync(
        FinanceContext context,
        CashTransferRow row,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        // FNS-D215: no zone, no guess (FNS-D75): unavailable, nothing written.
        if (!FinanceBusinessDay.TryDateOf(now, out var today))
            return Refused(context, CommandOutcome.Unavailable, Issue("occurredOn", FinanceBusinessDay.BusinessDayUnavailable));
        if (today < row.OccurredOn)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("occurredOn", RejectionBeforeTransferCode));

        var period = await periodRule.CheckAsync(context, today, null, now, cancellationToken);
        if (await FenceAsync(context, cancellationToken) is { } afterPeriod) return Refused(context, afterPeriod);
        if (period.Outcome != RecordPeriodOutcome.Open)
            return Refused(context, period.Outcome == RecordPeriodOutcome.Unavailable
                    ? CommandOutcome.Unavailable : CommandOutcome.ValidationFailed,
                Issue("occurredOn", period.Code ?? (period.Outcome == RecordPeriodOutcome.Unavailable
                    ? RecordPeriodAnswer.RuleUnavailableCode : RecordPeriodAnswer.PeriodNotOpenCode)));

        var sourceRefusal = await AccountRefusalAsync(row.SourceKind, row.SourceAccountId, row.SourceCurrencyId, pays: false,
            cancellationToken);
        if (await FenceAsync(context, cancellationToken) is { } afterSource) return Refused(context, afterSource);
        if (sourceRefusal is not null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("sourceAccountId", sourceRefusal));
        var targetRefusal = await AccountRefusalAsync(row.TargetKind, row.TargetAccountId, row.TargetCurrencyId, pays: true,
            cancellationToken);
        if (await FenceAsync(context, cancellationToken) is { } afterTarget) return Refused(context, afterTarget);
        if (targetRefusal is not null)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("targetAccountId", targetRefusal));

        TreasuryBalanceAnswer? balance;
        try
        {
            // FNS-D215 + FNS-D11: the target account's balance of the rejection day (and its latest) covers the reversal.
            balance = await balanceGuard.CheckOutgoingOnAsync(context,
                row.TargetKind == CashTransferAccountKinds.Bank ? ExpensePaymentSourceKind.Bank : ExpensePaymentSourceKind.Cash,
                row.TargetAccountId, new MoneyText(row.TargetAmountText, row.TargetCurrencyId), today, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            balance = null;
        }

        if (await FenceAsync(context, cancellationToken) is { } afterBalance) return Refused(context, afterBalance);
        if (balance is null || balance.Outcome == TreasuryBalanceOutcome.Unavailable)
            return Refused(context, CommandOutcome.Unavailable,
                Issue("targetAccountId", TreasuryBalanceAnswer.UnavailableCode));
        return balance.Outcome == TreasuryBalanceOutcome.Sufficient
            ? null
            : Refused(context, CommandOutcome.ValidationFailed,
                Issue("targetMoney.amount", TreasuryBalanceAnswer.InsufficientCode));
    }

    /// <summary>The account may still take the reversal's movement (null), or the code why not. Finance's own tables only.</summary>
    private async Task<string?> AccountRefusalAsync(int kind, Guid accountId, Guid currencyId, bool pays,
        CancellationToken cancellationToken)
    {
        if (kind == CashTransferAccountKinds.Bank)
        {
            var bank = await dbContext.BankAccounts.AsNoTracking()
                .SingleOrDefaultAsync(candidate => candidate.Id == accountId, cancellationToken);
            return bank is not null && bank.Status == ApprovedTreasuryAccountStatus && bank.MoneyMovementEligible == true
                && !string.IsNullOrWhiteSpace(bank.Iban) && bank.CurrencyId == currencyId
                    ? null
                    : pays ? "cash_transfer_target_ineligible" : "cash_transfer_source_ineligible";
        }

        var cash = await dbContext.CashAccounts.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == accountId, cancellationToken);
        if (cash is null || cash.Status != ApprovedTreasuryAccountStatus || cash.CurrencyId != currencyId)
            return pays ? "cash_transfer_target_ineligible" : "cash_transfer_source_ineligible";
        // FNS-D50: paying out of a cash account whose passivation waits for its decision is refused; receiving is not a payment.
        return pays && ManualBankPaymentService.CashAccountRefusal(cash) is not null
            ? TargetPassivationPendingCode
            : null;
    }

    private async Task<CashTransferCommandResult?> PriorAsync(
        FinanceContext context,
        string commandName,
        string keyHash,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        var prior = await dbContext.CashTransferCommands.AsNoTracking().SingleOrDefaultAsync(row =>
            row.CommandName == commandName && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (await FenceAsync(context, cancellationToken) is { } fenced) return Refused(context, fenced);
        if (prior is null) return null;
        if (prior.PayloadHash != payloadHash || prior.ActorId != context.ActorId)
            return Refused(context, CommandOutcome.IdempotencyConflict);
        var stored = JsonSerializer.Deserialize<CashTransferCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayitli virman karar sonucu okunamadi.");
        return stored with { IsReplay = true };
    }

    /// <summary>
    /// A stale version is the key's terminal answer: it is stored (fenced right before) so the same key replays the same
    /// refusal; a concurrent winner's stored answer is returned instead.
    /// </summary>
    private async Task<CashTransferCommandResult> TerminalAsync(
        FinanceContext context,
        string commandName,
        string keyHash,
        string payloadHash,
        Guid transferId,
        CashTransferCommandResult refusal,
        CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, cancellationToken) is { } fenced) return Refused(context, fenced);
        AddCommand(context, commandName, keyHash, payloadHash, transferId, refusal, timeProvider.GetUtcNow());
        return await SaveAsync(context, commandName, keyHash, payloadHash, cancellationToken) ?? refusal;
    }

    private async Task<CashTransferCommandResult?> SaveAsync(
        FinanceContext context,
        string commandName,
        string keyHash,
        string payloadHash,
        CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Inside the rejection's SERIALIZABLE transaction the whole attempt rolls back (unavailable, no key consumed).
            if (FinanceTreasuryTransaction.RequiresFullRollback(dbContext)) throw;
            dbContext.ChangeTracker.Clear();
            return await PriorAsync(context, commandName, keyHash, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }
    }

    private async Task<Refusal?> FenceAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return new Refusal(CommandOutcome.Denied, []);
        var decision = await permissions.CheckAsync(context, Action, null, cancellationToken);
        if (decision != PermissionDecision.Allowed)
            return decision == PermissionDecision.Denied
                ? new Refusal(CommandOutcome.Denied, [])
                : new Refusal(CommandOutcome.Unavailable, [Issue("permission", "finance_permission_mapping_unavailable")]);
        return SameContext(context) ? null : new Refusal(CommandOutcome.Denied, []);
    }

    private void AddCommand(
        FinanceContext context,
        string commandName,
        string keyHash,
        string payloadHash,
        Guid transferId,
        CashTransferCommandResult result,
        DateTimeOffset now) => dbContext.CashTransferCommands.Add(new CashTransferCommandRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            CommandName = commandName,
            IdempotencyKeyHash = keyHash,
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            TransferId = transferId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    private void Audit(FinanceContext context, CommandMetadata metadata, CashTransferView before, CashTransferView after,
        CashTransferDecisionRow decision, (string Outcome, Guid ProposalId)? bookValue)
    {
        var rejected = decision.Decision == CashTransferDecisions.Rejected;
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var decisionJson = JsonSerializer.Serialize(new
        {
            rule = "record-then-approve",
            recordedBy = decision.RecordedBy,
            decidedBy = decision.DecidedBy,
            decision = rejected ? "Rejected" : "Approved",
            reversalOccurredOn = decision.ReversalOccurredOn,
            reason = decision.Reason,
            // FNS-D223/D226: what the rejection did to the exchange's book value (absent when nothing).
            bookValueOutcome = bookValue?.Outcome,
            bookValueProposalId = bookValue?.ProposalId,
        }, web);
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId,
            rejected ? "finance.cash-transfer.rejected.v1" : "finance.cash-transfer.approved.v1",
            EntityType,
            after.Id.ToString("D"),
            rejected ? "Reject" : "Approve",
            long.Parse(before.Version, CultureInfo.InvariantCulture),
            long.Parse(after.Version, CultureInfo.InvariantCulture),
            AuditActorTypes.User,
            context.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            JsonSerializer.Serialize(before, web),
            JsonSerializer.Serialize(after, web),
            rejected
                ? "Virman reddedildi; ret kendi ters kaydını ret gününe yazdı"
                : "Virman kaydedenden farklı bir kişi tarafından onaylandı",
            decisionJson,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && currentUser.UserId == context.ActorId && companyContext.IsResolved
        && companyContext.CompanyId != Guid.Empty && companyContext.CompanyId == context.CompanyId
        && currentUser.CanAccessCompany(context.CompanyId);

    private static CashTransferCommandResult Refused(FinanceContext context, Refusal refusal) =>
        new CashTransferCommandResult(refusal.Outcome, null, IsReplay: false, context.CorrelationId, refusal.Issues);

    private static CashTransferCommandResult Refused(
        FinanceContext context,
        CommandOutcome outcome,
        params ValidationIssue[] issues) => new CashTransferCommandResult(
            outcome, null, IsReplay: false, context.CorrelationId, issues);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private sealed record Refusal(CommandOutcome Outcome, ValidationIssue[] Issues);
}
