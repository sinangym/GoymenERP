using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Engines;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Manufacturing.UnitTests.Engines;

/// <summary>
/// MFG-6 slice 2: a plan's slitting spec and the fail-closed approval gate. Every outside value here is a
/// SYNTHETIC test input (the master §28.4 golden coil, density 7850 kg/m³ as its examples imply); none is a
/// production parameter. The planned mass is the engine's parent mass (the kg that passes the line).
/// </summary>
public sealed class SlittingPlanApprovalTests
{
    private static readonly Guid Company = Guid.Parse("6f000000-0000-4000-8000-00000000000a");
    private static readonly Guid WorkCenter = Guid.Parse("6f100000-0000-4000-8000-000000000001");
    private static readonly Guid Roll = Guid.Parse("6f200000-0000-4000-8000-000000000001");
    private static readonly Guid OtherRoll = Guid.Parse("6f200000-0000-4000-8000-000000000002");
    private static readonly Guid Approver = Guid.Parse("6f300000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset At = new(2026, 9, 19, 12, 0, 0, TimeSpan.Zero);

    private static readonly SlitLine[] GoldenLines = [new(150m, 4), new(240m, 3)];

    [Fact]
    public void A_spec_needs_a_line_and_takes_nominal_millimetres_and_a_positive_target()
    {
        Assert.Equal(ManufacturingRuleCodes.SlittingSpecWithoutLines,
            Assert.Throws<ManufacturingRuleException>(() => new SlittingSpec([])).Code);
        Assert.Equal(ManufacturingRuleCodes.MillimetrePrecisionExceeded,
            Assert.Throws<ManufacturingRuleException>(() => new SlitLine(150.0005m, 4)).Code);
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlitLine(0m, 4));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlitLine(150m, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlittingSpec(GoldenLines, Kilograms.Zero));

        // Trailing zeros are not digits (Ö2): 150.5000 mm is 150.5 mm.
        Assert.Equal(150.5m, new SlitLine(150.5000m, 1).BandWidthMm);
        Assert.Equal(new SlittingSpec(GoldenLines), new SlittingSpec([new SlitLine(150m, 4), new SlitLine(240m, 3)]));
    }

    [Fact]
    public void A_slitting_plan_without_bands_is_refused_even_with_every_outside_value_and_nothing_changes()
    {
        var plan = Plan(spec: null);

        var refusal = Assert.Throws<ManufacturingRuleException>(
            () => plan.WithDueDate().Approve(1, Approver, At, Known()));

        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, SlittingApprovalGate.SpecParameter),
            (refusal.Code, Assert.Single(refusal.Parameters)));
        Assert.Equal((PlanStatus.Draft, 1L, (Guid?)null), (plan.Status, plan.Version, plan.ApprovedByUserId));

        // The way on: the draft is cancelled and a new plan is prepared with its bands.
        plan.Cancel(1, Approver, At, "SENTETIK bant tanimi yok");
        var next = Plan(new SlittingSpec(GoldenLines));
        next.WithDueDate().Approve(1, Approver, At, Known());
        Assert.Equal((PlanStatus.Cancelled, PlanStatus.Approved), (plan.Status, next.Status));
    }

    [Theory]
    [InlineData(ManufacturingProcess.TubeProfile)]
    [InlineData(ManufacturingProcess.Paint)]
    [InlineData(ManufacturingProcess.ColdRolling)]
    public void Another_process_has_no_bands_and_is_approved_as_before(ManufacturingProcess process)
    {
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, process, [new PlannedInput(Roll, new Kilograms(28750m))]);
        plan.WithDueDate().Approve(1, Approver, At);
        Assert.Equal((PlanStatus.Approved, 2L), (plan.Status, plan.Version));
    }

    [Theory]
    [InlineData(410, 3, true)] // 1230 mm: exactly the net width
    [InlineData(310, 4, false)] // 1240 mm: inside the gross 1250, over the net 1230
    public void The_bands_are_measured_against_the_net_width_never_the_gross(int bandMm, int count, bool fits)
    {
        var plan = Plan(new SlittingSpec([new SlitLine(bandMm, count)], netUsableWidthMm: 1230m), Input(Roll, 1250m));
        void Approve() => plan.WithDueDate().Approve(1, Approver, At, Gross1250());
        if (fits)
        {
            Approve();
            Assert.Equal((PlanStatus.Approved, 2L), (plan.Status, plan.Version));
            return;
        }

        var refusal = Assert.Throws<ManufacturingRuleException>(Approve);
        Assert.Equal((ManufacturingRuleCodes.PlanEngineRefused, $"{EngineCodes.UsedWidthExceedsNetWidth},lines"),
            (refusal.Code, string.Join(',', refusal.Parameters)));
        Assert.Equal((PlanStatus.Draft, 1L), (plan.Status, plan.Version));
    }

    [Fact]
    public void Without_a_net_width_the_gross_width_does_not_stand_in_for_it()
    {
        var plan = Plan(new SlittingSpec([new SlitLine(410m, 3)]), Input(Roll, 1250m));
        var refusal = Assert.Throws<ManufacturingRuleException>(() => plan.WithDueDate().Approve(1, Approver, At, Gross1250()));
        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, "netUsableWidthMm"),
            (refusal.Code, Assert.Single(refusal.Parameters)));
    }

    [Fact]
    public void A_net_width_no_roll_can_give_is_refused_when_the_plan_is_prepared_or_revised()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new SlittingSpec([new SlitLine(410m, 3)], netUsableWidthMm: 0m));

        var spec = new SlittingSpec([new SlitLine(410m, 3)], netUsableWidthMm: 1230m);
        // The first roll is 1250 mm wide; a second one of 1220 mm cannot give 1230 mm.
        AssertNetWidthRefused(() => Plan(spec, Input(Roll, 1250m), Input(OtherRoll, 1220m)));

        var plan = Plan(spec, Input(Roll, 1250m));
        AssertNetWidthRefused(() => plan.Revise(1, WorkCenter, ManufacturingProcess.Slitting,
            [Input(Roll, 1250m), Input(OtherRoll, 1220m)], target: null));
        Assert.Equal((1L, 1), (plan.Version, plan.Inputs.Count));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_reapproval_needs_the_bands_too_while_the_stored_approval_stays_readable(bool withBands)
    {
        var spec = withBands ? new SlittingSpec([new SlitLine(410m, 3)], netUsableWidthMm: 1230m) : null;
        var plan = ProductionPlan.Restore(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [Input(Roll, 1250m)], target: null, Approver, At, version: 2, spec, parameterSnapshot: Settings());
        Assert.Equal(PlanStatus.Approved, plan.Status);
        var order = ProductionOrder.FromApprovedPlan(Guid.NewGuid(), plan);
        order.Cancel(order.Version, Approver, At, "SENTETIK iptal");
        plan.ReleaseCancelledOrder(order.Id);
        plan.Revise(plan.Version, WorkCenter, ManufacturingProcess.Slitting, [Input(OtherRoll, 1250m)], target: null);
        var version = plan.Version;

        void Reapprove() => plan.Reapprove(version, Approver, At, Settings(), Gross1250());
        if (withBands)
        {
            Reapprove();
            Assert.Single(plan.Reapprovals);
            return;
        }

        var refusal = Assert.Throws<ManufacturingRuleException>(Reapprove);
        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, SlittingApprovalGate.SpecParameter),
            (refusal.Code, Assert.Single(refusal.Parameters)));
        Assert.Equal((version, true, 0), (plan.Version, plan.RequiresReapproval, plan.Reapprovals.Count));
    }

    [Fact]
    public void Nothing_known_refuses_the_approval_and_names_every_missing_input_nothing_changes()
    {
        var plan = Plan(new SlittingSpec(GoldenLines));

        var refusal = Assert.Throws<ManufacturingRuleException>(() => plan.WithDueDate().Approve(1, Approver, At));

        Assert.Equal(ManufacturingRuleCodes.PlanParametersUnavailable, refusal.Code);
        Assert.Equal(
            ["densityKgPerCubicMetre", "labelState", "lineSpeedMetresPerMinute", "netUsableWidthMm", "parentWidthMm", "thicknessMm"],
            refusal.Parameters);
        Assert.Equal((PlanStatus.Draft, 1L, (Guid?)null), (plan.Status, plan.Version, plan.ApprovedByUserId));
    }

    [Fact]
    public void With_a_winding_target_the_diameter_tolerance_and_core_are_named_too_never_placeholders()
    {
        var plan = Plan(new SlittingSpec(GoldenLines, new Kilograms(2000m)));

        var refusal = Assert.Throws<ManufacturingRuleException>(
            () => plan.WithDueDate().Approve(1, Approver, At, SlittingPlanParameters.Unknown));

        Assert.Equal(ManufacturingRuleCodes.PlanParametersUnavailable, refusal.Code);
        // The fit's computed inputs (walking / required metres, the outer diameter) are not outside
        // parameters: the engines above already named what they lack.
        Assert.Equal(
            ["densityKgPerCubicMetre", "innerDiameterMm", "labelState", "lineSpeedMetresPerMinute", "maximumOuterDiameterMm",
                "netUsableWidthMm", "parentWidthMm", "thicknessMm", "toleranceMetres"],
            refusal.Parameters);
    }

    [Fact]
    public void Every_input_known_approves_and_a_single_gap_still_refuses_naming_only_it()
    {
        var spec = new SlittingSpec(GoldenLines, new Kilograms(2000m));

        var complete = Plan(spec);
        complete.WithDueDate().Approve(1, Approver, At, Known());
        Assert.Equal((PlanStatus.Approved, 2L, (Guid?)Approver), (complete.Status, complete.Version, complete.ApprovedByUserId));

        var noSpeed = Plan(spec);
        var refusal = Assert.Throws<ManufacturingRuleException>(
            () => noSpeed.WithDueDate().Approve(1, Approver, At, Known() with { LineSpeedMetresPerMinute = null }));
        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, "lineSpeedMetresPerMinute"),
            (refusal.Code, Assert.Single(refusal.Parameters)));

        // A roll the parameters do not mention is unknown as a whole.
        var otherRoll = Plan(spec);
        var unknownRoll = Assert.Throws<ManufacturingRuleException>(() => otherRoll.WithDueDate().Approve(1, Approver, At,
            Known() with { Rolls = new Dictionary<Guid, SlittingRollParameters> { [Guid.NewGuid()] = KnownRoll() } }));
        Assert.Equal(["densityKgPerCubicMetre", "labelState", "netUsableWidthMm", "parentWidthMm", "thicknessMm"],
            unknownRoll.Parameters);
    }

    [Fact]
    public void A_wrong_value_is_refused_before_missing_ones_are_named()
    {
        // The slit lines use more width than the coil has (master §28.4 invariant), while the density is missing too.
        var tooWide = Plan(new SlittingSpec([new SlitLine(150m, 4), new SlitLine(240m, 4)]));
        var refusal = Assert.Throws<ManufacturingRuleException>(() => tooWide.WithDueDate().Approve(1, Approver, At,
            Known() with { Rolls = Rolls(KnownRoll() with { DensityKgPerCubicMetre = null }) }));
        Assert.Equal((ManufacturingRuleCodes.PlanEngineRefused, EngineCodes.UsedWidthExceedsNetWidth, "lines"),
            (refusal.Code, refusal.Parameters[0], refusal.Parameters[1]));

        var notUsable = Plan(new SlittingSpec(GoldenLines));
        var label = Assert.Throws<ManufacturingRuleException>(() => notUsable.WithDueDate().Approve(1, Approver, At,
            Known() with { Rolls = Rolls(KnownRoll() with { LabelUsable = false }) }));
        Assert.Equal((ManufacturingRuleCodes.PlanLabelNotUsable, SlittingApprovalGate.LabelStateParameter),
            (label.Code, Assert.Single(label.Parameters)));
    }

    [Theory]
    [InlineData(1500, 2000, "diameterFits")] // the 150 mm band winds to 1555.85… mm > 1500 mm
    [InlineData(5000, 3000, "metresSufficient")] // 3000 kg of the 150 mm band needs 2038.2 m > 1953.3 m walking
    public void A_winding_fit_that_computes_and_fails_is_refused_never_a_pass(int maximumOuterDiameterMm, int targetKg, string check)
    {
        var plan = Plan(new SlittingSpec(GoldenLines, new Kilograms(targetKg)));

        var refusal = Assert.Throws<ManufacturingRuleException>(() => plan.WithDueDate().Approve(1, Approver, At,
            Known() with { MaximumOuterDiameterMm = maximumOuterDiameterMm }));

        Assert.Equal((ManufacturingRuleCodes.PlanWindingDoesNotFit, check), (refusal.Code, Assert.Single(refusal.Parameters)));
        Assert.Equal(PlanStatus.Draft, plan.Status);
    }

    [Fact]
    public void The_version_fence_and_the_draft_rule_come_before_the_gate()
    {
        var plan = Plan(new SlittingSpec(GoldenLines));
        Assert.Throws<ManufacturingVersionConflictException>(() => plan.WithDueDate().Approve(7, Approver, At));
    }

    [Fact]
    public void A_stored_approval_is_restored_without_re_running_the_gate()
    {
        // A stored approval stands under the inputs it was approved with; restoring it needs no parameters.
        var restored = ProductionPlan.Restore(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.Slitting,
            [new PlannedInput(Roll, new Kilograms(28750m))], target: null, Approver, At, version: 2,
            spec: new SlittingSpec(GoldenLines));

        Assert.Equal((PlanStatus.Approved, 2L), (restored.Status, restored.Version));
        Assert.Equal(new SlittingSpec(GoldenLines), restored.Spec);
    }

    /// <summary>URT-D124: one line of one band out of a roll is an edge trim; it is read from the bands and never entered a second time.</summary>
    [Fact]
    public void Only_one_band_out_of_a_roll_is_an_edge_trim()
    {
        Assert.True(new SlittingSpec([new(1240m, 1)]).IsEdgeTrim);
        Assert.False(new SlittingSpec([new(600m, 2)]).IsEdgeTrim);
        Assert.False(new SlittingSpec([new(600m, 1), new(640m, 1)]).IsEdgeTrim);
    }

    [Fact]
    public void An_edge_trim_keeps_the_width_of_the_roll_it_makes_and_only_a_roll_has_one()
    {
        var plan = Plan(new SlittingSpec([new SlitLine(1230m, 1)], netUsableWidthMm: 1230m), Input(Roll, 1250m));
        plan.WithDueDate().Approve(1, Approver, At, Gross1250());
        var order = ProductionOrder.FromApprovedPlan(Guid.NewGuid(), plan);
        order.IssueInput(1, Guid.NewGuid(), Roll, new Kilograms(1_000m), At);
        void Refused(string code, OutputClass output) => Assert.Equal(code, Assert.Throws<ManufacturingRuleException>(() =>
            order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, output, new Kilograms(20m), At, widthMm: 5m)).Code);

        Refused(ManufacturingRuleCodes.OutputWidthNotApplicable, OutputClass.Scrap);
        Refused(ManufacturingRuleCodes.OutputWidthNotApplicable, OutputClass.ProcessLoss);
        foreach (var width in new[] { 0m, -1m, 1229.0005m })
            Assert.Throws<ArgumentOutOfRangeException>(() => order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.GoodProduct,
                new Kilograms(970m), At, PlanOutputLineReference.ForSlitLine(1), widthMm: width));
        Assert.Empty(order.Outputs);

        var made = order.DeclareOutput(order.Version, Guid.NewGuid(), Roll, OutputClass.GoodProduct, new Kilograms(970m), At,
            PlanOutputLineReference.ForSlitLine(1), widthMm: 1229.5m);
        Assert.Equal((1229.5m, (decimal?)1230m, 1250m),
            (made.WidthMm!.Value, order.Slitting!.PlannedWidthOf(made.OutputLine), order.Slitting.ParentWidthsMm[Roll]));
        Assert.True(order.Slitting.IsEdgeTrim);
        Assert.Null(order.Slitting.PlannedWidthOf(PlanOutputLineReference.ClassLine));
    }

    private static ProductionPlan Plan(SlittingSpec? spec) => new(Guid.NewGuid(), Company, WorkCenter,
        ManufacturingProcess.Slitting, [new PlannedInput(Roll, new Kilograms(28750m))], target: null, spec);

    private static ProductionPlan Plan(SlittingSpec spec, params PlannedInput[] inputs) => new(Guid.NewGuid(), Company,
        WorkCenter, ManufacturingProcess.Slitting, inputs, target: null, spec);

    private static PlannedInput Input(Guid roll, decimal widthMm) => CutPlanFacts.Input(Company, roll, 1000m, widthMm);

    private static PlanParameterSnapshotV1 Settings() => CutPlanFacts.Settings(process: ManufacturingProcess.Slitting);

    /// <summary>Every outside value but the net width, with a gross width of 1250 mm.</summary>
    private static SlittingPlanParameters Gross1250()
    {
        var roll = KnownRoll() with { NetUsableWidthMm = null, ParentWidthMm = 1250m };
        return Known() with { Rolls = new Dictionary<Guid, SlittingRollParameters> { [Roll] = roll, [OtherRoll] = roll } };
    }

    private static void AssertNetWidthRefused(Action action) =>
        Assert.Equal(ManufacturingRuleCodes.PlanNetWidthExceedsParent, Assert.Throws<ManufacturingRuleException>(action).Code);

    private static SlittingRollParameters KnownRoll() => new(
        LabelUsable: true, NetUsableWidthMm: 1500m, ParentWidthMm: 1500m, ThicknessMm: 1.25m, DensityKgPerCubicMetre: 7850m);

    private static Dictionary<Guid, SlittingRollParameters> Rolls(SlittingRollParameters roll) => new() { [Roll] = roll };

    private static SlittingPlanParameters Known() => new(Rolls(KnownRoll()), LineSpeedMetresPerMinute: 120m,
        InnerDiameterMm: 508m, MaximumOuterDiameterMm: 1600m, ToleranceMetres: 0m);
}
