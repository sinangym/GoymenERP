using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// YOL-D268 (ASSUMPTION-YOLD268-1): an opening kg or unit cost text of the shape "12.500" is refused with the module's
/// own code, never read as 12.5 or 12500; the scale is measured on the value (843.9960 kg has 3 decimals); a direct
/// command takes the canonical text, so its comma is refused with a code of its own. SENTETIK values only.
/// </summary>
public sealed class InventoryOpeningAmbiguousNumberTests
{
    [Theory]
    [InlineData("12.500")]
    [InlineData("1.000")]
    [InlineData("999.999")]
    [InlineData("1.250.000")]
    [InlineData("843.996")]
    public void The_shared_rule_finds_the_ambiguous_shape(string text)
    {
        Assert.True(DecimalEntryText.IsAmbiguous(text));
        Assert.Equal(text + "0", DecimalEntryText.ToSystemText(text));
    }

    [Theory]
    [InlineData("12500")]
    [InlineData("12.5")]
    [InlineData("12.50")]
    [InlineData("12.3450")]
    [InlineData("843.9960")]
    [InlineData("1047.228")]
    [InlineData("1250.500")]
    [InlineData("12,500")]
    [InlineData(".500")]
    [InlineData("1.25.000")]
    [InlineData("")]
    [InlineData(null)]
    public void The_shared_rule_leaves_every_other_text_alone(string? text)
    {
        Assert.False(DecimalEntryText.IsAmbiguous(text));
        if (text is not null)
        {
            Assert.Equal(text, DecimalEntryText.ToSystemText(text));
        }
    }

    [Fact]
    public void The_sentence_is_the_decided_one_and_the_example_is_built_from_the_value()
    {
        Assert.Equal("On iki bin beş yüz için 12500, on iki buçuk için 12,5 yazın.", DecimalEntryText.AmbiguousHint);
        Assert.Equal(DecimalEntryText.AmbiguousHint + " 843 virgül 996 için 843,996 yazın.",
            DecimalEntryText.AmbiguousHintFor("843.996"));
        Assert.Equal(DecimalEntryText.AmbiguousHint, DecimalEntryText.AmbiguousHintFor("1.250.000"));
        Assert.Equal("Komutta ondalık ayırıcı nokta olmalı: 12.5", DecimalEntryText.CommandCommaHint);
        Assert.DoesNotContain("12,5", DecimalEntryText.CommandCommaHint, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("843.9960", 3, "843.996")]
    [InlineData("843.9960", 4, "843.9960")]
    [InlineData("843.9960", 2, null)]
    [InlineData("1250.500", 2, "1250.50")]
    [InlineData("100.00", 2, "100.00")]
    [InlineData("100.000", 0, "100")]
    [InlineData("7", 2, "7")]
    [InlineData("843.9961", 3, null)]
    public void A_scale_is_measured_on_the_value_and_a_text_within_it_is_kept_as_written(string text, int scale,
        string? expected)
    {
        Assert.Equal(expected, DecimalEntryText.WithinScale(text, scale));
    }

    [Theory]
    [InlineData("12.500", false, InventoryOpeningBatchCodesV1.QuantityAmbiguous)]
    [InlineData("1.250.000", false, InventoryOpeningBatchCodesV1.QuantityAmbiguous)]
    [InlineData("843.9961", false, InventoryOpeningBatchCodesV1.QuantityInvalid)]
    [InlineData("12,5", false, InventoryOpeningBatchCodesV1.QuantityInvalid)]
    [InlineData("12500", true, "12500")]
    [InlineData("12.5", true, "12.5")]
    [InlineData("12.50", true, "12.50")]
    [InlineData("843.9960", true, "843.996")]
    [InlineData("1047.228", true, "1047.228")]
    public void A_batch_kg_text_is_read_by_value_and_the_ambiguous_shape_is_refused(string text, bool accepted,
        string expected)
    {
        var read = InventoryOpeningBatchService.TryKilograms(text, out var kg, out var code);

        Assert.Equal(accepted, read);
        if (accepted)
        {
            Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), kg);
        }
        else
        {
            Assert.Equal(expected, code);
            Assert.Equal(0m, kg);
        }
    }

    [Theory]
    [InlineData("12.500", false, InventoryOpeningCodesV1.QuantityAmbiguous)]
    [InlineData("1.250.000", false, InventoryOpeningCodesV1.QuantityAmbiguous)]
    // The command takes the canonical text: the comma is read only on a screen and in Excel text (a deliberate difference).
    [InlineData("12,5", false, InventoryOpeningCodesV1.QuantityDecimalComma)]
    [InlineData("12500", true, "12500")]
    [InlineData("12.5", true, "12.5")]
    [InlineData("12.50", true, "12.5")]
    [InlineData("843.9960", true, "843.996")]
    [InlineData("1047.228", true, "1047.228")]
    public void A_command_kg_text_is_read_by_value_and_the_ambiguous_shape_and_a_comma_are_refused(string text,
        bool accepted, string expected)
    {
        var read = InventoryOpeningCommandService.TryKilograms(text, out var quantity, out var code);

        Assert.Equal(accepted, read);
        if (accepted)
        {
            Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), quantity.Value);
        }
        else
        {
            Assert.Equal(expected, code);
            Assert.Contains(code, InventoryOpeningCodesV1.IssueCodes);
        }
    }

    [Fact]
    public void A_batch_kg_and_a_command_kg_give_the_same_answer_for_the_same_text()
    {
        foreach (var text in new[] { "12.500", "1.250.000", "12500", "12.5", "843.9960" })
        {
            var batch = InventoryOpeningBatchService.TryKilograms(text, out var batchKg, out var batchCode);
            var command = InventoryOpeningCommandService.TryKilograms(text, out var commandKg, out var commandCode);
            Assert.Equal(batch, command);
            Assert.Equal(batchKg, commandKg.Value);
            if (!batch)
            {
                Assert.Equal(InventoryOpeningBatchCodesV1.QuantityAmbiguous, batchCode);
                Assert.Equal(InventoryOpeningCodesV1.QuantityAmbiguous, commandCode);
            }
        }
    }

    [Theory]
    [InlineData("12.500", InventoryOpeningCostCodesV1.CostAmbiguous)]
    [InlineData("1.250.000", InventoryOpeningCostCodesV1.CostAmbiguous)]
    [InlineData("12,5", InventoryOpeningCostCodesV1.CostDecimalComma)]
    [InlineData("12.34567", InventoryOpeningCostCodesV1.ValidationFailed)]
    public void An_opening_cost_text_is_refused_with_its_own_code_inside_the_submit_set(string text, string code)
    {
        var error = Assert.Throws<InventoryOpeningCostException>(() => InventoryStore.ParseOpeningCost(Cost(text)));

        Assert.Equal(400, error.Status);
        Assert.Equal(code, error.Code);
        Assert.Contains(code, InventoryOpeningCostHttpCodesV1.SubmitStatus400Codes);
    }

    [Theory]
    [InlineData("12500", "12500")]
    [InlineData("12.5", "12.5")]
    [InlineData("12.50", "12.5")]
    [InlineData("12.3450", "12.345")]
    [InlineData("12.34560", "12.3456")]
    public void An_opening_cost_is_read_by_value(string text, string expected)
    {
        var (unitCost, _) = InventoryStore.ParseOpeningCost(Cost(text));

        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), unitCost);
    }

    [Fact]
    public void The_decide_route_keeps_its_one_400_code()
    {
        Assert.Equal([InventoryOpeningCostCodesV1.ValidationFailed], InventoryOpeningCostHttpCodesV1.Status400Codes);
    }

    private static SubmitInventoryOpeningCostV1 Cost(string text) =>
        new(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), text, "SENTETIK açılış maliyeti");
}
