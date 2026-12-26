using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Modules.Manufacturing.Domain.Orders;

/// <summary>
/// URT-D124: what the order's plan says about widths — its slit lines in plan order and, per parent roll, the width captured
/// from the product card (a roll of a legacy plan has none).
/// </summary>
public sealed record PlannedSlittingV1(IReadOnlyList<SlitLine> Lines, IReadOnlyDictionary<Guid, decimal> ParentWidthsMm)
{
    public bool IsEdgeTrim => Lines.Count > 0 && SlittingSpec.IsEdgeTrimOf(Lines.Count, Lines[0].Count);

    public static PlannedSlittingV1? Of(ProductionPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.Spec is not { } spec
            ? null
            : new PlannedSlittingV1(spec.Lines, plan.Inputs.Where(input => input.TechnicalSnapshot is not null)
                .ToDictionary(input => input.ParentRollId, input => input.TechnicalSnapshot!.WidthMm));
    }

    /// <summary>The band width the plan gives an output's line, or null for an output that is on no slit line.</summary>
    public decimal? PlannedWidthOf(PlanOutputLineReference? line) =>
        line?.SlitLineSequence is { } sequence && sequence <= Lines.Count ? Lines[sequence - 1].BandWidthMm : null;
}
