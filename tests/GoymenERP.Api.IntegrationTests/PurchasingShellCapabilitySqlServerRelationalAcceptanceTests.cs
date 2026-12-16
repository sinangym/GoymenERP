using System.Net;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using static GoymenERP.Api.IntegrationTests.ShellCapabilitySyntheticGrants;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Purchasing 1.28 publishes the incoming invoice
/// list and detail routes and their five controls. Through the real host on a real SQL Server each opens only for its
/// exact AND of permissions in the context company, company-wide; the list's own endpoint answers only that actor.
/// Synthetic, isolated grants in this test's own database; no Sinan, role-package (ROL-D30) or production grant.
/// </summary>
public sealed class PurchasingShellCapabilitySqlServerRelationalAcceptanceTests
{
    private static readonly Guid CompanyA = TestCompanyIds.CompanyA;
    private static readonly Guid CompanyB = TestCompanyIds.CompanyB;

    private static readonly string[] Invoices =
    [
        "purchasing.invoices.approve-variance", "purchasing.invoices.detail", "purchasing.invoices.finalize",
        "purchasing.invoices.import", "purchasing.invoices.list", "purchasing.invoices.match",
        "purchasing.unordered-commercial-review.decide",
    ];

    private static readonly string[] ControlNames =
    [
        PurchaseIncomingInvoicePermissionNamesV1.Import, PurchaseIncomingInvoicePermissionNamesV1.Match,
        PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, PurchaseIncomingInvoicePermissionNamesV1.Finalize,
        PurchaseUnorderedCommercialReviewContractV1.Permission,
    ];

    [SqlServerFact]
    public async Task The_published_IP27_incoming_invoice_screens_open_only_for_invoice_read_and_price_read_and_each_control_name()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using (var startup = factory.CreateClient())
            {
                (await startup.GetAsync("/health/live")).EnsureSuccessStatusCode();
            }

            // The invoice read alone opens nothing: both routes AND the order price read (amounts are on screen).
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, PurchaseIncomingInvoicePermissionNamesV1.Read);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Invoices));

            // + the price read: the list and the detail, no control.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, PurchasingPermissionManifestV1.OrdersPriceRead);
            Assert.Equal(new[] { "purchasing.invoices.detail", "purchasing.invoices.list" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Invoices));
            using (var reader = factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
            {
                Assert.Equal(HttpStatusCode.OK, (await reader.GetAsync(PurchaseIncomingInvoiceWireV1.Path)).StatusCode);
            }

            // Each control name adds exactly its own control.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, PurchaseIncomingInvoicePermissionNamesV1.Import);
            Assert.Equal(new[] { "purchasing.invoices.detail", "purchasing.invoices.import", "purchasing.invoices.list" },
                await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Invoices));
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyA, PurchaseIncomingInvoicePermissionNamesV1.Match,
                PurchaseIncomingInvoicePermissionNamesV1.ApproveVariance, PurchaseIncomingInvoicePermissionNamesV1.Finalize,
                PurchaseUnorderedCommercialReviewContractV1.Permission);
            Assert.Equal(Invoices, await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyA, Invoices));

            // Every control name and the price read without the invoice read: nothing opens and the list refuses.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyA,
                [PurchasingPermissionManifestV1.OrdersPriceRead, .. ControlNames]);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyA, Invoices));
            using (var withoutRead = factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
            {
                Assert.Equal(HttpStatusCode.Forbidden, (await withoutRead.GetAsync(PurchaseIncomingInvoiceWireV1.Path)).StatusCode);
            }

            // Every control name and the invoice read without the price read: nothing opens.
            await GrantAllAsync(factory, TestUsers.CompanyAViewer, CompanyB,
                [PurchaseIncomingInvoicePermissionNamesV1.Read, .. ControlNames]);
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyAViewer, CompanyB, Invoices));

            // Company A's grants open nothing in company B for the same actor.
            await GrantAllAsync(factory, TestUsers.CompanyA, CompanyB, ErpPermissions.OrganizationLocationsRead);
            Assert.True(await ResolvesAsync(factory, TestUsers.CompanyA, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.CompanyA, CompanyB, Invoices));

            // Company-wide is the rule: every name granted on a site opens nothing.
            await GrantAllAsync(factory, TestUsers.SiteAuditReader, CompanyB, ErpPermissions.OrganizationLocationsRead);
            foreach (var permission in new[] { PurchaseIncomingInvoicePermissionNamesV1.Read, PurchasingPermissionManifestV1.OrdersPriceRead }
                         .Concat(ControlNames))
            {
                await GrantAsync(factory, TestUsers.SiteAuditReader, CompanyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            Assert.True(await ResolvesAsync(factory, TestUsers.SiteAuditReader, CompanyB, "organization.sites.list"));
            Assert.Empty(await CapabilitiesAsync(factory, TestUsers.SiteAuditReader, CompanyB, Invoices));
        }
        finally
        {
            await DropAsync(factory, baseConnection);
        }
    }
}
