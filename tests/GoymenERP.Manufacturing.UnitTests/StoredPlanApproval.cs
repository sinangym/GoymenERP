using GoymenERP.Modules.Manufacturing.Domain.Common;
using GoymenERP.Modules.Manufacturing.Domain.Plans;

namespace GoymenERP.Manufacturing.UnitTests;

/// <summary>
/// Test shorthand: a slitting plan without its bands (R12 decision 2) and a cut-to-length plan without its cut lines (AG-180)
/// are no longer approved, but one approved before stands.
/// A case that only needs such an approved plan and is not about its approval restores it as stored; every other plan
/// is approved by its own rules. Tests about the approval call the plan directly.
/// </summary>
internal static class StoredPlanApproval
{
    public static ProductionPlan ApprovedOrStored(this ProductionPlan plan, Guid approvedBy, DateTimeOffset approvedAt,
        SlittingPlanParameters? parameters = null, PlanParameterSnapshotV1? settings = null)
    {
        plan.WithDueDate();
        if (!(plan.Process == ManufacturingProcess.Slitting && plan.Spec is null
            || plan.Process == ManufacturingProcess.CutToLength && plan.CutToLengthSpec is null))
        {
            plan.Approve(plan.Version, approvedBy, approvedAt, parameters, settings);
            return plan;
        }

        return ProductionPlan.Restore(plan.Id, plan.CompanyId, plan.WorkCenterId, plan.Process, plan.Inputs, plan.Target,
            approvedBy, approvedAt, plan.Version + 1, parameterSnapshot: settings,
            lineSpeedMetresPerMinute: plan.LineSpeedMetresPerMinute, preparedBy: plan.PreparedBy,
            salesOrderLink: plan.SalesOrderLink, salesOrderLinkRevision: plan.SalesOrderLinkRevision,
            requestedDueDate: plan.RequestedDueDate, dueDateRevision: plan.DueDateRevision);
    }
}
