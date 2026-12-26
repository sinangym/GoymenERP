using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D258 (ASSUMPTION-FNS-D258-STAGE-1): an advance's screen stage from its state and its live movements. SENTETIK.</summary>
public sealed class FinanceEmployeeAdvanceStageTests
{
    private const int Payment = 1, Refund = 2, Pending = 1, Approved = 2, MoneyKept = 5;

    public static TheoryData<int, string, (int, int)[], FinanceEmployeeAdvanceStageV1> Cases => new()
    {
        { 0, "5000", [], FinanceEmployeeAdvanceStageV1.Draft },
        { 2, "5000", [], FinanceEmployeeAdvanceStageV1.Withdrawn },
        // FNS-D252: a cancelled advance (approved, never paid) whatever history of rejected or reversed payments it keeps.
        { 3, "5000", [], FinanceEmployeeAdvanceStageV1.Cancelled },
        { 1, "5000", [], FinanceEmployeeAdvanceStageV1.AwaitingPayment },
        { 1, "5000", [(Payment, Pending)], FinanceEmployeeAdvanceStageV1.Given },
        { 1, "5000", [(Payment, Approved)], FinanceEmployeeAdvanceStageV1.Open },
        // FNS-D284: a bank payment rejected with its money kept leaves the advance open on the employee, as a paid one.
        { 1, "5000", [(Payment, MoneyKept)], FinanceEmployeeAdvanceStageV1.Open },
        { 1, "2000", [(Payment, MoneyKept), (Refund, Approved)], FinanceEmployeeAdvanceStageV1.PartlySettled },
        { 1, "4200", [(Payment, Approved), (Refund, Pending)], FinanceEmployeeAdvanceStageV1.PartlySettled },
        { 1, "0", [(Payment, Approved)], FinanceEmployeeAdvanceStageV1.Closed },
        { 1, "0", [(Payment, Approved), (Refund, Approved)], FinanceEmployeeAdvanceStageV1.Refunded },
        // inceleme N3: a refund still waiting for the second person is not money back yet.
        { 1, "0", [(Payment, Approved), (Refund, Pending)], FinanceEmployeeAdvanceStageV1.Closed },
    };

    [Fact]
    public void An_advance_settled_by_a_claim_and_a_refund_together_is_closed_not_refunded()
    {
        // kural: "İade edildi" only when the whole amount came back as money.
        var row = new FinanceEmployeeAdvanceRow { Status = 1, AmountText = "5000", RemainingText = "0" };
        (int, int)[] live = [(Payment, Approved), (Refund, Approved)];
        Assert.Equal(FinanceEmployeeAdvanceStageV1.Closed, FinanceEmployeeAdvanceServiceV1.StageOf(row, live, offset: true));
        Assert.Equal(FinanceEmployeeAdvanceStageV1.Closed,
            FinanceEmployeeAdvanceServiceV1.StageOf(row, [(Payment, Approved)], offset: true));
        Assert.Equal(FinanceEmployeeAdvanceStageV1.PartlySettled,
            FinanceEmployeeAdvanceServiceV1.StageOf(
                new FinanceEmployeeAdvanceRow { Status = 1, AmountText = "5000", RemainingText = "800" }, live, offset: true));
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void The_stage_follows_the_state_the_payment_and_the_remainder(int status, string remaining, (int, int)[] live,
        FinanceEmployeeAdvanceStageV1 expected)
    {
        var row = new FinanceEmployeeAdvanceRow { Status = status, AmountText = "5000", RemainingText = remaining };
        Assert.Equal(expected, FinanceEmployeeAdvanceServiceV1.StageOf(row, live));
    }
}
