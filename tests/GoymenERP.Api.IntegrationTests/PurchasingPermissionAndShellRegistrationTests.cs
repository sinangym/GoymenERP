using GoymenERP.Api.Shell;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using GoymenERP.Modules.Finance.Infrastructure.Shell;
using GoymenERP.Modules.Logistics.Infrastructure.Shell;
using GoymenERP.Modules.Manufacturing.Infrastructure.Shell;
using GoymenERP.Modules.Organization.Infrastructure.Shell;
using GoymenERP.Modules.Product.Infrastructure.Shell;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Shell;
using GoymenERP.Modules.Sales.Infrastructure.Shell;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// PUR-4a: the Purchasing owner's permission names are registered centrally with the same strings (company-wide
/// only, not Critical, no grant; #66 5743488059), and nothing else is registered under <c>purchasing.</c>; the
/// Purchasing 1.5 shell provider (A1-1: + the request decision control) joins the host set with its own reviewed
/// normal-host authority.
/// </summary>
public sealed class PurchasingPermissionAndShellRegistrationTests
{
    [Theory]
    [InlineData(PurchasingPermissionManifestV1.OrdersCreate, ErpPermissions.PurchasingOrdersCreate)]
    [InlineData(PurchasingPermissionManifestV1.OrdersRead, ErpPermissions.PurchasingOrdersRead)]
    [InlineData(PurchasingPermissionManifestV1.OrdersApprove, ErpPermissions.PurchasingOrdersApprove)]
    [InlineData(PurchasingPermissionManifestV1.GoodsReceiptsRecord, ErpPermissions.PurchasingGoodsReceiptsRecord)]
    [InlineData(PurchasingPermissionManifestV1.RequestsApprove, ErpPermissions.PurchasingRequestsApprove)]
    [InlineData(PurchasingPermissionManifestV1.RequestsWithdraw, ErpPermissions.PurchasingRequestsWithdraw)]
    [InlineData(PurchasingPermissionManifestV1.OrdersCancel, ErpPermissions.PurchasingOrdersCancel)]
    [InlineData(PurchasingPermissionManifestV1.OrdersPriceRead, ErpPermissions.PurchasingOrdersPriceRead)]
    [InlineData(PurchasingPermissionManifestV1.OrdersRevise, ErpPermissions.PurchasingOrdersRevise)]
    [InlineData(PurchasingPermissionManifestV1.OrdersClose, ErpPermissions.PurchasingOrdersClose)]
    [InlineData(PurchasingPermissionManifestV1.GoodsReceiptsApproveVariance, ErpPermissions.PurchasingGoodsReceiptsApproveVariance)]
    [InlineData(PurchasingPermissionManifestV1.GoodsReceiptsApproveOverdelivery, ErpPermissions.PurchasingGoodsReceiptsApproveOverdelivery)]
    [InlineData(PurchasingPermissionManifestV1.FutureAllocationRelease, ErpPermissions.PurchasingFutureAllocationRelease)]
    [InlineData(PurchasingPermissionManifestV1.SupplierReturnsRecord, ErpPermissions.PurchasingSupplierReturnsRecord)]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.Read, ErpPermissions.PurchasingInvoicesRead)]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.Import, ErpPermissions.PurchasingInvoicesImport)]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.Match, ErpPermissions.PurchasingInvoicesMatch)]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, ErpPermissions.PurchasingInvoicesApproveVariance)]
    [InlineData(PurchaseIncomingInvoicePermissionNamesV1.Finalize, ErpPermissions.PurchasingInvoicesFinalize)]
    public void The_owner_name_is_the_registered_central_name(string ownerName, string centralName)
    {
        Assert.Equal(ownerName, centralName);
        Assert.True(ErpPermissions.IsKnown(ownerName));
        Assert.Single(ErpPermissions.All, known => known == ownerName);
        Assert.True(ErpPermissions.RequiresCompanyWideScope(ownerName));
        Assert.False(ErpPermissions.IsCritical(ownerName));
    }

    [Fact]
    public void Optional_supplier_confirmation_has_only_existing_native_order_document_and_confirmation_permissions_and_no_AI_activation_requirement()
    {
        var declaration = Assert.Single(new PurchasingShellCapabilityProvider().GetDeclarations(), x => x.CapabilityId == PurchasingShellCapabilityProvider.SupplierConfirmationCapabilityId);
        Assert.Equal(PurchasingShellCapabilityProvider.DetailCapabilityId, declaration.ParentCapabilityId);
        Assert.Equal(PurchasingShellCapabilityProvider.DetailRoutePath, declaration.RoutePath);
        Assert.True(declaration.ImplementationAvailable);
        Assert.Equal(new[] { ErpPermissions.PurchasingOrdersRead, ErpPermissions.DocumentsFilesRead, ErpPermissions.AiDocumentDraftsSupplierConfirmation }, declaration.RequiredPermissions);
        Assert.Equal(ErpPermissions.AiDocumentDraftsSupplierConfirmation, PurchaseSupplierConfirmationV1.Permission);
        Assert.DoesNotContain(ErpPermissions.AiPanelUse, declaration.RequiredPermissions);
        Assert.DoesNotContain(ErpPermissions.DocumentsFilesUpload, declaration.RequiredPermissions);
        Assert.False(ErpPermissions.IsCritical(PurchaseSupplierConfirmationV1.Permission));
    }

    [Fact]
    public void Every_owner_name_is_registered_and_nothing_else_under_purchasing()
    {
        Assert.Equal(PurchasingPermissionManifestV1.Names.Order(StringComparer.Ordinal),
            ErpPermissions.All.Where(name => name.StartsWith("purchasing.", StringComparison.Ordinal)).Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_Purchasing_authority_is_the_registry_revision_of_the_eight_real_providers()
    {
        IShellCapabilityProvider[] providers =
        [
            new CounterpartyShellCapabilityProvider(), new OrganizationShellCapabilityProvider(),
            new ProductShellCapabilityProvider(), new SalesShellCapabilityProvider(),
            new FinanceShellCapabilityProvider(), new ManufacturingShellCapabilityProvider(),
            new LogisticsShellCapabilityProvider(), new PurchasingShellCapabilityProvider(),
        ];

        var actual = ShellCapabilityRegistry.ComputeCandidateRevision(providers);
        Assert.True(
            string.Equals(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14, actual,
                StringComparison.Ordinal),
            $"Purchasing normal-host authority drifted. Actual: {actual}");
    }

    [Fact]
    public void The_normal_host_publishes_request_and_order_routes_with_their_detail_controls()
    {
        var services = NormalHost();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.CounterpartyV15PublishedListCreateAndDetailOrganizationV13ProductV12PublishedSalesV21PublishedFinanceV15PublishedManufacturingV15PublishedLogisticsV13AndPublishedPurchasingV14, authority);
        using var container = services.BuildServiceProvider();
        var registry = new ShellCapabilityRegistry(container.GetServices<IShellCapabilityProvider>(),
            new ShellCapabilityAuthorityCatalog([authority]));
        var purchasing = registry.Registrations
            .Where(item => item.Owner == PurchasingShellCapabilityProvider.OwnerId)
            .ToArray();
        Assert.Equal(46, purchasing.Length); // 1.32: + the two line-closure controls.
        string[] published =
        [
            PurchasingShellCapabilityProvider.AdditionalCostReadCapabilityId,
            PurchasingShellCapabilityProvider.AdditionalCostRecordCapabilityId,
            PurchasingShellCapabilityProvider.GoodsReceiptBatchWorkDecisionCapabilityId,
            PurchasingShellCapabilityProvider.GoodsReceiptOverdeliveryDecisionCapabilityId,
            PurchasingShellCapabilityProvider.GoodsReceiptCapabilityId,
            PurchasingShellCapabilityProvider.InvoiceVarianceWorkDecisionCapabilityId,
            "purchasing.order-line-department.work-decision",
            "purchasing.order-line-general-manager.work-decision",
            "purchasing.order-line-second-manager.work-decision",
            "purchasing.order-line-stock.work-decision",
            PurchasingShellCapabilityProvider.OrderWorkDecisionCapabilityId,
            PurchasingShellCapabilityProvider.ApproveCapabilityId,
            PurchasingShellCapabilityProvider.CancelCapabilityId,
            PurchasingShellCapabilityProvider.CreateCapabilityId,
            PurchasingShellCapabilityProvider.DetailCapabilityId,
            PurchasingShellCapabilityProvider.LineScheduleCapabilityId,
            // 1.32 API-11: the line closure / reopening control and the allocation-releasing closure control of the detail.
            PurchasingShellCapabilityProvider.LineCloseCapabilityId,
            PurchasingShellCapabilityProvider.LineCloseReleasingAllocationsCapabilityId,
            PurchasingShellCapabilityProvider.ListCapabilityId,
            PurchasingShellCapabilityProvider.SupplierRevisionCapabilityId,
            PurchasingShellCapabilityProvider.RequestWorkDecisionCapabilityId,
            PurchasingShellCapabilityProvider.RequestApproveCapabilityId,
            PurchasingShellCapabilityProvider.RequestCreateCapabilityId,
            PurchasingShellCapabilityProvider.RequestDetailCapabilityId,
            PurchasingShellCapabilityProvider.RequestListCapabilityId,
            PurchasingShellCapabilityProvider.RequestSubmitCapabilityId,
            PurchasingShellCapabilityProvider.RequestWithdrawCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderWorkDecisionCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderAcceptCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderApproveCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderCreateCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderDetailCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderListCapabilityId,
            PurchasingShellCapabilityProvider.ServiceOrderRevisePricesCapabilityId,
            PurchasingShellCapabilityProvider.SupplierConfirmationCapabilityId,
            PurchasingShellCapabilityProvider.SupplierReturnWorkDecisionCapabilityId,
            PurchasingShellCapabilityProvider.SupplierReturnCapabilityId,
            PurchasingShellCapabilityProvider.UnorderedAcceptanceRecordCapabilityId,
            PurchasingShellCapabilityProvider.UnorderedServiceControlCapabilityId,
        ];
        Assert.Equal(published, purchasing.Where(item => item.Declaration.ImplementationAvailable)
            .Select(item => item.Declaration.CapabilityId).Order(StringComparer.Ordinal).ToArray());
        string[] staged = [PurchasingShellCapabilityProvider.InvoiceApproveVarianceCapabilityId,
            PurchasingShellCapabilityProvider.InvoiceDetailCapabilityId, PurchasingShellCapabilityProvider.InvoiceFinalizeCapabilityId,
            PurchasingShellCapabilityProvider.InvoiceImportCapabilityId,
            PurchasingShellCapabilityProvider.InvoiceListCapabilityId, PurchasingShellCapabilityProvider.InvoiceMatchCapabilityId,
            PurchasingShellCapabilityProvider.UnorderedCommercialReviewCapabilityId];
        Assert.Equal(staged, purchasing.Where(item => !item.Declaration.ImplementationAvailable)
            .Select(item => item.Declaration.CapabilityId).Order(StringComparer.Ordinal).ToArray());
        Assert.All(purchasing.Where(item => !item.Declaration.ImplementationAvailable), item =>
        {
            Assert.Contains(PurchaseIncomingInvoicePermissionNamesV1.Read, item.Declaration.RequiredPermissions);
            Assert.Contains(PurchasingPermissionManifestV1.OrdersPriceRead, item.Declaration.RequiredPermissions);
        });

        var returnPurpose = Assert.Single(purchasing, item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.SupplierReturnWorkDecisionCapabilityId).Declaration;
        Assert.True(returnPurpose.ImplementationAvailable);
        Assert.Null(returnPurpose.ParentCapabilityId);
        Assert.Equal("/onaylarim/purchasing.supplier-return-cost-exception.v1/:approvalId", returnPurpose.RoutePath);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersApprove], returnPurpose.RequiredPermissions);

        var purpose = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.RequestWorkDecisionCapabilityId).Declaration;
        Assert.Equal("/onaylarim/purchasing.request.v1/:approvalId", purpose.RoutePath);
        Assert.Equal("purchasing-request-work-decision", purpose.RouteId);
        Assert.Equal("W-PURCHASING-REQUEST-01", purpose.ScreenId);
        Assert.Null(purpose.ParentCapabilityId);
        Assert.Equal(ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, purpose.RoutePrecedence);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, purpose.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, purpose.ScopeRequirement);
        Assert.Equal([PurchasingPermissionManifestV1.RequestsApprove], purpose.RequiredPermissions);

        var orderPurpose = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.OrderWorkDecisionCapabilityId).Declaration;
        Assert.Equal("purchasing.order.work-decision", orderPurpose.CapabilityId);
        Assert.Equal("/onaylarim/purchasing.order.v1/:approvalId", orderPurpose.RoutePath);
        Assert.Equal("purchasing-order-work-decision", orderPurpose.RouteId);
        Assert.Equal("W-PURCHASING-ORDER-01", orderPurpose.ScreenId);
        Assert.Null(orderPurpose.ParentCapabilityId);
        Assert.Equal(ShellCapabilityRoutePrecedence.ParameterizedAfterStatic, orderPurpose.RoutePrecedence);
        Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, orderPurpose.ContextRequirement);
        Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, orderPurpose.ScopeRequirement);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersApprove], orderPurpose.RequiredPermissions);
        Assert.True(orderPurpose.ImplementationAvailable);

        // AG-031: one purpose per line approval step, each with that step's own permission.
        Assert.All(PurchaseOrderLineWorkStepV1.All, step =>
        {
            var purpose = Assert.Single(purchasing,
                item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.LineWorkDecisionCapabilityId(step)).Declaration;
            Assert.Equal($"/onaylarim/{step.WorkKind}/:approvalId", purpose.RoutePath);
            Assert.Null(purpose.ParentCapabilityId);
            Assert.Equal(ShellCapabilityScopeRequirement.CompanyWide, purpose.ScopeRequirement);
            Assert.Equal([step.Permission], purpose.RequiredPermissions);
        });

        var servicePurpose = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.ServiceOrderWorkDecisionCapabilityId).Declaration;
        Assert.Equal("/onaylarim/purchasing.service-order.v1/:approvalId", servicePurpose.RoutePath);
        Assert.Equal("purchasing-service-order-work-decision", servicePurpose.RouteId);
        Assert.Equal("W-PURCHASING-SERVICE-ORDER-01", servicePurpose.ScreenId);
        Assert.Null(servicePurpose.ParentCapabilityId);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersApprove], servicePurpose.RequiredPermissions);
        Assert.True(servicePurpose.ImplementationAvailable);

        var variancePurpose = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.InvoiceVarianceWorkDecisionCapabilityId).Declaration;
        Assert.Equal("/onaylarim/purchasing.incoming-invoice-variance.v1/:approvalId", variancePurpose.RoutePath);
        Assert.Null(variancePurpose.ParentCapabilityId);
        Assert.Equal([PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, PurchasingPermissionManifestV1.OrdersPriceRead], variancePurpose.RequiredPermissions);
        Assert.True(variancePurpose.ImplementationAvailable);

        var batchPurpose = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.GoodsReceiptBatchWorkDecisionCapabilityId).Declaration;
        Assert.Equal("/onaylarim/purchasing.goods-receipt-batch.v1/:approvalId", batchPurpose.RoutePath);
        Assert.Null(batchPurpose.ParentCapabilityId);
        Assert.Equal([PurchasingPermissionManifestV1.GoodsReceiptsApproveVariance], batchPurpose.RequiredPermissions);
        Assert.True(batchPurpose.ImplementationAvailable);

        var create = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.CreateCapabilityId);
        Assert.True(create.Declaration.ImplementationAvailable);
        Assert.All(purchasing, item =>
            Assert.Equal(ShellCapabilityContextRequirement.SingleCompany, item.Declaration.ContextRequirement));

        var detail = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.DetailCapabilityId).Declaration;
        var approve = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.ApproveCapabilityId).Declaration;
        Assert.Equal(detail.CapabilityId, approve.ParentCapabilityId);
        Assert.Equal(detail.RoutePath, approve.RoutePath);
        Assert.Equal(detail.ContextRequirement, approve.ContextRequirement);
        Assert.Equal(detail.ScopeRequirement, approve.ScopeRequirement);

        var goodsReceipt = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.GoodsReceiptCapabilityId).Declaration;
        Assert.Equal(detail.CapabilityId, goodsReceipt.ParentCapabilityId);
        Assert.Equal(detail.RoutePath, goodsReceipt.RoutePath);
        Assert.Equal(detail.ContextRequirement, goodsReceipt.ContextRequirement);
        Assert.Equal(detail.ScopeRequirement, goodsReceipt.ScopeRequirement);
        Assert.Equal(
            [PurchasingPermissionManifestV1.OrdersRead, PurchasingPermissionManifestV1.GoodsReceiptsRecord],
            goodsReceipt.RequiredPermissions);
        var supplierReturn = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.SupplierReturnCapabilityId).Declaration;
        Assert.Equal(detail.CapabilityId, supplierReturn.ParentCapabilityId);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersRead, PurchasingPermissionManifestV1.SupplierReturnsRecord],
            supplierReturn.RequiredPermissions);

        var requestDetail = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.RequestDetailCapabilityId).Declaration;
        var requestSubmit = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.RequestSubmitCapabilityId).Declaration;
        Assert.Equal(requestDetail.CapabilityId, requestSubmit.ParentCapabilityId);
        Assert.Equal(requestDetail.RoutePath, requestSubmit.RoutePath);
        Assert.Equal(requestDetail.ContextRequirement, requestSubmit.ContextRequirement);
        Assert.Equal(requestDetail.ScopeRequirement, requestSubmit.ScopeRequirement);

        // A1-1: the request decision control is a child of the request detail with its own name.
        var requestApprove = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.RequestApproveCapabilityId).Declaration;
        Assert.Equal(requestDetail.CapabilityId, requestApprove.ParentCapabilityId);
        Assert.Equal(requestDetail.RoutePath, requestApprove.RoutePath);
        Assert.Equal(requestDetail.ContextRequirement, requestApprove.ContextRequirement);
        Assert.Equal(requestDetail.ScopeRequirement, requestApprove.ScopeRequirement);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersRead, PurchasingPermissionManifestV1.RequestsApprove], requestApprove.RequiredPermissions);

        // A1-1b (ALS-D46): the withdrawal control is another child of the request detail with its own name.
        var requestWithdraw = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.RequestWithdrawCapabilityId).Declaration;
        Assert.Equal(requestDetail.CapabilityId, requestWithdraw.ParentCapabilityId);
        Assert.Equal(requestDetail.RoutePath, requestWithdraw.RoutePath);
        Assert.Equal(requestDetail.ContextRequirement, requestWithdraw.ContextRequirement);
        Assert.Equal(requestDetail.ScopeRequirement, requestWithdraw.ScopeRequirement);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersRead, PurchasingPermissionManifestV1.RequestsWithdraw], requestWithdraw.RequiredPermissions);

        // A1-3 (plan API-10/UI-05): the remainder cancellation control is a child of the order detail with its own name.
        var cancel = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.CancelCapabilityId).Declaration;
        Assert.Equal(detail.CapabilityId, cancel.ParentCapabilityId);
        Assert.Equal(detail.RoutePath, cancel.RoutePath);
        Assert.Equal(detail.ContextRequirement, cancel.ContextRequirement);
        Assert.Equal(detail.ScopeRequirement, cancel.ScopeRequirement);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersRead, PurchasingPermissionManifestV1.OrdersCancel], cancel.RequiredPermissions);

        // F-027 (UI-07, EK16 §2a; ALS-D94): the line delivery schedule control is a child of the order detail measured with the revise name.
        var lineSchedule = Assert.Single(purchasing,
            item => item.Declaration.CapabilityId == PurchasingShellCapabilityProvider.LineScheduleCapabilityId).Declaration;
        Assert.Equal(detail.CapabilityId, lineSchedule.ParentCapabilityId);
        Assert.Equal(detail.RoutePath, lineSchedule.RoutePath);
        Assert.Equal(detail.ContextRequirement, lineSchedule.ContextRequirement);
        Assert.Equal(detail.ScopeRequirement, lineSchedule.ScopeRequirement);
        Assert.Equal([PurchasingPermissionManifestV1.OrdersRead, PurchasingPermissionManifestV1.OrdersRevise], lineSchedule.RequiredPermissions);
    }

    [Fact]
    public void The_C01_envelope_removes_the_Purchasing_provider_too()
    {
        var services = NormalHost();

        var authority = C01E2eShellCapabilityActivation.Configure(services, new TestingEnvironment(),
            new ConfigurationBuilder().AddInMemoryCollection(C01E2eShellCapabilityActivationTests.ExactEnvelope()).Build());

        Assert.Equal(ShellCapabilityRegistryAuthorities.C01DisposableListOnlyV1, authority);
        Assert.Equal(typeof(C01E2eShellCapabilityProvider),
            Assert.Single(services, item => item.ServiceType == typeof(IShellCapabilityProvider)).ImplementationType);
    }

    private static ServiceCollection NormalHost()
    {
        var services = new ServiceCollection();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, OrganizationShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ProductShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, SalesShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, FinanceShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, ManufacturingShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, LogisticsShellCapabilityProvider>();
        services.AddSingleton<IShellCapabilityProvider, PurchasingShellCapabilityProvider>();
        return services;
    }

    private sealed class TestingEnvironment : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Testing";
        public string ApplicationName { get; set; } = "GoymenERP.Api.IntegrationTests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
