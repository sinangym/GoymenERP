using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Logistics.Domain;
using GoymenERP.Modules.Logistics.Domain.Loading;

namespace GoymenERP.Logistics.UnitTests;

/// <summary>SAT-D16 / SAT-D319: which loads the weighing tolerance admits without a plan approval.</summary>
public sealed class LoadingWeighingToleranceTests
{
    private static readonly DateTimeOffset At = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData("12040", true)]
    [InlineData("12239.999", true)]
    [InlineData("12240", false)]
    [InlineData("13000", false)]
    public void A_kilogram_load_passes_its_instruction_only_below_the_approval_percent(string loaded, bool admitted)
    {
        var (instruction, lineId) = Issued(QuantityUnit.Kilogram, 12_000m);
        var kilograms = decimal.Parse(loaded, System.Globalization.CultureInfo.InvariantCulture);

        var refused = Record.Exception(() => Load(instruction, lineId, kilograms, QuantityUnit.Kilogram, 2m));

        var line = instruction.Lines.Single();
        Assert.Equal(admitted, refused is null);
        Assert.Equal(admitted ? kilograms - 12_000m : 0m, line.ToleratedWeighingExcessQuantity.Value);
        Assert.Equal(admitted ? kilograms : 0m, line.LoadedQuantity.Value);
    }

    [Fact]
    public void A_piece_line_and_a_load_without_a_policy_tolerate_nothing()
    {
        var (pieces, pieceLine) = Issued(QuantityUnit.Piece, 1_000m);
        var (kilograms, kilogramLine) = Issued(QuantityUnit.Kilogram, 12_000m);

        Assert.Throws<LogisticsRuleException>(() => Load(pieces, pieceLine, 1_001m, QuantityUnit.Piece, 2m,
            Quantity.Of(50m, QuantityUnit.Kilogram)));
        Assert.Throws<LogisticsRuleException>(() => Load(kilograms, kilogramLine, 12_001m, QuantityUnit.Kilogram, null));
    }

    [Theory]
    [InlineData("0.5", "0.005")]
    [InlineData("0.0001", "0.000001")]
    [InlineData("100", "1")]
    [InlineData("0", null)]
    [InlineData("100.5", null)]
    [InlineData(null, null)]
    public void The_settings_percent_reaches_inventory_as_a_ratio(string? percent, string? ratio) => Assert.Equal(ratio,
        GoymenERP.Modules.Logistics.Application.Contracts.LogisticsWeighingDifferenceLimit.RatioText(
            percent is null ? null : decimal.Parse(percent, System.Globalization.CultureInfo.InvariantCulture)));

    private static (LoadingInstruction, Guid) Issued(QuantityUnit unit, decimal instructed)
    {
        var instruction = LoadingInstruction.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), At);
        var lineId = Guid.NewGuid();
        instruction.AddLine(instruction.Version, lineId, new SourceOrderLineRef(Guid.NewGuid(), Guid.NewGuid(), 1),
            Guid.NewGuid(), Guid.NewGuid(), null, Quantity.Of(instructed, unit), At);
        instruction.Issue(instruction.Version, At);
        return (instruction, lineId);
    }

    private static void Load(LoadingInstruction instruction, Guid lineId, decimal quantity, QuantityUnit unit, decimal? percent,
        Quantity? kilograms = null) => instruction.RecordLoad(instruction.Version, Guid.NewGuid(), lineId, Quantity.Of(quantity, unit),
            MeasurementKind.Measured, At, kilograms, percent);
}
