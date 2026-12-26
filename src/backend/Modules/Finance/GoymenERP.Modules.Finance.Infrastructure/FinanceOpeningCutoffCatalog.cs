using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259: every row type <see cref="FinanceDbContext"/> maps, in exactly one class, with the dates the opening cut-off
/// judges. This is the one place that says which date of a row is its date in the books; a new row type that is not listed
/// makes the guard answer 503 and the classification test red, so it is decided on purpose, never by default.
/// <list type="bullet">
/// <item><see cref="RowClass.Dated"/>: a money fact in the books (open items, allocations, money events, payments,
/// instrument steps, card, FX, offsets, transfers, carry-forward…). An added row is judged by each listed date it carries; a
/// changed row by the listed dates it changes. Value dates (valör) and due dates are not book dates and are not listed.</item>
/// <item><see cref="RowClass.NoBalance"/>: drafts, proposals and decisions whose money moves through another row, command
/// and idempotency rows, settings, limits, collateral, DBS, bank statement import and match, FX book-value proposals,
/// identity claims, official invoice documents, opening batch staging rows and state caches. Never judged.</item>
/// <item><see cref="RowClass.Opening"/>: the opening balance movement; it passes only as an approved two-person opening
/// (<see cref="FinanceOpeningCutoffOpenings"/>). Open items and instruments that an opening batch produces are
/// <see cref="RowClass.Dated"/> rows recognised as opening rows by their own link to the batch.</item>
/// </list>
/// </summary>
internal static class FinanceOpeningCutoffCatalog
{
    internal enum RowClass
    {
        Dated = 1,
        NoBalance = 2,
        Opening = 3,
    }

    /// <summary>
    /// <paramref name="Dates"/>: the book dates (DateOnly, or a decision instant read as its Europe/Istanbul business day).
    /// <paramref name="Today"/>: the row has no business date of its own and is dated on the business day it is saved.
    /// <paramref name="SavedAt"/>: for such a row, the stored instant whose business day it is (read back when a cut-off moves).
    /// <paramref name="DateRequired"/>: an added row must carry one of its dates (or the fallback), else 503.
    /// </summary>
    internal sealed record Rule(RowClass Class, IReadOnlyList<string> Dates, bool Today = false, bool DateRequired = false,
        string? SavedAt = null);

    private static Rule Dated(params string[] dates) => new(RowClass.Dated, dates);

    private static Rule DatedRequired(params string[] dates) => new(RowClass.Dated, dates, DateRequired: true);

    private static Rule TodayDated(string savedAt) => new(RowClass.Dated, [], Today: true, SavedAt: savedAt);

    private static readonly Rule NoBalance = new(RowClass.NoBalance, []);

    internal static readonly IReadOnlyDictionary<Type, Rule> Rules = new Dictionary<Type, Rule>
    {
        // ---- dated money facts ----
        [typeof(FinanceOpenItemRow)] = DatedRequired(nameof(FinanceOpenItemRow.EconomicDate)),
        [typeof(FinanceInvoiceCancellationRow)] = DatedRequired(nameof(FinanceInvoiceCancellationRow.EconomicDate)),
        [typeof(FinanceCustomerReturnCreditRow)] = Dated(nameof(FinanceCustomerReturnCreditRow.BusinessDate)),
        [typeof(FinanceAllocationRow)] = Dated(nameof(FinanceAllocationRow.EconomicDate), nameof(FinanceAllocationRow.ReleaseEconomicDate)),
        [typeof(FinancePaymentAllocationRow)] = Dated(nameof(FinancePaymentAllocationRow.EconomicDate),
            nameof(FinancePaymentAllocationRow.ReleaseEconomicDate)),
        [typeof(CustomerInstrumentAllocationRow)] = Dated(nameof(CustomerInstrumentAllocationRow.EconomicDate),
            nameof(CustomerInstrumentAllocationRow.ReleaseEconomicDate)),
        [typeof(MoneyEventRow)] = Dated(nameof(MoneyEventRow.OccurredOn)),
        [typeof(OutgoingMoneyEventRow)] = Dated(nameof(OutgoingMoneyEventRow.OccurredOn)),
        [typeof(OutgoingMoneyEventReversalRow)] = Dated(nameof(OutgoingMoneyEventReversalRow.OccurredOn)),
        [typeof(ManualBankPaymentRow)] = Dated(nameof(ManualBankPaymentRow.OccurredOn)),
        [typeof(ExpensePaymentRow)] = Dated(nameof(ExpensePaymentRow.OccurredOn)),
        [typeof(CashTransferRow)] = Dated(nameof(CashTransferRow.OccurredOn)),
        [typeof(FinancePartyOffsetRow)] = Dated(nameof(FinancePartyOffsetRow.OccurredOn)),
        [typeof(FinancePartyOffsetReversalRow)] = Dated(nameof(FinancePartyOffsetReversalRow.OccurredOn)),
        [typeof(FinancePartyBalanceTransferRow)] = Dated(nameof(FinancePartyBalanceTransferRow.OccurredOn)),
        [typeof(CustomerInstrumentRow)] = Dated(nameof(CustomerInstrumentRow.ReceivedOn), nameof(CustomerInstrumentRow.StatusChangedOn)),
        [typeof(CustomerInstrumentMovementRow)] = Dated(nameof(CustomerInstrumentMovementRow.OccurredOn)),
        [typeof(GivenInstrumentRow)] = Dated(nameof(GivenInstrumentRow.IssuedOn), nameof(GivenInstrumentRow.StatusChangedOn)),
        [typeof(GivenInstrumentMovementRow)] = Dated(nameof(GivenInstrumentMovementRow.OccurredOn)),
        [typeof(FinanceCompanyCardSpendRow)] = Dated(nameof(FinanceCompanyCardSpendRow.SpentOn), nameof(FinanceCompanyCardSpendRow.CancelledOn)),
        [typeof(FinanceCompanyCardStatementRow)] = Dated(nameof(FinanceCompanyCardStatementRow.StatementDate)),
        [typeof(FinanceRealizedExchangeDifferenceRow)] = Dated(nameof(FinanceRealizedExchangeDifferenceRow.SettlementDay),
            nameof(FinanceRealizedExchangeDifferenceRow.EconomicDate)),
        // A credit (loan) movement carries no business date: the decision that books it is its date.
        [typeof(FinanceCreditMovementRow)] = Dated(nameof(FinanceCreditMovementRow.DecidedAtUtc)),
        // The rejection of a virman is its reversal in the books; an approval moves no money and carries no date.
        [typeof(CashTransferDecisionRow)] = Dated(nameof(CashTransferDecisionRow.ReversalOccurredOn)),
        // The counter record of a rejected exchange's book value, on the day the reversal really happened.
        [typeof(CashExchangeBookValueReversalRow)] = DatedRequired(nameof(CashExchangeBookValueReversalRow.ReversalOccurredOn)),
        [typeof(FinanceEmployeeAdvanceMovementRow)] = DatedRequired(nameof(FinanceEmployeeAdvanceMovementRow.OccurredOn),
            nameof(FinanceEmployeeAdvanceMovementRow.ReversalOn), nameof(FinanceEmployeeAdvanceMovementRow.MoneyKeptOn)),
        // An advance offset has no business date of its own: it is dated on the business day it is recorded.
        [typeof(FinanceEmployeeAdvanceOffsetRow)] = DatedRequired(nameof(FinanceEmployeeAdvanceOffsetRow.RecordedAtUtc)),
        [typeof(FinanceExpenseClaimCashPaymentRow)] = DatedRequired(nameof(FinanceExpenseClaimCashPaymentRow.OccurredOn),
            nameof(FinanceExpenseClaimCashPaymentRow.ReversalOn), nameof(FinanceExpenseClaimCashPaymentRow.ReceivableOn)),
        // Spending on or before the cut-off belongs to Mikro's books; a 2026 document comes only through an approved late
        // transfer. The claim service refuses the line first, with its own code; this is the second gate.
        [typeof(FinanceExpenseClaimLineRow)] = DatedRequired(nameof(FinanceExpenseClaimLineRow.SpentOn)),
        // Cari devir is not an opening exception (ASSUMPTION-YOLD259-2): judged like any dated fact.
        [typeof(FinancePeriodCarryVoucherRow)] = Dated(nameof(FinancePeriodCarryVoucherRow.TargetStartsOn)),
        [typeof(FinancePeriodCarryReversalRow)] = TodayDated(nameof(FinancePeriodCarryReversalRow.RecordedAtUtc)),

        // ---- opening ----
        [typeof(OpeningBalanceMovementRow)] = new(RowClass.Opening, [nameof(OpeningBalanceMovementRow.OccurredOn)]),

        // ---- no balance ----
        // Audit's own rows (written in the same save) and the read-only company reference.
        [typeof(AuditEvent)] = NoBalance,
        [typeof(OrganizationCompanyReference)] = NoBalance,
        // A rejected receipt or expense payment moves no money; its date is the refused draft's.
        [typeof(ReceiptRejectionRow)] = NoBalance,
        [typeof(ExpensePaymentRejectionRow)] = NoBalance,
        // Evidence, terms and headers whose money moves through another row.
        [typeof(CustomerInstrumentSettlementReviewRow)] = NoBalance,
        [typeof(FinanceBankConfirmationCommandRow)] = NoBalance,
        [typeof(FinanceBankConfirmationRow)] = NoBalance,
        [typeof(FinanceEmployeeAdvanceCommandRow)] = NoBalance,
        [typeof(FinanceEmployeeAdvanceRow)] = NoBalance,
        [typeof(FinanceExpenseClaimCommandRow)] = NoBalance,
        [typeof(FinanceExpenseClaimRow)] = NoBalance,
        [typeof(PartyWorkingTermsCommandRow)] = NoBalance,
        [typeof(PartyWorkingTermsRow)] = NoBalance,
        [typeof(BankAccountRow)] = NoBalance,
        [typeof(CashAccountRow)] = NoBalance,
        [typeof(CashAccountCommandRow)] = NoBalance,
        [typeof(CashExchangeBookValueCommandRow)] = NoBalance,
        [typeof(CashExchangeBookValueDecisionRow)] = NoBalance,
        [typeof(CashExchangeBookValueProposalRow)] = NoBalance,
        [typeof(CashTransferCommandRow)] = NoBalance,
        [typeof(CreditAccountRow)] = NoBalance,
        [typeof(CreditAccountCommandRow)] = NoBalance,
        [typeof(CreditAccountInstallmentRow)] = NoBalance,
        [typeof(CustomerInstrumentAllocationStateRow)] = NoBalance,
        [typeof(CustomerInstrumentBulkSettlementRow)] = NoBalance,
        [typeof(ExpensePaymentCommandRow)] = NoBalance,
        [typeof(FinanceBankStatementCommandRow)] = NoBalance,
        [typeof(FinanceBankStatementImportRow)] = NoBalance,
        [typeof(FinanceBankStatementLineRow)] = NoBalance,
        [typeof(FinanceBankStatementMatchRow)] = NoBalance,
        [typeof(FinanceBankStatementMatchReversalRow)] = NoBalance,
        [typeof(FinanceBankTransactionClaimRow)] = NoBalance,
        [typeof(FinanceCommandRow)] = NoBalance,
        [typeof(FinanceCompanyCardCommandRow)] = NoBalance,
        [typeof(FinanceCompanyCardProposalRow)] = NoBalance,
        [typeof(FinanceCompanyCardRow)] = NoBalance,
        [typeof(FinanceCompanyCardStatementPaymentRow)] = NoBalance,
        [typeof(FinanceCreditLimitOpeningBatchCommandRow)] = NoBalance,
        [typeof(FinanceCreditLimitOpeningBatchLineRow)] = NoBalance,
        [typeof(FinanceCreditLimitOpeningBatchRow)] = NoBalance,
        [typeof(FinanceCreditLimitRow)] = NoBalance,
        [typeof(FinanceCreditMovementCommandRow)] = NoBalance,
        [typeof(FinanceCustomerReturnCreditItemRow)] = NoBalance,
        [typeof(FinanceCustomerReturnInvoiceStateRow)] = NoBalance,
        [typeof(FinanceCustomerReturnRefusalRow)] = NoBalance,
        [typeof(FinanceDbsAssignmentRow)] = NoBalance,
        [typeof(FinanceDbsCommandRow)] = NoBalance,
        [typeof(FinanceDbsLineRow)] = NoBalance,
        [typeof(FinanceDbsProposalRow)] = NoBalance,
        [typeof(FinanceInstrumentOpeningBatchCommandRow)] = NoBalance,
        [typeof(FinanceInstrumentOpeningBatchLineRow)] = NoBalance,
        [typeof(FinanceInstrumentOpeningBatchRow)] = NoBalance,
        [typeof(FinanceInvoiceCancellationItemRow)] = NoBalance,
        [typeof(FinanceInvoicePurchaseOrderRow)] = NoBalance,
        [typeof(FinanceOfficialInvoiceIdentityClaimRow)] = NoBalance,
        [typeof(FinanceOfficialInvoiceImportApprovalRow)] = NoBalance,
        [typeof(FinanceOfficialInvoiceImportBatchRow)] = NoBalance,
        [typeof(FinanceOfficialInvoiceImportCommandRow)] = NoBalance,
        [typeof(FinanceOfficialInvoiceImportWorkDeliveryRow)] = NoBalance,
        [typeof(FinanceOfficialSalesInvoiceCommandRow)] = NoBalance,
        [typeof(FinanceOfficialSalesInvoiceReservationRow)] = NoBalance,
        [typeof(FinanceOfficialSalesInvoiceRow)] = NoBalance,
        [typeof(FinanceOpenItemOpeningBatchCommandRow)] = NoBalance,
        [typeof(FinanceOpenItemOpeningBatchLineRow)] = NoBalance,
        [typeof(FinanceOpenItemOpeningBatchRow)] = NoBalance,
        [typeof(FinanceOpenItemSourceBatchRow)] = NoBalance,
        [typeof(FinanceOpeningLateLedgerDecisionRow)] = NoBalance,
        [typeof(FinanceOutboxRow)] = NoBalance,
        [typeof(FinancePartyBalanceAssignmentRow)] = NoBalance,
        [typeof(FinancePartyBalanceTransferCommandRow)] = NoBalance,
        [typeof(FinancePartyOffsetCommandRow)] = NoBalance,
        [typeof(FinancePaymentAllocationStateRow)] = NoBalance,
        [typeof(FinanceRealizedExchangeCompletionCommandRow)] = NoBalance,
        [typeof(FinanceSourceAllocationStateRow)] = NoBalance,
        [typeof(GivenInstrumentCommandRow)] = NoBalance,
        [typeof(OpeningBalanceCommandRow)] = NoBalance,
        [typeof(OpeningBalanceReversalRow)] = NoBalance,
        [typeof(OpeningBalanceRow)] = NoBalance,
        [typeof(PartyCollateralCommandRow)] = NoBalance,
        [typeof(PartyCollateralRow)] = NoBalance,
        [typeof(PartyCreditLimitCommandRow)] = NoBalance,
        [typeof(PartyCreditLimitRow)] = NoBalance,
        [typeof(PaymentReversalProposalRow)] = NoBalance,
        [typeof(ReceiptDraftRow)] = NoBalance,
        [typeof(ReversalProposalRow)] = NoBalance,
        [typeof(SupplierAdvanceCommandRow)] = NoBalance,
        [typeof(SupplierAdvanceLinkRow)] = NoBalance,
        [typeof(SupplierAdvanceOffsetProposalRow)] = NoBalance,
        [typeof(FinanceTreasuryOpeningBatchCommandRow)] = NoBalance,
        [typeof(FinanceTreasuryOpeningBatchLineRow)] = NoBalance,
        [typeof(FinanceTreasuryOpeningBatchRow)] = NoBalance,
    };

    internal static Rule? RuleFor(Type type) => Rules.TryGetValue(type, out var rule) ? rule : null;

    /// <summary>A stored date as a book day: a DateOnly as it is, an instant as its Europe/Istanbul business day.</summary>
    internal static bool TryDateOf(object? value, out DateOnly? day)
    {
        switch (value)
        {
            case null:
                day = null;
                return true;
            case DateOnly date:
                day = date;
                return true;
            case DateTimeOffset instant when FinanceBusinessDay.TryDateOf(instant, out var business):
                day = business;
                return true;
            default:
                day = null;
                return false;
        }
    }

    internal static string RowName(EntityEntry entry) => entry.Metadata.ClrType.Name;
}
