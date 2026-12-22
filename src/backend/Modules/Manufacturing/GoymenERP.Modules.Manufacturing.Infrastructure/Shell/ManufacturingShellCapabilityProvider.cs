using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;

namespace GoymenERP.Modules.Manufacturing.Infrastructure.Shell;

/// <summary>
/// Publishes the Manufacturing order and plan screens to the shell (MFG-UI card, coordinator-approved) —
/// Published screens declare <c>ImplementationAvailable: true</c>, after the corresponding
/// browser suite accepted the staged screen (the S03-c / FIN-UI-1c pattern). The screen opens to whoever
/// holds the permission in the context company; publishing grants nothing (every grant is a human gate).
/// <list type="bullet">
/// <item><c>manufacturing.orders.detail</c> → <c>/uretim/emir/:orderId</c> on
/// <see cref="ErpPermissions.ManufacturingOrdersRead"/>.</item>
/// <item><c>manufacturing.orders.facts</c>: the fact forms inside that screen, a control on the same
/// route (<c>ParentCapabilityId</c>), adding <see cref="ErpPermissions.ManufacturingFactsRecord"/>.
/// Without it the forms are not drawn (card D3); the endpoints enforce either way.</item>
/// <item><c>manufacturing.plans.create</c> → <c>/uretim/plan/yeni</c> on
/// <see cref="ErpPermissions.ManufacturingPlansWrite"/>.</item>
/// <item><c>manufacturing.plans.detail</c> → <c>/uretim/plan/:planId</c> on
/// <see cref="ErpPermissions.ManufacturingPlansRead"/>.</item>
/// <item><c>manufacturing.plans.approve</c> and <c>manufacturing.plans.order-create</c>: controls on the
/// plan detail route, adding the existing approve and order-create permissions respectively.</item>
/// <item><c>manufacturing.plans.edit</c> (MFG-PLAN-EDIT, contract 1.4): a control on the plan detail route adding
/// the plan save's own <see cref="ErpPermissions.ManufacturingPlansWrite"/> — the Draft edit and its history. No new
/// permission.</item>
/// <item><c>manufacturing.plans.cancel</c> (TAKIP-URT-02, contract 1.6): a control on the plan detail route adding the
/// existing <see cref="ErpPermissions.ManufacturingPlansCancel"/> (API-11) — the plan cancellation. No new permission,
/// and nothing is granted by publishing it.</item>
/// <item><c>manufacturing.plans.list</c> → <c>/uretim/planlar</c> on
/// <see cref="ErpPermissions.ManufacturingPlansRead"/> (MFG-PLAN-LIST, contract 1.3): the company's saved plans,
/// so a plan whose screen was closed is found and reopened. The plan read's own grant; no new permission.</item>
/// <item><c>manufacturing.scrap-prices.list</c> → <c>/uretim/hurda-fiyatlari</c> on
/// <see cref="ErpPermissions.ManufacturingScrapPricesRead"/> (URT-S13, contract 1.7): the company's monthly scrap prices
/// of a year (URT-D47, URT-D65).</item>
/// <item><c>manufacturing.scrap-prices.record</c> (URT-S13, contract 1.7): a control on that route adding
/// <see cref="ErpPermissions.ManufacturingScrapPricesWrite"/> — the month's price entry. Both names are registered and
/// granted to no role: who enters the scrap price is not decided.</item>
/// <item><c>manufacturing.orders.due-date</c> (URT-S23, contract 1.8): a control on the order detail route adding
/// <see cref="ErpPermissions.ManufacturingOrdersWrite"/> — the order's own termin (URT-D66 (3)). The name is registered
/// and granted to no role: who edits an order is not decided.</item>
/// <item><c>manufacturing.orders.cost-trace</c> (URT-S19, contract 1.9): a control on the order detail route adding
/// <see cref="ErpPermissions.ManufacturingReportsRead"/> — the order's cost trace (B-27, DEC-PRDCT-009, API-42). The name
/// is registered and granted to no role: URT-D90 declares its personas (Üretim Müdürü, Üretim Planlama, Genel Müdür), and
/// the grant itself stays a human gate.</item>
/// </list>
/// Company-wide scope only, as the API requires (K-1): the routes do not filter by work center.
/// <c>MFG-01</c> is a technical sub-view id, like ORG-01/02; the canonical production screens
/// (PR-09/13/14/15) are <c>DECISION_ONLY_REFERENCE_MISSING</c>, and this is not their locked reference.
/// The ids and route are the frontend's (<c>src/manufacturing/capabilities.ts</c>); a contract test
/// pins them to that file. The host registers this provider in the central writer's round, together
/// with its accepted authority revision.
/// </summary>
public sealed class ManufacturingShellCapabilityProvider : IShellCapabilityProvider
{
    public const string OwnerId = "MANUFACTURING";
    // 1.2 -> 1.3 (MFG-PLAN-LIST): the plan list route. 1.3 -> 1.4 (MFG-PLAN-EDIT): the plan edit control. The owner
    // contract version enters the canonical form of every declaration, so the accepted authority revisions move with it
    // in the central writer's round. 1.5 -> 1.6 (TAKIP-URT-02): the plan cancel control. 1.6 -> 1.7 (URT-S13): the
    // monthly scrap price route and its record control. 1.7 -> 1.8 (URT-S23): the order termin control. 1.8 -> 1.9
    // (URT-S19): the order cost trace control. 1.10 adds correction/cancel; 1.11 stages reorder (URT-D106).
    // 1.15 publishes the approval-only Work purpose alongside the unchanged native plan routes.
    // 1.16 IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): the order reopen control is published
    // with its permissions unchanged (orders read + reopen + Accounting period read); no role or user receives any name.
    public const string OwnerContractVersion = "1.16";

    public const string DetailCapabilityId = "manufacturing.orders.detail";
    public const string OutputCorrectionCapabilityId = "manufacturing.orders.output-correction";
    public const string CancelCapabilityId = "manufacturing.orders.cancel";
    public const string ReopenCapabilityId = "manufacturing.orders.reopen";
    public const string FactsCapabilityId = "manufacturing.orders.facts";
    public const string ListCapabilityId = "manufacturing.orders.list";
    public const string CloseCapabilityId = "manufacturing.orders.close";
    public const string CloseExceptionApproveCapabilityId = "manufacturing.orders.close-exception-approve";
    public const string DueDateCapabilityId = "manufacturing.orders.due-date";
    public const string CostTraceCapabilityId = "manufacturing.orders.cost-trace";
    public const string DetailRouteId = "manufacturing.order-detail";
    public const string DetailRoutePath = "/uretim/emir/:orderId";
    public const string DetailScreenId = "MFG-01";
    public const string ListRouteId = "manufacturing.order-list";
    public const string ListRoutePath = "/uretim/emirler";
    public const string ListScreenId = "MFG-02";
    public const string PlanCreateCapabilityId = "manufacturing.plans.create";
    public const string PlanCreateRouteId = "manufacturing.plan-create";
    public const string PlanCreateRoutePath = "/uretim/plan/yeni";
    public const string PlanCreateScreenId = "MFG-PLAN-CREATE";
    public const string PlanDetailCapabilityId = "manufacturing.plans.detail";
    public const string PlanDetailRouteId = "manufacturing.plan-detail";
    public const string PlanDetailRoutePath = "/uretim/plan/:planId";
    public const string PlanDetailScreenId = "MFG-PLAN-DETAIL";
    public const string PlanWorkDecisionCapabilityId = "manufacturing.plans.work-decision";
    public const string PlanApproveCapabilityId = "manufacturing.plans.approve";
    public const string PlanOrderCreateCapabilityId = "manufacturing.plans.order-create";
    public const string PlanEditCapabilityId = "manufacturing.plans.edit";
    public const string PlanReorderCapabilityId = "manufacturing.plans.reorder";
    public const string PlanCancelCapabilityId = "manufacturing.plans.cancel";
    public const string PlanListCapabilityId = "manufacturing.plans.list";
    public const string PlanListRouteId = "manufacturing.plan-list";
    public const string PlanListRoutePath = "/uretim/planlar";
    public const string PlanListScreenId = "MFG-PLAN-LIST";
    public const string ScrapPriceListCapabilityId = "manufacturing.scrap-prices.list";
    public const string ScrapPriceRecordCapabilityId = "manufacturing.scrap-prices.record";
    public const string ScrapPriceListRouteId = "manufacturing.scrap-price-list";
    public const string ScrapPriceListRoutePath = "/uretim/hurda-fiyatlari";
    public const string ScrapPriceListScreenId = "MFG-SCRAP-PRICES";

    public string Owner => OwnerId;

    public string ContractVersion => OwnerContractVersion;

    public IReadOnlyCollection<ShellCapabilityDeclaration> GetDeclarations()
    {
        var detail = new ShellCapabilityDeclaration(
            DetailCapabilityId,
            DetailRouteId,
            DetailRoutePath,
            DetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.ManufacturingOrdersRead],
            ImplementationAvailable: true);

        var list = new ShellCapabilityDeclaration(
            ListCapabilityId,
            ListRouteId,
            ListRoutePath,
            ListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.ManufacturingOrdersRead],
            ImplementationAvailable: true);

        var planCreate = new ShellCapabilityDeclaration(
            PlanCreateCapabilityId,
            PlanCreateRouteId,
            PlanCreateRoutePath,
            PlanCreateScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.ManufacturingPlansWrite],
            ImplementationAvailable: true);

        var planDetail = new ShellCapabilityDeclaration(
            PlanDetailCapabilityId,
            PlanDetailRouteId,
            PlanDetailRoutePath,
            PlanDetailScreenId,
            ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.ManufacturingPlansRead],
            ImplementationAvailable: true);

        var planList = new ShellCapabilityDeclaration(
            PlanListCapabilityId,
            PlanListRouteId,
            PlanListRoutePath,
            PlanListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.ManufacturingPlansRead],
            ImplementationAvailable: true);

        var scrapPriceList = new ShellCapabilityDeclaration(
            ScrapPriceListCapabilityId,
            ScrapPriceListRouteId,
            ScrapPriceListRoutePath,
            ScrapPriceListScreenId,
            ShellCapabilityRoutePrecedence.Static,
            ShellCapabilityContextRequirement.SingleCompany,
            ShellCapabilityScopeRequirement.CompanyWide,
            [ErpPermissions.ManufacturingScrapPricesRead],
            ImplementationAvailable: true);

        return
        [
            // WP8 composes the native first approval, rejection and explicit-label reapproval commands.
            // This descriptor grants nothing and does not replace the native plan list/detail routes.
            new ShellCapabilityDeclaration(PlanWorkDecisionCapabilityId, "manufacturing-plan-work-decision",
                "/onaylarim/manufacturing.plan.v1/:approvalId", "W-MANUFACTURING-PLAN-01",
                ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, ShellCapabilityContextRequirement.SingleCompany,
                ShellCapabilityScopeRequirement.CompanyWide, [ErpPermissions.ManufacturingPlansApprove], ImplementationAvailable: true),
            detail,
            detail with
            {
                CapabilityId = FactsCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingFactsRecord],
            },
            // MFG-ORD: the close is a control of the order screen, like the fact forms — the same route
            // and context, its own permission on top of the read. Recording a fact never closes an order.
            detail with
            {
                CapabilityId = CloseCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingOrdersClose],
            },
            detail with
            {
                CapabilityId = CloseExceptionApproveCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions =
                [
                    ErpPermissions.ManufacturingOrdersRead,
                    ErpPermissions.ManufacturingOrdersCloseExceptionApprove,
                ],
            },
            // URT-S23 (URT-D66 (3)/(5)): the order's own termin is a control of the order screen, on the order edit
            // permission.
            detail with
            {
                CapabilityId = DueDateCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingOrdersWrite],
            },
            // URT-S19 (B-27, API-42): the order's cost trace is a control of the order screen, on its own report grant.
            detail with
            {
                CapabilityId = CostTraceCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingReportsRead],
            },
            detail with
            {
                CapabilityId = OutputCorrectionCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingFactsCorrect],
            },
            detail with
            {
                CapabilityId = CancelCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingOrdersCancel],
            },
            detail with
            {
                CapabilityId = ReopenCapabilityId,
                ParentCapabilityId = DetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingOrdersRead, ErpPermissions.ManufacturingOrdersReopen, ErpPermissions.AccountingPeriodsRead],
                // IP-27 (1.16): published; the real Inventory generation participant is registered
                // (ManufacturingCostRuntimeComposition) and the reopen is accepted on real SQL and in the browser.
                ImplementationAvailable = true,
            },
            list,
            planCreate,
            planDetail,
            // Üretim U2-a/U2-b1: approving a Slitting plan also reads each parent roll's current label through Inventory,
            // which asks for inventory.labels.read and inventory.balances.read (company-wide). They are not required here,
            // since every other process approves without them; an approver without them gets 403 on a Slitting plan only.
            planDetail with
            {
                CapabilityId = PlanApproveCapabilityId,
                ParentCapabilityId = PlanDetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingPlansRead, ErpPermissions.ManufacturingPlansApprove],
            },
            planDetail with
            {
                CapabilityId = PlanOrderCreateCapabilityId,
                ParentCapabilityId = PlanDetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingPlansRead, ErpPermissions.ManufacturingOrdersCreate],
            },
            // MFG-PLAN-EDIT: the Draft edit is a control of the plan detail, on the plan save's own permission.
            planDetail with
            {
                CapabilityId = PlanEditCapabilityId,
                ParentCapabilityId = PlanDetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingPlansRead, ErpPermissions.ManufacturingPlansWrite],
            },
            // TAKIP-URT-02: the plan cancellation is a control of the plan detail, on its own API-11 permission.
            planDetail with
            {
                CapabilityId = PlanCancelCapabilityId,
                ParentCapabilityId = PlanDetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingPlansRead, ErpPermissions.ManufacturingPlansCancel],
            },
            // URT-D106/D110: queue mutation on its own registered permission; no grant is made here.
            planDetail with
            {
                CapabilityId = PlanReorderCapabilityId,
                ParentCapabilityId = PlanDetailCapabilityId,
                RequiredPermissions = [ErpPermissions.ManufacturingPlansRead, ErpPermissions.ManufacturingPlansReorder],
                ImplementationAvailable = true,
            },
            planList,
            scrapPriceList,
            // URT-S13: the month's price entry is a control of the scrap price screen, on its own write permission.
            scrapPriceList with
            {
                CapabilityId = ScrapPriceRecordCapabilityId,
                ParentCapabilityId = ScrapPriceListCapabilityId,
                RequiredPermissions =
                [
                    ErpPermissions.ManufacturingScrapPricesRead,
                    ErpPermissions.ManufacturingScrapPricesWrite,
                ],
            },
        ];
    }
}
