using System.Globalization;
using GoymenERP.Modules.Inventory.Domain.Costing;
using static GoymenERP.Modules.Inventory.Domain.Costing.AverageCostMovementKind;
using static GoymenERP.Modules.Inventory.Domain.Costing.AverageCostUnreadableReason;

namespace GoymenERP.Inventory.UnitTests;

/// <summary>
/// SAT-D262..D267 (SINAN_KARARLARI_2026-11-10_SATIS_EK52), the deterministic moving-average purchase cost core: golden
/// examples at the 4-decimal internal scale (AwayFromZero), the transfer rule, the production rule, every point without a
/// figure answered Unreadable instead of a guess, and SAT-D302 (additional cost stays out of the v1 average). SENTETIK
/// data only.
/// </summary>
public sealed class InventoryAverageCostCalculatorTests
{
    private static AverageCostMovement Purchase(decimal qty, decimal before, decimal cost) =>
        new(PurchaseReceipt, qty, before, cost);

    private static void AssertKnown(AverageCostPosition position, decimal qty, decimal average)
    {
        Assert.Equal(AverageCostStatus.Known, position.Status);
        Assert.Equal((qty, average), (position.QuantityKg, position.AverageCostPerKg));
    }

    [Fact]
    public void The_first_purchase_receipt_sets_the_average_to_its_own_cost()
    {
        AssertKnown(AverageCostCalculator.Apply(null, Purchase(100m, 0m, 10m)), 100m, 10m);
    }

    [Fact]
    public void A_purchase_receipt_recalculates_the_weighted_average()
    {
        var first = AverageCostCalculator.Apply(null, Purchase(100m, 0m, 10m));
        AssertKnown(AverageCostCalculator.Apply(first, Purchase(50m, 100m, 13m)), 150m, 11.0000m);
    }

    [Fact]
    public void The_average_is_rounded_to_four_decimals_and_the_remainder_is_never_carried()
    {
        var first = AverageCostCalculator.Apply(null, Purchase(3m, 0m, 10m));
        // (30 + 44) / 7 = 10.571428... -> 10.5714
        AssertKnown(AverageCostCalculator.Apply(first, Purchase(4m, 3m, 11m)), 7m, 10.5714m);
    }

    [Theory]
    [InlineData("0.00025", "0.0003")]
    [InlineData("0.00024", "0.0002")]
    [InlineData("10.00005", "10.0001")]
    [InlineData("10.00004", "10.0000")]
    public void Rounding_is_away_from_zero_at_the_midpoint(string cost, string expected)
    {
        AssertKnown(AverageCostCalculator.Apply(null, Purchase(1m, 0m, decimal.Parse(cost, System.Globalization.CultureInfo.InvariantCulture))),
            1m, decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture));
    }

    [Fact]
    public void An_issue_keeps_the_average_and_lowers_the_quantity()
    {
        var held = AverageCostPosition.Known(150m, 11m);
        AssertKnown(AverageCostCalculator.Apply(held, new(Issue, 40m, 150m)), 110m, 11m);
    }

    [Fact]
    public void Zero_stock_keeps_the_last_average_and_the_next_receipt_restarts_from_its_own_cost()
    {
        // Sinan 2026-11-11 (SAT-D296): at zero stock the last average stays readable (a Value, not Unreadable).
        var empty = AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), new(Issue, 5m, 5m));
        AssertKnown(empty, 0m, 8m);
        AssertKnown(AverageCostCalculator.Apply(empty, Purchase(2m, 0m, 20m)), 2m, 20m);
    }

    [Fact]
    public void A_zero_cost_purchase_is_cost_unknown_and_never_enters_the_average()
    {
        // Sinan 2026-11-11 (SAT-D297): zero unit cost is "cost unknown" (Unreadable), sticky like the other reasons.
        var first = AverageCostCalculator.Apply(null, Purchase(5m, 0m, 0m));
        Assert.Equal(AverageCostStatus.Unreadable, first.Status);
        Assert.Equal(ZeroCostReceipt, first.UnreadableReason);

        var held = AverageCostPosition.Known(10m, 12m);
        var after = AverageCostCalculator.Apply(held, Purchase(4m, 10m, 0m));
        Assert.Equal(ZeroCostReceipt, after.UnreadableReason);
        Assert.Equal(ZeroCostReceipt, AverageCostCalculator.Apply(after, Purchase(1m, 14m, 9m)).UnreadableReason);
    }

    [Fact]
    public void A_transfer_enters_the_target_at_the_source_average_and_blends_with_the_target_stock()
    {
        var source = AverageCostPosition.Known(7m, 10.5714m);
        var target = AverageCostPosition.Known(3m, 12m);

        var result = AverageCostCalculator.ApplyTransfer(source, 7m, target, 3m, 2m);

        // (3 * 12 + 2 * 10.5714) / 5 = 11.42856 -> 11.4286
        AssertKnown(result.Source, 5m, 10.5714m);
        AssertKnown(result.Target, 5m, 11.4286m);
    }

    [Fact]
    public void A_transfer_into_an_empty_target_takes_the_source_average_unchanged()
    {
        var result = AverageCostCalculator.ApplyTransfer(AverageCostPosition.Known(10m, 9.5m), 10m, null, 0m, 4m);

        AssertKnown(result.Source, 6m, 9.5m);
        AssertKnown(result.Target, 4m, 9.5m);
    }

    [Theory]
    [InlineData("no-source")]
    [InlineData("unreadable-source")]
    [InlineData("quantity-above-source")]
    public void A_transfer_from_a_source_without_a_readable_average_leaves_the_target_unreadable(string fault)
    {
        AverageCostPosition? source = fault switch
        {
            "no-source" => null,
            "unreadable-source" => AverageCostPosition.Unreadable(ForeignCurrency),
            _ => AverageCostPosition.Known(1m, 5m),
        };
        var sourceOnHand = fault == "no-source" ? 0m : (source!.QuantityKg ?? 0m);

        var result = AverageCostCalculator.ApplyTransfer(source, sourceOnHand, null, 0m, 2m);

        Assert.Equal(AverageCostStatus.Unreadable, result.Target.Status);
        Assert.Equal(TransferSourceUnreadable, result.Target.UnreadableReason);
    }

    [Fact]
    public void A_cancelled_dispatch_returns_to_an_empty_source_at_the_dispatch_unit_cost()
    {
        // KLN-D64 (1): the reverse movement re-enters the source at the unit cost the dispatch used.
        var result = AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 9.5m), 4m, null, 0m, 4m, 9.5m);

        AssertKnown(result.DispatchedTo, 0m, 9.5m);
        AssertKnown(result.Source, 4m, 9.5m);
    }

    [Fact]
    public void A_cancelled_dispatch_never_uses_the_source_average_at_cancel_time()
    {
        // The source average moved from 9.5 to 12 after the dispatch. KLN-D64 (1): the 4 kg come back at 9.5, the
        // dispatch cost, and blend with the 6 kg held: (6 * 12 + 4 * 9.5) / 10 = 11.0. Using 12 would leave 12.
        var result = AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 9.5m), 4m, AverageCostPosition.Known(6m, 12m), 6m, 4m, 9.5m);

        AssertKnown(result.DispatchedTo, 0m, 9.5m);
        AssertKnown(result.Source, 10m, 11.0000m);
    }

    [Fact]
    public void A_cancelled_dispatch_blends_at_the_internal_scale_and_rounds_once()
    {
        // (3 * 12 + 4 * 10.5714) / 7 = 11.183657... -> 11.1837
        var result = AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 10.5714m), 4m, AverageCostPosition.Known(3m, 12m), 3m, 4m, 10.5714m);

        AssertKnown(result.Source, 7m, 11.1837m);
    }

    [Fact]
    public void A_cancelled_dispatch_leaves_the_dispatched_to_average_and_returns_the_dispatch_cost_not_that_average()
    {
        // The dispatch entered a position that blended to 11.4286 (the transfer golden above). Cancelling 2 kg issues
        // them there at that average and returns them to the source at 10.5714, the dispatch cost: the source comes back
        // to its pre-dispatch figure.
        var dispatch = AverageCostCalculator.ApplyTransfer(
            AverageCostPosition.Known(7m, 10.5714m), 7m, AverageCostPosition.Known(3m, 12m), 3m, 2m);

        var result = AverageCostCalculator.ApplyTransferDispatchCancel(
            dispatch.Target, 5m, dispatch.Source, 5m, 2m, 10.5714m);

        AssertKnown(result.DispatchedTo, 3m, 11.4286m);
        AssertKnown(result.Source, 7m, 10.5714m);
    }

    [Fact]
    public void A_transfer_receipt_shortage_is_valued_at_the_dispatch_unit_cost_not_the_average_at_receipt()
    {
        // KLN-D90: dispatched at 10.5714/kg; the moving average at receipt may since be 12, which is never used.
        var valuation = AverageCostCalculator.ValueTransferReceiptShortage(2.5m, 10.5714m);

        Assert.True(valuation.IsKnown);
        Assert.Equal((2.5m, (decimal?)10.5714m, (decimal?)26.4285m),
            (valuation.QuantityKg, valuation.UnitCostPerKg, valuation.Value));
    }

    [Fact]
    public void A_transfer_receipt_shortage_value_is_left_unrounded_for_the_finance_posting_spec()
    {
        var valuation = AverageCostCalculator.ValueTransferReceiptShortage(0.333m, 10.5714m);

        Assert.Equal(3.5202762m, valuation.Value);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("0")]
    public void A_transfer_receipt_shortage_without_a_known_dispatch_cost_has_no_value(string? dispatchUnitCost)
    {
        decimal? cost = dispatchUnitCost is null ? null : decimal.Parse(dispatchUnitCost, CultureInfo.InvariantCulture);

        var valuation = AverageCostCalculator.ValueTransferReceiptShortage(4m, cost);

        Assert.False(valuation.IsKnown);
        Assert.Equal((4m, (decimal?)null, (decimal?)null),
            (valuation.QuantityKg, valuation.UnitCostPerKg, valuation.Value));
    }

    [Fact]
    public void A_transfer_receipt_shortage_refuses_a_non_positive_quantity_or_a_negative_dispatch_cost()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ValueTransferReceiptShortage(0m, 10m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ValueTransferReceiptShortage(-1m, 10m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ValueTransferReceiptShortage(1m, -0.01m));
    }

    [Fact]
    public void A_cancelled_dispatch_without_a_known_dispatch_cost_leaves_the_source_unreadable_not_at_its_own_average()
    {
        var known = AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 9.5m), 4m, AverageCostPosition.Known(6m, 12m), 6m, 4m, null);
        AssertKnown(known.DispatchedTo, 0m, 9.5m);
        Assert.Equal((AverageCostStatus.Unreadable, TransferSourceUnreadable), (known.Source.Status, known.Source.UnreadableReason));

        // A source that is already unreadable keeps its own reason.
        var unreadable = AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 9.5m), 4m, AverageCostPosition.Unreadable(ForeignCurrency), 6m, 4m, null);
        Assert.Equal(ForeignCurrency, unreadable.Source.UnreadableReason);
    }

    [Fact]
    public void A_cancelled_dispatch_refuses_a_negative_dispatch_cost_and_treats_zero_as_cost_unknown()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 9.5m), 4m, null, 0m, 4m, -0.0001m));

        var zero = AverageCostCalculator.ApplyTransferDispatchCancel(
            AverageCostPosition.Known(4m, 9.5m), 4m, AverageCostPosition.Known(6m, 12m), 6m, 4m, 0m);
        Assert.Equal((AverageCostStatus.Unreadable, ZeroCostReceipt), (zero.Source.Status, zero.Source.UnreadableReason));
    }

    [Fact]
    public void An_issue_beyond_the_held_quantity_is_negative_stock_and_unreadable_not_clamped()
    {
        // SAT-D318 (1): stock never goes below zero. Staying fail-closed on a breach is the decision file's author
        // reading (SAT-D318 (4), SAT-D323 (2)).
        var result = AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), new(Issue, 6m, 5m));
        Assert.Equal((AverageCostStatus.Unreadable, NegativeStock), (result.Status, result.UnreadableReason));
        Assert.Null(result.AverageCostPerKg);
        Assert.Null(result.QuantityKg);
    }

    [Fact]
    public void An_issue_from_a_position_the_ledger_never_costed_is_negative_stock_unreadable()
    {
        var result = AverageCostCalculator.Apply(null, new(Issue, 1m, 0m));
        Assert.Equal(NegativeStock, result.UnreadableReason);
    }

    [Fact]
    public void A_production_receipt_never_enters_the_average_and_leaves_the_position_unreadable()
    {
        // OPEN-INV-AVGCOST-PRODUCTION: mixed purchased/produced stock has no decided cost.
        var result = AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), new(ProductionReceipt, 2m, 5m));
        Assert.Equal((AverageCostStatus.Unreadable, ProductionSource), (result.Status, result.UnreadableReason));
    }

    [Fact]
    public void An_unclassified_return_stays_unreadable()
    {
        var result = AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), new(AverageCostMovementKind.Return, 1m, 5m));
        Assert.Equal(AverageCostUnreadableReason.Return, result.UnreadableReason);
    }

    [Fact]
    public void A_customer_return_enters_at_the_original_issue_cost_and_blends_like_a_receipt()
    {
        // SAT-D303 / KLN-D64: 10 kg held at 12, 2 kg return at the original issue's 9: (10 * 12 + 2 * 9) / 12 = 11.5.
        var result = AverageCostCalculator.Apply(AverageCostPosition.Known(10m, 12m), new(CustomerReturn, 2m, 10m, 9m));
        AssertKnown(result, 12m, 11.5000m);

        // (3 * 10 + 1 * 11) / 4 = 10.25; a return into a position at zero blends from nothing.
        AssertKnown(AverageCostCalculator.Apply(AverageCostPosition.Known(3m, 10m), new(CustomerReturn, 1m, 3m, 11m)), 4m, 10.2500m);
        AssertKnown(AverageCostCalculator.Apply(null, new(CustomerReturn, 2m, 0m, 7m)), 2m, 7m);
    }

    [Fact]
    public void A_customer_return_without_its_original_cost_is_unreadable_and_a_zero_cost_is_unknown()
    {
        var held = AverageCostPosition.Known(10m, 12m);
        Assert.Equal(AverageCostUnreadableReason.Return, AverageCostCalculator.Apply(held, new(CustomerReturn, 2m, 10m)).UnreadableReason);
        Assert.Equal(ZeroCostReceipt, AverageCostCalculator.Apply(held, new(CustomerReturn, 2m, 10m, 0m)).UnreadableReason);
        Assert.Equal(
            ForeignCurrency,
            AverageCostCalculator.Apply(held, new(CustomerReturn, 2m, 10m, 9m, IsBaseCurrency: false)).UnreadableReason);
        Assert.Equal(LedgerStockMismatch, AverageCostCalculator.Apply(held, new(CustomerReturn, 2m, 11m, 9m)).UnreadableReason);
    }

    [Fact]
    public void A_purchase_return_leaves_at_the_original_purchase_cost_and_recalculates_the_average()
    {
        // SAT-D306: 150 kg at 11 (100 at 10 + 50 at 13); returning 50 kg of the 13 lot leaves (1650 - 650) / 100 = 10.
        var result = AverageCostCalculator.Apply(AverageCostPosition.Known(150m, 11m), new(PurchaseReturn, 50m, 150m, 13m));
        AssertKnown(result, 100m, 10.0000m);

        // (3 * 10 - 1 * 11) / 2 = 9.5; (7 * 10.3333 - 2 * 9) / 5 = 10.86662 -> 10.8666.
        AssertKnown(AverageCostCalculator.Apply(AverageCostPosition.Known(3m, 10m), new(PurchaseReturn, 1m, 3m, 11m)), 2m, 9.5000m);
        AssertKnown(
            AverageCostCalculator.Apply(AverageCostPosition.Known(7m, 10.3333m), new(PurchaseReturn, 2m, 7m, 9m)), 5m, 10.8666m);
    }

    [Fact]
    public void A_purchase_return_that_empties_the_position_keeps_the_last_average_only_without_a_left_over_value()
    {
        AssertKnown(AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), new(PurchaseReturn, 5m, 5m, 8m)), 0m, 8m);

        // SAT-D306 (c): a residual value would need a cost-difference record whose posting is not specified: fail-closed.
        Assert.Equal(
            AverageCostUnreadableReason.Return,
            AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), new(PurchaseReturn, 5m, 5m, 9m)).UnreadableReason);
    }

    [Fact]
    public void A_purchase_return_never_produces_a_negative_or_zero_average()
    {
        // 10 kg at 2 hold 20; returning 5 kg at 5 takes 25 out: the remaining value is negative -> unreadable, no guess.
        Assert.Equal(
            AverageCostUnreadableReason.Return,
            AverageCostCalculator.Apply(AverageCostPosition.Known(10m, 2m), new(PurchaseReturn, 5m, 10m, 5m)).UnreadableReason);

        // Exactly zero remaining value with stock left is not a readable average either.
        Assert.Equal(
            AverageCostUnreadableReason.Return,
            AverageCostCalculator.Apply(AverageCostPosition.Known(10m, 2m), new(PurchaseReturn, 5m, 10m, 4m)).UnreadableReason);
    }

    [Fact]
    public void A_purchase_return_beyond_the_held_stock_or_without_its_original_cost_is_unreadable()
    {
        var held = AverageCostPosition.Known(5m, 8m);
        Assert.Equal(NegativeStock, AverageCostCalculator.Apply(null, new(PurchaseReturn, 1m, 0m, 8m)).UnreadableReason);
        Assert.Equal(NegativeStock, AverageCostCalculator.Apply(held, new(PurchaseReturn, 6m, 5m, 8m)).UnreadableReason);
        Assert.Equal(AverageCostUnreadableReason.Return, AverageCostCalculator.Apply(held, new(PurchaseReturn, 1m, 5m)).UnreadableReason);
        Assert.Equal(ZeroCostReceipt, AverageCostCalculator.Apply(held, new(PurchaseReturn, 1m, 5m, 0m)).UnreadableReason);
        Assert.Equal(
            UnitConversion,
            AverageCostCalculator.Apply(held, new(PurchaseReturn, 1m, 5m, 8m, UnitCostIsPerStockKg: false)).UnreadableReason);
        Assert.Equal(
            ForeignCurrency,
            AverageCostCalculator.Apply(held, new(PurchaseReturn, 1m, 5m, 8m, IsBaseCurrency: false)).UnreadableReason);
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(held, new(PurchaseReturn, 1m, 5m, -1m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(held, new(CustomerReturn, 1m, 5m, -1m)));
    }

    [Fact]
    public void The_purchase_return_cost_difference_check_answers_exactly_where_the_ledger_step_turns_unreadable()
    {
        // SAT-D371 / SAT-D306 (c): the refusal predicate and the ledger step read one rule. Each row: held kg, held
        // average, returned kg, return cost. SENTETIK figures.
        (decimal HeldKg, decimal Average, decimal Kg, decimal Cost)[] cases =
        [
            (150m, 11m, 50m, 13m), // (1650 - 650) / 100 = 10: no difference.
            (3m, 10m, 1m, 11m), // remaining value 19 over 2 kg: no difference.
            (5m, 8m, 5m, 8m), // empties at the average: no left-over value.
            (5m, 8m, 5m, 9m), // empties with a left-over value of -5: difference.
            (5m, 8m, 5m, 7m), // empties with a left-over value of 5: difference.
            (10m, 2m, 5m, 5m), // remaining value -5 with stock left: difference.
            (10m, 2m, 5m, 4m), // remaining value exactly 0 with stock left: difference.
        ];
        foreach (var (heldKg, average, kg, cost) in cases)
        {
            var held = AverageCostPosition.Known(heldKg, average);
            var stepIsUnreadable = AverageCostCalculator.Apply(held, new(PurchaseReturn, kg, heldKg, cost)).Status
                == AverageCostStatus.Unreadable;
            Assert.Equal(stepIsUnreadable, AverageCostCalculator.PurchaseReturnLeavesCostDifference(held, kg, cost));
        }

        Assert.False(AverageCostCalculator.PurchaseReturnLeavesCostDifference(AverageCostPosition.Known(150m, 11m), 50m, 13m));
        Assert.True(AverageCostCalculator.PurchaseReturnLeavesCostDifference(AverageCostPosition.Known(5m, 8m), 5m, 9m));
        Assert.True(AverageCostCalculator.PurchaseReturnLeavesCostDifference(AverageCostPosition.Known(10m, 2m), 5m, 4m));
    }

    [Fact]
    public void The_purchase_return_cost_difference_check_has_no_figure_without_a_readable_covering_position()
    {
        // An unreadable position or a return larger than the position keeps its own rule; nothing is measured here.
        Assert.False(AverageCostCalculator.PurchaseReturnLeavesCostDifference(
            AverageCostPosition.Unreadable(AverageCostUnreadableReason.Return), 1m, 8m));
        Assert.False(AverageCostCalculator.PurchaseReturnLeavesCostDifference(AverageCostPosition.Known(5m, 8m), 6m, 1m));

        // An unknown cost is never passed in as zero, and a return moves a positive quantity.
        var held = AverageCostPosition.Known(5m, 8m);
        Assert.Throws<ArgumentNullException>(() => AverageCostCalculator.PurchaseReturnLeavesCostDifference(null!, 1m, 8m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.PurchaseReturnLeavesCostDifference(held, 0m, 8m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.PurchaseReturnLeavesCostDifference(held, 1m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.PurchaseReturnLeavesCostDifference(held, 1m, -1m));
    }

    [Fact]
    public void An_approved_opening_cost_seeds_only_an_untracked_position_with_a_positive_cost()
    {
        // SAT-D304: the entered cost costs the whole stock on hand; afterwards receipts blend normally.
        var opening = AverageCostCalculator.ApplyOpeningCost(null, 10m, 12.5m);
        AssertKnown(opening, 10m, 12.5m);
        AssertKnown(AverageCostCalculator.Apply(opening, Purchase(10m, 10m, 14.5m)), 20m, 13.5000m);

        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyOpeningCost(opening, 10m, 12.5m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyOpeningCost(null, 0m, 12.5m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyOpeningCost(null, 10m, 0m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyOpeningCost(null, 10m, 1.00001m));
    }

    [Fact]
    public void The_movement_kind_numbers_are_pinned()
    {
        Assert.Equal(
            [(1, "PurchaseReceipt"), (2, "Issue"), (3, "ProductionReceipt"), (4, "Return"), (5, "CustomerReturn"), (6, "PurchaseReturn")],
            Enum.GetValues<AverageCostMovementKind>().Select(kind => ((int)kind, kind.ToString())).Order());
    }

    [Theory]
    [InlineData("unit", UnitConversion)]
    [InlineData("fx", ForeignCurrency)]
    public void An_undecided_receipt_input_is_unreadable_instead_of_a_guess(string fault, AverageCostUnreadableReason expected)
    {
        var movement = fault switch
        {
            "unit" => Purchase(1m, 0m, 10m) with { UnitCostIsPerStockKg = false },
            _ => Purchase(1m, 0m, 10m) with { IsBaseCurrency = false },
        };

        var result = AverageCostCalculator.Apply(null, movement);

        Assert.Equal((AverageCostStatus.Unreadable, expected), (result.Status, result.UnreadableReason));
    }

    [Fact]
    public void Additional_cost_never_enters_the_average_and_the_receipt_enters_at_its_own_purchase_price()
    {
        // SAT-D302 (1): freight and customs stay outside the v1 average; nothing turns the position unreadable.
        var first = AverageCostCalculator.Apply(null, Purchase(100m, 0m, 10m) with { AdditionalCostPerStockKg = 1.5m });
        AssertKnown(first, 100m, 10m);

        // (100 * 10 + 50 * 13) / 150 = 11.0000, the 2.25 additional cost is not blended in.
        var second = AverageCostCalculator.Apply(first, Purchase(50m, 100m, 13m) with { AdditionalCostPerStockKg = 2.25m });
        AssertKnown(second, 150m, 11.0000m);
        Assert.Equal(second, AverageCostCalculator.Apply(first, Purchase(50m, 100m, 13m)));
    }

    [Fact]
    public void Stock_the_ledger_never_costed_is_not_blended_into_the_average()
    {
        // 10 kg are on hand but the ledger costed none (for example opening stock without an entered cost, SAT-D304 (2):
        // the cost reads "yok", it is not counted as zero or guessed).
        var result = AverageCostCalculator.Apply(null, Purchase(5m, 10m, 12m));
        Assert.Equal(LedgerStockMismatch, result.UnreadableReason);

        var tracked = AverageCostCalculator.Apply(AverageCostPosition.Known(5m, 8m), Purchase(5m, 7m, 12m));
        Assert.Equal(LedgerStockMismatch, tracked.UnreadableReason);
    }

    [Fact]
    public void An_unreadable_position_is_sticky_for_every_later_movement()
    {
        // Every reason stays sticky, NegativeStock included: the core never reopens a position by itself (for
        // NegativeStock this is the decision file's author reading of SAT-D318 (4) and SAT-D323 (2)).
        foreach (var reason in Enum.GetValues<AverageCostUnreadableReason>())
        {
            var unreadable = AverageCostPosition.Unreadable(reason);
            Assert.Same(unreadable, AverageCostCalculator.Apply(unreadable, Purchase(1m, 0m, 10m)));
            Assert.Same(unreadable, AverageCostCalculator.Apply(unreadable, new(Issue, 1m, 0m)));
        }
    }

    [Fact]
    public void The_calculation_is_deterministic()
    {
        var held = AverageCostPosition.Known(3m, 10m);
        Assert.Equal(
            AverageCostCalculator.Apply(held, Purchase(4m, 3m, 11m)),
            AverageCostCalculator.Apply(held, Purchase(4m, 3m, 11m)));
    }

    [Fact]
    public void Invalid_movements_are_refused()
    {
        Assert.Throws<ArgumentNullException>(() => AverageCostCalculator.Apply(null, null!));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(null, Purchase(0m, 0m, 1m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(null, Purchase(-1m, 0m, 1m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(null, Purchase(1m, -1m, 1m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(null, Purchase(1m, 0m, -1m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(null, new(PurchaseReceipt, 1m, 0m)));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.Apply(null, new((AverageCostMovementKind)99, 1m, 0m)));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AverageCostCalculator.Apply(null, Purchase(1m, 0m, 1m) with { AdditionalCostPerStockKg = -0.01m }));
        Assert.Throws<ArgumentOutOfRangeException>(
            () => AverageCostCalculator.Apply(AverageCostPosition.Known(1m, 1m), new(Issue, 1m, 1m, AdditionalCostPerStockKg: 1m)));
    }

    [Fact]
    public void A_position_is_known_with_non_negative_four_decimal_figures_or_unreadable_without_numbers()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostPosition.Known(-1m, 1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostPosition.Known(1m, -1m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostPosition.Known(1m, 1.00001m));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostPosition.Unreadable((AverageCostUnreadableReason)0));
        var unreadable = AverageCostPosition.Unreadable(NegativeStock);
        Assert.Equal((null, null), (unreadable.QuantityKg, unreadable.AverageCostPerKg));
    }

    [Fact]
    public void The_persisted_reason_numbers_are_pinned()
    {
        Assert.Equal(
            [1, 2, 3, 4, 5, 6, 7, 8, 9],
            Enum.GetValues<AverageCostUnreadableReason>().Select(reason => (int)reason).Order());
        Assert.Equal((1, 2), ((int)AverageCostStatus.Known, (int)AverageCostStatus.Unreadable));
        Assert.Equal(4, AverageCostPrecision.InternalScale);
    }
    // URN-D27 structural contracts only. Synthetic identities are not approved live company/unit profiles.
    private static AverageCostBaseUnitBindingV1 BaseUnit(string? changed = null, int scale = 3) => new(
        changed == "company" ? Guid.Parse("bc270000-0000-4000-8000-000000000002") : Guid.Parse("bc270000-0000-4000-8000-000000000001"),
        changed == "unit" ? Guid.Parse("bc270000-0000-4000-8000-000000000004") : Guid.Parse("bc270000-0000-4000-8000-000000000003"),
        changed == "profile" ? Guid.Parse("bc270000-0000-4000-8000-000000000006") : Guid.Parse("bc270000-0000-4000-8000-000000000005"),
        changed == "version" ? 2 : 1, changed == "scale" ? 2 : scale,
        changed == "currency" ? Guid.Parse("bc270000-0000-4000-8000-000000000008") : Guid.Parse("bc270000-0000-4000-8000-000000000007"));

    [Theory]
    [InlineData(0)] [InlineData(2)] [InlineData(3)] [InlineData(28)]
    public void Bound_base_units_share_the_existing_receipt_issue_and_original_return_math(int scale)
    {
        var basis = BaseUnit(scale: scale);
        AverageCostPosition? legacy = null, bound = null;
        var steps = new[] { Purchase(3m, 0m, 10m), Purchase(4m, 3m, 11m), new AverageCostMovement(Issue, 2m, 7m),
            new AverageCostMovement(CustomerReturn, 1m, 5m, 11m), new AverageCostMovement(PurchaseReturn, 1m, 6m, 10m) };
        foreach (var step in steps)
        {
            legacy = AverageCostCalculator.Apply(legacy, step);
            bound = AverageCostCalculator.ApplyInBaseUnit(bound, new(basis, step.Kind, step.QuantityKg,
                step.StockOnHandBeforeKg, step.UnitCostPerStockKg));
            Assert.Equal((legacy.Status, legacy.QuantityKg, legacy.AverageCostPerKg, legacy.UnreadableReason),
                (bound.Status, bound.QuantityInBaseUnit, bound.AverageCostPerBaseUnit, bound.UnreadableReason));
            Assert.Equal(basis, bound.BaseUnitBinding);
        }
    }

    [Theory]
    [InlineData("company")] [InlineData("unit")] [InlineData("profile")]
    [InlineData("version")] [InlineData("scale")] [InlineData("currency")]
    public void A_bound_cost_history_cannot_be_relabelled_or_mixed_with_a_different_binding(string changed)
    {
        var original = AverageCostPosition.KnownInBaseUnit(BaseUnit(), 2m, 10m);
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyInBaseUnit(original,
            new(BaseUnit(changed), PurchaseReceipt, 1m, 2m, 20m)));
        Assert.Equal(2m, original.QuantityInBaseUnit); Assert.Equal(10m, original.AverageCostPerBaseUnit);
        Assert.Equal(BaseUnit(), original.BaseUnitBinding);
    }

    [Theory]
    [InlineData(0, "1.1", "0")] [InlineData(2, "1.001", "0")] [InlineData(2, "1", "0.001")]
    public void Bound_physical_inputs_use_only_the_supplied_profile_scale_without_rounding(int scale, string quantity, string before)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyInBaseUnit(null,
            new(BaseUnit(scale: scale), PurchaseReceipt, decimal.Parse(quantity, CultureInfo.InvariantCulture),
                decimal.Parse(before, CultureInfo.InvariantCulture), 10m)));
    }

    [Theory]
    [InlineData("apply")] [InlineData("restore")] [InlineData("reverse")] [InlineData("opening")]
    [InlineData("transfer-source")] [InlineData("transfer-target")]
    [InlineData("cancel-source")] [InlineData("cancel-target")] [InlineData("return-read")]
    public void Legacy_kg_paths_cannot_strip_a_bound_positions_identity(string entry)
    {
        var bound = AverageCostPosition.KnownInBaseUnit(BaseUnit(), 2m, 10m);
        Assert.Throws<InvalidOperationException>(() =>
        {
            switch (entry)
            {
                case "apply": AverageCostCalculator.Apply(bound, new(Issue, 1m, 2m)); break;
                case "restore": AverageCostCalculator.RestoreKnownMovementValue(bound, 2m, 1m, ExactCostRatio.Of(10m)); break;
                case "reverse": AverageCostCalculator.ReverseRecordedPoolEffect(bound, 2m, 1m, ExactCostRatio.Of(10m)); break;
                case "opening": AverageCostCalculator.ApplyOpeningCost(bound, 2m, 10m); break;
                case "transfer-source": AverageCostCalculator.ApplyTransfer(bound, 2m, null, 0m, 1m); break;
                case "transfer-target": AverageCostCalculator.ApplyTransfer(null, 0m, bound, 2m, 1m); break;
                case "cancel-source": AverageCostCalculator.ApplyTransferDispatchCancel(null, 0m, bound, 2m, 1m, 10m); break;
                case "cancel-target": AverageCostCalculator.ApplyTransferDispatchCancel(bound, 2m, null, 0m, 1m, 10m); break;
                default: AverageCostCalculator.PurchaseReturnLeavesCostDifference(bound, 1m, 10m); break;
            }
        });
        Assert.Throws<InvalidOperationException>(() => bound.QuantityKg);
        Assert.Throws<InvalidOperationException>(() => bound.AverageCostPerKg);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void A_new_binding_does_not_adopt_or_rename_legacy_unbound_state(bool unreadable)
    {
        var old = unreadable ? AverageCostPosition.Unreadable(UnitConversion) : AverageCostPosition.Known(2m, 10m);
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyInBaseUnit(old,
            new(BaseUnit(), PurchaseReceipt, 1m, 2m, 10m)));
        Assert.Null(old.BaseUnitBinding);
    }

    [Theory]
    [InlineData("conversion", AverageCostUnreadableReason.UnitConversion)]
    [InlineData("foreign", AverageCostUnreadableReason.ForeignCurrency)]
    [InlineData("zero", AverageCostUnreadableReason.ZeroCostReceipt)]
    [InlineData("stock", AverageCostUnreadableReason.LedgerStockMismatch)]
    public void Missing_conversion_currency_or_cost_evidence_retains_the_binding_but_never_invents_a_value(string fault, AverageCostUnreadableReason reason)
    {
        var basis = BaseUnit();
        var result = AverageCostCalculator.ApplyInBaseUnit(null, new(basis, PurchaseReceipt, 1m, fault == "stock" ? 1m : 0m,
            fault == "zero" ? 0m : 10m, UnitCostIsPerBaseUnit: fault != "conversion", IsBaseCurrency: fault != "foreign"));
        Assert.Equal(AverageCostStatus.Unreadable, result.Status); Assert.Equal(reason, result.UnreadableReason);
        Assert.Equal(basis, result.BaseUnitBinding); Assert.Null(result.QuantityInBaseUnit); Assert.Null(result.AverageCostPerBaseUnit);
        Assert.Same(result, AverageCostCalculator.ApplyInBaseUnit(result, new(basis, PurchaseReceipt, 1m, 0m, 10m)));
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyInBaseUnit(result, new(BaseUnit("unit"), PurchaseReceipt, 1m, 0m, 10m)));
    }

    [Theory]
    [InlineData("company")] [InlineData("unit")] [InlineData("profile")] [InlineData("currency")]
    [InlineData("zero-version")] [InlineData("negative-version")] [InlineData("negative-scale")] [InlineData("overflow-scale")]
    public void Structural_binding_rejects_missing_identity_or_unrepresentable_scale_without_claiming_approval(string fault)
    {
        var b = BaseUnit();
        Assert.ThrowsAny<ArgumentException>(() => new AverageCostBaseUnitBindingV1(fault == "company" ? Guid.Empty : b.CompanyId,
            fault == "unit" ? Guid.Empty : b.UnitId, fault == "profile" ? Guid.Empty : b.UnitProfileId,
            fault == "zero-version" ? 0 : fault == "negative-version" ? -1 : b.UnitProfileVersion,
            fault == "negative-scale" ? -1 : fault == "overflow-scale" ? 29 : b.QuantityScale,
            fault == "currency" ? Guid.Empty : b.BaseCurrencyId));
    }

    [Fact]
    public void Legacy_position_JSON_and_movement_positional_constructor_remain_unchanged()
    {
        var movement = new AverageCostMovement(PurchaseReceipt, 2m, 0m, 10m);
        var (kind, quantity, before, price, perKg, currency, additional) = movement;
        Assert.Equal((PurchaseReceipt, 2m, 0m, (decimal?)10m, true, true, (decimal?)null), (kind, quantity, before, price, perKg, currency, additional));
        var position = AverageCostCalculator.Apply(null, movement);
        using var json = System.Text.Json.JsonDocument.Parse(System.Text.Json.JsonSerializer.Serialize(position));
        Assert.Equal(new[] { "Status", "QuantityKg", "AverageCostPerKg", "UnreadableReason" }, json.RootElement.EnumerateObject().Select(x => x.Name));
        Assert.Equal(2m, json.RootElement.GetProperty("QuantityKg").GetDecimal());
        Assert.Equal(10m, json.RootElement.GetProperty("AverageCostPerKg").GetDecimal());
        Assert.Null(position.BaseUnitBinding);
    }

    [Theory]
    [InlineData(0)] [InlineData(2)] [InlineData(3)] [InlineData(28)]
    public void Base_unit_opening_transfer_and_original_dispatch_cancel_reuse_legacy_math(int scale)
    {
        var binding = BaseUnit(scale: scale);
        var legacy = AverageCostCalculator.ApplyOpeningCost(null, 10m, 12m);
        var bound = AverageCostCalculator.ApplyOpeningCostInBaseUnit(null, binding, 10m, 12m);
        AssertBoundEquivalent(legacy, bound, binding);
        var target = AverageCostCalculator.ApplyOpeningCost(null, 4m, 20m);
        var boundTarget = AverageCostCalculator.ApplyOpeningCostInBaseUnit(null, binding, 4m, 20m);
        var transfer = AverageCostCalculator.ApplyTransfer(legacy, 10m, target, 4m, 3m);
        var boundTransfer = AverageCostCalculator.ApplyTransferInBaseUnit(binding, bound, 10m, boundTarget, 4m, 3m);
        AssertBoundEquivalent(transfer.Source, boundTransfer.Source, binding);
        AssertBoundEquivalent(transfer.Target, boundTransfer.Target, binding);
        // A different price at the source does not reinterpret the original dispatch cost on cancellation.
        var newSource = AverageCostCalculator.Apply(transfer.Source, Purchase(1m, 7m, 30m));
        var newBoundSource = AverageCostCalculator.ApplyInBaseUnit(boundTransfer.Source,
            new(binding, PurchaseReceipt, 1m, 7m, 30m));
        var cancel = AverageCostCalculator.ApplyTransferDispatchCancel(transfer.Target, 7m, newSource, 8m, 3m, 12m);
        var boundCancel = AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(binding,
            boundTransfer.Target, 7m, newBoundSource, 8m, 3m, 12m);
        AssertBoundEquivalent(cancel.DispatchedTo, boundCancel.DispatchedTo, binding);
        AssertBoundEquivalent(cancel.Source, boundCancel.Source, binding);
        Assert.Equal(12m, bound.AverageCostPerBaseUnit); // Immutable source history remains untouched.
    }

    [Theory]
    [InlineData("company")] [InlineData("unit")] [InlineData("profile")]
    [InlineData("version")] [InlineData("scale")] [InlineData("currency")]
    public void Bound_transfer_and_cancel_refuse_either_foreign_history_before_computing(string changed)
    {
        var binding = BaseUnit();
        var position = AverageCostPosition.KnownInBaseUnit(binding, 10m, 12m);
        var foreign = AverageCostPosition.KnownInBaseUnit(BaseUnit(changed), 10m, 12m);
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyTransferInBaseUnit(binding,
            foreign, 10m, position, 10m, 1m));
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyTransferInBaseUnit(binding,
            position, 10m, foreign, 10m, 1m));
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(binding,
            foreign, 10m, position, 10m, 1m, 12m));
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(binding,
            position, 10m, foreign, 10m, 1m, 12m));
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.PurchaseReturnLeavesCostDifferenceInBaseUnit(
            position, BaseUnit(changed), 1m, 12m));
        Assert.Equal(10m, position.QuantityInBaseUnit);
        Assert.Equal(12m, position.AverageCostPerBaseUnit);
    }

    [Theory]
    [InlineData("source")] [InlineData("target")] [InlineData("quantity")]
    public void Bound_transfer_and_cancel_do_not_round_out_of_profile_physical_inputs(string field)
    {
        var binding = BaseUnit(scale: 0);
        var position = AverageCostPosition.KnownInBaseUnit(binding, 10m, 12m);
        var sourceBefore = field == "source" ? 10.1m : 10m;
        var targetBefore = field == "target" ? 10.1m : 10m;
        var quantity = field == "quantity" ? 1.1m : 1m;
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyTransferInBaseUnit(binding,
            position, sourceBefore, position, targetBefore, quantity));
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(binding,
            position, sourceBefore, position, targetBefore, quantity, 12m));
    }

    [Theory]
    [InlineData(true)] [InlineData(false)]
    public void A_bound_opening_never_overwrites_or_adopts_existing_history(bool bound)
    {
        var binding = BaseUnit();
        var current = bound ? AverageCostPosition.KnownInBaseUnit(binding, 2m, 10m)
            : AverageCostPosition.Known(2m, 10m);
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyOpeningCostInBaseUnit(current,
            binding, 2m, 15m));
    }

    [Theory]
    [InlineData("scale")] [InlineData("zero-stock")] [InlineData("zero-cost")] [InlineData("cost-precision")]
    public void Bound_opening_preserves_existing_positive_price_and_exact_scale_rules(string fault)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => AverageCostCalculator.ApplyOpeningCostInBaseUnit(null,
            BaseUnit(scale: 0), fault == "scale" ? 1.1m : fault == "zero-stock" ? 0m : 2m,
            fault == "zero-cost" ? 0m : fault == "cost-precision" ? 10.12345m : 10m));
    }

    [Theory]
    [InlineData(null)] [InlineData(0)] [InlineData(12)]
    public void Bound_cancel_retains_missing_zero_or_original_dispatch_price_rules(int? price)
    {
        var binding = BaseUnit();
        var source = AverageCostPosition.Known(2m, 30m);
        var destination = AverageCostPosition.Known(3m, 20m);
        var expected = AverageCostCalculator.ApplyTransferDispatchCancel(destination, 3m, source, 2m, 1m, price);
        var actual = AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(binding,
            AverageCostPosition.KnownInBaseUnit(binding, 3m, 20m), 3m,
            AverageCostPosition.KnownInBaseUnit(binding, 2m, 30m), 2m, 1m, price);
        AssertBoundEquivalent(expected.DispatchedTo, actual.DispatchedTo, binding);
        AssertBoundEquivalent(expected.Source, actual.Source, binding);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public void Bound_transfer_from_unknown_source_keeps_identity_on_both_unreadable_results(bool missing)
    {
        var binding = BaseUnit();
        AverageCostPosition? current = missing ? null : AverageCostCalculator.ApplyInBaseUnit(null,
            new(binding, PurchaseReceipt, 1m, 0m, 0m));
        var result = AverageCostCalculator.ApplyTransferInBaseUnit(binding, current, 0m, null, 0m, 1m);
        Assert.Equal(binding, result.Source.BaseUnitBinding);
        Assert.Equal(binding, result.Target.BaseUnitBinding);
        Assert.Equal(AverageCostStatus.Unreadable, result.Source.Status);
        Assert.Equal(TransferSourceUnreadable, result.Target.UnreadableReason);
        Assert.Null(result.Target.AverageCostPerBaseUnit);
    }

    [Theory]
    [InlineData(1, 10)] [InlineData(2, 10)] [InlineData(2, 11)] [InlineData(1, 30)] [InlineData(3, 10)]
    public void Bound_purchase_return_difference_guard_reuses_existing_rule(int quantity, int cost)
    {
        var binding = BaseUnit(scale: 0);
        var expected = AverageCostCalculator.PurchaseReturnLeavesCostDifference(AverageCostPosition.Known(2m, 10m), quantity, cost);
        var actual = AverageCostCalculator.PurchaseReturnLeavesCostDifferenceInBaseUnit(
            AverageCostPosition.KnownInBaseUnit(binding, 2m, 10m), binding, quantity, cost);
        Assert.Equal(expected, actual);
    }

    [Theory]
    [InlineData("source")] [InlineData("target")]
    public void Bound_transfers_never_adopt_legacy_kilogram_history(string side)
    {
        var binding = BaseUnit();
        var legacy = AverageCostPosition.Known(2m, 10m);
        var bound = AverageCostPosition.KnownInBaseUnit(binding, 2m, 10m);
        var source = side == "source" ? legacy : bound;
        var target = side == "target" ? legacy : bound;
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyTransferInBaseUnit(binding,
            source, 2m, target, 2m, 1m));
        Assert.Throws<InvalidOperationException>(() => AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(binding,
            source, 2m, target, 2m, 1m, 10m));
    }

    [Fact]
    public void Bound_entry_points_require_identity_even_when_no_previous_position_exists()
    {
        Assert.Throws<ArgumentNullException>(() => AverageCostCalculator.ApplyOpeningCostInBaseUnit(null, null!, 2m, 10m));
        Assert.Throws<ArgumentNullException>(() => AverageCostCalculator.ApplyTransferInBaseUnit(null!, null, 0m, null, 0m, 1m));
        Assert.Throws<ArgumentNullException>(() => AverageCostCalculator.ApplyTransferDispatchCancelInBaseUnit(null!,
            null, 0m, null, 0m, 1m, 10m));
    }

    private static void AssertBoundEquivalent(AverageCostPosition expected, AverageCostPosition actual,
        AverageCostBaseUnitBindingV1 binding)
    {
        Assert.Equal((expected.Status, expected.QuantityKg, expected.AverageCostPerKg, expected.UnreadableReason),
            (actual.Status, actual.QuantityInBaseUnit, actual.AverageCostPerBaseUnit, actual.UnreadableReason));
        Assert.Equal(binding, actual.BaseUnitBinding);
    }

}
