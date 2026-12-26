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
    public void Exactly_Finances_judgements_of_the_installment_plan_open_another_choice()
    {
        // The shape refusal comes before Finance looks for an earlier acceptance, so it is no proof that there is none.
        Assert.Equal(PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix + "invalid", FinanceInvoiceAcceptanceService.AllocationInvalidCode);
        var opening = FinanceCodes.Where(code => new PurchaseSupplierReturnFinanceAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused, code).RefusesInstallments);

        Assert.Equal(FinanceCodes.Where(code => code.StartsWith(PurchaseSupplierReturnFinanceAnswerV1.InstallmentRefusalPrefix, StringComparison.Ordinal)
            && code != FinanceInvoiceAcceptanceService.AllocationInvalidCode).Order(StringComparer.Ordinal), opening.Order(StringComparer.Ordinal));
        Assert.Equal(5, opening.Count());
    }

    [Fact]
    public void The_code_of_an_acceptance_with_other_content_is_Finances_own() =>
        Assert.Equal(FinanceInvoiceAcceptanceService.AcceptanceIdentityConflictCode, PurchaseSupplierReturnFinanceAnswerV1.AcceptedWithOtherContent);
}
