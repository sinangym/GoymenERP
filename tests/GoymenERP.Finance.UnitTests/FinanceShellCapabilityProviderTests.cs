using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Shell;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// FIN-UI-1's shell declarations: F-02 and F-04's routes and the approval control, exactly as mapped,
/// every one PUBLISHED by the FIN-UI-1c flip after the FIN-01 browser acceptance (#332). The host
/// registry's own rules are proven where the host registers it.
/// </summary>
public sealed class FinanceShellCapabilityProviderTests
{
    [Fact]
    public void The_DBS_workspace_is_one_route_with_propose_and_approve_controls_under_the_existing_names()
    {
        var byId = new FinanceShellCapabilityProvider().GetDeclarations().ToDictionary(row => row.CapabilityId, StringComparer.Ordinal);
        string[] read = [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead];
        var route = byId[FinanceShellCapabilityProvider.DbsCapabilityId];
        Assert.Equal(("/finans/dbs", "F-41-DBS", (string?)null, true), (route.RoutePath, route.ScreenId, route.ParentCapabilityId, route.ImplementationAvailable));
        Assert.Equal(read, route.RequiredPermissions);
        Assert.Equal([.. read, ErpPermissions.FinanceDbsPropose], byId[FinanceShellCapabilityProvider.DbsProposeCapabilityId].RequiredPermissions);
        Assert.Equal([.. read, ErpPermissions.FinanceDbsApprove], byId[FinanceShellCapabilityProvider.DbsApproveCapabilityId].RequiredPermissions);
        Assert.Equal(FinanceShellCapabilityProvider.DbsCapabilityId, byId[FinanceShellCapabilityProvider.DbsApproveCapabilityId].ParentCapabilityId);
    }

    [Fact]
    public void Existing_declarations_remain_published_and_the_remaining_source_work_stays_staged()
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();

        Assert.Equal(94, declarations.Count);
        Assert.All(declarations, declaration => Assert.Equal(
            !declaration.CapabilityId.StartsWith("finance.official-sales-invoices.", StringComparison.Ordinal)
            && declaration.CapabilityId != FinanceShellCapabilityProvider.PartyBalanceTransferCapabilityId
            && !declaration.CapabilityId.StartsWith("finance.cash-exchange-book-values.", StringComparison.Ordinal), declaration.ImplementationAvailable));
    }

    [Fact]
    public void Credit_purpose_uses_only_the_native_approve_name_and_the_published_credit_workspace_grants_nothing_new()
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        var purpose = Assert.Single(declarations, row => row.CapabilityId == "finance.credit-account.work-decision");
        Assert.Null(purpose.ParentCapabilityId); Assert.True(purpose.ImplementationAvailable);
        Assert.Equal([ErpPermissions.FinanceCreditsApprove], purpose.RequiredPermissions);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, purpose.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, purpose.ScopeRequirement);
        // 1.41 (Q-04, YOL-D93): the credit workspace is published under the existing credit names only.
        Assert.All(declarations.Where(row => row.CapabilityId.StartsWith("finance.credits.", StringComparison.Ordinal)), row =>
        {
            Assert.True(row.ImplementationAvailable);
            Assert.Contains(ErpPermissions.FinanceCreditsRead, row.RequiredPermissions);
            Assert.All(row.RequiredPermissions, name => Assert.StartsWith("finance.credits.", name, StringComparison.Ordinal));
        });
    }

    [Theory]
    [InlineData("finance.credit-movement.work-decision", ErpPermissions.FinanceCreditsApprove)]
    [InlineData("finance.cash-exchange-book-value.work-decision", CashExchangeBookValuePermissionsV1.Approve)]
    [InlineData("finance.bank-credit-limit.work-decision", ErpPermissions.FinanceCreditsApprove)]
    [InlineData("finance.opening-balance.work-decision", ErpPermissions.FinanceOpeningBalancesApprove)]
    [InlineData("finance.opening-balance-reversal.work-decision", ErpPermissions.FinanceOpeningBalancesApprove)]
    public void Native_bank_and_opening_purposes_require_only_the_existing_company_wide_decision_permission(string capability, string permission)
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        var purpose = Assert.Single(declarations, row => row.CapabilityId == capability);
        Assert.True(purpose.ImplementationAvailable); Assert.Null(purpose.ParentCapabilityId);
        Assert.Equal([permission], purpose.RequiredPermissions);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, purpose.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, purpose.ScopeRequirement);
        // 1.41 (Q-04, YOL-D93): the credit workspace is published under the existing credit names only.
        Assert.All(declarations.Where(row => row.CapabilityId.StartsWith("finance.credits.", StringComparison.Ordinal)), row =>
        {
            Assert.True(row.ImplementationAvailable);
            Assert.Contains(ErpPermissions.FinanceCreditsRead, row.RequiredPermissions);
            Assert.All(row.RequiredPermissions, name => Assert.StartsWith("finance.credits.", name, StringComparison.Ordinal));
        });
        Assert.Equal([ErpPermissions.FinanceOpeningBalancesRead], Assert.Single(declarations, row => row.CapabilityId == "finance.opening-balances.list").RequiredPermissions);
    }

    [Fact]
    public void The_routes_screens_and_permissions_are_the_cards()
    {
        var provider = new FinanceShellCapabilityProvider();
        var byId = provider.GetDeclarations().ToDictionary(declaration => declaration.CapabilityId, StringComparer.Ordinal);

        Assert.Equal("CHATGPT-BUSINESS/FINANCE", provider.Owner);
        Assert.Equal("1.46", provider.ContractVersion);
        (string Capability, string Route, string Path, string Screen, ShellCapabilityRoutePrecedence Precedence, string[] Permissions)[] expected =
        [
            ("finance.credit-movement.work-decision", "finance-credit-movement-work-decision", "/onaylarim/finance.credit-movement.v1/:approvalId", "F-CREDIT-MOVEMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditsApprove]),
            ("finance.cash-exchange-book-value.work-decision", "finance-cash-exchange-book-value-work-decision", "/onaylarim/finance.cash-exchange-book-value.v1/:approvalId", "F-CASH-EXCHANGE-BOOK-VALUE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [CashExchangeBookValuePermissionsV1.Approve]),
            ("finance.bank-credit-limit.work-decision", "finance-bank-credit-limit-work-decision", "/onaylarim/finance.bank-credit-limit.v1/:approvalId", "F-BANK-CREDIT-LIMIT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditsApprove]),
            ("finance.opening-balance.work-decision", "finance-opening-balance-work-decision", "/onaylarim/finance.opening-balance.v1/:approvalId", "F-OPENING-BALANCE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceOpeningBalancesApprove]),
            ("finance.opening-balance-reversal.work-decision", "finance-opening-balance-reversal-work-decision", "/onaylarim/finance.opening-balance-reversal.v1/:approvalId", "F-OPENING-BALANCE-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceOpeningBalancesApprove]),
            ("finance.expense-payment.work-decision", "finance-expense-payment-work-decision", "/onaylarim/finance.expense-payment.v1/:approvalId", "F-EXPENSE-PAYMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ExpensePaymentApprove]),
            ("finance.manual-bank-payment-reversal.work-decision", "finance-manual-bank-payment-reversal-work-decision", "/onaylarim/finance.manual-bank-payment-reversal.v1/:approvalId", "F-MANUAL-BANK-PAYMENT-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.PaymentReverseApprove]),
            ("finance.manual-receipt-reversal.work-decision", "finance-manual-receipt-reversal-work-decision", "/onaylarim/finance.manual-receipt-reversal.v1/:approvalId", "F-MANUAL-RECEIPT-REVERSAL-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ReverseApprove]),
            ("finance.expense-claim.work-decision", "finance-expense-claim-work-decision", "/onaylarim/finance.expense-claim.v1/:approvalId", "F-EXPENSE-CLAIM-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceExpenseClaimsApprove]),
            ("finance.cash-receipt.work-decision", "finance-cash-receipt-work-decision", "/onaylarim/finance.cash-receipt.v1/:approvalId", "F-CASH-RECEIPT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ReceiptApprove]),
            ("finance.recorded-expense-payment.work-decision", "finance-recorded-expense-payment-work-decision", "/onaylarim/finance.recorded-expense-payment.v1/:approvalId", "F-RECORDED-EXPENSE-PAYMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ExpensePaymentApprove]),
            ("finance.cash-transfer.work-decision", "finance-cash-transfer-work-decision", "/onaylarim/finance.cash-transfer.v1/:approvalId", "F-CASH-TRANSFER-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.CashTransferApprove]),
            ("finance.official-sales-invoice.work-decision", "finance-official-sales-invoice-work-decision", "/onaylarim/finance.official-sales-invoice.v1/:approvalId", "F-OFFICIAL-SALES-INVOICE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinanceOfficialSalesInvoicePermissionNamesV1.Approve]),
            ("finance.official-invoice-import.work-decision", "finance-official-invoice-import-work-decision", "/onaylarim/finance.official-invoice-import.v1/:approvalId", "F-OFFICIAL-INVOICE-IMPORT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinanceOfficialInvoiceImportPermissionNamesV1.Approve]),
            ("finance.party-credit-limit.work-decision", "finance-party-credit-limit-work-decision", "/onaylarim/finance.party-credit-limit.v1/:approvalId", "F-PARTY-CREDIT-LIMIT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditLimitsApprove]),
            ("finance.manual-bank-payment.work-decision", "finance-manual-bank-payment-work-decision", "/onaylarim/finance.manual-bank-payment.v1/:approvalId", "F-MANUAL-BANK-PAYMENT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.ManualBankPaymentApprove]),
            ("finance.bank-account-iban-change.work-decision", "finance-bank-account-iban-change-work-decision", "/onaylarim/finance.bank-account-iban-change.v1/:approvalId", "F-BANK-ACCOUNT-IBAN-CHANGE-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceBankAccountApprove]),
            ("finance.bank-account.work-decision", "finance-bank-account-work-decision", "/onaylarim/finance.bank-account.v1/:approvalId", "F-BANK-ACCOUNT-WORK-DECISION",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceBankAccountApprove]),
            ("finance.credit-account.work-decision", "finance.credit-account-work-decision", "/onaylarim/finance.credit-account.v1/:approvalId", "W-FIN-CREDIT-ACCOUNT-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCreditsApprove]),
            ("finance.cash-account.work-decision", "finance.cash-account-work-decision", "/onaylarim/finance.cash-account.v1/:approvalId", "W-FIN-CASH-ACCOUNT-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCashAccountApprove]),
            ("finance.cash-account-passivation.work-decision", "finance.cash-account-passivation-work-decision", "/onaylarim/finance.cash-account-passivation.v1/:approvalId", "W-FIN-CASH-ACCOUNT-PASSIVATION-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCashAccountPassivationApprove]),
            ("finance.cash-account-reactivation.work-decision", "finance.cash-account-reactivation-work-decision", "/onaylarim/finance.cash-account-reactivation.v1/:approvalId", "W-FIN-CASH-ACCOUNT-REACTIVATION-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [ErpPermissions.FinanceCashAccountReactivationApprove]),
            ("finance.cash-exchange-book-values.prepare", "finance.cash-exchange-book-values.prepare", "/finans/doviz-defter-degeri-hazirla", "F-32-EXCHANGE-BOOK-PREPARE",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.AccountingNormalJournalDraftCreate]),
            ("finance.cash-exchange-book-values.approve", "finance.cash-exchange-book-values.approve", "/finans/doviz-defter-degeri-onaylari", "F-32-EXCHANGE-BOOK-APPROVE",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.AccountingNormalJournalDraftApprove]),
            ("finance.bank-statements.read", "finance.bank-statements.read", "/finans/banka-ekstresi", "F-13-BANK-STATEMENT",
                ShellCapabilityRoutePrecedence.Static, [FinanceBankStatementPermissionsV1.Read]),
            ("finance.bank-statements.import", "finance.bank-statements.read", "/finans/banka-ekstresi", "F-13-BANK-STATEMENT",
                ShellCapabilityRoutePrecedence.Static, [FinanceBankStatementPermissionsV1.Read, FinanceBankStatementPermissionsV1.Import]),
            ("finance.bank-statements.match", "finance.bank-statements.read", "/finans/banka-ekstresi", "F-13-BANK-STATEMENT",
                ShellCapabilityRoutePrecedence.Static, [FinanceBankStatementPermissionsV1.Read, FinanceBankStatementPermissionsV1.Match]),
            ("finance.party-balance-transfers.record", "finance.party-balance-transfers.record", "/finans/cari-bakiye-devri", "F-32-PARTY-BALANCE-TRANSFER",
                ShellCapabilityRoutePrecedence.Static, [FinancePartyBalanceTransferPermissionsV1.Record, FinancePermissionNames.PartyLedgerRead,
                    FinancePermissionNames.PartyLedgerAmountRead]),
            ("finance.official-sales-invoices.record", "finance.official-sales-invoices.record", "/finans/resmi-satis-faturalari", "F-005-OFFICIAL",
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialSalesInvoicePermissionNamesV1.Record]),
            ("finance.official-sales-invoices.approve", "finance.official-sales-invoices.approve", "/finans/resmi-satis-faturasi-onaylari", "F-005-OFFICIAL-APPROVAL",
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialSalesInvoicePermissionNamesV1.Approve]),
            ("finance.official-sales-invoices.withdraw", "finance.official-sales-invoices.record", "/finans/resmi-satis-faturalari", "F-005-OFFICIAL",
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialSalesInvoicePermissionNamesV1.Record, FinanceOfficialSalesInvoicePermissionNamesV1.Withdraw]),
            ("finance.credits.workspace", "finance.credits.workspace", "/finans/krediler", "F-47-CREDITS",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCreditsRead]),
            ("finance.credits.propose", "finance.credits.workspace", "/finans/krediler", "F-47-CREDITS",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCreditsRead, ErpPermissions.FinanceCreditsPropose]),
            ("finance.credits.approve", "finance.credits.workspace", "/finans/krediler", "F-47-CREDITS",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCreditsRead, ErpPermissions.FinanceCreditsApprove]),
            ("finance.receipts.list", "finance.receipts", "/finans/tahsilatlar", "F-02", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.DraftRead]),
            ("finance.receipts.draft", "finance.receipts.new", "/finans/tahsilatlar/yeni", "F-02-NEW", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.DraftSave, ErpPermissions.FinanceBankAccountRead]),
            ("finance.receipts.detail", "finance.receipts.detail", "/finans/tahsilatlar/:sourceId", "F-02-DETAIL",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, [FinancePermissionNames.DraftRead]),
            ("finance.receipts.record", "finance.receipts.detail", "/finans/tahsilatlar/:sourceId", "F-02-DETAIL",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.DraftRead, FinancePermissionNames.Record, ErpPermissions.AccountingPeriodsRead]),
            ("finance.receipts.reverse.propose", "finance.receipts.detail", "/finans/tahsilatlar/:sourceId", "F-02-DETAIL",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.DraftRead, FinancePermissionNames.ReversePropose]),
            ("finance.receipts.reverse.approve", "finance.receipts.reversal-approvals", "/finans/ters-kayit-onaylari",
                "F-02-REVERSAL-APPROVAL", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ReverseApprove]),
            ("finance.customer-instruments.list", "finance.customer-instruments.list", "/finans/musteri-cek-senetleri",
                "F-02-INSTRUMENTS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCustomerInstrumentRead]),
            ("finance.given-instruments.list", "finance.given-instruments.list", "/finans/verilen-cek-senetleri",
                "F-02-GIVEN-INSTRUMENTS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceGivenInstrumentRead]),
            ("finance.official-invoice-import.upload", "finance.official-invoice-import.upload",
                "/finans/onayli-fatura-taksit-kaynagi-yukle", "F-02-OFFICIAL-INVOICE-UPLOAD",
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialInvoiceImportPermissionNamesV1.Upload]),
            ("finance.official-invoice-import.approve", "finance.official-invoice-import.approve",
                "/finans/resmi-fatura-aktarim-onaylari", "F-02-OFFICIAL-INVOICE-APPROVALS",
                ShellCapabilityRoutePrecedence.Static, [FinanceOfficialInvoiceImportPermissionNamesV1.Approve]),
            ("finance.bank-accounts.list", "finance.bank-accounts", "/finans/banka-hesaplari", "F-04",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceBankAccountRead]),
            ("finance.bank-accounts.propose", "finance.bank-accounts.new", "/finans/banka-hesaplari/yeni", "F-04-NEW",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceBankAccountPropose]),
            ("finance.bank-accounts.approve", "finance.bank-accounts", "/finans/banka-hesaplari", "F-04",
                ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceBankAccountRead, ErpPermissions.FinanceBankAccountApprove]),
            ("finance.manual-bank-payments.list", "finance.manual-bank-payments.list", "/finans/odemeler",
                "F-02-PAYMENTS", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ManualBankPaymentDraftRead]),
            ("finance.manual-bank-payments.create", "finance.manual-bank-payments.create", "/finans/odemeler/yeni",
                "F-02-PAYMENT-NEW", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ManualBankPaymentDraftSave]),
            ("finance.manual-bank-payments.detail", "finance.manual-bank-payments.detail", "/finans/odemeler/:paymentId",
                "F-02-PAYMENT-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.ManualBankPaymentDraftRead]),
            ("finance.manual-bank-payments.approve", "finance.manual-bank-payments.detail", "/finans/odemeler/:paymentId",
                "F-02-PAYMENT-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.ManualBankPaymentDraftRead, FinancePermissionNames.ManualBankPaymentApprove]),
            ("finance.manual-bank-payments.record", "finance.manual-bank-payments.detail", "/finans/odemeler/:paymentId",
                "F-02-PAYMENT-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.ManualBankPaymentDraftRead, FinancePermissionNames.ManualBankPaymentRecord,
                    ErpPermissions.AccountingPeriodsRead]),
            // API-23: the reversal of a recorded payment is two controls of the payment detail (no new route).
            ("finance.manual-bank-payments.reverse.propose", "finance.manual-bank-payments.detail",
                "/finans/odemeler/:paymentId", "F-02-PAYMENT-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.ManualBankPaymentDraftRead, FinancePermissionNames.PaymentReversePropose]),
            ("finance.manual-bank-payments.reverse.approve", "finance.manual-bank-payments.detail",
                "/finans/odemeler/:paymentId", "F-02-PAYMENT-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.ManualBankPaymentDraftRead, FinancePermissionNames.PaymentReverseApprove,
                    ErpPermissions.AccountingPeriodsRead]),
            // 1.39 (İP-15, FNS-D142): the caller's own expense claims and finance's view of every claim, two routes.
            ("finance.expense-claims.submit-own", "finance.expense-claims.submit-own", "/finans/masraf-beyanlarim",
                "F-IP15-EXPENSE-CLAIMS-OWN", ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceExpenseClaimsSubmitOwn]),
            ("finance.expense-claims.manage", "finance.expense-claims.manage", "/finans/masraf-beyanlari",
                "F-IP15-EXPENSE-CLAIMS", ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceExpenseClaimsManage]),
            // 1.41 (İP-15 3b-2, decision (a)): the work advance page, one route per required name set.
            ("finance.employee-advances.manage", "finance.employee-advances.manage", "/finans/is-avanslari",
                "F-IP15-EMPLOYEE-ADVANCES", ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceExpenseClaimsManage]),
            ("finance.employee-advances.approve", "finance.employee-advances.approve", "/finans/is-avanslari/onay",
                "F-IP15-EMPLOYEE-ADVANCES-APPROVAL", ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceExpenseClaimsApprove]),
            ("finance.employee-advances.payment-approve", "finance.employee-advances.payment-approve", "/finans/is-avanslari/odeme-onayi",
                "F-IP15-EMPLOYEE-ADVANCES-PAYMENT-APPROVAL", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceExpensePaymentDraftRead, ErpPermissions.FinanceExpensePaymentApprove]),
            // 1.9 (FNS-D25): the payment not tied to a party; each command is a control of its workspace.
            ("finance.expense-payments.workspace", "finance.expense-payments.workspace", "/finans/masraf-odemeleri",
                "F-25-EXPENSE-PAYMENTS", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ExpensePaymentDraftRead]),
            ("finance.expense-payments.draft", "finance.expense-payments.workspace", "/finans/masraf-odemeleri",
                "F-25-EXPENSE-PAYMENTS", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ExpensePaymentDraftRead, FinancePermissionNames.ExpensePaymentDraftSave]),
            ("finance.expense-payments.approve", "finance.expense-payments.workspace", "/finans/masraf-odemeleri",
                "F-25-EXPENSE-PAYMENTS", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ExpensePaymentDraftRead, FinancePermissionNames.ExpensePaymentApprove]),
            ("finance.expense-payments.record", "finance.expense-payments.workspace", "/finans/masraf-odemeleri",
                "F-25-EXPENSE-PAYMENTS", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.ExpensePaymentDraftRead, FinancePermissionNames.ExpensePaymentRecord,
                    ErpPermissions.AccountingPeriodsRead]),
            ("finance.allocations.list", "finance.allocations.list", "/finans/dagitimlar", "F-03",
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.AllocationRead]),
            ("finance.allocations.write", "finance.allocations.list", "/finans/dagitimlar", "F-03",
                ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.AllocationRead, FinancePermissionNames.AllocationWrite]),
            ("finance.open-items.list", "finance.open-items.list", "/finans/acik-kalemler", "F-03-OPEN-ITEMS",
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.OpenItemRead]),
            ("finance.open-items.detail", "finance.open-items.detail", "/finans/acik-kalemler/:openItemId",
                "F-03-OPEN-ITEM-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                [FinancePermissionNames.OpenItemRead]),
            ("finance.party-ledger.accounting", "finance.party-ledger.accounting", "/muhasebe/cari-hesaplar", "M-03",
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.PartyLedgerRead]),
            ("finance.party-ledger.cari", "finance.party-ledger.cari", "/cari/hesap-takibi", "C-04",
                ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.PartyLedgerRead]),
            // 1.10 (FNS-D27 / FNS-D46; one step, FNS-D57(3)): credit limits; propose and approve are controls of the one route.
            ("finance.credit-limits.list", "finance.credit-limits.list", "/finans/kredi-limitleri", "F-18-CREDIT-LIMITS",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCreditLimitsRead]),
            ("finance.credit-limits.propose", "finance.credit-limits.list", "/finans/kredi-limitleri", "F-18-CREDIT-LIMITS",
                ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCreditLimitsRead, ErpPermissions.FinanceCreditLimitsPropose]),
            ("finance.credit-limits.approve", "finance.credit-limits.list", "/finans/kredi-limitleri", "F-18-CREDIT-LIMITS",
                ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCreditLimitsRead, ErpPermissions.FinanceCreditLimitsApprove]),
            // 1.12 (FNS-D57 / FNS-D31 / FNS-D58): customer collaterals; the one-step record is a control of the route.
            ("finance.collaterals.list", "finance.collaterals.list", "/finans/teminatlar", "F-18-COLLATERALS",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCollateralsRead]),
            ("finance.collaterals.record", "finance.collaterals.list", "/finans/teminatlar", "F-18-COLLATERALS",
                ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCollateralsRead, ErpPermissions.FinanceCollateralsRecord]),
            // 1.13 (FIN-S9, FNS-D23): opening balances; propose and approve are controls of the route.
            ("finance.opening-balances.list", "finance.opening-balances.list", "/finans/acilis-bakiyeleri",
                "F-23-OPENING-BALANCES", ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceOpeningBalancesRead]),
            ("finance.opening-balances.propose", "finance.opening-balances.list", "/finans/acilis-bakiyeleri",
                "F-23-OPENING-BALANCES", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceOpeningBalancesRead, ErpPermissions.FinanceOpeningBalancesPropose]),
            ("finance.opening-balances.approve", "finance.opening-balances.list", "/finans/acilis-bakiyeleri",
                "F-23-OPENING-BALANCES", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceOpeningBalancesRead, ErpPermissions.FinanceOpeningBalancesApprove]),
            // 1.11 (FNS-D24): one workspace; the commit is its control and also needs the Accounting period read.
            ("finance.cash-transfers.workspace", "finance.cash-transfers.workspace", "/finans/virman",
                "F-32-CASH-TRANSFERS", ShellCapabilityRoutePrecedence.Static, [FinancePermissionNames.CashTransferRead]),
            ("finance.cash-transfers.commit", "finance.cash-transfers.workspace", "/finans/virman",
                "F-32-CASH-TRANSFERS", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.CashTransferRead, FinancePermissionNames.CashTransferCommit,
                    ErpPermissions.AccountingPeriodsRead]),
            // 1.35 (E-18; API-30): the cash account master; the three proposals are controls of the one route.
            ("finance.cash-accounts.list", "finance.cash-accounts.list", "/finans/kasa-hesaplari", "F-30-CASH-ACCOUNTS",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceCashAccountRead]),
            ("finance.cash-accounts.propose", "finance.cash-accounts.list", "/finans/kasa-hesaplari", "F-30-CASH-ACCOUNTS",
                ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCashAccountRead, ErpPermissions.FinanceCashAccountPropose]),
            ("finance.cash-accounts.passivation.propose", "finance.cash-accounts.list", "/finans/kasa-hesaplari",
                "F-30-CASH-ACCOUNTS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCashAccountRead, ErpPermissions.FinanceCashAccountPassivationPropose]),
            ("finance.cash-accounts.reactivation.propose", "finance.cash-accounts.list", "/finans/kasa-hesaplari",
                "F-30-CASH-ACCOUNTS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceCashAccountRead, ErpPermissions.FinanceCashAccountReactivationPropose]),
            // 1.36 (H-2; FNS-D204): the treasury desk under the existing treasury ledger balance read.
            ("finance.treasury-desk.view", "finance.treasury-desk.view", "/finans/hazine-masasi", "F-05-TREASURY-DESK",
                ShellCapabilityRoutePrecedence.Static, [ErpPermissions.FinanceTreasuryBalanceRead]),
            // 1.39 (DBS-2; FNS-D201): the DBS workspace and its propose/approve controls under the existing DBS names.
            ("finance.dbs.workspace", "finance.dbs.workspace", "/finans/dbs", "F-41-DBS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead]),
            ("finance.dbs.propose", "finance.dbs.workspace", "/finans/dbs", "F-41-DBS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                    ErpPermissions.FinanceDbsPropose]),
            ("finance.dbs.approve", "finance.dbs.workspace", "/finans/dbs", "F-41-DBS", ShellCapabilityRoutePrecedence.Static,
                [ErpPermissions.FinanceDbsRead, FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                    ErpPermissions.FinanceDbsApprove]),
            // 1.40 (KK-2; FNS-D201): the company card workspace and its propose/approve/record controls under the existing names.
            ("finance.company-cards.workspace", "finance.company-cards.workspace", "/finans/sirket-kartlari", "F-42-COMPANY-CARDS",
                ShellCapabilityRoutePrecedence.Static, [FinanceCompanyCardPermissionsV1.Read]),
            ("finance.company-cards.propose", "finance.company-cards.workspace", "/finans/sirket-kartlari", "F-42-COMPANY-CARDS",
                ShellCapabilityRoutePrecedence.Static, [FinanceCompanyCardPermissionsV1.Read, FinanceCompanyCardPermissionsV1.Propose]),
            ("finance.company-cards.approve", "finance.company-cards.workspace", "/finans/sirket-kartlari", "F-42-COMPANY-CARDS",
                ShellCapabilityRoutePrecedence.Static, [FinanceCompanyCardPermissionsV1.Read, FinanceCompanyCardPermissionsV1.Approve]),
            ("finance.company-cards.record", "finance.company-cards.workspace", "/finans/sirket-kartlari", "F-42-COMPANY-CARDS",
                ShellCapabilityRoutePrecedence.Static, [FinanceCompanyCardPermissionsV1.Read, FinanceCompanyCardPermissionsV1.Record]),
            // 1.44 (AG-043; FNS-D144): the supplier advance workspace and its link / offset-decision controls.
            ("finance.supplier-advances.workspace", "finance.supplier-advances.workspace", "/finans/tedarikci-avanslari",
                "F-43-SUPPLIER-ADVANCES", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead]),
            ("finance.supplier-advances.link", "finance.supplier-advances.workspace", "/finans/tedarikci-avanslari",
                "F-43-SUPPLIER-ADVANCES", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                    FinanceSupplierAdvancePermissionsV1.Link]),
            ("finance.supplier-advance-offsets.approve", "finance.supplier-advances.workspace", "/finans/tedarikci-avanslari",
                "F-43-SUPPLIER-ADVANCES", ShellCapabilityRoutePrecedence.Static,
                [FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                    FinanceSupplierAdvancePermissionsV1.ApproveOffset]),
        ];

        Assert.Equal(expected.Select(item => item.Capability).Order(StringComparer.Ordinal), byId.Keys.Order(StringComparer.Ordinal));
        foreach (var item in expected)
        {
            var declaration = byId[item.Capability];
            Assert.Equal((item.Route, item.Path, item.Screen, item.Precedence),
                (declaration.RouteId, declaration.RoutePath, declaration.ScreenId, declaration.RoutePrecedence));
            Assert.Equal(item.Permissions, declaration.RequiredPermissions);
            // Finance records are one company's, with no site dimension.
            Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, declaration.ContextRequirement);
            Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, declaration.ScopeRequirement);
            Assert.Null(declaration.GlobalProductOperation);
            Assert.All(declaration.RequiredPermissions, permission => Assert.True(ErpPermissions.IsKnown(permission), permission));
        }
    }

    [Fact]
    public void Money_and_approval_controls_keep_their_parent_access()
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        var list = Assert.Single(declarations, item => item.CapabilityId == FinanceShellCapabilityProvider.BankAccountListCapabilityId);
        var approve = Assert.Single(declarations, item => item.CapabilityId == FinanceShellCapabilityProvider.BankAccountApproveCapabilityId);
        var detail = Assert.Single(declarations, item => item.CapabilityId == FinanceShellCapabilityProvider.ReceiptDetailCapabilityId);
        var record = Assert.Single(declarations, item => item.CapabilityId == FinanceShellCapabilityProvider.ReceiptRecordCapabilityId);
        var reversePropose = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.ReceiptReverseProposeCapabilityId);
        var paymentDetail = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.ManualBankPaymentDetailCapabilityId);
        var paymentApprove = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.ManualBankPaymentApproveCapabilityId);
        var paymentRecord = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.ManualBankPaymentRecordCapabilityId);

        Assert.Equal(list.CapabilityId, approve.ParentCapabilityId);
        Assert.Equal(approve with { CapabilityId = list.CapabilityId, ParentCapabilityId = null, RequiredPermissions = list.RequiredPermissions },
            list);
        Assert.Superset(list.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            approve.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(detail.CapabilityId, record.ParentCapabilityId);
        Assert.Superset(detail.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            record.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(detail.CapabilityId, reversePropose.ParentCapabilityId);
        Assert.Superset(detail.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            reversePropose.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(paymentDetail.CapabilityId, paymentApprove.ParentCapabilityId);
        Assert.Superset(paymentDetail.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            paymentApprove.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        Assert.Equal(paymentDetail.CapabilityId, paymentRecord.ParentCapabilityId);
        Assert.Superset(paymentDetail.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            paymentRecord.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        foreach (var id in new[]
                 {
                     FinanceShellCapabilityProvider.ManualBankPaymentReverseProposeCapabilityId,
                     FinanceShellCapabilityProvider.ManualBankPaymentReverseApproveCapabilityId,
                 })
        {
            var control = Assert.Single(declarations, item => item.CapabilityId == id);
            Assert.Equal(paymentDetail.CapabilityId, control.ParentCapabilityId);
            Assert.Superset(paymentDetail.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
                control.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        }
        var expenseWorkspace = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.ExpensePaymentWorkspaceCapabilityId);
        foreach (var id in new[]
                 {
                     FinanceShellCapabilityProvider.ExpensePaymentDraftCapabilityId,
                     FinanceShellCapabilityProvider.ExpensePaymentApproveCapabilityId,
                     FinanceShellCapabilityProvider.ExpensePaymentRecordCapabilityId,
                 })
        {
            var control = Assert.Single(declarations, item => item.CapabilityId == id);
            Assert.Equal(expenseWorkspace.CapabilityId, control.ParentCapabilityId);
            Assert.Superset(expenseWorkspace.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
                control.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        }
        var creditLimits = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.CreditLimitListCapabilityId);
        foreach (var id in new[]
                 {
                     FinanceShellCapabilityProvider.CreditLimitProposeCapabilityId,
                     FinanceShellCapabilityProvider.CreditLimitApproveCapabilityId,
                 })
        {
            var control = Assert.Single(declarations, item => item.CapabilityId == id);
            Assert.Equal(creditLimits.CapabilityId, control.ParentCapabilityId);
            Assert.Superset(creditLimits.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
                control.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        }
        var cashTransfers = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.CashTransferWorkspaceCapabilityId);
        var cashTransferCommit = Assert.Single(declarations,
            item => item.CapabilityId == FinanceShellCapabilityProvider.CashTransferCommitCapabilityId);
        Assert.Equal(cashTransfers.CapabilityId, cashTransferCommit.ParentCapabilityId);
        Assert.Superset(cashTransfers.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
            cashTransferCommit.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
        foreach (var (parentId, controlIds) in new (string, string[])[]
                 {
                     (FinanceShellCapabilityProvider.OfficialInvoiceRecordCapabilityId,
                         [FinanceShellCapabilityProvider.OfficialInvoiceWithdrawCapabilityId]),
                     (FinanceShellCapabilityProvider.CollateralListCapabilityId,
                         [FinanceShellCapabilityProvider.CollateralRecordCapabilityId]),
                     (FinanceShellCapabilityProvider.CompanyCardCapabilityId,
                         [FinanceShellCapabilityProvider.CompanyCardProposeCapabilityId,
                             FinanceShellCapabilityProvider.CompanyCardApproveCapabilityId,
                             FinanceShellCapabilityProvider.CompanyCardRecordCapabilityId]),
                     (FinanceShellCapabilityProvider.DbsCapabilityId,
                         [FinanceShellCapabilityProvider.DbsProposeCapabilityId, FinanceShellCapabilityProvider.DbsApproveCapabilityId]),
                     (FinanceShellCapabilityProvider.OpeningBalanceListCapabilityId,
                         [FinanceShellCapabilityProvider.OpeningBalanceProposeCapabilityId,
                             FinanceShellCapabilityProvider.OpeningBalanceApproveCapabilityId]),
                     (FinanceShellCapabilityProvider.CashAccountListCapabilityId,
                         [FinanceShellCapabilityProvider.CashAccountProposeCapabilityId,
                             FinanceShellCapabilityProvider.CashAccountPassivationProposeCapabilityId,
                             FinanceShellCapabilityProvider.CashAccountReactivationProposeCapabilityId]),
                 })
        {
            var parent = Assert.Single(declarations, item => item.CapabilityId == parentId);
            foreach (var id in controlIds)
            {
                var control = Assert.Single(declarations, item => item.CapabilityId == id);
                Assert.Equal(parent.CapabilityId, control.ParentCapabilityId);
                Assert.Superset(parent.RequiredPermissions.ToHashSet(StringComparer.Ordinal),
                    control.RequiredPermissions.ToHashSet(StringComparer.Ordinal));
            }
        }
        Assert.Equal(32, declarations.Count(item => item.ParentCapabilityId is not null));
    }

    [Fact]
    public void Treasury_desk_route_uses_only_the_existing_treasury_balance_read_name()
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        var desk = Assert.Single(declarations, row => row.CapabilityId == FinanceShellCapabilityProvider.TreasuryDeskCapabilityId);
        Assert.True(desk.ImplementationAvailable);
        Assert.Null(desk.ParentCapabilityId);
        Assert.Equal("/finans/hazine-masasi", desk.RoutePath);
        Assert.Equal([ErpPermissions.FinanceTreasuryBalanceRead], desk.RequiredPermissions);
        Assert.Equal("finance.treasury-balance.read", ErpPermissions.FinanceTreasuryBalanceRead);
        // The desk is a read: no control hangs under it.
        Assert.DoesNotContain(declarations, row => row.ParentCapabilityId == FinanceShellCapabilityProvider.TreasuryDeskCapabilityId);
    }

    [Fact]
    public void Cash_account_master_route_uses_the_existing_read_name_and_grants_no_decision()
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        var list = Assert.Single(declarations, row => row.CapabilityId == FinanceShellCapabilityProvider.CashAccountListCapabilityId);
        Assert.True(list.ImplementationAvailable); Assert.Null(list.ParentCapabilityId);
        Assert.Equal([ErpPermissions.FinanceCashAccountRead], list.RequiredPermissions);
        var cashRows = declarations.Where(row => row.CapabilityId.StartsWith("finance.cash-accounts.", StringComparison.Ordinal)).ToArray();
        Assert.Equal(4, cashRows.Length);
        // The approve names stay only on the Work inbox decision routes; the master offers proposals only.
        Assert.All(cashRows, row => Assert.DoesNotContain(row.RequiredPermissions, permission =>
            permission is ErpPermissions.FinanceCashAccountApprove or ErpPermissions.FinanceCashAccountPassivationApprove
                or ErpPermissions.FinanceCashAccountReactivationApprove));
    }

    [Fact]
    public void Iban_purpose_is_standalone_company_wide_approve_only_and_does_not_expand_native_bank_read()
    {
        var rows = new FinanceShellCapabilityProvider().GetDeclarations();
        var purpose = Assert.Single(rows, row => row.CapabilityId == FinanceShellCapabilityProvider.BankAccountIbanChangeWorkDecisionCapabilityId);
        Assert.Null(purpose.ParentCapabilityId); Assert.True(purpose.ImplementationAvailable);
        Assert.Equal([ErpPermissions.FinanceBankAccountApprove], purpose.RequiredPermissions);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, purpose.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, purpose.ScopeRequirement);
        Assert.Equal([ErpPermissions.FinanceBankAccountRead], Assert.Single(rows, row => row.CapabilityId == FinanceShellCapabilityProvider.BankAccountListCapabilityId).RequiredPermissions);
    }

    [Fact]
    public void The_frontends_capability_file_names_every_declared_id_and_route()
    {
        // FIN-UI-1b: src/finance/capabilities.ts read from the repository, so a drift is red here.
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(),
            "src/frontend/goymen-erp-web/src/finance/capabilities.ts"));
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        Assert.True(Assert.Single(declarations, item => item.CapabilityId == FinanceShellCapabilityProvider.BankAccountWorkDecisionCapabilityId).ImplementationAvailable);
        foreach (var declaration in declarations)
        {
            Assert.Contains($"'{declaration.CapabilityId}'", source);
            Assert.Contains($"'{declaration.RoutePath}'", source);
        }
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }

    [Fact]
    public void Every_route_has_its_own_screen_id_and_the_control_keeps_its_lists()
    {
        var declarations = new FinanceShellCapabilityProvider().GetDeclarations();
        var routes = declarations.Where(item => item.ParentCapabilityId is null).ToArray();

        // The registry refuses a screen id shared by two routes (ValidateUnique on ScreenId).
        Assert.Equal(routes.Length, routes.Select(item => item.ScreenId).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(["C-04", "F-005-OFFICIAL", "F-005-OFFICIAL-APPROVAL", "F-02", "F-02-DETAIL", "F-02-GIVEN-INSTRUMENTS", "F-02-INSTRUMENTS", "F-02-NEW",
                "F-02-OFFICIAL-INVOICE-APPROVALS", "F-02-OFFICIAL-INVOICE-UPLOAD",
                "F-02-PAYMENT-DETAIL", "F-02-PAYMENT-NEW",
                "F-02-PAYMENTS", "F-02-REVERSAL-APPROVAL", "F-03", "F-03-OPEN-ITEM-DETAIL",
                "F-03-OPEN-ITEMS", "F-04", "F-04-NEW", "F-05-TREASURY-DESK", "F-13-BANK-STATEMENT", "F-18-COLLATERALS", "F-18-CREDIT-LIMITS", "F-23-OPENING-BALANCES",
                "F-25-EXPENSE-PAYMENTS", "F-30-CASH-ACCOUNTS", "F-32-CASH-TRANSFERS", "F-32-EXCHANGE-BOOK-APPROVE", "F-32-EXCHANGE-BOOK-PREPARE",
                "F-32-PARTY-BALANCE-TRANSFER", "F-41-DBS", "F-42-COMPANY-CARDS", "F-43-SUPPLIER-ADVANCES", "F-47-CREDITS", "F-BANK-ACCOUNT-IBAN-CHANGE-WORK-DECISION", "F-BANK-ACCOUNT-WORK-DECISION", "F-BANK-CREDIT-LIMIT-WORK-DECISION",
                "F-CASH-EXCHANGE-BOOK-VALUE-WORK-DECISION", "F-CASH-RECEIPT-WORK-DECISION", "F-CASH-TRANSFER-WORK-DECISION", "F-CREDIT-MOVEMENT-WORK-DECISION", "F-EXPENSE-CLAIM-WORK-DECISION", "F-EXPENSE-PAYMENT-WORK-DECISION", "F-IP15-EMPLOYEE-ADVANCES", "F-IP15-EMPLOYEE-ADVANCES-APPROVAL", "F-IP15-EMPLOYEE-ADVANCES-PAYMENT-APPROVAL", "F-IP15-EXPENSE-CLAIMS", "F-IP15-EXPENSE-CLAIMS-OWN", "F-MANUAL-BANK-PAYMENT-REVERSAL-WORK-DECISION", "F-MANUAL-BANK-PAYMENT-WORK-DECISION", "F-MANUAL-RECEIPT-REVERSAL-WORK-DECISION",
                "F-OFFICIAL-INVOICE-IMPORT-WORK-DECISION", "F-OFFICIAL-SALES-INVOICE-WORK-DECISION", "F-OPENING-BALANCE-REVERSAL-WORK-DECISION", "F-OPENING-BALANCE-WORK-DECISION", "F-PARTY-CREDIT-LIMIT-WORK-DECISION", "F-RECORDED-EXPENSE-PAYMENT-WORK-DECISION", "M-03", "W-FIN-CASH-ACCOUNT-01",
                "W-FIN-CASH-ACCOUNT-PASSIVATION-01", "W-FIN-CASH-ACCOUNT-REACTIVATION-01", "W-FIN-CREDIT-ACCOUNT-01"],
            routes.Select(item => item.ScreenId).Order(StringComparer.Ordinal));
    }
}
