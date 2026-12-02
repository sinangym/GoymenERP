using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// API-30: the Finance cash account (kasa) master. A definition only — no balance, no opening balance,
/// no money movement. It follows the bank-account master (<see cref="FinanceBankAccountService"/>):
/// <list type="bullet">
/// <item><b>Lifecycle:</b> a proposal (version 1) is neither active nor selectable; one decision by an
/// authorized actor OTHER than the proposer approves (active) or rejects it (with a reason). The
/// database refuses a decision by the proposer too (<c>CK_CashAccounts_Decision</c>, binary collation).</item>
/// <item><b>Currency (FNS-D24):</b> one of Settings' money currency candidates of the server-resolved
/// company, checked on propose and again on approve, exactly as the bank master does. Nothing is
/// hard-coded; an unavailable Settings source refuses, fail-closed.</item>
/// <item><b>Name:</b> a proposed, approved or passive name is unique per company
/// (<c>UX_CashAccounts_LiveName</c>); a rejected proposal frees it.</item>
/// <item><b>Passivation / reactivation (user decision on Issue #66, 13 November 2026):</b> the same
/// two-person flow as opening, each under its own propose/approve authority: one actor proposes the
/// change, a DIFFERENT actor approves or rejects it (<c>CK_CashAccounts_StateChange</c> holds it in the
/// database too). The account's state moves only on approval; every step takes the account's expected
/// version and moves it. A passivation is refused, on proposal and again on approval, unless the balance
/// reads zero through <see cref="IFinanceCashAccountBalanceReader"/> — the one seam; no cash movement
/// exists yet, so its only implementation answers zero. A passive account is not active
/// (<see cref="CashAccountView.IsActive"/>): a future cash movement command must refuse it. It stays
/// readable, to a read-only caller too.</item>
/// <item><b>While a passivation waits (FNS-D40, FNS-D50):</b> the account is still active, so money may
/// still come in; a new payment out of it is refused (<see cref="ExpensePaymentService"/>). A rejected
/// passivation is no longer pending: the account pays again.</item>
/// <item><b>Reactivation currency (FNS-D41):</b> a reactivation is refused, on proposal and again on
/// approval, when the account's currency is no longer one of Settings' money currency candidates
/// (<c>cash_account_currency_not_a_candidate</c>); an unavailable Settings source refuses, fail-closed.
/// A reactivation never changes the currency.</item>
/// <item><b>Authority:</b> server company/actor must be the request's; the action is checked before
/// anything is read, after every owner await, on replay and immediately before the save.</item>
/// <item><b>Visibility:</b> proposals and rejections are shown only to a caller who may propose or
/// approve; a read-only caller sees approved and passive accounts, in the list and by id alike.</item>
/// <item><b>Idempotency (ADR-011):</b> the cash account's own command record keyed by (company, command,
/// key hash) with the actor and the canonical payload hash; terminal refusals (not found, stale version)
/// are recorded and replayed; the loser of a same-key race answers the winner's record.</item>
/// <item><b>Audit (ADR-009):</b> each write is audited with the roles that granted its own permission.</item>
/// </list>
/// </summary>
public sealed class FinanceCashAccountService(
    FinanceDbContext dbContext,
    ICompanyContext companyContext,
    ICurrentUser currentUser,
    IFinancePermissionPort permissions,
    ISettingsMoneyCandidateReader currencies,
    IAuditEventCollector auditEvents,
    FinanceCashAccountEnvelopes envelopes,
    IFinanceCashAccountBalanceReader balances,
    TimeProvider timeProvider,
    IAuditTransactionWriterV1? auditOwner = null) : IFinanceCashAccountMaster
{
    public const string ProposeCommand = "finance.cash-account.propose";
    public const string ApproveCommand = "finance.cash-account.approve";
    public const string RejectCommand = "finance.cash-account.reject";
    public const string ProposePassivationCommand = "finance.cash-account.passivation.propose";
    public const string ApprovePassivationCommand = "finance.cash-account.passivation.approve";
    public const string RejectPassivationCommand = "finance.cash-account.passivation.reject";
    public const string ProposeReactivationCommand = "finance.cash-account.reactivation.propose";
    public const string ApproveReactivationCommand = "finance.cash-account.reactivation.approve";
    public const string RejectReactivationCommand = "finance.cash-account.reactivation.reject";
    internal const string LiveNameIndex = "UX_CashAccounts_LiveName";
    private const string EntityType = "Finance.CashAccount";
    internal const int Proposed = 1;
    internal const int Approved = 2;
    private const int Rejected = 3;
    internal const int Passive = 4;
    internal const int PassivationKind = 1;
    internal const int ReactivationKind = 2;
    internal const int ChangePending = 1;
    private const int ChangeApproved = 2;
    private const int ChangeRejected = 3;
    private const int IdentityMaximumLength = 128;
    private const int DisplayNameMaximumLength = 200;
    private const int ReasonMaximumLength = 500;
    private const string CurrencyField = "currencyId";
    private const string CurrencyNotCandidateCode = "currency_not_a_candidate";

    private static readonly JsonSerializerOptions Json = FinanceJson.CreateOptions();

    public async Task<CashAccountCommandResult> ProposeAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountProposeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (await StartAsync(context, metadata, FinanceAction.ProposeCashAccount, null, cancellationToken) is { } refused)
        {
            return refused;
        }

        // A null text cannot be the contract's JSON; refused before it is hashed.
        if (request.DisplayName is null)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("displayName", "display_name_invalid"));
        }

        var payloadHash = PayloadHash(ProposeCommand, request);
        if (await PriorAsync(context, metadata, FinanceAction.ProposeCashAccount, ProposeCommand, payloadHash, cancellationToken)
            is { } prior)
        {
            return prior;
        }

        if (!IsCanonical(request.DisplayName))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("displayName", "display_name_invalid"));
        }

        if (request.DisplayName.Length > DisplayNameMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("displayName", "finance_value_does_not_fit"));
        }

        if (request.CurrencyId == Guid.Empty)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("currencyId", "identity_required"));
        }

        if (await CurrencyRefusalAsync(context, FinanceAction.ProposeCashAccount, null, request.CurrencyId, CurrencyField,
            CurrencyNotCandidateCode, cancellationToken)
            is { } currencyRefused)
        {
            return currencyRefused;
        }

        // The database's unique index is the authority; this answers the common case before a write.
        if (await dbContext.CashAccounts.AsNoTracking().AnyAsync(row => row.DisplayName == request.DisplayName
            && (row.Status == Proposed || row.Status == Approved || row.Status == Passive), cancellationToken))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("displayName", "cash_account_name_taken"));
        }

        var now = timeProvider.GetUtcNow();
        var row = new CashAccountRow
        {
            Id = Guid.NewGuid(),
            CompanyId = context.CompanyId,
            CurrencyId = request.CurrencyId,
            DisplayName = request.DisplayName,
            Status = Proposed,
            Version = 1,
            ProposedBy = context.ActorId,
            ProposedAtUtc = now,
            UpdatedAtUtc = now,
        };
        dbContext.CashAccounts.Add(row);
        var result = Succeeded(context, row);
        AddCommand(context, metadata, ProposeCommand, payloadHash, row.Id, result, now);
        Audit(context, metadata, envelopes.Propose, row.Id, "finance.cash-account.proposed.v1", "Propose", versionBefore: null,
            row.Version, "{}", AccountAudit(row), approvalContextJson: null, "Finans kasa hesabı önerisi (para etkisi yok)");
        return await SaveAsync(context, metadata, FinanceAction.ProposeCashAccount, ProposeCommand, payloadHash, result,
            cancellationToken);
    }

    public async Task<CashAccountCommandResult> ApproveAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountApproveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, FinanceAction.ApproveCashAccount, request.AccountId, cancellationToken) is { } refused) return refused;
        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed) return malformed;
        return await RunDecisionAsync(context, metadata, ApproveCommand, PayloadHash(ApproveCommand, request), request.AccountId,
            () => ApproveCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    /// <summary>
    /// ADR-011 §8: two decisions of one proposal meet at their Serializable read/update conversion, so the loser can
    /// be the SQL1205 victim before the expected version answers it. The treasury envelope has already rolled the
    /// attempt back in full and cleaned it; one bounded read-only lookup of the original key, in a fresh Serializable
    /// read that waits for the winner, answers a same-key winner's replay, otherwise <c>concurrent_change</c>. The
    /// decision is never rerun, and a fence refusal or any other unavailable answer is kept.
    /// </summary>
    private async Task<CashAccountCommandResult> RunDecisionAsync(FinanceContext context, CommandMetadata metadata,
        string command, string payloadHash, Guid accountId, Func<Task<CashAccountCommandResult>> decide,
        CancellationToken cancellationToken)
    {
        var lost = false;
        var result = await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () =>
            {
                try { return await decide(); }
                catch (Exception error) when (IsCashDecisionDeadlock(error)) { lost = true; throw; }
            },
            Unavailable, auditOwner, cancellationToken,
            canCommit: async answer => answer.Outcome != CommandOutcome.Succeeded || await FenceAsync(context, FinanceAction.ApproveCashAccount, accountId, cancellationToken) is null);
        if (!lost || result.Outcome != CommandOutcome.Unavailable) return result;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            async () => await PriorAsync(context, metadata, FinanceAction.ApproveCashAccount, command, payloadHash, cancellationToken)
                ?? Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change")),
            Unavailable, auditOwner, cancellationToken);

        async Task<CashAccountCommandResult> Unavailable()
            => await FenceAsync(context, FinanceAction.ApproveCashAccount, accountId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("request", TreasuryBalanceAnswer.UnavailableCode));
    }

    // EF's non-retrying execution strategy wraps a query/save deadlock victim in InvalidOperationException.
    internal static bool IsCashDecisionDeadlock(Exception error) => error is SqlException { Number: 1205 }
        || error is DbUpdateException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException
            { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } };

    private async Task<CashAccountCommandResult> ApproveCoreAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountApproveRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (await StartAsync(context, metadata, FinanceAction.ApproveCashAccount, request.AccountId, cancellationToken)
            is { } refused)
        {
            return refused;
        }

        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed)
        {
            return malformed;
        }

        var payloadHash = PayloadHash(ApproveCommand, request);
        if (await PriorAsync(context, metadata, FinanceAction.ApproveCashAccount, ApproveCommand, payloadHash, cancellationToken)
            is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await DecisionTargetAsync(context, metadata, FinanceAction.ApproveCashAccount, ApproveCommand,
            payloadHash, request.AccountId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        if (await CurrencyRefusalAsync(context, FinanceAction.ApproveCashAccount, row!.Id, row.CurrencyId, CurrencyField,
            CurrencyNotCandidateCode, cancellationToken)
            is { } currencyRefused)
        {
            return currencyRefused;
        }

        return await DecideAsync(context, metadata, FinanceAction.ApproveCashAccount, ApproveCommand, payloadHash, row,
            Approved, reason: null, envelopes.Approve, "finance.cash-account.approved.v1", "Approve",
            "Finans kasa hesabı onayı (hazırlayandan farklı tek onay; para etkisi yok)", cancellationToken);
    }

    /// <summary>
    /// Rejects a proposal: the same decider rule as approval (not the proposer), a reason, and the
    /// approve authority — a rejection is the other answer of the same decision.
    /// </summary>
    public async Task<CashAccountCommandResult> RejectAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountRejectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        if (await StartAsync(context, metadata, FinanceAction.ApproveCashAccount, request.AccountId, cancellationToken) is { } refused) return refused;
        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed) return malformed;
        if (!IsCanonical(request.Reason)) return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        if (request.Reason.Length > ReasonMaximumLength) return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_value_does_not_fit"));
        return await RunDecisionAsync(context, metadata, RejectCommand, PayloadHash(RejectCommand, request), request.AccountId,
            () => RejectCoreAsync(context, metadata, request, cancellationToken), cancellationToken);
    }

    private async Task<CashAccountCommandResult> RejectCoreAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountRejectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        if (await StartAsync(context, metadata, FinanceAction.ApproveCashAccount, request.AccountId, cancellationToken)
            is { } refused)
        {
            return refused;
        }

        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed)
        {
            return malformed;
        }

        if (!IsCanonical(request.Reason))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        }

        if (request.Reason.Length > ReasonMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_value_does_not_fit"));
        }

        var payloadHash = PayloadHash(RejectCommand, request);
        if (await PriorAsync(context, metadata, FinanceAction.ApproveCashAccount, RejectCommand, payloadHash, cancellationToken)
            is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await DecisionTargetAsync(context, metadata, FinanceAction.ApproveCashAccount, RejectCommand,
            payloadHash, request.AccountId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        return await DecideAsync(context, metadata, FinanceAction.ApproveCashAccount, RejectCommand, payloadHash, row!,
            Rejected, request.Reason, envelopes.Approve, "finance.cash-account.rejected.v1", "Reject",
            "Finans kasa hesabı reddi (hazırlayandan farklı tek karar; para etkisi yok)", cancellationToken);
    }

    /// <summary>
    /// Proposes the passivation of an active account or the reactivation of a passive one. The account
    /// does not move: the change waits for a different actor's decision. A passivation is refused unless
    /// the balance reads zero; a reactivation unless the account's currency is still a Settings candidate.
    /// </summary>
    public async Task<CashAccountCommandResult> ProposeStateChangeAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountStateChange change, CashAccountStateChangeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        var kind = KindOf(change);
        if (await StartAsync(context, metadata, kind.Propose, request.AccountId, cancellationToken)
            is { } denied) return denied;
        // Canonical identity validation precedes opening a treasury transaction or reading its target.
        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed) return malformed;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => ProposeStateChangeTreasuryCoreAsync(context, metadata, change, request, cancellationToken),
            async () => await FenceAsync(context, kind.Propose, request.AccountId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("balance", TreasuryBalanceAnswer.UnavailableCode)), auditOwner, cancellationToken);
    }

    private async Task<CashAccountCommandResult> ProposeStateChangeTreasuryCoreAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountStateChange change, CashAccountStateChangeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = KindOf(change);
        if (await StartAsync(context, metadata, kind.Propose, request.AccountId, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed)
        {
            return malformed;
        }

        var payloadHash = PayloadHash(kind.ProposeCommand, request);
        if (await PriorAsync(context, metadata, kind.Propose, kind.ProposeCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await VersionedTargetAsync(context, metadata, kind.Propose, kind.ProposeCommand, payloadHash,
            request.AccountId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        // Only an active account is passivated and only a passive one reactivated; one change at a time.
        if (row!.Status != kind.From)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", kind.WrongStateCode));
        }

        if (row.ChangeStatus == ChangePending)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", "cash_account_change_pending"));
        }

        if (kind.Number == PassivationKind
            && await BalanceRefusalAsync(context, kind.Propose, row.Id, cancellationToken) is { } balanceRefused)
        {
            return balanceRefused;
        }

        if (kind.Number == ReactivationKind
            && await ReactivationCurrencyRefusalAsync(context, kind.Propose, row, cancellationToken) is { } currencyRefused)
        {
            return currencyRefused;
        }

        var now = timeProvider.GetUtcNow();
        var versionBefore = row.Version;
        var before = AccountAudit(row);
        row.ChangeKind = kind.Number;
        row.ChangeStatus = ChangePending;
        row.ChangeProposedBy = context.ActorId;
        row.ChangeProposedAtUtc = now;
        row.ChangeDecidedBy = null;
        row.ChangeDecidedAtUtc = null;
        row.ChangeRejectionReason = null;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, metadata, kind.ProposeCommand, payloadHash, row.Id, result, now);
        Audit(context, metadata, kind.ProposeEnvelope(envelopes), row.Id, kind.EventPrefix + "-proposed.v1", "Propose",
            versionBefore, row.Version, before, AccountAudit(row), approvalContextJson: null, kind.ProposeReason);
        return await SaveAsync(context, metadata, kind.Propose, kind.ProposeCommand, payloadHash, result, cancellationToken);
    }

    /// <summary>
    /// Approves the pending change: a different actor than its proposer. The account becomes passive
    /// (passivation; the balance must still read zero) or active again (reactivation; its currency must
    /// still be a Settings candidate).
    /// </summary>
    public async Task<CashAccountCommandResult> ApproveStateChangeAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountStateChange change, CashAccountStateChangeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        var kind = KindOf(change);
        if (await StartAsync(context, metadata, kind.Approve, request.AccountId, cancellationToken)
            is { } denied) return denied;
        // Canonical identity validation precedes opening a treasury transaction or reading its target.
        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed) return malformed;
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => ApproveStateChangeTreasuryCoreAsync(context, metadata, change, request, cancellationToken),
            async () => await FenceAsync(context, kind.Approve, request.AccountId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("balance", TreasuryBalanceAnswer.UnavailableCode)), auditOwner, cancellationToken,
            canCommit: async result => result.Outcome != CommandOutcome.Succeeded || await FenceAsync(context, kind.Approve, request.AccountId, cancellationToken) is null);
    }

    private async Task<CashAccountCommandResult> ApproveStateChangeTreasuryCoreAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountStateChange change, CashAccountStateChangeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = KindOf(change);
        if (await StartAsync(context, metadata, kind.Approve, request.AccountId, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed)
        {
            return malformed;
        }

        var payloadHash = PayloadHash(kind.ApproveCommand, request);
        if (await PriorAsync(context, metadata, kind.Approve, kind.ApproveCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await ChangeDecisionTargetAsync(context, metadata, kind, kind.ApproveCommand, payloadHash,
            request.AccountId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        if (kind.Number == PassivationKind
            && await BalanceRefusalAsync(context, kind.Approve, row!.Id, cancellationToken) is { } balanceRefused)
        {
            return balanceRefused;
        }

        if (kind.Number == ReactivationKind
            && await ReactivationCurrencyRefusalAsync(context, kind.Approve, row!, cancellationToken) is { } currencyRefused)
        {
            return currencyRefused;
        }

        return await DecideChangeAsync(context, metadata, kind, kind.ApproveCommand, payloadHash, row!, reason: null,
            cancellationToken);
    }

    /// <summary>
    /// Rejects the pending change: a different actor than its proposer, with a reason, under the kind's
    /// approve authority. The account stays as it was.
    /// </summary>
    public async Task<CashAccountCommandResult> RejectStateChangeAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountStateChange change, CashAccountStateChangeRejectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        var kind = KindOf(change);
        if (await StartAsync(context, metadata, kind.Approve, request.AccountId, cancellationToken)
            is { } denied) return denied;
        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed) return malformed;
        // Approval holds the account's treasury read locks. Rejection must share its owner boundary:
        // either decision may be the deadlock victim, whose command and audit must roll back together.
        if (!IsCanonical(request.Reason))
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        if (request.Reason.Length > ReasonMaximumLength)
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_value_does_not_fit"));
        return await FinanceTreasuryTransaction.ExecuteAsync(dbContext,
            () => RejectStateChangeTreasuryCoreAsync(context, metadata, change, request, cancellationToken),
            async () => await FenceAsync(context, kind.Approve, request.AccountId, cancellationToken)
                ?? Refused(context, CommandOutcome.Unavailable, Issue("balance", TreasuryBalanceAnswer.UnavailableCode)),
            auditOwner, cancellationToken,
            canCommit: async result => result.Outcome != CommandOutcome.Succeeded || await FenceAsync(context, kind.Approve, request.AccountId, cancellationToken) is null);
    }

    private async Task<CashAccountCommandResult> RejectStateChangeTreasuryCoreAsync(FinanceContext context, CommandMetadata metadata,
        CashAccountStateChange change, CashAccountStateChangeRejectRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(metadata);
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        var kind = KindOf(change);
        if (await StartAsync(context, metadata, kind.Approve, request.AccountId, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (IdentityRefusal(context, request.AccountId, request.ExpectedVersion) is { } malformed)
        {
            return malformed;
        }

        if (!IsCanonical(request.Reason))
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "reason_invalid"));
        }

        if (request.Reason.Length > ReasonMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("reason", "finance_value_does_not_fit"));
        }

        var payloadHash = PayloadHash(kind.RejectCommand, request);
        if (await PriorAsync(context, metadata, kind.Approve, kind.RejectCommand, payloadHash, cancellationToken) is { } prior)
        {
            return prior;
        }

        var (row, terminal) = await ChangeDecisionTargetAsync(context, metadata, kind, kind.RejectCommand, payloadHash,
            request.AccountId, request.ExpectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return terminal;
        }

        return await DecideChangeAsync(context, metadata, kind, kind.RejectCommand, payloadHash, row!, request.Reason,
            cancellationToken);
    }

    public async Task<ReadResult<CashAccountMasterPage>> ListAsync(FinanceContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (await ReadFenceAsync(context, null, cancellationToken) is { } outcome)
        {
            return new ReadResult<CashAccountMasterPage>(outcome, null);
        }

        var query = dbContext.CashAccounts.AsNoTracking();
        if (!await SeesProposalsAsync(context, cancellationToken))
        {
            // A passive account stays visible: only proposals and rejections are withheld.
            query = query.Where(row => row.Status == Approved || row.Status == Passive);
        }

        var rows = await query.OrderBy(row => row.DisplayName).ThenBy(row => row.Id).ToListAsync(cancellationToken);
        if (await ReadFenceAsync(context, null, cancellationToken) is { } again)
        {
            return new ReadResult<CashAccountMasterPage>(again, null);
        }

        return new ReadResult<CashAccountMasterPage>(ReadOutcome.Found, new CashAccountMasterPage(context.CompanyId,
            [.. rows.Select(row => new CashAccountMasterItem(View(row),
                string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal),
                row.ChangeStatus == ChangePending
                && string.Equals(row.ChangeProposedBy, context.ActorId, StringComparison.Ordinal)))]));
    }

    public async Task<ReadResult<CashAccountView>> GetAsync(FinanceContext context, Guid accountId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (await ReadFenceAsync(context, accountId, cancellationToken) is { } outcome)
        {
            return new ReadResult<CashAccountView>(outcome, null);
        }

        var row = await dbContext.CashAccounts.AsNoTracking()
            .SingleOrDefaultAsync(candidate => candidate.Id == accountId, cancellationToken);
        if (row is not null && row.Status != Approved && row.Status != Passive
            && !await SeesProposalsAsync(context, cancellationToken))
        {
            // Not disclosed to a read-only caller: the same answer as no account.
            row = null;
        }

        if (await ReadFenceAsync(context, accountId, cancellationToken) is { } again)
        {
            return new ReadResult<CashAccountView>(again, null);
        }

        return row is null
            ? new ReadResult<CashAccountView>(ReadOutcome.NotFound, null)
            : new ReadResult<CashAccountView>(ReadOutcome.Found, View(row));
    }

    /// <summary>
    /// Settings' candidates under the PROPOSE authority, passed through as given (shape-checked, never
    /// filtered, reordered or defaulted).
    /// </summary>
    public async Task<ReadResult<CashAccountCurrencyCandidates>> CurrencyCandidatesAsync(FinanceContext context,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (await FenceAsync(context, FinanceAction.ProposeCashAccount, null, cancellationToken) is { } refused)
        {
            return new ReadResult<CashAccountCurrencyCandidates>(ReadOutcomeOf(refused.Outcome), null);
        }

        IReadOnlyList<MoneyCurrencyCandidateV1> candidates;
        try
        {
            candidates = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                await currencies.GetMoneyCurrencyCandidatesAsync(cancellationToken));
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, FinanceAction.ProposeCashAccount, null, cancellationToken) is { } fenced)
            {
                return new ReadResult<CashAccountCurrencyCandidates>(ReadOutcomeOf(fenced.Outcome), null);
            }

            return new ReadResult<CashAccountCurrencyCandidates>(
                exception.Code == "settings_access_denied" ? ReadOutcome.Denied : ReadOutcome.Unavailable, null);
        }

        if (await FenceAsync(context, FinanceAction.ProposeCashAccount, null, cancellationToken) is { } afterSettings)
        {
            return new ReadResult<CashAccountCurrencyCandidates>(ReadOutcomeOf(afterSettings.Outcome), null);
        }

        return new ReadResult<CashAccountCurrencyCandidates>(ReadOutcome.Found, new CashAccountCurrencyCandidates(
            context.CompanyId,
            [.. candidates.Select(candidate => new CashAccountCurrencyCandidate(candidate.CurrencyId, candidate.Code,
                candidate.DisplayLabel))]));
    }

    /// <summary>The canonical content of a command: its name and the exact contract JSON of the request.</summary>
    internal static string PayloadHash<T>(string command, T request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(command + "|" + JsonSerializer.Serialize(request, Json))))
            .ToLowerInvariant();

    internal static string VersionText(long version) => version.ToString(CultureInfo.InvariantCulture);

    private static CashAccountView View(CashAccountRow row) =>
        new CashAccountView(row.Id, row.CompanyId, row.CurrencyId, row.DisplayName, StatusOf(row.Status),
            IsActive: row.Status == Approved, row.RejectionReason,
            row.ChangeStatus == ChangePending ? ChangeOf(row.ChangeKind) : null, VersionText(row.Version));

    private static CashAccountStateChange ChangeOf(int? kind) => kind switch
    {
        PassivationKind => CashAccountStateChange.Passivation,
        ReactivationKind => CashAccountStateChange.Reactivation,
        _ => throw new InvalidOperationException("Kasa hesabı durum değişikliği tanınmıyor."),
    };

    private static CashAccountStatus StatusOf(int status) => status switch
    {
        Proposed => CashAccountStatus.Proposed,
        Approved => CashAccountStatus.Approved,
        Rejected => CashAccountStatus.Rejected,
        Passive => CashAccountStatus.Passive,
        _ => throw new InvalidOperationException("Kasa hesabı durumu tanınmıyor."),
    };

    private static CashAccountCommandResult? IdentityRefusal(FinanceContext context, Guid accountId, string? expectedVersion)
    {
        // Malformed identities are refused before anything is read (never stored, so never a replay).
        if (accountId == Guid.Empty)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", "identity_required"));
        }

        return IsCanonical(expectedVersion)
            ? null
            : Refused(context, CommandOutcome.ValidationFailed, Issue("expectedVersion", "identity_required"));
    }

    /// <summary>
    /// The proposal a decision names: not the company's (terminal), a stale version (terminal), not a
    /// proposal any more, or the proposer's own (maker≠checker).
    /// </summary>
    private async Task<(CashAccountRow? Row, CashAccountCommandResult? Refusal)> DecisionTargetAsync(FinanceContext context,
        CommandMetadata metadata, FinanceAction action, string command, string payloadHash, Guid accountId,
        string expectedVersion, CancellationToken cancellationToken)
    {
        var (row, terminal) = await VersionedTargetAsync(context, metadata, action, command, payloadHash, accountId,
            expectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return (null, terminal);
        }

        if (row!.Status != Proposed)
        {
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", "cash_account_not_proposed")));
        }

        // Maker≠checker: a single authorized person other than the one who proposed it.
        return string.Equals(row.ProposedBy, context.ActorId, StringComparison.Ordinal)
            ? (null, Refused(context, CommandOutcome.Denied, Issue("approval", "finance_approver_is_proposer")))
            : (row, null);
    }

    /// <summary>The company's account at the expected version; not found and a stale version are terminal (§7).</summary>
    private async Task<(CashAccountRow? Row, CashAccountCommandResult? Refusal)> VersionedTargetAsync(FinanceContext context,
        CommandMetadata metadata, FinanceAction action, string command, string payloadHash, Guid accountId,
        string expectedVersion, CancellationToken cancellationToken)
    {
        var row = await dbContext.CashAccounts.SingleOrDefaultAsync(candidate => candidate.Id == accountId, cancellationToken);
        if (row is null)
        {
            // Another company's account is not visible either: the same answer, nothing leaks (§7).
            return (null, await TerminalAsync(context, metadata, action, command, payloadHash, accountId: null,
                Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", "cash_account_not_found")),
                cancellationToken));
        }

        return string.Equals(VersionText(row.Version), expectedVersion, StringComparison.Ordinal)
            ? (row, null)
            : (null, await TerminalAsync(context, metadata, action, command, payloadHash, row.Id,
                Refused(context, CommandOutcome.VersionConflict, Issue("expectedVersion", "version_conflict")),
                cancellationToken));
    }

    /// <summary>
    /// The pending change a decision names: the account at the expected version, a pending change of this
    /// kind, and a decider other than the one who proposed the change (maker≠checker).
    /// </summary>
    private async Task<(CashAccountRow? Row, CashAccountCommandResult? Refusal)> ChangeDecisionTargetAsync(
        FinanceContext context, CommandMetadata metadata, StateChangeKind kind, string command, string payloadHash,
        Guid accountId, string expectedVersion, CancellationToken cancellationToken)
    {
        var (row, terminal) = await VersionedTargetAsync(context, metadata, kind.Approve, command, payloadHash, accountId,
            expectedVersion, cancellationToken);
        if (terminal is not null)
        {
            return (null, terminal);
        }

        if (row!.ChangeStatus != ChangePending || row.ChangeKind != kind.Number)
        {
            return (null, Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", "cash_account_change_not_pending")));
        }

        return string.Equals(row.ChangeProposedBy, context.ActorId, StringComparison.Ordinal)
            ? (null, Refused(context, CommandOutcome.Denied, Issue("approval", "finance_approver_is_proposer")))
            : (row, null);
    }

    private async Task<CashAccountCommandResult> DecideChangeAsync(FinanceContext context, CommandMetadata metadata,
        StateChangeKind kind, string command, string payloadHash, CashAccountRow row, string? reason,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var versionBefore = row.Version;
        var before = AccountAudit(row);
        var approved = reason is null;
        row.ChangeStatus = approved ? ChangeApproved : ChangeRejected;
        row.ChangeDecidedBy = context.ActorId;
        row.ChangeDecidedAtUtc = now;
        row.ChangeRejectionReason = reason;
        if (approved)
        {
            row.Status = kind.To;
        }

        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, metadata, command, payloadHash, row.Id, result, now);
        object decision = approved
            ? new { rule = "O4", proposedBy = row.ChangeProposedBy, approvedBy = context.ActorId }
            : new { rule = "O4", proposedBy = row.ChangeProposedBy, rejectedBy = context.ActorId };
        Audit(context, metadata, kind.ApproveEnvelope(envelopes), row.Id,
            kind.EventPrefix + (approved ? "-approved.v1" : "-rejected.v1"), approved ? "Approve" : "Reject", versionBefore,
            row.Version, before, AccountAudit(row),
            JsonSerializer.Serialize(decision, new JsonSerializerOptions(JsonSerializerDefaults.Web)),
            approved ? kind.ApproveReason : kind.RejectReason + ": " + reason);
        return await SaveAsync(context, metadata, kind.Approve, command, payloadHash, result, cancellationToken);
    }

    /// <summary>
    /// Passivation rule 2: the balance must read zero now. Asked through the one seam, fenced again after
    /// it; a balance that is not zero refuses, and one that cannot be read refuses too (fail-closed).
    /// </summary>
    private async Task<CashAccountCommandResult?> BalanceRefusalAsync(FinanceContext context, FinanceAction action,
        Guid accountId, CancellationToken cancellationToken)
    {
        var balance = await balances.ReadAsync(context.CompanyId, accountId, cancellationToken);
        if (await FenceAsync(context, action, accountId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        return balance switch
        {
            CashAccountBalanceState.Zero => null,
            CashAccountBalanceState.NotZero =>
                Refused(context, CommandOutcome.ValidationFailed, Issue("accountId", "cash_account_balance_not_zero")),
            _ => Refused(context, CommandOutcome.Unavailable, Issue("accountId", "cash_account_balance_unavailable")),
        };
    }

    /// <summary>
    /// FNS-D41: a passive account comes back only in a currency Settings still allows. The account's own
    /// currency is checked as it is (a reactivation never changes it); the refusal names the account.
    /// </summary>
    private Task<CashAccountCommandResult?> ReactivationCurrencyRefusalAsync(FinanceContext context, FinanceAction action,
        CashAccountRow row, CancellationToken cancellationToken) =>
        CurrencyRefusalAsync(context, action, row.Id, row.CurrencyId, "accountId", "cash_account_currency_not_a_candidate",
            cancellationToken);

    private static StateChangeKind KindOf(CashAccountStateChange change) => change switch
    {
        CashAccountStateChange.Passivation => new StateChangeKind(PassivationKind, Approved, Passive,
            FinanceAction.ProposeCashAccountPassivation, FinanceAction.ApproveCashAccountPassivation,
            ProposePassivationCommand, ApprovePassivationCommand, RejectPassivationCommand,
            "finance.cash-account.passivation", "cash_account_not_active",
            item => item.ProposePassivation, item => item.ApprovePassivation,
            "Finans kasa hesabı pasife alma önerisi (bakiye sıfır; para etkisi yok)",
            "Finans kasa hesabı pasife alma onayı (önerenden farklı tek onay; bakiye sıfır; para etkisi yok)",
            "Finans kasa hesabı pasife alma reddi (önerenden farklı tek karar; para etkisi yok)"),
        CashAccountStateChange.Reactivation => new StateChangeKind(ReactivationKind, Passive, Approved,
            FinanceAction.ProposeCashAccountReactivation, FinanceAction.ApproveCashAccountReactivation,
            ProposeReactivationCommand, ApproveReactivationCommand, RejectReactivationCommand,
            "finance.cash-account.reactivation", "cash_account_not_passive",
            item => item.ProposeReactivation, item => item.ApproveReactivation,
            "Finans kasa hesabı yeniden etkinleştirme önerisi (para etkisi yok)",
            "Finans kasa hesabı yeniden etkinleştirme onayı (önerenden farklı tek onay; para etkisi yok)",
            "Finans kasa hesabı yeniden etkinleştirme reddi (önerenden farklı tek karar; para etkisi yok)"),
        _ => throw new ArgumentOutOfRangeException(nameof(change)),
    };

    /// <summary>One kind of state change: where it starts and leads, its authorities, commands and audit texts.</summary>
    private sealed record StateChangeKind(int Number, int From, int To, FinanceAction Propose, FinanceAction Approve,
        string ProposeCommand, string ApproveCommand, string RejectCommand, string EventPrefix, string WrongStateCode,
        Func<FinanceCashAccountEnvelopes, FinanceAuditEnvelope> ProposeEnvelope,
        Func<FinanceCashAccountEnvelopes, FinanceAuditEnvelope> ApproveEnvelope,
        string ProposeReason, string ApproveReason, string RejectReason);

    private async Task<CashAccountCommandResult> DecideAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, CashAccountRow row, int status, string? reason,
        FinanceAuditEnvelope envelope, string eventType, string operation, string auditReason,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow();
        var versionBefore = row.Version;
        var before = AccountAudit(row);
        row.Status = status;
        row.DecidedBy = context.ActorId;
        row.DecidedAtUtc = now;
        row.RejectionReason = reason;
        row.UpdatedAtUtc = now;
        row.Version = checked(row.Version + 1);
        var result = Succeeded(context, row);
        AddCommand(context, metadata, command, payloadHash, row.Id, result, now);
        // The decider is named for what they did: a rejection is not recorded as an approval.
        object decision = status == Rejected
            ? new { rule = "O4", proposedBy = row.ProposedBy, rejectedBy = context.ActorId }
            : new { rule = "O4", proposedBy = row.ProposedBy, approvedBy = context.ActorId };
        var approval = JsonSerializer.Serialize(decision, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Audit(context, metadata, envelope, row.Id, eventType, operation, versionBefore, row.Version, before,
            AccountAudit(row), approval, reason is null ? auditReason : auditReason + ": " + reason);
        return await SaveAsync(context, metadata, action, command, payloadHash, result, cancellationToken);
    }

    /// <summary>Context, the action's fresh authority, and the key and context storage limits.</summary>
    private async Task<CashAccountCommandResult?> StartAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, Guid? accountId, CancellationToken cancellationToken)
    {
        if (await FenceAsync(context, action, accountId, cancellationToken) is { } denied)
        {
            return denied;
        }

        var key = metadata.IdempotencyKey;
        if (!IsCanonical(key) || key.Length > IdentityMaximumLength)
        {
            return Refused(context, CommandOutcome.ValidationFailed, Issue("idempotencyKey", "idempotency_key_invalid"));
        }

        return context.ActorId.Length > IdentityMaximumLength || context.CorrelationId.Length > IdentityMaximumLength
            ? Refused(context, CommandOutcome.ValidationFailed, Issue("context", "finance_value_does_not_fit"))
            : null;
    }

    /// <summary>
    /// ADR-011: the same (command, key hash) again answers its stored result as a replay with its first
    /// correlation; another payload or actor is a conflict that discloses nothing. The action is measured
    /// afresh before the replay.
    /// </summary>
    private async Task<CashAccountCommandResult?> PriorAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, CancellationToken cancellationToken)
    {
        var keyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey);
        var prior = await dbContext.CashAccountCommands.AsNoTracking()
            .SingleOrDefaultAsync(row => row.CommandName == command && row.IdempotencyKeyHash == keyHash, cancellationToken);
        if (prior is null)
        {
            return null;
        }

        if (prior.PayloadHash != payloadHash || !string.Equals(prior.ActorId, context.ActorId, StringComparison.Ordinal))
        {
            return Refused(context, CommandOutcome.IdempotencyConflict);
        }

        if (await FenceAsync(context, action, prior.CashAccountId, cancellationToken) is { } fenced)
        {
            return fenced;
        }

        var stored = JsonSerializer.Deserialize<CashAccountCommandResult>(prior.ResultJson, Json)
            ?? throw new InvalidOperationException("Kayıtlı komut sonucu okunamadı.");
        return stored with { IsReplay = true };
    }

    /// <summary>
    /// The currency must be one of Settings' candidates now; an unavailable source refuses. The issue is
    /// reported on <paramref name="field"/> with <paramref name="notCandidateCode"/>.
    /// </summary>
    private async Task<CashAccountCommandResult?> CurrencyRefusalAsync(FinanceContext context, FinanceAction action,
        Guid? accountId, Guid currencyId, string field, string notCandidateCode, CancellationToken cancellationToken)
    {
        IReadOnlyList<MoneyCurrencyCandidateV1> candidates;
        try
        {
            candidates = MoneyCurrencyCandidatesV1.EnsureWellFormed(
                await currencies.GetMoneyCurrencyCandidatesAsync(cancellationToken));
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, action, accountId, cancellationToken) is { } fenced)
            {
                return fenced;
            }

            return exception.Code == "settings_access_denied"
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, Issue(field, exception.Code));
        }

        if (await FenceAsync(context, action, accountId, cancellationToken) is { } afterSettings)
        {
            return afterSettings;
        }

        return candidates.Any(candidate => candidate.CurrencyId == currencyId)
            ? null
            : Refused(context, CommandOutcome.ValidationFailed, Issue(field, notCandidateCode));
    }

    /// <summary>Company/actor still the request's, then a fresh decision on the action.</summary>
    private async Task<CashAccountCommandResult?> FenceAsync(FinanceContext context, FinanceAction action, Guid? accountId,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return Refused(context, CommandOutcome.Denied);
        }

        var decision = await permissions.CheckAsync(context, action, accountId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied
                ? Refused(context, CommandOutcome.Denied)
                : Refused(context, CommandOutcome.Unavailable, Issue("permission", "finance_permission_mapping_unavailable"));
        }

        return SameContext(context) ? null : Refused(context, CommandOutcome.Denied);
    }

    /// <summary>Whether proposals and rejections are the caller's business: a fresh grant to propose or approve.</summary>
    private async Task<bool> SeesProposalsAsync(FinanceContext context, CancellationToken cancellationToken) =>
        await permissions.CheckAsync(context, FinanceAction.ProposeCashAccount, null, cancellationToken) == PermissionDecision.Allowed
        || await permissions.CheckAsync(context, FinanceAction.ApproveCashAccount, null, cancellationToken) == PermissionDecision.Allowed;

    private async Task<ReadOutcome?> ReadFenceAsync(FinanceContext context, Guid? accountId, CancellationToken cancellationToken)
    {
        if (!SameContext(context))
        {
            return ReadOutcome.Denied;
        }

        var decision = await permissions.CheckAsync(context, FinanceAction.ReadCashAccounts, accountId, cancellationToken);
        if (decision != PermissionDecision.Allowed)
        {
            return decision == PermissionDecision.Denied ? ReadOutcome.Denied : ReadOutcome.Unavailable;
        }

        return SameContext(context) ? null : ReadOutcome.Denied;
    }

    private bool SameContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);

    private void AddCommand(FinanceContext context, CommandMetadata metadata, string command, string payloadHash,
        Guid? accountId, CashAccountCommandResult result, DateTimeOffset now) =>
        dbContext.CashAccountCommands.Add(new CashAccountCommandRow
        {
            CompanyId = context.CompanyId,
            CommandName = command,
            IdempotencyKeyHash = FinanceCommandKeys.Hash(metadata.IdempotencyKey),
            ActorId = context.ActorId,
            PayloadHash = payloadHash,
            CashAccountId = accountId,
            ResultJson = JsonSerializer.Serialize(result, Json),
            CorrelationId = context.CorrelationId,
            RecordedAtUtc = now,
        });

    /// <summary>
    /// One save, fenced again immediately before it. A lost race (a unique key or the row version) clears
    /// the tracker and reads the key afresh: a same-key winner is this answer too (ADR-011 §8). A propose
    /// that lost only the live-name index answers <c>cash_account_name_taken</c>; anything else is a
    /// <c>concurrent_change</c> the caller may retry.
    /// </summary>
    private async Task<CashAccountCommandResult> SaveAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, CashAccountCommandResult result,
        CancellationToken cancellationToken)
    {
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
            if (await PriorAsync(context, metadata, action, command, payloadHash, cancellationToken) is { } prior)
            {
                return prior;
            }

            return exception.InnerException is SqlException { Number: 2601 } duplicate
                && duplicate.Message.Contains(LiveNameIndex, StringComparison.Ordinal)
                ? Refused(context, CommandOutcome.ValidationFailed, Issue("displayName", "cash_account_name_taken"))
                : Refused(context, CommandOutcome.VersionConflict, Issue("request", "concurrent_change"));
        }

        return result;
    }

    /// <summary>ADR-011 §7: an authorized terminal refusal is recorded alone (no change, no audit) and answered.</summary>
    private Task<CashAccountCommandResult> TerminalAsync(FinanceContext context, CommandMetadata metadata,
        FinanceAction action, string command, string payloadHash, Guid? accountId, CashAccountCommandResult refusal,
        CancellationToken cancellationToken)
    {
        AddCommand(context, metadata, command, payloadHash, accountId, refusal, timeProvider.GetUtcNow());
        return SaveAsync(context, metadata, action, command, payloadHash, refusal, cancellationToken);
    }

    private static ReadOutcome ReadOutcomeOf(CommandOutcome outcome) =>
        outcome == CommandOutcome.Denied ? ReadOutcome.Denied : ReadOutcome.Unavailable;

    private void Audit(FinanceContext context, CommandMetadata metadata, FinanceAuditEnvelope envelope, Guid accountId,
        string eventType, string operation, long? versionBefore, long? versionAfter, string before, string after,
        string? approvalContextJson, string reason)
    {
        auditEvents.Enqueue(new AuditEventDraft(
            context.CompanyId,
            eventType,
            EntityType,
            accountId.ToString("D"),
            operation,
            versionBefore,
            versionAfter,
            AuditActorTypes.User,
            context.ActorId,
            envelope.PermissionCode,
            envelope.RoleCodes,
            before,
            after,
            reason,
            approvalContextJson,
            AuditAiInvolvement.None,
            AiContextJson: null,
            envelope.SourceChannel,
            envelope.ClientIpAddress,
            envelope.UserAgent,
            context.CorrelationId,
            context.CausationId,
            metadata.IdempotencyKey));
    }

    private static string AccountAudit(CashAccountRow row) => JsonSerializer.Serialize(new
    {
        row.Id,
        version = VersionText(row.Version),
        status = StatusOf(row.Status).ToString(),
        row.CurrencyId,
        row.DisplayName,
        row.ProposedBy,
        row.DecidedBy,
        row.RejectionReason,
        row.ChangeKind,
        row.ChangeStatus,
        row.ChangeProposedBy,
        row.ChangeDecidedBy,
        row.ChangeRejectionReason,
    }, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static CashAccountCommandResult Succeeded(FinanceContext context, CashAccountRow row) =>
        new CashAccountCommandResult(CommandOutcome.Succeeded, View(row), IsReplay: false, context.CorrelationId, []);

    private static bool IsCanonical(string? value) =>
        !string.IsNullOrWhiteSpace(value) && string.Equals(value, value.Trim(), StringComparison.Ordinal);

    private static ValidationIssue Issue(string field, string code) => new ValidationIssue(field, code);

    private static CashAccountCommandResult Refused(FinanceContext context, CommandOutcome outcome, params ValidationIssue[] issues) =>
        new CashAccountCommandResult(outcome, null, IsReplay: false, context.CorrelationId, issues);
}

/// <summary>
/// The ADR-009 envelopes of the cash-account master's writes: a proposal with the roles that granted
/// <c>finance.cash-account.propose</c>; an approval or a rejection with those of
/// <c>finance.cash-account.approve</c>; a passivation or reactivation step with those of its own
/// <c>finance.cash-account.passivation.*</c> / <c>finance.cash-account.reactivation.*</c> permission.
/// </summary>
public sealed record FinanceCashAccountEnvelopes(FinanceAuditEnvelope Propose, FinanceAuditEnvelope Approve,
    FinanceAuditEnvelope ProposePassivation, FinanceAuditEnvelope ApprovePassivation,
    FinanceAuditEnvelope ProposeReactivation, FinanceAuditEnvelope ApproveReactivation);

/// <summary>
/// The only balance reading there is today: the system has no cash movement, so no cash account can hold
/// a balance and every account reads zero. It reads nothing and decides nothing else. The slice that adds
/// cash movements registers its own <see cref="IFinanceCashAccountBalanceReader"/> instead.
/// </summary>
public sealed class NoCashMovementBalanceReader : IFinanceCashAccountBalanceReader
{
    public Task<CashAccountBalanceState> ReadAsync(Guid companyId, Guid cashAccountId, CancellationToken cancellationToken) =>
        Task.FromResult(CashAccountBalanceState.Zero);
}
