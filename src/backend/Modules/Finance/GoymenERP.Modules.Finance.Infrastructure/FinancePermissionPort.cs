using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// The real <see cref="IFinancePermissionPort"/> (FIN-T04b): every check is a FRESH measurement
/// through <see cref="IErpAuthorityRevalidationService"/> (#276), so a grant revoked while a request
/// is in flight is seen at the services' next fence, replay included.
/// <list type="bullet">
/// <item><b>Allowed</b> only for the server-resolved company and actor of the request, a granted and
/// company-wide scope (the names are CompanyWideOnly: Finance records have no site dimension).</item>
/// <item><b>Denied</b> when the grant is missing or narrower, or the context is not the request's.</item>
/// <item><b>Unavailable</b> when the action has no name (only the unpublished legacy direct Reverse; FIN-T06
/// proposal/approval actions have distinct declared names) or
/// the name is not registered centrally. Record left this branch when
/// <c>finance.manual-receipt.record</c> was registered: its name is now known, so it is MEASURED, and an
/// actor without the grant is Denied. The branch itself remains for Reverse and for any future name the
/// registry does not carry yet — an unmapped action is not reported as a refusal: "I cannot tell" must not
/// look like "you may not".</item>
/// </list>
/// The role codes of each action's latest allowed measurement are kept for the ADR-009 audit
/// envelope (<see cref="RoleCodesOf"/>): a save is audited with the roles that granted the save.
/// </summary>
public sealed class FinancePermissionPort(
    IErpAuthorityRevalidationService authority,
    ICompanyContext companyContext,
    ICurrentUser currentUser) : IFinancePermissionPort
{
    private readonly Dictionary<FinanceAction, IReadOnlyCollection<string>> _roleCodes =
        new Dictionary<FinanceAction, IReadOnlyCollection<string>>();

    /// <summary>
    /// A live view of the role codes behind the latest allowed decision for <paramref name="action"/>
    /// in this request; empty until one is allowed. Read when the audit event is written, after the
    /// services' fences.
    /// </summary>
    public IReadOnlyCollection<string> RoleCodesOf(FinanceAction action) => new RoleCodesView(this, action);

    public static string? NameOf(FinanceAction action) => action switch
    {
        FinanceAction.SaveDraft => FinancePermissionNames.DraftSave,
        FinanceAction.ReadSources => FinancePermissionNames.DraftRead,
        FinanceAction.ReadAmount => FinancePermissionNames.AmountRead,
        FinanceAction.Record => FinancePermissionNames.Record,
        FinanceAction.ProposeReversal => FinancePermissionNames.ReversePropose,
        FinanceAction.ApproveReversal => FinancePermissionNames.ReverseApprove,
        // E-35 / FNS-D210: the approval after record (registered, granted to nobody).
        FinanceAction.ApproveRecordedReceipt => FinancePermissionNames.ReceiptApprove,
        FinanceAction.WriteAllocation => FinancePermissionNames.AllocationWrite,
        FinanceAction.ReadAllocation => FinancePermissionNames.AllocationRead,
        // FI04 has independent metadata and amount disclosures. These declarations grant nothing; until the
        // central registry knows each name, CheckAsync deliberately returns Unavailable rather than inferring a role.
        FinanceAction.ReadOpenItems => FinancePermissionNames.OpenItemRead,
        FinanceAction.ReadOpenItemAmount => FinancePermissionNames.OpenItemAmountRead,
        FinanceAction.ReadBankAccounts => ErpPermissions.FinanceBankAccountRead,
        FinanceAction.ProposeBankAccount => ErpPermissions.FinanceBankAccountPropose,
        FinanceAction.ApproveBankAccount => ErpPermissions.FinanceBankAccountApprove,
        // D4: the same Ö4 names, deliberately. The IBAN change re-enters the EXISTING dual control, so
        // whoever may propose a card may propose its IBAN change and whoever may approve one may
        // approve the other. A new name here would be a grant nobody decided.
        FinanceAction.ProposeBankAccountIbanChange => ErpPermissions.FinanceBankAccountPropose,
        FinanceAction.ApproveBankAccountIbanChange => ErpPermissions.FinanceBankAccountApprove,
        // YOL-D118 (SINAN-CEVAP #1189 7660186861 item 3): whoever may propose a bank account gives or changes its
        // code directly, without Ö4. The existing name, deliberately; a new one would be a grant nobody decided.
        FinanceAction.SetBankAccountCode => ErpPermissions.FinanceBankAccountPropose,
        FinanceAction.SaveManualBankPaymentDraft => FinancePermissionNames.ManualBankPaymentDraftSave,
        FinanceAction.ReadManualBankPayments => FinancePermissionNames.ManualBankPaymentDraftRead,
        FinanceAction.ApproveManualBankPayment => FinancePermissionNames.ManualBankPaymentApprove,
        FinanceAction.RecordManualBankPayment => FinancePermissionNames.ManualBankPaymentRecord,
        FinanceAction.SaveExpensePaymentDraft => FinancePermissionNames.ExpensePaymentDraftSave,
        FinanceAction.ReadExpensePayments => FinancePermissionNames.ExpensePaymentDraftRead,
        FinanceAction.ApproveExpensePayment => FinancePermissionNames.ExpensePaymentApprove,
        FinanceAction.RecordExpensePayment => FinancePermissionNames.ExpensePaymentRecord,
        // FNS-D24: the transfer's own names; Unavailable (503) until the central registry knows them.
        FinanceAction.ReadCashTransfers => FinancePermissionNames.CashTransferRead,
        FinanceAction.CommitCashTransfer => FinancePermissionNames.CashTransferCommit,
        // FNS-D208/D210: the approval after record (registered, granted to nobody).
        FinanceAction.ApproveRecordedCashTransfer => FinancePermissionNames.CashTransferApprove,
        // API-23: the payment reversal's own names; Unavailable (503) until the central registry knows them.
        FinanceAction.ProposePaymentReversal => FinancePermissionNames.PaymentReversePropose,
        FinanceAction.ApprovePaymentReversal => FinancePermissionNames.PaymentReverseApprove,
        // DEC-FIN-016 first release: the portfolio's own names (FinancePermissionNames). Until the central registry
        // knows them the port answers Unavailable (503) — "cannot tell", never a refusal.
        FinanceAction.ReadCustomerInstruments => FinancePermissionNames.CustomerInstrumentRead,
        FinanceAction.ReadCustomerInstrumentAmount => FinancePermissionNames.CustomerInstrumentAmountRead,
        FinanceAction.ReceiveCustomerInstrument => FinancePermissionNames.CustomerInstrumentReceive,
        FinanceAction.ChangeCustomerInstrumentStatus => FinancePermissionNames.CustomerInstrumentStatusChange,
        FinanceAction.CollectCustomerInstrument => FinancePermissionNames.CustomerInstrumentCollect,
        FinanceAction.EndorseCustomerInstrument => FinancePermissionNames.CustomerInstrumentEndorse,
        // P2-f1b: the given instrument register's own names, registered centrally (company-wide; not Critical; no grant).
        FinanceAction.ReadGivenInstruments => FinancePermissionNames.GivenInstrumentRead,
        FinanceAction.ReadGivenInstrumentAmount => FinancePermissionNames.GivenInstrumentAmountRead,
        FinanceAction.IssueGivenInstrument => FinancePermissionNames.GivenInstrumentIssue,
        FinanceAction.PayGivenInstrument => FinancePermissionNames.GivenInstrumentPay,
        FinanceAction.ChangeGivenInstrumentStatus => FinancePermissionNames.GivenInstrumentStatusChange,
        // The party ledger's own names; Unavailable (503) until the central registry knows them.
        FinanceAction.ReadPartyLedger => FinancePermissionNames.PartyLedgerRead,
        FinanceAction.ReadPartyLedgerAmount => FinancePermissionNames.PartyLedgerAmountRead,
        // API-30: the cash account master's own names, registered centrally (company-wide; propose and approve Critical; no grant).
        FinanceAction.ReadCashAccounts => ErpPermissions.FinanceCashAccountRead,
        FinanceAction.ProposeCashAccount => ErpPermissions.FinanceCashAccountPropose,
        FinanceAction.ApproveCashAccount => ErpPermissions.FinanceCashAccountApprove,
        FinanceAction.ProposeCashAccountPassivation => ErpPermissions.FinanceCashAccountPassivationPropose,
        FinanceAction.ApproveCashAccountPassivation => ErpPermissions.FinanceCashAccountPassivationApprove,
        FinanceAction.ProposeCashAccountReactivation => ErpPermissions.FinanceCashAccountReactivationPropose,
        FinanceAction.ApproveCashAccountReactivation => ErpPermissions.FinanceCashAccountReactivationApprove,
        // API-85a: the credit limit master's own names, registered centrally (company-wide; only approve Critical, FNS-D46; no grant).
        FinanceAction.ReadCreditLimits => ErpPermissions.FinanceCreditLimitsRead,
        FinanceAction.ProposeCreditLimit => ErpPermissions.FinanceCreditLimitsPropose,
        FinanceAction.ApproveCreditLimit => ErpPermissions.FinanceCreditLimitsApprove,
        // API-85b: the customer collateral's own names, registered centrally (company-wide; not Critical; no grant).
        FinanceAction.ReadCollaterals => ErpPermissions.FinanceCollateralsRead,
        FinanceAction.RecordCollateral => ErpPermissions.FinanceCollateralsRecord,
        // FIN-S9 (FNS-D23): the opening balance's own names (company-wide; not Critical; no grant).
        FinanceAction.ReadOpeningBalances => ErpPermissions.FinanceOpeningBalancesRead,
        FinanceAction.ProposeOpeningBalance => ErpPermissions.FinanceOpeningBalancesPropose,
        FinanceAction.ApproveOpeningBalance => ErpPermissions.FinanceOpeningBalancesApprove,
        // FIN-SC47 (FNS-D88): the credit account's own names (company-wide; not Critical; no grant).
        FinanceAction.ReadCredits => ErpPermissions.FinanceCreditsRead,
        FinanceAction.ProposeCredit => ErpPermissions.FinanceCreditsPropose,
        FinanceAction.ApproveCredit => ErpPermissions.FinanceCreditsApprove,
        FinanceAction.RecordPartyBalanceTransfer => FinancePartyBalanceTransferPermissionsV1.Record,
        // İP-15 / FNS-D142: the expense claim (registered, granted to nobody).
        FinanceAction.SubmitOwnExpenseClaim => FinanceExpenseClaimPermissionsV1.SubmitOwn,
        FinanceAction.ManageExpenseClaims => FinanceExpenseClaimPermissionsV1.Manage,
        FinanceAction.ApproveExpenseClaim => FinanceExpenseClaimPermissionsV1.Approve,
        // FX-F (FNS-D157/D144): the party offset's own names (company-wide; not Critical; no grant).
        FinanceAction.ProposePartyOffset => FinancePartyOffsetPermissionsV1.Propose,
        FinanceAction.ApprovePartyOffset => FinancePartyOffsetPermissionsV1.Approve,
        FinanceAction.LinkSupplierAdvance => FinanceSupplierAdvancePermissionsV1.Link,
        FinanceAction.ApproveSupplierAdvanceOffset => FinanceSupplierAdvancePermissionsV1.ApproveOffset,
        // FNS-D201 (E-41): the DBS names (company-wide; not Critical; no grant).
        FinanceAction.ReadDbs => FinanceDbsPermissionsV1.Read,
        FinanceAction.ProposeDbs => FinanceDbsPermissionsV1.Propose,
        FinanceAction.ApproveDbs => FinanceDbsPermissionsV1.Approve,
        // FNS-D201 (E-42): the company card names (company-wide; not Critical; no grant).
        FinanceAction.ReadCompanyCards => FinanceCompanyCardPermissionsV1.Read,
        FinanceAction.ProposeCompanyCard => FinanceCompanyCardPermissionsV1.Propose,
        FinanceAction.ApproveCompanyCard => FinanceCompanyCardPermissionsV1.Approve,
        FinanceAction.RecordCompanyCard => FinanceCompanyCardPermissionsV1.Record,
        // WP12 (FNS-D13/D52): the statement import's own names, registered centrally (company-wide; not Critical; no grant).
        FinanceAction.ImportBankStatement => FinanceBankStatementPermissionsV1.Import,
        FinanceAction.ReadBankStatements => FinanceBankStatementPermissionsV1.Read,
        FinanceAction.MatchBankStatement => FinanceBankStatementPermissionsV1.Match,
        // AI-D43 (WP-A3c): the ledger balance's own name, registered centrally (company-wide; not Critical; no grant).
        FinanceAction.ReadTreasuryBalances => FinancePermissionNames.TreasuryBalanceRead,
        _ => null,
    };

    public async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsRequestContext(context))
        {
            return PermissionDecision.Denied;
        }

        if (NameOf(action) is not { } name || !ErpPermissions.IsKnown(name))
        {
            return PermissionDecision.Unavailable;
        }

        var scope = await authority.RevalidatePermissionScopeAsync(name, context.CompanyId, cancellationToken);
        if (!scope.IsGranted || !scope.IsCompanyWide || !IsRequestContext(context))
        {
            return PermissionDecision.Denied;
        }

        _roleCodes[action] = [.. scope.RoleCodes.Order(StringComparer.Ordinal)];
        return PermissionDecision.Allowed;
    }

    public async Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();
        _roleCodes.Remove(FinanceAction.ReadOpenItems); _roleCodes.Remove(FinanceAction.ReadOpenItemAmount);
        FinanceOpenItemReadAuthorityV1 Denied() => new(context.CompanyId, context.ActorId, PermissionDecision.Denied, PermissionDecision.Denied);
        if (!IsRequestContext(context)) return Denied();
        var read = NameOf(FinanceAction.ReadOpenItems); var amount = NameOf(FinanceAction.ReadOpenItemAmount);
        if (read is null || amount is null || !ErpPermissions.IsKnown(read) || !ErpPermissions.IsKnown(amount)) return null;
        AuthorityRevalidationBatch? image;
        try { image = await authority.RevalidatePermissionScopesAsync([read, amount], context.CompanyId, cancellationToken); }
        catch (Exception error) when (error is not OperationCanceledException)
        { cancellationToken.ThrowIfCancellationRequested(); return null; }
        cancellationToken.ThrowIfCancellationRequested();
        if (!IsRequestContext(context)) return Denied();
        if (image is { IsDenied: true } && image.CompanyId == context.CompanyId) return Denied();
        if (image is null || image.IsDenied || image.CompanyId != context.CompanyId || image.ActorId != context.ActorId
            || image.Snapshot is null || image.Snapshot.PermissionScopes.Count != 2
            || !image.Snapshot.PermissionScopes.TryGetValue(read, out var readScope)
            || !image.Snapshot.PermissionScopes.TryGetValue(amount, out var amountScope)) return null;
        if (!image.Snapshot.AllowedCompanyIds.Contains(context.CompanyId)) return Denied();
        var readAllowed = readScope.IsGranted && readScope.IsCompanyWide;
        var amountAllowed = amountScope.IsGranted && amountScope.IsCompanyWide;
        if (readAllowed) _roleCodes[FinanceAction.ReadOpenItems] = [.. readScope.RoleCodes.Order(StringComparer.Ordinal)];
        if (amountAllowed) _roleCodes[FinanceAction.ReadOpenItemAmount] = [.. amountScope.RoleCodes.Order(StringComparer.Ordinal)];
        return new(context.CompanyId, context.ActorId, readAllowed ? PermissionDecision.Allowed : PermissionDecision.Denied,
            amountAllowed ? PermissionDecision.Allowed : PermissionDecision.Denied);
    }

    private IReadOnlyCollection<string> Current(FinanceAction action) =>
        _roleCodes.TryGetValue(action, out var codes) ? codes : [];

    private sealed class RoleCodesView(FinancePermissionPort port, FinanceAction action) : IReadOnlyCollection<string>
    {
        public int Count => port.Current(action).Count;

        public IEnumerator<string> GetEnumerator() => port.Current(action).GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private bool IsRequestContext(FinanceContext context) =>
        currentUser.IsAuthenticated && !string.IsNullOrWhiteSpace(currentUser.UserId)
        && string.Equals(currentUser.UserId, context.ActorId, StringComparison.Ordinal)
        && companyContext.IsResolved && companyContext.CompanyId != Guid.Empty
        && companyContext.CompanyId == context.CompanyId && currentUser.CanAccessCompany(context.CompanyId);
}
