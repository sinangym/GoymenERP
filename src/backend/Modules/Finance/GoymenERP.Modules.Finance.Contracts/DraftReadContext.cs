using System.Globalization;
using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Finance.Contracts;

public static class FinanceMoneyOperations
{
    // Technical Settings lookup key. It does not select scale, currency, grant or period policy.
    public const string ManualBankReceiptV1 = "finance.manual-bank-receipt.v1";
    public const string ManualBankPaymentV1 = "finance.manual-bank-payment.v1";
    public const string CashTransferV1 = "finance.cash-transfer.v1";
    // FNS-D48/FNS-D55: the expense payment reads its own Settings money profile row, never the manual bank payment's.
    public const string ExpensePaymentV1 = "finance.expense-payment.v1";
}

// E-35: TreasuryKind null or Bank reads a bank account; Cash reads an approved cash account (FNS-D206).
public sealed record DraftReadContextRequest(Guid TreasuryAccountId, Guid PartyId,
    Guid CompanyAccountId, DateOnly OccurredOn, FinanceTreasuryAccountKindV1? TreasuryKind = null);
public sealed record DraftPartyLabel(Guid PartyId, Guid CompanyAccountId, string Code,
    string LegalName, string? TradeName, string PartyVersion, string CompanyAccountVersion);
public sealed record DraftEffectiveProfile(ProfileReference Reference, int Scale,
    DateOnly EffectiveFrom, DateOnly? EffectiveThrough);
public sealed record DraftCurrencyContext(Guid CurrencyId, string DisplayCode, DraftEffectiveProfile Profile);
// A preparation read response has no amount, balance, write permission or source identity.
// E-35: a cash context carries TreasuryKind Cash and the approved cash account's id, currency, name and version in
// BankAccount (the treasury account member of this V1 shape); a bank context omits TreasuryKind, so its JSON is unchanged.
public sealed record DraftReadContextView(Guid CompanyId, DateOnly OccurredOn,
    BankAccountView BankAccount, DraftCurrencyContext Currency, DraftPartyLabel Party,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] FinanceTreasuryAccountKindV1? TreasuryKind = null);
public enum DraftReadOutcome { Found, InvalidRequest, Denied, NotFound, Unavailable }
public sealed record DraftReadContextResult(DraftReadOutcome Outcome, DraftReadContextView? Resource, string? Code);

/// <summary>
/// Composes owner reads only. Host supplies an accepted operation mapping; null remains unavailable.
/// The authenticated company and actor are derived from server context, never request data.
/// Read permission does not authorize DraftSave, Record or Reverse.
/// </summary>
public sealed class DraftReadContextReader(ICompanyContext companyContext, ICurrentUser currentUser,
    IFinancePermissionPort permissions, IFinanceBankAccountReader banks,
    IFinancePartyAccountPort parties, ISettingsPrerequisiteProvider settings,
    IFinanceCashAccountMaster? cashAccounts = null)
{
    public async Task<DraftReadContextResult> GetAsync(DraftReadContextRequest request,
        string? acceptedMoneyOperation, string correlationId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!HasCompanyAccess()) return Fail(DraftReadOutcome.Denied);
        var context = new FinanceContext(companyContext.CompanyId, currentUser.UserId!, correlationId, null);
        if (request.TreasuryKind is { } kind && !Enum.IsDefined(kind))
            return Fail(DraftReadOutcome.InvalidRequest, "finance_draft_context_invalid");
        var cash = request.TreasuryKind == FinanceTreasuryAccountKindV1.Cash;
        // A cash context is read under the cash account read authority, a bank context under the bank one.
        var readAction = cash ? FinanceAction.ReadCashAccounts : FinanceAction.ReadBankAccounts;
        var permission = await permissions.CheckAsync(context, readAction, null, cancellationToken);
        if (permission != PermissionDecision.Allowed) return PermissionFailure(permission);
        // The permission check is itself an await: the first owner is only invoked for the
        // company/actor that decision was made for.
        if (!SameContext(context)) return Fail(DraftReadOutcome.Denied);
        if (request.TreasuryAccountId == Guid.Empty || request.PartyId == Guid.Empty ||
            request.CompanyAccountId == Guid.Empty)
            return Fail(DraftReadOutcome.InvalidRequest, "finance_draft_context_invalid");
        if (string.IsNullOrWhiteSpace(acceptedMoneyOperation))
            return Fail(DraftReadOutcome.Unavailable, "finance_operation_mapping_unavailable");

        // Every owner await is followed by a fresh company/actor/permission fence BEFORE any
        // outcome derived from it (success, failure or exception) is returned and before the next
        // owner is invoked. Otherwise a pending call can leak NotFound-versus-Unavailable, or reach
        // another owner, under an authorization snapshot that is no longer current.
        ReadResult<BankAccountView> bankResult;
        try
        {
            bankResult = cash
                ? await CashAccountAsync(context, request.TreasuryAccountId, cancellationToken)
                : await banks.GetAuthorizedAsync(context, request.TreasuryAccountId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (await FenceAsync(context, readAction, cancellationToken) is { } fenced) return fenced;
            throw;
        }
        if (await FenceAsync(context, readAction, cancellationToken) is { } afterBank) return afterBank;
        if (bankResult.Outcome == ReadOutcome.Denied) return Fail(DraftReadOutcome.Denied);
        if (bankResult.Outcome == ReadOutcome.NotFound) return Fail(DraftReadOutcome.NotFound);
        if (bankResult.Outcome != ReadOutcome.Found || bankResult.Resource is not { } bank)
            return Fail(DraftReadOutcome.Unavailable, "finance_bank_source_unavailable");
        if (bank.Id != request.TreasuryAccountId || bank.CompanyId != context.CompanyId ||
            bank.CurrencyId == Guid.Empty || !bank.IsActive || !bank.IsUsableForReceipt)
            return Fail(DraftReadOutcome.NotFound);
        if (string.IsNullOrWhiteSpace(bank.DisplayName) || string.IsNullOrWhiteSpace(bank.Version))
            return Fail(DraftReadOutcome.Unavailable, "finance_bank_source_invalid");

        ReadResult<PartyAccountEligibility> partyResult;
        try
        {
            partyResult = await parties.GetAuthorizedAsync(context, request.PartyId, request.CompanyAccountId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (await FenceAsync(context, readAction, cancellationToken) is { } fenced) return fenced;
            throw;
        }
        if (await FenceAsync(context, readAction, cancellationToken) is { } afterParty) return afterParty;
        if (partyResult.Outcome == ReadOutcome.Denied) return Fail(DraftReadOutcome.Denied);
        if (partyResult.Outcome == ReadOutcome.NotFound) return Fail(DraftReadOutcome.NotFound);
        if (partyResult.Outcome != ReadOutcome.Found || partyResult.Resource is not { } party)
            return Fail(DraftReadOutcome.Unavailable, "finance_party_source_unavailable");
        // No role-bit requirement: the owner adapter may return an active roles0 account.
        if (party.PartyId != request.PartyId || party.CompanyAccountId != request.CompanyAccountId ||
            party.CompanyId != context.CompanyId || !party.IsActive || !party.IsPartyActive)
            return Fail(DraftReadOutcome.NotFound);
        if (party.Label is not { } label || label.PartyId != party.PartyId || label.CompanyAccountId != party.CompanyAccountId ||
            string.IsNullOrWhiteSpace(label.Code) || string.IsNullOrWhiteSpace(label.LegalName) ||
            string.IsNullOrWhiteSpace(label.PartyVersion) || string.IsNullOrWhiteSpace(label.CompanyAccountVersion))
            return Fail(DraftReadOutcome.Unavailable, "finance_party_source_invalid");

        MoneyProfileV1 profile;
        try
        {
            profile = await settings.GetMoneyProfileAsync(bank.CurrencyId, acceptedMoneyOperation,
                request.OccurredOn, cancellationToken);
        }
        catch (SettingsPrerequisiteException exception)
        {
            if (await FenceAsync(context, readAction, cancellationToken) is { } fenced) return fenced;
            return exception.Code == "settings_access_denied"
                ? Fail(DraftReadOutcome.Denied)
                : Fail(DraftReadOutcome.Unavailable, exception.Code);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            if (await FenceAsync(context, readAction, cancellationToken) is { } fenced) return fenced;
            throw;
        }
        // This fence is also the final disclosure check: nothing below awaits again.
        if (await FenceAsync(context, readAction, cancellationToken) is { } afterSettings) return afterSettings;
        if (profile is null || profile.Profile is null || profile.Profile.ProfileId == Guid.Empty ||
            profile.Profile.Version <= 0 || profile.CompanyId != context.CompanyId ||
            profile.CurrencyId != bank.CurrencyId || profile.Operation != acceptedMoneyOperation ||
            !profile.IsActive || profile.Scale < 0 || string.IsNullOrWhiteSpace(profile.CurrencyCode) ||
            request.OccurredOn < profile.EffectiveFrom ||
            (profile.EffectiveThrough is { } through && request.OccurredOn > through))
            return Fail(DraftReadOutcome.Unavailable, "settings_profile_invalid");

        return new(DraftReadOutcome.Found, new(context.CompanyId, request.OccurredOn, bank,
            new(bank.CurrencyId, profile.CurrencyCode,
                new(new(profile.Profile.ProfileId.ToString("D"), profile.Profile.Version.ToString(CultureInfo.InvariantCulture)),
                    profile.Scale, profile.EffectiveFrom, profile.EffectiveThrough)),
            label, cash ? FinanceTreasuryAccountKindV1.Cash : null), null);
    }

    /// <summary>
    /// E-35: the cash account through its owner's read. Only an approved, active account with no pending passivation can
    /// take a receipt (the same rule as the receipt's own DraftSave and Record); any other account is found but reads as not
    /// usable (<c>IsActive</c> / <c>IsUsableForReceipt</c> false), and DraftSave and Record refuse it again. A host without the
    /// cash owner is unavailable, never a fabricated account.
    /// </summary>
    private async Task<ReadResult<BankAccountView>> CashAccountAsync(FinanceContext context, Guid accountId,
        CancellationToken cancellationToken)
    {
        if (cashAccounts is null) return new(ReadOutcome.Unavailable, null);
        var read = await cashAccounts.GetAsync(context, accountId, cancellationToken);
        if (read.Outcome != ReadOutcome.Found || read.Resource is not { } account) return new(read.Outcome, null);
        var usable = account.Status == CashAccountStatus.Approved && account.IsActive
            && account.PendingChange != CashAccountStateChange.Passivation;
        return new(ReadOutcome.Found, new BankAccountView(account.Id, account.CompanyId, account.CurrencyId,
            account.DisplayName, usable, usable, account.Version));
    }

    private bool HasCompanyAccess() => currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId) &&
        companyContext.IsResolved && companyContext.CompanyId != Guid.Empty && currentUser.CanAccessCompany(companyContext.CompanyId);
    private bool SameContext(FinanceContext context) => HasCompanyAccess() &&
        companyContext.CompanyId == context.CompanyId && currentUser.UserId == context.ActorId;

    /// <summary>
    /// Current company/actor plus a fresh Finance read decision. Returns the terminal result to use
    /// instead of anything derived from the preceding owner await, or null when access is still current.
    /// A context change is Denied; a permission port that cannot answer stays its own Unavailable
    /// code and never the owner's stale outcome.
    /// </summary>
    private async Task<DraftReadContextResult?> FenceAsync(FinanceContext context, FinanceAction readAction,
        CancellationToken cancellationToken)
    {
        if (!SameContext(context)) return Fail(DraftReadOutcome.Denied);
        var permission = await permissions.CheckAsync(context, readAction, null, cancellationToken);
        if (permission != PermissionDecision.Allowed) return PermissionFailure(permission);
        return SameContext(context) ? null : Fail(DraftReadOutcome.Denied);
    }
    private static DraftReadContextResult PermissionFailure(PermissionDecision permission) => permission == PermissionDecision.Denied
        ? Fail(DraftReadOutcome.Denied)
        : Fail(DraftReadOutcome.Unavailable, "finance_read_mapping_unavailable");
    private static DraftReadContextResult Fail(DraftReadOutcome outcome, string? code = null) => new(outcome, null, code);
}

// Concrete unavailable adapters never provide a fabricated account or grant.
public sealed class UnavailableFinancePermissionPort : IFinancePermissionPort
{
    public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(PermissionDecision.Unavailable);
    }
}

public sealed class UnavailableFinanceBankAccountReader(ICompanyContext companyContext, ICurrentUser currentUser)
    : IFinanceBankAccountReader
{
    public Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context, CancellationToken cancellationToken) =>
        Unavailable<BankAccountPage>(context, cancellationToken);
    public Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId, CancellationToken cancellationToken) =>
        Unavailable<BankAccountView>(context, cancellationToken);
    private Task<ReadResult<T>> Unavailable<T>(FinanceContext context, CancellationToken cancellationToken) where T : class
    {
        cancellationToken.ThrowIfCancellationRequested();
        var allowed = currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId) &&
            currentUser.UserId == context.ActorId && companyContext.IsResolved &&
            companyContext.CompanyId != Guid.Empty && companyContext.CompanyId == context.CompanyId &&
            currentUser.CanAccessCompany(context.CompanyId);
        return Task.FromResult(new ReadResult<T>(allowed ? ReadOutcome.Unavailable : ReadOutcome.Denied, null));
    }
}
