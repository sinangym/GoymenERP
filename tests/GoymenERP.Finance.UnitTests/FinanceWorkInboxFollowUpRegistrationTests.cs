using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Finance.Infrastructure.WorkInbox;

namespace GoymenERP.Finance.UnitTests;

/// <summary>WRK-03: exactly the followed Finance approval sources — the eight of the first slice and the AG-043 offset approval.</summary>
public sealed class FinanceWorkInboxFollowUpRegistrationTests
{
    [Fact]
    public void The_eight_finance_approval_sources_are_follow_up_sources_and_no_other_finance_source_is()
    {
        var followed = typeof(FinanceWorkInboxFence).Assembly.GetTypes()
            .Where(type => !type.IsAbstract && typeof(IWorkInboxFollowUpSourceV1).IsAssignableFrom(type)
                && type.Namespace == typeof(FinanceWorkInboxFence).Namespace)
            .OrderBy(type => type.Name, StringComparer.Ordinal).ToArray();

        Assert.Equal(
        [
            typeof(FinanceBankCreditLimitWorkInboxSourceV1), typeof(FinanceCashExchangeBookValueWorkInboxSourceV1),
            typeof(FinanceCreditMovementWorkInboxSourceV1), typeof(FinanceExpensePaymentWorkInboxSourceV1),
            typeof(FinanceManualBankPaymentReversalWorkInboxSourceV1), typeof(FinanceOfficialSalesInvoiceWorkInboxSourceV1),
            typeof(FinanceOpeningBalanceReversalWorkInboxSourceV1), typeof(FinanceOpeningBalanceWorkInboxSourceV1),
            typeof(FinanceSupplierAdvanceOffsetWorkInboxSourceV1),
        ], followed);
        Assert.Equal(
        [
            "finance.bank-credit-limit.v1", "finance.cash-exchange-book-value.v1", "finance.credit-movement.v1",
            "finance.expense-payment.v1", "finance.manual-bank-payment-reversal.v1", "finance.official-sales-invoice.v1",
            "finance.opening-balance-reversal.v1", "finance.opening-balance.v1", "finance.supplier-advance-offset.v1",
        ],
        [
            FinanceBankCreditLimitWorkInboxSourceV1.KindName, FinanceCashExchangeBookValueWorkInboxSourceV1.KindName,
            FinanceCreditMovementWorkInboxSourceV1.KindName, FinanceExpensePaymentWorkInboxSourceV1.KindName,
            FinanceManualBankPaymentReversalWorkInboxSourceV1.KindName, FinanceOfficialSalesInvoiceWorkInboxSourceV1.KindName,
            FinanceOpeningBalanceReversalWorkInboxSourceV1.KindName, FinanceOpeningBalanceWorkInboxSourceV1.KindName,
            FinanceSupplierAdvanceOffsetWorkInboxSourceV1.KindName,
        ]);
    }
}
