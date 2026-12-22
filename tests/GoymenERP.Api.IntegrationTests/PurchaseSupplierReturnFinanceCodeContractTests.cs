using System.Reflection;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Purchasing.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-080: Purchasing decides by Finance's own refusal code whether the user may choose other installments. The codes are read from
/// Finance's acceptance service, whose supplier return runs the same path as the customer return, so a renamed or a new code fails
/// here instead of leaving a finalised return invoice waiting.
/// </summary>
public sealed class PurchaseSupplierReturnFinanceCodeContractTests
{
    private static readonly string[] FinanceCodes = typeof(FinanceInvoiceAcceptanceService)
        .GetFields(BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public)
        .Where(field => field.IsLiteral && field.FieldType == typeof(string) && field.Name.EndsWith("Code", StringComparison.Ordinal))
        .Select(field => (string)field.GetRawConstantValue()!).ToArray();

    [Fact]
    public void Exactly_Finances_installment_refusals_open_another_choice()
    {
        var opening = FinanceCodes.Where(code => new PurchaseSupplierReturnFinanceAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, code).RefusesInstallments);

        Assert.Equal(
        [
            "finance_customer_return_allocation_exceeds_open_amount",
            "finance_customer_return_allocation_invalid",
            "finance_customer_return_allocation_item_unknown",
            "finance_customer_return_allocation_not_applicable",
            "finance_customer_return_allocation_required",
            "finance_customer_return_allocation_total_mismatch",
        ], opening.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_code_of_an_acceptance_with_other_content_is_Finances_own() =>
        Assert.Equal(FinanceInvoiceAcceptanceService.AcceptanceIdentityConflictCode, PurchaseSupplierReturnFinanceAnswerV1.AcceptedWithOtherContent);
}
