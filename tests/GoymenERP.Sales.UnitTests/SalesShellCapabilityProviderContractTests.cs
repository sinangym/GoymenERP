using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Shell;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// The published Sales shell provider: three screens plus the approve, commercial-revision, floor-exception, delivery-schedule and cancel controls, the frontend
/// lane's ids and routes (<c>src/sales/capabilities.ts</c> read from the repository, so a drift is red
/// here), the Sales permission names, and <c>ImplementationAvailable: true</c> (S03-c; the registry
/// never publishes a staged declaration, so the browser suite s03 accepts the flip rather than
/// preceding it).
/// </summary>
public sealed class SalesShellCapabilityProviderContractTests
{
    [Fact]
    public void Work_decision_routes_publish_native_decision_permissions_without_browsing_grants()
    {
        var declarations=new SalesShellCapabilityProvider().GetDeclarations();
        var order=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.OrderWorkDecisionCapabilityId);
        var invoice=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.InvoiceWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.OrdersApprove],order.RequiredPermissions);
        Assert.Equal([SalesPermissionManifestV1.InvoicesApprove,SalesPermissionManifestV1.OrdersPriceRead],invoice.RequiredPermissions);
        var subcontract=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.SubcontractInvoiceWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.InvoicesApprove,SalesPermissionManifestV1.OrdersPriceRead],subcontract.RequiredPermissions);
        Assert.Null(subcontract.ParentCapabilityId);
        Assert.Equal("/onaylarim/sales.subcontract-invoice.v1/:approvalId",subcontract.RoutePath);
        Assert.Equal("sales-subcontract-invoice-work-decision",subcontract.RouteId);
        Assert.Equal("W-SALES-SUBCONTRACT-01",subcontract.ScreenId);
        var request=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.RequestWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.RequestsApprove],request.RequiredPermissions);
        Assert.Null(request.ParentCapabilityId);
        Assert.True(request.ImplementationAvailable);
        Assert.Equal(("sales-request-work-decision","/onaylarim/sales.request.v1/:approvalId","W-SALES-REQUEST-01"),
            (request.RouteId,request.RoutePath,request.ScreenId));
        var contract=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.ContractDiscountWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.ContractsDiscountApprove],contract.RequiredPermissions);
        Assert.Null(contract.ParentCapabilityId);Assert.True(contract.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,contract.ScopeRequirement);
        Assert.Equal(("sales-contract-discount-work-decision","/onaylarim/sales.contract-discount.v1/:approvalId","W-SALES-CONTRACT-DISCOUNT-01"),(contract.RouteId,contract.RoutePath,contract.ScreenId));
        var customerReturn=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.CustomerReturnWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.ReturnsApprove,SalesPermissionManifestV1.OrdersPriceRead],customerReturn.RequiredPermissions);
        Assert.Null(customerReturn.ParentCapabilityId);Assert.True(customerReturn.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,customerReturn.ScopeRequirement);
        Assert.Equal(("sales-customer-return-work-decision","/onaylarim/sales.customer-return.v1/:approvalId","W-SALES-CUSTOMER-RETURN-01"),(customerReturn.RouteId,customerReturn.RoutePath,customerReturn.ScreenId));
        var remainder=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.RemainderChangeWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.OrdersApprove],remainder.RequiredPermissions);
        Assert.Null(remainder.ParentCapabilityId);Assert.True(remainder.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,remainder.ScopeRequirement);
        Assert.Equal(("sales-remainder-change-work-decision","/onaylarim/sales.remainder-change.v1/:approvalId","W-SALES-REMAINDER-CHANGE-01"),(remainder.RouteId,remainder.RoutePath,remainder.ScreenId));
        var risk=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.RiskExceptionWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.OrdersRiskExceptionApprove],risk.RequiredPermissions);
        Assert.Null(risk.ParentCapabilityId);Assert.True(risk.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,risk.ScopeRequirement);
        Assert.Equal(("sales-risk-exception-work-decision","/onaylarim/sales.risk-exception.v1/:approvalId","W-SALES-RISK-EXCEPTION-01"),(risk.RouteId,risk.RoutePath,risk.ScreenId));
        var over=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.OverDeliveryRequestWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.OrdersOverDeliveryApprove],over.RequiredPermissions);
        Assert.Null(over.ParentCapabilityId);Assert.True(over.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,over.ScopeRequirement);
        Assert.Equal(("sales-over-delivery-request-work-decision","/onaylarim/sales.over-delivery-request.v1/:approvalId","W-SALES-OVER-DELIVERY-REQUEST-01"),(over.RouteId,over.RoutePath,over.ScreenId));
        var discount=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.DiscountWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.OrdersDiscountExceptionApprove],discount.RequiredPermissions);
        Assert.Null(discount.ParentCapabilityId);Assert.True(discount.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,discount.ScopeRequirement);
        Assert.Equal(("sales-discount-exception-work-decision","/onaylarim/sales.discount-exception.v1/:approvalId","W-SALES-DISCOUNT-01"),
            (discount.RouteId,discount.RoutePath,discount.ScreenId));
        var floor=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.PriceFloorWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove],floor.RequiredPermissions);
        Assert.Null(floor.ParentCapabilityId);Assert.True(floor.ImplementationAvailable);
        Assert.Equal(("sales-price-floor-exception-work-decision","/onaylarim/sales.price-floor-exception.v1/:approvalId","W-SALES-PRICE-FLOOR-01"),
            (floor.RouteId,floor.RoutePath,floor.ScreenId));
        var quote=Assert.Single(declarations,item=>item.CapabilityId==SalesShellCapabilityProvider.QuoteConversionWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.QuotesExpiredConversionApprove],quote.RequiredPermissions);
        Assert.Null(quote.ParentCapabilityId);Assert.True(quote.ImplementationAvailable);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide,quote.ScopeRequirement);
        Assert.Equal(("sales-quote-conversion-request-work-decision","/onaylarim/sales.quote-conversion-request.v1/:approvalId","W-SALES-QUOTE-CONVERSION-REQUEST-01"),
            (quote.RouteId,quote.RoutePath,quote.ScreenId));
        Assert.All(new[]{customerReturn,contract,remainder,risk,over,discount,floor,order,invoice,subcontract,request,quote},item=>Assert.Equal(ShellCapabilityContextRequirement.SingleCompany,item.ContextRequirement));
    }
    private const string FrontendCapabilities = "src/frontend/goymen-erp-web/src/sales/capabilities.ts";

    [Fact]
    public void Official_cancellation_is_a_single_company_price_free_route_with_only_existing_finalize_authority()
    {
        var declaration = Assert.Single(new SalesShellCapabilityProvider().GetDeclarations(), x =>
            x.CapabilityId == SalesShellCapabilityProvider.OfficialCancellationCapabilityId);
        Assert.Equal("/satis/fatura-resmi-iptal", declaration.RoutePath);
        Assert.Equal([SalesPermissionManifestV1.InvoicesFinalize], declaration.RequiredPermissions);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, declaration.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, declaration.ScopeRequirement);
        Assert.Null(declaration.ParentCapabilityId);
    }

    [Fact]
    public void The_three_screens_and_the_two_controls_are_declared_with_the_frontends_ids_and_routes()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var provider = new SalesShellCapabilityProvider();
        var declarations = provider.GetDeclarations();

        // DEC-SAL-003 (1.2): the delivery-schedule control joins the approve and commercial-revision controls;
        // DEC-SAL-005 (1.3): cancel; DEC-SAL-002 (1.4): quantity revision; Q9 (1.5): customer acceptance;
        // AT-021 (1.6): reasoned floor-exception approval remains a separate child control; No 30 (1.7): force-close.
        // UI-20 (1.8): the S-01 request and quote screens with their decision, write and conversion controls.
        // UI-60 / UI-61 (1.9): the S-07 dispatch list and the S-08 invoice candidates.
        // SAT-D24 / SAT-D44 merged over 1.9 (1.10): the expired-quote conversion approval control of the quote detail.
        // UI-80 (1.11): the Sales reports screen.
        // API-04 (1.12, merged after 1.11): the header-revision control of the detail.
        // SAT-D32 (1.13): the user-closure control of the detail.
        // SAT-D30 / SAT-D168 (1.14): the over-delivery approval control of the detail.
        // SAT-D238 (1.20): the S-09 invoice list drops the price read; the list read withholds the amounts instead.
        // UI-63 (1.19): the S-09 sales invoice list on the invoice read plus the price read; no control.
        // S5 API-36 (1.18, merged after SAT-D17): registers sales.invoices.finalize (manifest v25); no new screen control.
        // SAT-D17 (1.17): registers sales.orders.lines.close (manifest v24) and its detail control.
        // S5 API-35 (1.16): registers sales.invoices.match (manifest v23); API-33 (1.15) registered sales.invoices.approve (v22); no screen control is declared yet (frontend lane).
        // SAT-D250 / SAT-D266 (1.21, merged after SAT-D238 1.20): registers sales.orders.margin.read (manifest v26); no screen, route or control.
        // SAT-D252..SAT-D255 / API-11 (1.22, merged after SAT-D250 1.21): registers sales.orders.source-plan.write (manifest v27) and its detail control.
        // S5 API-34 (1.23, merged after API-11 1.22): registers sales.invoices.export (manifest v28); no screen control.
        // API-07 / SAT-D153..SAT-D162 (1.24, merged after API-34 1.23): registers the two risk exception names (manifest v29) and their detail controls.
        // API-40 / UI-70b / SAT-D288..SAT-D294 (1.25, merged after API-07 1.24): registers the four return names (manifest v30), the S-10
        // return list, create and detail screens and the detail's submission, approval and finalisation controls.
        // API-33 / API-36 (1.27): the four invoice controls of the S-09 list (write, approve, match, finalize); no new name.
        // WP8 1.36 adds the quantity-only remainder purpose on native OrdersApprove with SAT-D2 unchanged; 1.35 adds the price-free Risk purpose on its native approval alone; 1.34 adds the numbered over-delivery purpose on its native approval alone; 1.33 adds the Discount purpose on its native approval alone; 1.32 adds the Floor purpose without a price-read co-grant; 1.31 adds the quote conversion purpose with its native disclosure; 1.30 adds the price-free request purpose; 1.29 adds the subcontract native decision purpose alongside the two earlier routes without a browsing read permission or a new grant.
        // AG-079 / AG-108 / AG-109 (1.39): the S-11 contract screen with its create, discount and increase decision controls, and the
        // S-04 shipment request control; no new name.
        Assert.Equal(("SALES", "1.39"), (provider.Owner, provider.ContractVersion));
        Assert.Equal(60, declarations.Count);
        foreach (var declaration in declarations)
        {
            Assert.Contains($"'{declaration.CapabilityId}'", source);
            Assert.Contains($"'{declaration.RoutePath}'", source);
            Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, declaration.ScopeRequirement);
            Assert.Null(declaration.GlobalProductOperation);
            // S03-c: published to the shell (the grant stays a human gate; an ungranted actor still sees nothing).
            Assert.True(declaration.ImplementationAvailable);
        }

        var list = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.ListCapabilityId);
        Assert.Equal(("/satis/siparisler", ShellCapabilityRoutePrecedence.Static, ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead),
            (list.RoutePath, list.RoutePrecedence, list.ContextRequirement));
        Assert.Equal([SalesPermissionManifestV1.DraftsRead], list.RequiredPermissions);
        Assert.Null(list.ParentCapabilityId);

        var create = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.CreateCapabilityId);
        Assert.Equal(("/satis/siparisler/yeni", ShellCapabilityRoutePrecedence.Static, ShellCapabilityContextRequirement.SingleCompany),
            (create.RoutePath, create.RoutePrecedence, create.ContextRequirement));
        Assert.Equal([SalesPermissionManifestV1.DraftsCreate], create.RequiredPermissions);
        Assert.Null(create.ParentCapabilityId);

        var detail = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.DetailCapabilityId);
        Assert.Equal(("/satis/siparisler/:draftId", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic), (detail.RoutePath, detail.RoutePrecedence));
        Assert.Equal([SalesPermissionManifestV1.DraftsRead], detail.RequiredPermissions);
        Assert.Null(detail.ParentCapabilityId);

        // SALES-A1: the decision is a control of the detail (the Finance bank-account approval pattern):
        // exactly the detail's route, screen, precedence, context and scope (the registry's control rule),
        // the read plus the approve name — nothing of its own.
        var approve = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.ApproveCapabilityId);
        Assert.Equal("sales.orders.approve", approve.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (approve.RouteId, approve.RoutePath, approve.ScreenId, approve.RoutePrecedence, approve.ContextRequirement, approve.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, approve.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersApprove], approve.RequiredPermissions);

        var price = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.PriceWriteCapabilityId);
        Assert.Equal("sales.orders.price.write", price.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (price.RouteId, price.RoutePath, price.ScreenId, price.RoutePrecedence, price.ContextRequirement, price.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, price.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersPriceWrite], price.RequiredPermissions);

        var floorApproval = Assert.Single(declarations,
            item => item.CapabilityId == SalesShellCapabilityProvider.PriceFloorExceptionApproveCapabilityId);
        Assert.Equal("sales.orders.price-floor-exception.approve", floorApproval.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (floorApproval.RouteId, floorApproval.RoutePath, floorApproval.ScreenId, floorApproval.RoutePrecedence,
                floorApproval.ContextRequirement, floorApproval.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, floorApproval.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove],
            floorApproval.RequiredPermissions);

        // DEC-SAL-003: the planner's delivery-date update is a control of the detail too — the read plus its own name.
        var schedule = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.DeliveryScheduleWriteCapabilityId);
        Assert.Equal("sales.orders.delivery-schedule.write", schedule.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (schedule.RouteId, schedule.RoutePath, schedule.ScreenId, schedule.RoutePrecedence, schedule.ContextRequirement, schedule.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, schedule.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersDeliveryScheduleWrite], schedule.RequiredPermissions);

        // DEC-SAL-005: the impact preview and the cancellation are a control of the detail — the read plus the cancel name.
        var cancel = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.CancelCapabilityId);
        Assert.Equal("sales.orders.cancel", cancel.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (cancel.RouteId, cancel.RoutePath, cancel.ScreenId, cancel.RoutePrecedence, cancel.ContextRequirement, cancel.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, cancel.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersCancel], cancel.RequiredPermissions);

        // DEC-SAL-002: the quantity revision is a control of the detail — the read plus its own name.
        var quantity = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.QuantityWriteCapabilityId);
        Assert.Equal("sales.orders.quantity.write", quantity.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (quantity.RouteId, quantity.RoutePath, quantity.ScreenId, quantity.RoutePrecedence, quantity.ContextRequirement, quantity.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, quantity.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersQuantityWrite], quantity.RequiredPermissions);

        // API-04: the header revision is a control of the detail — the read plus its own name.
        var header = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.HeaderWriteCapabilityId);
        Assert.Equal("sales.orders.header.write", header.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (header.RouteId, header.RoutePath, header.ScreenId, header.RoutePrecedence, header.ContextRequirement, header.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, header.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersHeaderWrite], header.RequiredPermissions);

        // No 30 / SAT-D12: the force-close preview and command are a control of the detail — the read plus its own name, never
        // the cancel name.
        var forceClose = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.ForceCloseCapabilityId);
        Assert.Equal("sales.orders.force-close", forceClose.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (forceClose.RouteId, forceClose.RoutePath, forceClose.ScreenId, forceClose.RoutePrecedence, forceClose.ContextRequirement, forceClose.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, forceClose.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersForceClose], forceClose.RequiredPermissions);

        // SAT-D32: the user closure is a control of the detail — the read plus its own name, never the force-close or cancel name.
        var close = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.CloseCapabilityId);
        Assert.Equal("sales.orders.close", close.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (close.RouteId, close.RoutePath, close.ScreenId, close.RoutePrecedence, close.ContextRequirement, close.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, close.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersClose], close.RequiredPermissions);
        // SAT-D30 / SAT-D168: the over-delivery approval is a control of the detail — the read plus its own name only.
        var overDelivery = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.OverDeliveryApproveCapabilityId);
        Assert.Equal("sales.orders.over-delivery.approve", overDelivery.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (overDelivery.RouteId, overDelivery.RoutePath, overDelivery.ScreenId, overDelivery.RoutePrecedence, overDelivery.ContextRequirement,
                overDelivery.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, overDelivery.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersOverDeliveryApprove], overDelivery.RequiredPermissions);

        // SAT-D17 / SAT-D168: the line closure is a control of the detail - the read plus its own name only.
        var lineClose = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.LineCloseCapabilityId);
        Assert.Equal("sales.orders.lines.close", lineClose.CapabilityId);
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, lineClose.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersLineClose], lineClose.RequiredPermissions);

        // SAT-D252..SAT-D255 / API-11: the source plan save is a control of the detail - the read plus its own name only.
        var sourcePlan = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.SourcePlanWriteCapabilityId);
        Assert.Equal("sales.orders.source-plan.write", sourcePlan.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (sourcePlan.RouteId, sourcePlan.RoutePath, sourcePlan.ScreenId, sourcePlan.RoutePrecedence, sourcePlan.ContextRequirement,
                sourcePlan.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, sourcePlan.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersSourcePlanWrite], sourcePlan.RequiredPermissions);

        // API-07 / SAT-D153 / SAT-D159: the risk exception request and decision are two controls of the detail - the read plus each
        // one's own name only; the request name does not confer the decision.
        var riskRequest = Assert.Single(declarations,
            item => item.CapabilityId == SalesShellCapabilityProvider.RiskExceptionRequestCapabilityId);
        Assert.Equal("sales.orders.risk-exception.request", riskRequest.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId), (riskRequest.RouteId, riskRequest.RoutePath, riskRequest.ScreenId));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, riskRequest.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersRiskExceptionRequest], riskRequest.RequiredPermissions);
        var riskApprove = Assert.Single(declarations,
            item => item.CapabilityId == SalesShellCapabilityProvider.RiskExceptionApproveCapabilityId);
        Assert.Equal("sales.orders.risk-exception.approve", riskApprove.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId), (riskApprove.RouteId, riskApprove.RoutePath, riskApprove.ScreenId));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, riskApprove.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersRiskExceptionApprove], riskApprove.RequiredPermissions);

        var customerAcceptance = Assert.Single(declarations,
            item => item.CapabilityId == SalesShellCapabilityProvider.CustomerAcceptanceRecordCapabilityId);
        Assert.Equal("sales.orders.customer-acceptance.record", customerAcceptance.CapabilityId);
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement, detail.ScopeRequirement),
            (customerAcceptance.RouteId, customerAcceptance.RoutePath, customerAcceptance.ScreenId, customerAcceptance.RoutePrecedence,
                customerAcceptance.ContextRequirement, customerAcceptance.ScopeRequirement));
        Assert.Equal(SalesShellCapabilityProvider.DetailCapabilityId, customerAcceptance.ParentCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord],
            customerAcceptance.RequiredPermissions);
    }

    [Fact]
    public void The_S01_pool_screens_and_their_controls_are_declared_with_the_frontends_ids_routes_and_the_real_names()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var declarations = new SalesShellCapabilityProvider().GetDeclarations();

        // Routed screens: each its own grant, list/detail on the read name, create on the write name (UI-20, plan §3.2 S-01).
        var routes = new (string Id, string Path, string Screen, ShellCapabilityRoutePrecedence Precedence,
            ShellCapabilityContextRequirement Context, string[] Permissions)[]
        {
            ("sales.requests.list", "/satis/talepler", "S-01", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, [SalesPermissionManifestV1.RequestsRead]),
            ("sales.requests.create", "/satis/talepler/yeni", "S-01-NEW", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany, [SalesPermissionManifestV1.RequestsWrite]),
            ("sales.requests.detail", "/satis/talepler/:requestId", "S-01-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, [SalesPermissionManifestV1.RequestsRead]),
            ("sales.quotes.list", "/satis/teklifler", "S-01-QUOTES", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, [SalesPermissionManifestV1.QuotesRead]),
            ("sales.quotes.create", "/satis/teklifler/yeni", "S-01-QUOTE-NEW", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany, [SalesPermissionManifestV1.QuotesWrite]),
            ("sales.quotes.detail", "/satis/teklifler/:quoteId", "S-01-QUOTE-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, [SalesPermissionManifestV1.QuotesRead]),
        };
        foreach (var expected in routes)
        {
            var declaration = Assert.Single(declarations, item => item.CapabilityId == expected.Id);
            Assert.Equal((expected.Id, expected.Path, expected.Screen, expected.Precedence, expected.Context),
                (declaration.RouteId, declaration.RoutePath, declaration.ScreenId, declaration.RoutePrecedence, declaration.ContextRequirement));
            Assert.Equal(expected.Permissions, declaration.RequiredPermissions);
            Assert.Null(declaration.ParentCapabilityId);
            Assert.Contains($"'{expected.Id}'", source);
            Assert.Contains($"'{expected.Path}'", source);
        }

        // Controls: exactly the parent's route, screen, precedence, context and scope, the parent's read plus their own names.
        var controls = new (string Id, string Parent, string[] Permissions)[]
        {
            // SAT-D22: the single-approver decision; the write name never confers it.
            ("sales.requests.approve", "sales.requests.detail",
                [SalesPermissionManifestV1.RequestsRead, SalesPermissionManifestV1.RequestsApprove]),
            // Revision and loss (SAT-D26: the quote write name alone writes the quote's price).
            ("sales.quotes.write", "sales.quotes.detail",
                [SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.QuotesWrite]),
            // Conversion: the two names the command measures — the quote write name and the order create name.
            ("sales.quotes.convert", "sales.quotes.detail",
                [SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.QuotesWrite, SalesPermissionManifestV1.DraftsCreate]),
            // SAT-D24 / SAT-D44: the expired-quote approval — the read plus its own name; the quote write name does not confer it.
            ("sales.quotes.expired-conversion.approve", "sales.quotes.detail",
                [SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.QuotesExpiredConversionApprove]),
        };
        foreach (var expected in controls)
        {
            var control = Assert.Single(declarations, item => item.CapabilityId == expected.Id);
            var parent = Assert.Single(declarations, item => item.CapabilityId == expected.Parent);
            Assert.Equal(expected.Parent, control.ParentCapabilityId);
            Assert.Equal((parent.RouteId, parent.RoutePath, parent.ScreenId, parent.RoutePrecedence, parent.ContextRequirement, parent.ScopeRequirement),
                (control.RouteId, control.RoutePath, control.ScreenId, control.RoutePrecedence, control.ContextRequirement, control.ScopeRequirement));
            Assert.Equal(expected.Permissions, control.RequiredPermissions);
            Assert.True(control.ImplementationAvailable);
            Assert.Contains($"'{expected.Id}'", source);
        }

        // The standalone request purpose belongs to the pool permission boundary too; it is not an order declaration.
        // Keep its exact native permission checked here, rather than weakening the exclusion for other declarations.
        var requestPurpose = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.RequestWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.RequestsApprove], requestPurpose.RequiredPermissions);
        Assert.Null(requestPurpose.ParentCapabilityId);
        Assert.Contains($"'{requestPurpose.CapabilityId}'", source);
        var quotePurpose = Assert.Single(declarations, item => item.CapabilityId == SalesShellCapabilityProvider.QuoteConversionWorkDecisionCapabilityId);
        Assert.Equal([SalesPermissionManifestV1.QuotesExpiredConversionApprove], quotePurpose.RequiredPermissions);
        Assert.Null(quotePurpose.ParentCapabilityId);
        Assert.Contains($"'{quotePurpose.CapabilityId}'", source);
        // No pool declaration asks for an order name it does not use, and no draft/order declaration gained a pool name.
        var poolIds = routes.Select(item => item.Id).Concat(controls.Select(item => item.Id)).ToHashSet(StringComparer.Ordinal);
        Assert.True(poolIds.Add(requestPurpose.CapabilityId));
        Assert.True(poolIds.Add(quotePurpose.CapabilityId));
        var poolNames = new[]
        {
            SalesPermissionManifestV1.RequestsRead, SalesPermissionManifestV1.RequestsWrite, SalesPermissionManifestV1.RequestsApprove,
            SalesPermissionManifestV1.QuotesRead, SalesPermissionManifestV1.QuotesWrite,
            SalesPermissionManifestV1.QuotesExpiredConversionApprove,
        };
        foreach (var declaration in declarations.Where(item => !poolIds.Contains(item.CapabilityId)))
        {
            Assert.DoesNotContain(declaration.RequiredPermissions, permission => poolNames.Contains(permission, StringComparer.Ordinal));
        }

        Assert.All(declarations.Where(item => poolIds.Contains(item.CapabilityId)), declaration =>
            Assert.All(declaration.RequiredPermissions, permission =>
                Assert.True(poolNames.Contains(permission, StringComparer.Ordinal)
                    || (declaration.CapabilityId == "sales.quotes.convert" && permission == SalesPermissionManifestV1.DraftsCreate))));
    }

    [Fact]
    public void The_S07_dispatch_list_and_the_S08_invoice_candidates_are_routed_lists_on_their_own_names()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var declarations = new SalesShellCapabilityProvider().GetDeclarations();

        // API-30 reads under the order read name (plan §3.3); API-31 under its own sales.invoices.read. Neither has a control.
        var expected = new (string Id, string Path, string Screen, string[] Permissions)[]
        {
            ("sales.dispatches.list", "/satis/sevkiyatlar", "S-07", [SalesPermissionManifestV1.DraftsRead]),
            ("sales.invoice-candidates.list", "/satis/faturaya-hazir", "S-08", [SalesPermissionManifestV1.InvoicesRead]),
        };
        foreach (var item in expected)
        {
            var declaration = Assert.Single(declarations, candidate => candidate.CapabilityId == item.Id);
            Assert.Equal((item.Id, item.Path, item.Screen, ShellCapabilityRoutePrecedence.Static,
                    ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, ShellCapabilityScopeRequirement.CompanyWide),
                (declaration.RouteId, declaration.RoutePath, declaration.ScreenId, declaration.RoutePrecedence,
                    declaration.ContextRequirement, declaration.ScopeRequirement));
            Assert.Equal(item.Permissions, declaration.RequiredPermissions);
            Assert.Null(declaration.ParentCapabilityId);
            Assert.True(declaration.ImplementationAvailable);
            Assert.DoesNotContain(declarations, candidate => candidate.ParentCapabilityId == item.Id);
            Assert.Contains($"'{item.Id}'", source);
            Assert.Contains($"'{item.Path}'", source);
        }

        // The invoice read name opens only S-08 and the S-09 invoice list (UI-63, 1.19; alone since 1.20) and, since 1.27, the four
        // invoice controls of that list: no other declaration asks for it.
        Assert.Equal(["sales.invoice-candidates.list", "sales.invoices.approve", "sales.invoices.finalize", "sales.invoices.list",
                "sales.invoices.match", "sales.invoices.write"],
            declarations.Where(candidate => candidate.RequiredPermissions.Contains(SalesPermissionManifestV1.InvoicesRead))
                .Select(candidate => candidate.CapabilityId).Order(StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void The_UI63_invoice_list_is_a_routed_screen_on_the_invoice_read_alone_and_parents_the_four_invoice_controls_SAT_D238()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var declarations = new SalesShellCapabilityProvider().GetDeclarations();

        // SAT-D238 (1.20): API-32 GET invoices requires sales.invoices.read and only asks sales.orders.price.read (an actor without it
        // sees the rows with every amount withheld), so the screen asks for the invoice read alone and never opens onto its own 403.
        // No new name. Since 1.27 (API-33 / API-36) the list parents the four invoice controls.
        var invoices = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.invoices.list");
        Assert.Equal(("sales.invoices.list", "/satis/faturalar", "S-09", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, ShellCapabilityScopeRequirement.CompanyWide),
            (invoices.RouteId, invoices.RoutePath, invoices.ScreenId, invoices.RoutePrecedence, invoices.ContextRequirement,
                invoices.ScopeRequirement));
        Assert.Equal([SalesPermissionManifestV1.InvoicesRead], invoices.RequiredPermissions);
        Assert.Null(invoices.ParentCapabilityId);
        Assert.True(invoices.ImplementationAvailable);
        // Each control keeps the list's route, screen, precedence, context and scope, and needs the invoice read, the price read
        // (every invoice command measures it) and its own existing name; the frontend gates its control on the same id.
        var expectedControls = new (string Id, string Own)[]
        {
            ("sales.invoices.approve", SalesPermissionManifestV1.InvoicesApprove),
            ("sales.invoices.finalize", SalesPermissionManifestV1.InvoicesFinalize),
            ("sales.invoices.match", SalesPermissionManifestV1.InvoicesMatch),
            ("sales.invoices.write", SalesPermissionManifestV1.InvoicesWrite),
        };
        var controls = declarations.Where(candidate => candidate.ParentCapabilityId == invoices.CapabilityId)
            .OrderBy(candidate => candidate.CapabilityId, StringComparer.Ordinal).ToArray();
        Assert.Equal(expectedControls.Select(item => item.Id), controls.Select(control => control.CapabilityId));
        foreach (var (control, item) in controls.Zip(expectedControls))
        {
            Assert.Equal((invoices.RouteId, invoices.RoutePath, invoices.ScreenId, invoices.RoutePrecedence,
                    invoices.ContextRequirement, invoices.ScopeRequirement),
                (control.RouteId, control.RoutePath, control.ScreenId, control.RoutePrecedence, control.ContextRequirement,
                    control.ScopeRequirement));
            Assert.Equal([SalesPermissionManifestV1.InvoicesRead, SalesPermissionManifestV1.OrdersPriceRead, item.Own],
                control.RequiredPermissions);
            Assert.True(control.ImplementationAvailable);
            Assert.Contains($"'{item.Id}'", source);
        }

        Assert.Contains("'sales.invoices.list'", source);
        Assert.Contains("'/satis/faturalar'", source);
    }

    [Fact]
    public void The_UI80_reports_screen_is_a_routed_screen_on_its_own_read_name_without_a_control()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var declarations = new SalesShellCapabilityProvider().GetDeclarations();

        // API-41 / API-42 read under their own sales.reports.read; the amounts are the server's price-read decision, not a control.
        var reports = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.reports.view");
        Assert.Equal(("sales.reports.view", "/satis/raporlar", "R-02-SALES", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead, ShellCapabilityScopeRequirement.CompanyWide),
            (reports.RouteId, reports.RoutePath, reports.ScreenId, reports.RoutePrecedence, reports.ContextRequirement,
                reports.ScopeRequirement));
        Assert.Equal([SalesPermissionManifestV1.ReportsRead], reports.RequiredPermissions);
        Assert.Null(reports.ParentCapabilityId);
        Assert.True(reports.ImplementationAvailable);
        Assert.DoesNotContain(declarations, candidate => candidate.ParentCapabilityId == reports.CapabilityId);
        Assert.Contains("'sales.reports.view'", source);
        Assert.Contains("'/satis/raporlar'", source);
        // The report read name is UI-80's alone: no other declaration asks for it.
        Assert.Single(declarations, candidate => candidate.RequiredPermissions.Contains(SalesPermissionManifestV1.ReportsRead));
    }

    [Fact]
    public void The_S11_contract_screen_and_its_three_controls_ask_only_for_the_contract_names_and_the_shipment_request_control_for_the_order_read()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var declarations = new SalesShellCapabilityProvider().GetDeclarations();

        // SAT-D361: the contract read withholds the amounts without the price read, so the screen does not ask for it; every write
        // is recorded in one company, so the screen is single-company.
        var list = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.contracts.list");
        Assert.Equal(("sales.contracts.list", "/satis/baglantilar", "S-11", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany, ShellCapabilityScopeRequirement.CompanyWide),
            (list.RouteId, list.RoutePath, list.ScreenId, list.RoutePrecedence, list.ContextRequirement, list.ScopeRequirement));
        Assert.Equal([SalesPermissionManifestV1.ContractsRead], list.RequiredPermissions);
        Assert.Null(list.ParentCapabilityId);

        foreach (var (capabilityId, permission) in new[]
                 {
                     ("sales.contracts.create", SalesPermissionManifestV1.ContractsWrite),
                     ("sales.contracts.discount-approve", SalesPermissionManifestV1.ContractsDiscountApprove),
                     ("sales.contracts.commitment.increase-approve", SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove),
                 })
        {
            var control = Assert.Single(declarations, candidate => candidate.CapabilityId == capabilityId);
            Assert.Equal((list.RouteId, list.RoutePath, list.ScreenId, list.CapabilityId, list.ContextRequirement),
                (control.RouteId, control.RoutePath, control.ScreenId, control.ParentCapabilityId, control.ContextRequirement));
            Assert.Equal([SalesPermissionManifestV1.ContractsRead, permission], control.RequiredPermissions);
            Assert.Contains($"'{capabilityId}'", source);
        }

        Assert.Equal(3, declarations.Count(candidate => candidate.ParentCapabilityId == list.CapabilityId));
        Assert.Equal(4, declarations.Count(candidate => candidate.RequiredPermissions.Contains(SalesPermissionManifestV1.ContractsRead)));
        // R6: the increase decision is the only declaration on the increase name; no other contract name reaches it.
        Assert.Equal("sales.contracts.commitment.increase-approve", Assert.Single(declarations,
            candidate => candidate.RequiredPermissions.Contains(SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove)).CapabilityId);
        Assert.Contains("'/satis/baglantilar'", source);

        // AG-109: the shipment requests are a read section of the S-04 detail on the order read alone; the commands stay on the
        // delivery-schedule control.
        var detail = Assert.Single(declarations, candidate => candidate.CapabilityId == SalesShellCapabilityProvider.DetailCapabilityId);
        var shipment = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.orders.shipment-requests");
        Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.CapabilityId),
            (shipment.RouteId, shipment.RoutePath, shipment.ScreenId, shipment.ParentCapabilityId));
        Assert.Equal([SalesPermissionManifestV1.DraftsRead], shipment.RequiredPermissions);
        Assert.Contains("'sales.orders.shipment-requests'", source);
    }

    [Fact]
    public void The_UI70b_customer_return_screens_and_controls_ask_for_the_return_names_and_the_price_read_SAT_D290()
    {
        var source = File.ReadAllText(Path.Combine(FindRepositoryRoot(), FrontendCapabilities));
        var declarations = new SalesShellCapabilityProvider().GetDeclarations();

        // API-40 copies the original line's amounts into every return, so every return screen also asks for the price read and never
        // opens onto its own 403; the create screen is single-company (the return is recorded in one company).
        var list = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.customer-returns.list");
        Assert.Equal(("sales.customer-returns.list", "/satis/iadeler", "S-10", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead),
            (list.RouteId, list.RoutePath, list.ScreenId, list.RoutePrecedence, list.ContextRequirement));
        Assert.Equal([SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead], list.RequiredPermissions);
        Assert.Null(list.ParentCapabilityId);

        var create = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.customer-returns.create");
        Assert.Equal(("sales.customer-returns.create", "/satis/iadeler/yeni", "S-10-NEW", ShellCapabilityRoutePrecedence.Static,
                ShellCapabilityContextRequirement.SingleCompany),
            (create.RouteId, create.RoutePath, create.ScreenId, create.RoutePrecedence, create.ContextRequirement));
        Assert.Equal([SalesPermissionManifestV1.ReturnsWrite, SalesPermissionManifestV1.OrdersPriceRead], create.RequiredPermissions);
        Assert.Null(create.ParentCapabilityId);

        var detail = Assert.Single(declarations, candidate => candidate.CapabilityId == "sales.customer-returns.detail");
        Assert.Equal(("sales.customer-returns.detail", "/satis/iadeler/:returnId", "S-10-DETAIL", ShellCapabilityRoutePrecedence.ParameterizedAfterStatic,
                ShellCapabilityContextRequirement.SingleOrAuthorizedMultiCompanyRead),
            (detail.RouteId, detail.RoutePath, detail.ScreenId, detail.RoutePrecedence, detail.ContextRequirement));
        Assert.Equal([SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead], detail.RequiredPermissions);

        foreach (var (capabilityId, permission) in new[]
                 {
                     ("sales.customer-returns.submit", SalesPermissionManifestV1.ReturnsWrite),
                     ("sales.customer-returns.approve", SalesPermissionManifestV1.ReturnsApprove),
                     ("sales.customer-returns.finalize", SalesPermissionManifestV1.ReturnsFinalize),
                 })
        {
            var control = Assert.Single(declarations, candidate => candidate.CapabilityId == capabilityId);
            Assert.Equal((detail.RouteId, detail.RoutePath, detail.ScreenId, detail.CapabilityId),
                (control.RouteId, control.RoutePath, control.ScreenId, control.ParentCapabilityId));
            Assert.Equal([SalesPermissionManifestV1.ReturnsRead, SalesPermissionManifestV1.OrdersPriceRead, permission], control.RequiredPermissions);
            Assert.Contains($"'{capabilityId}'", source);
        }

        Assert.Equal(3, declarations.Count(candidate => candidate.ParentCapabilityId == detail.CapabilityId));
        Assert.Contains("'/satis/iadeler'", source);
        Assert.Contains("'/satis/iadeler/yeni'", source);
        Assert.Contains("'/satis/iadeler/:returnId'", source);
    }

    [Fact]
    public void The_permission_names_are_the_manifests_and_spelled_as_the_card_decided()
    {
        Assert.Equal("sales.drafts.create", SalesPermissionManifestV1.DraftsCreate);
        Assert.Equal("sales.drafts.read", SalesPermissionManifestV1.DraftsRead);
        // SALES-A1 (Business 5737989917): the decision's own name, company-wide; its class and grant are the central writer's and a human's.
        Assert.Equal("sales.orders.approve", SalesPermissionManifestV1.OrdersApprove);
        // K3 (Sinan 5748258299): the SEPARATE price-write name; the create name does not confer it, and it confers no approval.
        Assert.Equal("sales.orders.price.write", SalesPermissionManifestV1.OrdersPriceWrite);
        // K3 P2 (Sinan 5748258299; D5 5749046401): the SEPARATE, NARROW price-read name — the draft read does not confer it,
        // and it confers nothing adjacent (no cost, margin, bank or Finance read).
        Assert.Equal("sales.orders.price.read", SalesPermissionManifestV1.OrdersPriceRead);
        Assert.Equal("sales.orders.price-floor-exception.approve", SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove);
        // DEC-SAL-003: the SEPARATE planning/shipping name; the create, approve and price names do not confer it.
        Assert.Equal("sales.orders.delivery-schedule.write", SalesPermissionManifestV1.OrdersDeliveryScheduleWrite);
        // DEC-SAL-005: the SEPARATE cancel name; no other Sales name confers it and it confers none of them.
        Assert.Equal("sales.orders.cancel", SalesPermissionManifestV1.OrdersCancel);
        // DEC-SAL-002: the SEPARATE quantity-revision name; no other Sales name confers it and it confers no approval.
        Assert.Equal("sales.orders.quantity.write", SalesPermissionManifestV1.OrdersQuantityWrite);
        // API-04: the SEPARATE header-revision name (the plan's literal); no other Sales name confers it and it confers no approval.
        Assert.Equal("sales.orders.header.write", SalesPermissionManifestV1.OrdersHeaderWrite);
        Assert.Equal("sales.orders.customer-acceptance.record", SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord);
        // No 30: the SEPARATE force-close name, the decision's own literal, distinct from the cancel name.
        Assert.Equal("sales.orders.force-close", SalesPermissionManifestV1.OrdersForceClose);
        Assert.NotEqual(SalesPermissionManifestV1.OrdersCancel, SalesPermissionManifestV1.OrdersForceClose);
        // SAT-D32 / SAT-D168: the SEPARATE user-closure name; neither the force-close nor the cancel name confers it.
        Assert.Equal("sales.orders.close", SalesPermissionManifestV1.OrdersClose);
        Assert.NotEqual(SalesPermissionManifestV1.OrdersForceClose, SalesPermissionManifestV1.OrdersClose);
        // API-20 / API-21 (plan §3.2, S-01): the sales request's own three names; no draft or order name confers them.
        Assert.Equal("sales.requests.write", SalesPermissionManifestV1.RequestsWrite);
        Assert.Equal("sales.requests.read", SalesPermissionManifestV1.RequestsRead);
        Assert.Equal("sales.requests.approve", SalesPermissionManifestV1.RequestsApprove);
        // API-22…24: the sales quote's own two names; the conversion additionally needs the draft create name.
        Assert.Equal("sales.quotes.write", SalesPermissionManifestV1.QuotesWrite);
        Assert.Equal("sales.quotes.read", SalesPermissionManifestV1.QuotesRead);
        // SAT-D2 / API-12: the SEPARATE discount-exception approval name; price write, order approval and the floor approval do not confer it.
        Assert.Equal("sales.orders.discount-exception.approve", SalesPermissionManifestV1.OrdersDiscountExceptionApprove);
        // SAT-D24 / SAT-D44: the SEPARATE expired-quote conversion approval name; the quote write and order names do not confer it.
        Assert.Equal("sales.quotes.expired-conversion.approve", SalesPermissionManifestV1.QuotesExpiredConversionApprove);
        // API-31 (plan §3.3, S-08): the invoice candidates' own read name; no order name confers it.
        Assert.Equal("sales.invoices.read", SalesPermissionManifestV1.InvoicesRead);
        // S5 API-32 (Fatura çekirdeği 1; SAT-D202): the invoice draft's own write name; the invoice read and order names do not confer it.
        Assert.Equal("sales.invoices.write", SalesPermissionManifestV1.InvoicesWrite);
        // S5 API-33 (Fatura çekirdeği 2; SAT-D88/D204): the SEPARATE invoice approval name; the invoice write and read names do not confer it.
        Assert.Equal("sales.invoices.approve", SalesPermissionManifestV1.InvoicesApprove);
        // S5 API-35 (Fatura çekirdeği 3; SAT-D89/D106): the SEPARATE official-match name; the invoice write, read and approve names do not confer it.
        Assert.Equal("sales.invoices.match", SalesPermissionManifestV1.InvoicesMatch);
        // S5 API-36 (Fatura cekirdegi 4; S6): the SEPARATE finalisation name; the invoice write, read, approve and match names do not confer it.
        Assert.Equal("sales.invoices.finalize", SalesPermissionManifestV1.InvoicesFinalize);
        // S5 API-34 (SAT-D236/D244/D248): the SEPARATE invoice export name; no other invoice name confers it (it also needs the price read).
        Assert.Equal("sales.invoices.export", SalesPermissionManifestV1.InvoicesExport);
        // API-41 / API-42 (plan §3.4, UI-80): the reports' own read name; no order, quote, invoice or price name confers it.
        Assert.Equal("sales.reports.read", SalesPermissionManifestV1.ReportsRead);
        // SAT-D30 / SAT-D168: the SEPARATE over-delivery approval name; no other Sales name confers it.
        Assert.Equal("sales.orders.over-delivery.approve", SalesPermissionManifestV1.OrdersOverDeliveryApprove);
        // SAT-D252..SAT-D255 / API-11: the source plan's own write name; the order, price and schedule names do not confer it.
        Assert.Equal("sales.orders.source-plan.write", SalesPermissionManifestV1.OrdersSourcePlanWrite);
        // SAT-D250 / SAT-D266 / SAT-D267: the SEPARATE margin disclosure name; the price read does not confer it.
        Assert.Equal("sales.orders.margin.read", SalesPermissionManifestV1.OrdersMarginRead);
        Assert.NotEqual(SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.OrdersMarginRead);
        // API-07 / SAT-D153..SAT-D162: the SEPARATE risk exception request and decision names; neither confers the other.
        Assert.Equal("sales.orders.risk-exception.request", SalesPermissionManifestV1.OrdersRiskExceptionRequest);
        Assert.Equal("sales.orders.risk-exception.approve", SalesPermissionManifestV1.OrdersRiskExceptionApprove);
        // API-40 / SAT-D290 (K3): the return's own four names; no order or invoice name confers them and none confers another.
        Assert.Equal("sales.returns.read", SalesPermissionManifestV1.ReturnsRead);
        Assert.Equal("sales.returns.write", SalesPermissionManifestV1.ReturnsWrite);
        Assert.Equal("sales.returns.approve", SalesPermissionManifestV1.ReturnsApprove);
        Assert.Equal("sales.returns.finalize", SalesPermissionManifestV1.ReturnsFinalize);
        // S-11 / SAT-D28 / NS-13 (K3): the contract's own four names; no order, quote or return name confers them and none confers another.
        Assert.Equal("sales.contracts.read", SalesPermissionManifestV1.ContractsRead);
        Assert.Equal("sales.contracts.write", SalesPermissionManifestV1.ContractsWrite);
        Assert.Equal("sales.contracts.discount.approve", SalesPermissionManifestV1.ContractsDiscountApprove);
        // AG-110 R6: the bağlantı increase decision name (registered, granted to no role); no contract name confers it.
        Assert.Equal("sales.contracts.commitment.increase.approve", SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove);
        Assert.Equal((32, 41), (SalesPermissionManifestV1.Version, SalesPermissionManifestV1.Names.Count));
        var exactNames = new HashSet<string>(
            [
                SalesPermissionManifestV1.DraftsCreate,
                SalesPermissionManifestV1.DraftsRead,
                SalesPermissionManifestV1.OrdersApprove,
                SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord,
                SalesPermissionManifestV1.OrdersPriceWrite,
                SalesPermissionManifestV1.OrdersPriceRead,
                SalesPermissionManifestV1.OrdersMarginRead,
                SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove,
                SalesPermissionManifestV1.OrdersDiscountExceptionApprove,
                SalesPermissionManifestV1.OrdersDeliveryScheduleWrite,
                SalesPermissionManifestV1.OrdersCancel,
                SalesPermissionManifestV1.OrdersForceClose,
                SalesPermissionManifestV1.OrdersClose,
                SalesPermissionManifestV1.OrdersOverDeliveryApprove,
                SalesPermissionManifestV1.OrdersLineClose,
                SalesPermissionManifestV1.OrdersQuantityWrite,
                SalesPermissionManifestV1.OrdersHeaderWrite,
                SalesPermissionManifestV1.RequestsWrite,
                SalesPermissionManifestV1.RequestsRead,
                SalesPermissionManifestV1.RequestsApprove,
                SalesPermissionManifestV1.QuotesWrite,
                SalesPermissionManifestV1.QuotesRead,
                SalesPermissionManifestV1.QuotesExpiredConversionApprove,
                SalesPermissionManifestV1.InvoicesRead,
                SalesPermissionManifestV1.InvoicesWrite,
                SalesPermissionManifestV1.InvoicesApprove,
                SalesPermissionManifestV1.InvoicesMatch,
                SalesPermissionManifestV1.InvoicesFinalize,
                SalesPermissionManifestV1.InvoicesExport,
                SalesPermissionManifestV1.ReportsRead,
                SalesPermissionManifestV1.OrdersSourcePlanWrite,
                SalesPermissionManifestV1.OrdersRiskExceptionRequest,
                SalesPermissionManifestV1.OrdersRiskExceptionApprove,
                SalesPermissionManifestV1.ReturnsRead,
                SalesPermissionManifestV1.ReturnsWrite,
                SalesPermissionManifestV1.ReturnsApprove,
                SalesPermissionManifestV1.ReturnsFinalize,
                SalesPermissionManifestV1.ContractsRead,
                SalesPermissionManifestV1.ContractsWrite,
                SalesPermissionManifestV1.ContractsDiscountApprove,
                SalesPermissionManifestV1.ContractsCommitmentIncreaseApprove,
            ],
            StringComparer.Ordinal);
        Assert.True(exactNames.SetEquals(SalesPermissionManifestV1.Names));
        Assert.Equal(new SalesDraftServiceBindings(),
            new SalesDraftServiceBindings(SalesPermissionManifestV1.DraftsCreate, SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.OrdersApprove,
                SalesPermissionManifestV1.OrdersPriceWrite, SalesPermissionManifestV1.OrdersPriceRead, SalesPermissionManifestV1.OrdersDeliveryScheduleWrite,
                SalesPermissionManifestV1.OrdersCancel, SalesPermissionManifestV1.OrdersQuantityWrite,
                SalesPermissionManifestV1.OrdersCustomerAcceptanceRecord, SalesPermissionManifestV1.OrdersPriceFloorExceptionApprove,
                SalesPermissionManifestV1.OrdersForceClose,
                SalesPermissionManifestV1.RequestsWrite, SalesPermissionManifestV1.RequestsRead, SalesPermissionManifestV1.RequestsApprove,
                SalesPermissionManifestV1.QuotesWrite, SalesPermissionManifestV1.QuotesRead));
        Assert.Equal(new SalesDispatchReadBindings(),
            new SalesDispatchReadBindings(SalesPermissionManifestV1.DraftsRead, SalesPermissionManifestV1.InvoicesRead));
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
