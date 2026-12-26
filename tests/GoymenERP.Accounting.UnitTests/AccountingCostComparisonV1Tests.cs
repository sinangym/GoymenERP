using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using Notes = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonNotesV1;
using Rules = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonRulesV1;
using States = GoymenERP.Modules.Accounting.Application.AccountingCostComparisonStatesV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>YOL-D258: when the ERP and Mikro agree, and everything that must not look like agreement. SENTETIK.</summary>
public sealed class AccountingCostComparisonV1Tests
{
    private static AccountingCostComparisonErpFigureV1 Erp(string? amount, params string[] notes) => new("620", amount, [.. notes.Select(code => new AccountingCostComparisonNoteV1(code, 1, null))]);
    private static AccountingCostComparisonMikroLineV1 Mikro(string? amount, params string[] reasons) =>
        new("620", amount, [.. reasons.Select(reason => new AccountingCostComparisonReasonV1(AccountingCostComparisonReasonsV1.Labour, reason, "SENTETIK"))]);

    [Fact]
    public void Only_zero_difference_with_a_second_persons_control_is_a_match()
    {
        Assert.Equal(States.AwaitingControl, Rules.Row(Erp("100.00"), Mikro("100"), controlled: false).State);
        Assert.Equal(States.Matched, Rules.Row(Erp("100.00"), Mikro("100"), controlled: true).State);
        Assert.Equal(States.Matched, Rules.Row(Erp("100.00", Notes.LabourExcluded), Mikro("100"), controlled: true).State);
        Assert.Equal(States.Difference, Rules.Row(Erp("100.00"), Mikro("100.01"), controlled: true).State);
        foreach (var note in new[] { Notes.UnknownCost, Notes.ProductionWaiting, Notes.ClassWaiting, Notes.InvoiceCostMissing, Notes.ReturnCostMissing, Notes.ManufacturingDifferenceApart, Notes.StockClassSalesApart, Notes.PurchaseCancellationApart })
            Assert.Equal(States.Incomplete, Rules.Row(Erp("100.00", note), Mikro("100"), controlled: true).State);
    }

    [Fact]
    public void A_labour_reason_explains_a_difference_and_never_makes_it_a_match()
    {
        var row = Rules.Row(Erp("100.00", Notes.LabourExcluded), Mikro("130.5", "20", "10.5"), controlled: true);
        Assert.Equal(("30.50", "30.50", "0.00", States.Explained), (row.Difference, row.Explained, row.Unexplained, row.State));
        Assert.Equal(("0.50", States.Difference), (Rules.Row(Erp("100.00"), Mikro("130.5", "30"), controlled: true).Unexplained, Rules.Row(Erp("100.00"), Mikro("130.5", "30"), controlled: true).State));
        // The ERP figure moved onto Mikro's later: the reasons that are still there keep it from looking matched.
        Assert.Equal(States.Explained, Rules.Row(Erp("130.50"), Mikro("130.5", "10", "-10"), controlled: true).State);
    }

    [Fact]
    public void A_figure_that_is_missing_on_either_side_gives_no_difference_and_is_not_zero()
    {
        var entered = Rules.Row(Erp("100.00"), Mikro(null), controlled: true);
        Assert.Equal((null, null, null, States.NotEntered), (entered.Mikro, entered.Difference, entered.Unexplained, entered.State));
        Assert.Equal(States.NotEntered, Rules.Row(Erp("0.00"), null, controlled: false).State);
        var source = Rules.Row(Erp(null, Notes.SourceMissing), Mikro("0"), controlled: true);
        Assert.Equal(("0.00", null, States.SourceMissing), (source.Mikro, source.Difference, source.State));
    }

    [Theory]
    [InlineData("1234.56", true)]
    [InlineData("-1234.5", true)]
    [InlineData("0", true)]
    [InlineData("1.234,56", false)]
    [InlineData("1234,56", false)]
    [InlineData("12.345", false)]
    [InlineData("1e3", false)]
    [InlineData(" 12", false)]
    [InlineData("12\n", false)]
    [InlineData("+12", false)]
    public void An_amount_has_one_reading_or_none(string text, bool read) => Assert.Equal(read, Rules.TryAmount(text, out _));

    [Fact]
    public void A_request_names_every_account_once_whole_months_and_reasons_only_with_a_figure()
    {
        AccountingCostComparisonMikroLineV1[] lines = [.. AccountingCostComparisonRolesV1.All.Select(role => Mikro("1") with { Role = role })];
        Assert.Null(Rules.LinesIssue(lines));
        Assert.Equal("lines", Rules.LinesIssue(lines[1..]));
        Assert.Equal("lines", Rules.LinesIssue([.. lines.Reverse()]));
        Assert.Equal("lines[4].amount", Rules.LinesIssue([.. lines.Select((line, index) => index == 4 ? line with { Amount = "1,5" } : line)]));
        foreach (var wrong in new[] { Mikro("1", "0"), Mikro(null, "5"), Mikro("1", "5") with { Reasons = [new("labour", "5", "SENTETIK")] }, Mikro("1") with { Reasons = [new("other", "5", " ")] } })
            Assert.Equal("lines[4].reasons", Rules.LinesIssue([.. lines.Select((line, index) => index == 4 ? wrong : line)]));
        Assert.Null(Rules.RangeIssue(new(2027, 1, 1), new(2027, 12, 1)));
        Assert.Equal("toMonth", Rules.RangeIssue(new(2027, 1, 1), new(2028, 1, 1)));
        Assert.Equal("toMonth", Rules.RangeIssue(new(2027, 2, 1), new(2027, 1, 1)));
        Assert.Equal("fromMonth", Rules.RangeIssue(new(2027, 1, 2), new(2027, 2, 1)));
        // 31 January 21:30 UTC is already 1 February in Istanbul.
        Assert.False(Rules.IsOver(new(2027, 1, 1), new(2027, 1, 31, 20, 30, 0, TimeSpan.Zero)));
        Assert.True(Rules.IsOver(new(2027, 1, 1), new(2027, 1, 31, 21, 30, 0, TimeSpan.Zero)));
    }

    [Fact]
    public void Work_in_progress_is_read_at_the_end_of_the_day_with_unknown_costs_counted()
    {
        var order = Guid.NewGuid();
        string Issue(int day, int? tl) => JsonSerializer.Serialize(new
        {
            companyId = Guid.Parse("a7570000-0000-4000-8000-000000000001"), orderId = order, movementId = Guid.NewGuid(), revision = 1, direction = "Issue", sourceMovementId = (Guid?)null, labelId = order,
            productId = order, locationId = order, ownerKind = "Company", ownerId = order, quantityKg = "10", tlStatus = tl is null ? "Waiting" : "Known",
            tlAmount = tl is null ? null : new { numerator = $"{tl}", denominator = "1" }, tlAmountRounded = tl is null ? null : $"{tl}.0000", accountClass = "Production", origin = "Period",
            occurredAtUtc = new DateTimeOffset(2027, 1, day, 9, 0, 0, TimeSpan.Zero), correlationId = "SENTETIK",
        });
        string[] materials = [Issue(10, 300), Issue(20, null), Issue(31, 500)];
        Assert.Equal((300m, 0, 0), AccountingProductionCostRulesV1.LedgerAt(materials, [], new(2027, 1, 19)));
        Assert.Equal((300m, 1, 1), AccountingProductionCostRulesV1.LedgerAt(materials, [], new(2027, 1, 30)));
        Assert.Equal((800m, 1, 1), AccountingProductionCostRulesV1.LedgerAt(materials, [], new(2027, 1, 31)));
    }
}
