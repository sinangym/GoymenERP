using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>AG-031: one approval step as the Work inbox names it. The item is the order LINE; its order is the item's reference and its
/// kind the item's rule, so the host can build the owner's command from the item alone.</summary>
public sealed record PurchaseOrderLineWorkStepV1(string WorkKind, PurchaseOrderLineApprovalStep Step, string Permission,
    IReadOnlyList<PurchaseOrderLineApprovalKind> LineKinds)
{
    public const string OrderRole = "purchase-order";
    public const string DepartmentRole = "department";

    /// <summary>The line's own amount in Turkish lira, net of VAT; the kind's rule carries the measured total and its limit.</summary>
    public const string AmountRule = "purchasing.order-line-amount";
    public const string AmountUnit = "TRY";

    /// <summary>The line is in an own-material subcontract order: refusing it drops that whole document (ALS-D158).</summary>
    public const string WholeSubcontractRule = "purchasing.order-line-whole-subcontract";
    private const string RulePrefix = "purchasing.order-line-";

    public static readonly PurchaseOrderLineWorkStepV1 Stock = new("purchasing.order-line-stock.v1", PurchaseOrderLineApprovalStep.Owner,
        PurchasingPermissionManifestV1.OrdersApprove, [PurchaseOrderLineApprovalKind.Stock]);
    public static readonly PurchaseOrderLineWorkStepV1 Department = new("purchasing.order-line-department.v1", PurchaseOrderLineApprovalStep.Owner,
        PurchaseOrderLineApprovalPermissionNamesV1.ApproveDepartment, [PurchaseOrderLineApprovalKind.Department]);
    public static readonly PurchaseOrderLineWorkStepV1 GeneralManager = new("purchasing.order-line-general-manager.v1",
        PurchaseOrderLineApprovalStep.GeneralManager, PurchaseOrderLineApprovalPermissionNamesV1.ApproveInvestment,
        [PurchaseOrderLineApprovalKind.Department, PurchaseOrderLineApprovalKind.Investment]);
    public static readonly PurchaseOrderLineWorkStepV1 SecondManager = new("purchasing.order-line-second-manager.v1",
        PurchaseOrderLineApprovalStep.SecondManager, PurchaseOrderLineApprovalPermissionNamesV1.ApproveInvestment, [PurchaseOrderLineApprovalKind.Investment]);

    public static readonly IReadOnlyList<PurchaseOrderLineWorkStepV1> All = [Stock, Department, GeneralManager, SecondManager];

    public bool Fits(PurchaseOrderLineApprovalKind? kind) => kind is { } known && LineKinds.Contains(known);

    public static PurchaseOrderLineApprovalKind? KindOf(PurchaseOrderApprovalLine line) => line.IsService ? line.Kind : PurchaseOrderLineApprovalKind.Stock;

    /// <summary>ALS-D164: an order with bound service orders waits only for its own approval, every line being decided.</summary>
    public static bool ReadyToComplete(PurchaseOrder order, PurchaseOrderLineApprovalPolicyV1 policy)
    {
        if (!policy.Enabled || order.ServiceMemberships.Count == 0 || order.Status != PurchaseOrderStatus.Draft || order.Rejection is not null) return false;
        try { return order.AreLinesDecided(policy.Limits, SettingsCurrencyIdentitiesV1.TurkishLira); }
        catch (PurchasingRuleException) { return false; } // A kind, limit, price or rate is missing: some line still waits.
    }

    public static string RuleOf(PurchaseOrderLineApprovalKind kind) => RulePrefix + kind.ToString().ToLowerInvariant();

    public static PurchaseOrderLineApprovalKind? KindOfRule(string? rule) =>
        Enum.GetValues<PurchaseOrderLineApprovalKind>().Where(kind => RuleOf(kind) == rule).Select(kind => (PurchaseOrderLineApprovalKind?)kind).SingleOrDefault();
}
