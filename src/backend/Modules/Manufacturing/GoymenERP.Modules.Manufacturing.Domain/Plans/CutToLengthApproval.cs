using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Engines;

namespace GoymenERP.Modules.Manufacturing.Domain.Plans;

/// <summary>
/// AG-180 (MRK-235): a plan that carries a <see cref="CutToLengthSpec"/> is approved, and re-approved, only when
/// CUT-001…006 computes for every planned roll. The answer is <see cref="ProductionPlanCalculatorV1"/>'s own, the one the
/// preview shows: this gate adds no formula, no tolerance and no default. An engine refusal (more planned kg than the
/// roll's) is <see cref="ManufacturingRuleCodes.PlanEngineRefused"/> with the engine's code and parameter and wins over
/// missing values, which are <see cref="ManufacturingRuleCodes.PlanParametersUnavailable"/> with every name.
/// </summary>
public static class CutToLengthApprovalGate
{
    /// <summary>
    /// Throws unless the plan's cut lines fit its rolls. <paramref name="settings"/> is the parameter profile the approval
    /// captures; a re-approval passes the first approval's capture. A plan without cut lines claims no computation.
    /// </summary>
    public static void Require(ProductionPlan plan, PlanParameterSnapshotV1? settings)
    {
        ArgumentNullException.ThrowIfNull(plan);
        if (plan.CutToLengthSpec is null)
        {
            return;
        }

        var answers = ProductionPlanCalculatorV1.Calculate(plan,
                PlanCalculationParameters.FromCapturedSnapshots(plan.Inputs, settings))
            .Rolls.SelectMany(roll => roll.Answers).ToArray();
        if (answers.FirstOrDefault(answer => answer.Outcome == EngineOutcome.Refused) is { } refused)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanEngineRefused,
                "Planın hesabı girdilerinden birini reddetti; plan onaylanmadı.",
                [refused.RefusalCode!, refused.RefusedParameter!]);
        }

        var missing = new SortedSet<string>(answers.SelectMany(answer => answer.MissingParameters), StringComparer.Ordinal);
        if (missing.Count > 0)
        {
            throw new ManufacturingRuleException(ManufacturingRuleCodes.PlanParametersUnavailable,
                "Planın hesabı için gereken değerler eksik; plan onaylanmadı.", [.. missing]);
        }
    }
}
