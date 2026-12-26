using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D249 (e), agreed with #1441: a closing event always names what it closes. SENTETIK.</summary>
public sealed class FinanceEmployeeAdvanceClosingSourceTests
{
    private static readonly Guid Payment = Guid.Parse("5e000000-0000-4000-8000-000000000009");

    [Fact]
    public void A_work_advance_closes_without_a_payment_and_a_receivable_names_its_rejected_payment()
    {
        Assert.Equal(new FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, null),
            FinanceEmployeeAdvanceServiceV1.ClosingSourceOf(new FinanceEmployeeAdvanceRow { Purpose = 2 }));
        Assert.Equal(new FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment, Payment),
            FinanceEmployeeAdvanceServiceV1.ClosingSourceOf(new FinanceEmployeeAdvanceRow
                { ReceivableSourceKind = FinanceEmployeeReceivableSources.ClaimPayment, ReceivableSourceId = Payment }));
        Assert.Equal(new FinanceEmployeeAdvanceClosingSourceV1(FinanceEmployeeAdvanceClosingSourceKindV1.ExpensePayment, Payment),
            FinanceEmployeeAdvanceServiceV1.ClosingSourceOf(new FinanceEmployeeAdvanceRow
                { ReceivableSourceKind = FinanceEmployeeReceivableSources.ExpensePayment, ReceivableSourceId = Payment }));
    }

    [Fact]
    public void Only_a_source_whose_payment_id_matches_its_kind_is_valid()
    {
        Assert.True(FinanceFinancialMovementOutboxV1.ClosingSourceValid(new(FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, null)));
        Assert.True(FinanceFinancialMovementOutboxV1.ClosingSourceValid(new(FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment, Payment)));
        Assert.False(FinanceFinancialMovementOutboxV1.ClosingSourceValid(null));
        Assert.False(FinanceFinancialMovementOutboxV1.ClosingSourceValid(new(FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, Payment)));
        Assert.False(FinanceFinancialMovementOutboxV1.ClosingSourceValid(new(FinanceEmployeeAdvanceClosingSourceKindV1.ExpensePayment, null)));
        Assert.False(FinanceFinancialMovementOutboxV1.ClosingSourceValid(new(FinanceEmployeeAdvanceClosingSourceKindV1.ClaimPayment, Guid.Empty)));
        Assert.False(FinanceFinancialMovementOutboxV1.ClosingSourceValid(new((FinanceEmployeeAdvanceClosingSourceKindV1)9, null)));
    }

    [Fact]
    public void The_source_is_written_with_its_kind_as_text_and_a_null_payment_id_kept()
    {
        var json = System.Text.Json.JsonSerializer.Serialize(new FinanceEmployeeAdvanceClosingSourceV1(
            FinanceEmployeeAdvanceClosingSourceKindV1.EmployeeAdvance, null), new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal("""{"kind":"EmployeeAdvance","paymentId":null}""", json);
    }
}
