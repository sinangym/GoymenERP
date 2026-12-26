using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Engines;
using GoymenERP.Modules.Manufacturing.Domain.Orders;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Manufacturing.UnitTests.Engines;

/// <summary>
/// AG-180 (MRK-235): the cut-to-length engine decides the approval and the re-approval. SYNTHETIC: a 1 mm × 1000 mm
/// coil at 7850 kg/m³ cut to 1000 mm is 7.850 kg a piece, so 47.100 kg take exactly six and seven need 54.950 kg.
/// </summary>
public sealed class CutToLengthPlanApprovalTests
{
    private static readonly Guid Company = Guid.Parse("7f000000-0000-4000-8000-00000000000a");
    private static readonly Guid WorkCenter = Guid.Parse("7f100000-0000-4000-8000-000000000001");
    private static readonly Guid Roll = Guid.Parse("7f200000-0000-4000-8000-000000000001");
    private static readonly Guid SmallerRoll = Guid.Parse("7f200000-0000-4000-8000-000000000002");
    private static readonly Guid Approver = Guid.Parse("7f300000-0000-4000-8000-000000000001");
    private static readonly DateTimeOffset At = new(2026, 11, 2, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public void Six_pieces_fit_exactly_and_are_approved()
    {
        var plan = Plan(47.100m, 6);
        plan.WithDueDate().Approve(1, Approver, At, null, CutPlanFacts.Settings());
        Assert.Equal((PlanStatus.Approved, 2L), (plan.Status, plan.Version));
    }

    [Fact]
    public void Seven_pieces_are_refused_by_the_engine_and_nothing_changes()
    {
        var plan = Plan(47.100m, 7);
        AssertExceedsMass(() => plan.WithDueDate().Approve(1, Approver, At, null, CutPlanFacts.Settings()));
        Assert.Equal((PlanStatus.Draft, 1L, (Guid?)null, (PlanParameterSnapshotV1?)null),
            (plan.Status, plan.Version, plan.ApprovedByUserId, plan.ParameterSnapshot));
    }

    [Fact]
    public void Missing_values_are_named_with_their_own_code()
    {
        var plan = Plan(47.100m, 7);
        var noDensity = Assert.Throws<ManufacturingRuleException>(
            () => plan.WithDueDate().Approve(1, Approver, At, null, CutPlanFacts.Settings("lineSpeedMetresPerMinute", 10m)));
        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, "densityKgPerCubicMetre"),
            (noDensity.Code, Assert.Single(noDensity.Parameters)));

        var noCard = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.CutToLength,
            [new PlannedInput(Roll, new Kilograms(47.100m))], cutToLengthSpec: Spec(6));
        var nothing = Assert.Throws<ManufacturingRuleException>(() => noCard.WithDueDate().Approve(1, Approver, At));
        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, "densityKgPerCubicMetre,thicknessMm,widthMm"),
            (nothing.Code, string.Join(',', nothing.Parameters)));
        Assert.Equal(PlanStatus.Draft, noCard.Status);
    }

    [Fact]
    public void A_plan_without_cut_lines_is_refused_until_a_revision_adds_them()
    {
        var plan = new ProductionPlan(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.CutToLength,
            [CutPlanFacts.Input(Company, Roll, 47.100m)]);
        AssertNoCutLines(() => plan.WithDueDate().Approve(1, Approver, At, null, CutPlanFacts.Settings()));
        Assert.Equal((PlanStatus.Draft, 1L), (plan.Status, plan.Version));

        plan.Revise(1, WorkCenter, ManufacturingProcess.CutToLength, plan.Inputs, target: null, Spec(6));
        plan.Approve(2, Approver, At, null, CutPlanFacts.Settings());
        Assert.Equal(PlanStatus.Approved, plan.Status);
    }

    [Fact]
    public void A_stored_approval_without_cut_lines_stands_but_is_not_reapproved()
    {
        var plan = ProductionPlan.Restore(Guid.NewGuid(), Company, WorkCenter, ManufacturingProcess.CutToLength,
            [CutPlanFacts.Input(Company, Roll, 47.100m)], target: null, Approver, At, version: 2,
            parameterSnapshot: CutPlanFacts.Settings(), requestedDueDate: new DateOnly(2026, 11, 20), dueDateRevision: 1);
        Assert.Equal(PlanStatus.Approved, plan.Status);
        var order = ProductionOrder.FromApprovedPlan(Guid.NewGuid(), plan);
        order.Cancel(order.Version, Approver, At, "SENTETIK iptal");
        plan.ReleaseCancelledOrder(order.Id);
        plan.Revise(plan.Version, WorkCenter, ManufacturingProcess.CutToLength,
            [CutPlanFacts.Input(Company, SmallerRoll, 40.000m)], target: null);
        var version = plan.Version;

        AssertNoCutLines(() => plan.Reapprove(version, Approver, At, CutPlanFacts.Settings(), parameters: null));
        Assert.Equal(version, plan.Version);
        Assert.True(plan.RequiresReapproval);
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(7, false)]
    public void A_reapproval_decides_on_the_roll_the_plan_holds_now(int pieces, bool fits)
    {
        // Approved on 54.950 kg, where seven fit; its order was cancelled and the plan then moved to a 47.100 kg coil.
        var plan = Plan(54.950m, pieces);
        plan.WithDueDate().Approve(1, Approver, At, null, CutPlanFacts.Settings());
        var order = ProductionOrder.FromApprovedPlan(Guid.NewGuid(), plan);
        order.Cancel(order.Version, Approver, At, "SENTETIK iptal");
        plan.ReleaseCancelledOrder(order.Id);
        plan.Revise(plan.Version, WorkCenter, ManufacturingProcess.CutToLength, [CutPlanFacts.Input(Company, SmallerRoll, 47.100m)],
            target: null, plan.CutToLengthSpec);
        var version = plan.Version;

        void Reapprove() => plan.Reapprove(version, Approver, At, CutPlanFacts.Settings(), parameters: null);
        if (fits)
        {
            Reapprove();
            Assert.Equal(version + 1, plan.Version);
            Assert.Single(plan.Reapprovals);
            return;
        }

        AssertExceedsMass(Reapprove);
        Assert.Equal(version, plan.Version);
        Assert.True(plan.RequiresReapproval);
        Assert.Empty(plan.Reapprovals);
    }

    private static void AssertNoCutLines(Action action)
    {
        var refusal = Assert.Throws<ManufacturingRuleException>(action);
        Assert.Equal((ManufacturingRuleCodes.PlanParametersUnavailable, CutToLengthApprovalGate.SpecParameter),
            (refusal.Code, Assert.Single(refusal.Parameters)));
    }

    private static void AssertExceedsMass(Action action)
    {
        var refusal = Assert.Throws<ManufacturingRuleException>(action);
        Assert.Equal((ManufacturingRuleCodes.PlanEngineRefused, $"{EngineCodes.PlanExceedsInputMass},lines"),
            (refusal.Code, string.Join(',', refusal.Parameters)));
    }

    private static ProductionPlan Plan(decimal kg, int pieces) => new(Guid.NewGuid(), Company, WorkCenter,
        ManufacturingProcess.CutToLength, [CutPlanFacts.Input(Company, Roll, kg)], cutToLengthSpec: Spec(pieces));

    private static CutToLengthSpec Spec(int pieces) => new([new CutToLengthLine(Guid.NewGuid(), 1, 1000m, pieces)]);
}
