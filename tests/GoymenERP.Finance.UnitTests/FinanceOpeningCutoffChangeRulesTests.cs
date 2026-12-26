using GoymenERP.Modules.Finance.Contracts;
using static GoymenERP.Modules.Finance.Contracts.FinanceOpeningCutoffChangeOutcomeV1;

namespace GoymenERP.Finance.UnitTests;

/// <summary>YOL-D259: when the opening cut-off may be put on a day. SENTETIK / NOT_ENV.</summary>
public sealed class FinanceOpeningCutoffChangeRulesTests
{
    private static readonly DateOnly InForce = new(2026, 12, 31);
    private static readonly DateOnly Next = new(2027, 1, 31);
    private static readonly DateOnly First = new(2027, 1, 4);
    private static readonly DateOnly Last = new(2027, 1, 20);
    private static readonly FinanceCutoffDependentAcceptancesV1 Clear = new(true, 0, null, null);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void With_nothing_in_the_way_the_first_approval_and_a_change_pass(bool first) =>
        Assert.Equal(new FinanceOpeningCutoffChangeDecisionV1(Allowed, null, 0, null, null),
            FinanceOpeningCutoffChangeRulesV1.Judge(first ? null : InForce, Next, Clear));

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Dated_records_and_approved_openings_each_refuse_with_their_own_code_and_figures(bool first)
    {
        DateOnly? inForce = first ? null : InForce;
        Assert.Equal(new FinanceOpeningCutoffChangeDecisionV1(DatedRecords, "finance_opening_cutoff_change_dated_records", 3, First, Last),
            FinanceOpeningCutoffChangeRulesV1.Judge(inForce, Next,
                Clear with { DatedRecords = 3, EarliestRecordOn = First, LatestRecordOn = Last, ApprovedOpenings = 2 }));
        Assert.Equal(new FinanceOpeningCutoffChangeDecisionV1(ApprovedOpenings, "finance_opening_cutoff_change_approved_openings", 2, null, null),
            FinanceOpeningCutoffChangeRulesV1.Judge(inForce, Next, Clear with { ApprovedOpenings = 2 }));
    }

    [Fact]
    public void An_admitted_invoice_is_named_first_and_leaves_the_code_to_the_caller() =>
        Assert.Equal(new FinanceOpeningCutoffChangeDecisionV1(AdmittedInvoices, null, 1, First, Last),
            FinanceOpeningCutoffChangeRulesV1.Judge(InForce, Next, new(true, 1, First, Last, 5, First, 1, Last)));

    [Fact]
    public void An_answer_that_was_not_read_never_allows_a_new_day()
    {
        foreach (var read in new[] { null, new FinanceCutoffDependentAcceptancesV1(false, 0, null, null) })
            Assert.Equal((Unavailable, FinanceOpeningCutoffGuardCodesV1.OpeningCutoffUnavailable),
                (FinanceOpeningCutoffChangeRulesV1.Judge(null, Next, read).Outcome, FinanceOpeningCutoffChangeRulesV1.Judge(null, Next, read).Code));
    }

    [Fact]
    public void Moving_back_is_judged_too_and_the_same_day_moves_nothing()
    {
        Assert.Equal(ApprovedOpenings, FinanceOpeningCutoffChangeRulesV1.Judge(Next, InForce, Clear with { ApprovedOpenings = 1 }).Outcome);
        Assert.Equal(Allowed, FinanceOpeningCutoffChangeRulesV1.Judge(InForce, InForce,
            Clear with { DatedRecords = 1, ApprovedOpenings = 1 }).Outcome);
    }
}
