using System.Net;
using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Identity.Domain.Assignments;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// IP-27 (Sinan, Issue #1189 comments 7739934987 item 3 and 7740303026): Finance 1.39 publishes the nine formerly staged
/// declarations — the F-47 credit workspace with its propose/approve controls, the F-005 official sales invoice record route
/// with its withdraw control and the separate approval route, the two F-32 exchange book value routes and the F-32 party
/// balance transfer route. Through the real host on a real SQL Server, each one opens only for the exact permission set it
/// declares, in the context company, company-wide. The grants are synthetic, isolated role assignments in this test's own
/// database; no Sinan, role-package or production grant is made or implied (grant stays a human gate, ROL-D30).
/// </summary>
public sealed partial class FinanceShellCapabilitySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_published_IP27_Finance_screens_open_only_for_their_exact_company_wide_permission_sets()
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var factory = new SqlServerRelationalApiFactory(baseConnection);
        try
        {
            using var startup = factory.CreateClient();
            using var health = await startup.GetAsync("/health/live");
            health.EnsureSuccessStatusCode();

            // Credits: the read opens the F-47 workspace and its own list answers; propose and approve each add their control.
            await GrantAsync(factory, TestUsers.CompanyA, CompanyA, ErpPermissions.FinanceCreditsRead, AccessScopeType.Company, CompanyA);
            using (var creditReader = factory.CreateClientFor(TestUsers.CompanyA, CompanyA))
            {
                Assert.Equal(new[] { "finance.credits.workspace" }, Ip27Only(await ReadAsync(creditReader)));
                Assert.Equal(HttpStatusCode.OK, (await creditReader.GetAsync(FinanceEndpoints.CreditAccountsPath)).StatusCode);
            }

            await GrantAsync(factory, TestUsers.CompanyA, CompanyA, ErpPermissions.FinanceCreditsPropose, AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.CompanyA, CompanyA, "finance.credits.propose", "finance.credits.workspace");
            await GrantAsync(factory, TestUsers.CompanyA, CompanyA, ErpPermissions.FinanceCreditsApprove, AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.CompanyA, CompanyA,
                "finance.credits.approve", "finance.credits.propose", "finance.credits.workspace");

            // Official sales invoices: record opens its route; withdraw is a control of it and needs both names.
            await GrantAsync(factory, TestUsers.CompanyA, CompanyA, FinanceOfficialSalesInvoicePermissionNamesV1.Record,
                AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.CompanyA, CompanyA, "finance.credits.approve", "finance.credits.propose",
                "finance.credits.workspace", "finance.official-sales-invoices.record");
            await GrantAsync(factory, TestUsers.CompanyA, CompanyA, FinanceOfficialSalesInvoicePermissionNamesV1.Withdraw,
                AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.CompanyA, CompanyA, "finance.credits.approve", "finance.credits.propose",
                "finance.credits.workspace", "finance.official-sales-invoices.record", "finance.official-sales-invoices.withdraw");

            // ---- every side of an AND, alone, on its own actor and company context ----------------------------------
            // The credit propose name alone: its control needs the workspace read too, so nothing opens and the list refuses.
            await GrantAsync(factory, TestUsers.CompanyAViewer, CompanyA, ErpPermissions.FinanceCreditsPropose, AccessScopeType.Company, CompanyA);
            using (var proposeAlone = factory.CreateClientFor(TestUsers.CompanyAViewer, CompanyA))
            {
                Assert.Empty(Ip27Only(await ReadAsync(proposeAlone)));
                Assert.Equal(HttpStatusCode.Forbidden, (await proposeAlone.GetAsync(FinanceEndpoints.CreditAccountsPath)).StatusCode);
            }

            // The credit approve name alone: no workspace and no approve control.
            await GrantAsync(factory, TestUsers.CompanyB, CompanyA, ErpPermissions.FinanceCreditsApprove, AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.CompanyB, CompanyA);

            // Withdraw alone opens nothing; the approval route is its own single name and opens alone, without the record route.
            await GrantAsync(factory, TestUsers.CompanyAViewer, CompanyB, FinanceOfficialSalesInvoicePermissionNamesV1.Withdraw,
                AccessScopeType.Company, CompanyB);
            await AssertIp27Async(factory, TestUsers.CompanyAViewer, CompanyB);
            await GrantAsync(factory, TestUsers.CompanyAViewer, CompanyB, FinanceOfficialSalesInvoicePermissionNamesV1.Approve,
                AccessScopeType.Company, CompanyB);
            await AssertIp27Async(factory, TestUsers.CompanyAViewer, CompanyB, "finance.official-sales-invoices.approve");

            // Exchange book values: the Accounting journal draft create/approve purposes, each its own route.
            await GrantAsync(factory, TestUsers.SiteAuditReader, CompanyA, CashExchangeBookValuePermissionsV1.Prepare,
                AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.SiteAuditReader, CompanyA, "finance.cash-exchange-book-values.prepare");
            await GrantAsync(factory, TestUsers.SiteAuditReader, CompanyA, CashExchangeBookValuePermissionsV1.Approve,
                AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.SiteAuditReader, CompanyA,
                "finance.cash-exchange-book-values.approve", "finance.cash-exchange-book-values.prepare");
            await GrantAsync(factory, TestUsers.NoAssignment, CompanyA, CashExchangeBookValuePermissionsV1.Approve,
                AccessScopeType.Company, CompanyA);
            await AssertIp27Async(factory, TestUsers.NoAssignment, CompanyA, "finance.cash-exchange-book-values.approve");

            // Party balance transfer: record + party ledger read + amount read; any two of the three open nothing.
            await GrantAsync(factory, TestUsers.SiteAuditReader, CompanyB, FinancePartyBalanceTransferPermissionsV1.Record,
                AccessScopeType.Company, CompanyB);
            await GrantAsync(factory, TestUsers.SiteAuditReader, CompanyB, FinancePermissionNames.PartyLedgerRead,
                AccessScopeType.Company, CompanyB);
            await AssertIp27Async(factory, TestUsers.SiteAuditReader, CompanyB);
            await GrantAsync(factory, TestUsers.SiteAuditReader, CompanyB, FinancePermissionNames.PartyLedgerAmountRead,
                AccessScopeType.Company, CompanyB);
            await AssertIp27Async(factory, TestUsers.SiteAuditReader, CompanyB, "finance.party-balance-transfers.record");
            await GrantAsync(factory, TestUsers.NoAssignment, CompanyB, FinancePermissionNames.PartyLedgerRead,
                AccessScopeType.Company, CompanyB);
            await GrantAsync(factory, TestUsers.NoAssignment, CompanyB, FinancePermissionNames.PartyLedgerAmountRead,
                AccessScopeType.Company, CompanyB);
            await AssertIp27Async(factory, TestUsers.NoAssignment, CompanyB);
            await GrantAsync(factory, TestUsers.CompanyB, CompanyB, FinancePartyBalanceTransferPermissionsV1.Record,
                AccessScopeType.Company, CompanyB);
            await GrantAsync(factory, TestUsers.CompanyB, CompanyB, FinancePermissionNames.PartyLedgerAmountRead,
                AccessScopeType.Company, CompanyB);
            await AssertIp27Async(factory, TestUsers.CompanyB, CompanyB);

            // Company A's grants open nothing in company B for the same actor (a non-Finance assignment resolves the context).
            await GrantAsync(factory, TestUsers.CompanyA, CompanyB, ErpPermissions.OrganizationLocationsRead, AccessScopeType.Company, CompanyB);
            using (var elsewhere = factory.CreateClientFor(TestUsers.CompanyA, CompanyB))
            {
                var snapshot = await ReadAsync(elsewhere);
                Assert.Contains("organization.sites.list", snapshot.Capabilities);
                Assert.Empty(Ip27Only(snapshot));
            }

            // Company-wide is the rule: every IP-27 name granted on a site opens nothing.
            await GrantAsync(factory, TestUsers.Unprovisioned, CompanyB, ErpPermissions.OrganizationLocationsRead, AccessScopeType.Company, CompanyB);
            foreach (var permission in new[]
                     {
                         ErpPermissions.FinanceCreditsRead, ErpPermissions.FinanceCreditsPropose, ErpPermissions.FinanceCreditsApprove,
                         FinanceOfficialSalesInvoicePermissionNamesV1.Record, FinanceOfficialSalesInvoicePermissionNamesV1.Withdraw,
                         FinanceOfficialSalesInvoicePermissionNamesV1.Approve, CashExchangeBookValuePermissionsV1.Prepare,
                         CashExchangeBookValuePermissionsV1.Approve, FinancePartyBalanceTransferPermissionsV1.Record,
                         FinancePermissionNames.PartyLedgerRead, FinancePermissionNames.PartyLedgerAmountRead,
                     })
            {
                await GrantAsync(factory, TestUsers.Unprovisioned, CompanyB, permission, AccessScopeType.Site, SyntheticSiteOfB);
            }

            using (var siteScoped = factory.CreateClientFor(TestUsers.Unprovisioned, CompanyB))
            {
                var snapshot = await ReadAsync(siteScoped);
                Assert.Contains("organization.sites.list", snapshot.Capabilities);
                Assert.Empty(Ip27Only(snapshot));
            }
        }
        finally
        {
            await factory.DisposeAsync();
            SqlConnection.ClearAllPools();
            await using var connection = new SqlConnection(baseConnection);
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = $"""
                IF DB_ID(N'{factory.DatabaseName}') IS NOT NULL
                BEGIN
                    ALTER DATABASE [{factory.DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
                    DROP DATABASE [{factory.DatabaseName}];
                END
                """;
            await command.ExecuteNonQueryAsync();
        }
    }

    private static readonly string[] Ip27Capabilities =
    [
        "finance.cash-exchange-book-values.approve", "finance.cash-exchange-book-values.prepare",
        "finance.credits.approve", "finance.credits.propose", "finance.credits.workspace",
        "finance.official-sales-invoices.approve", "finance.official-sales-invoices.record",
        "finance.official-sales-invoices.withdraw", "finance.party-balance-transfers.record",
    ];

    private static async Task AssertIp27Async(SqlServerRelationalApiFactory factory, string developmentUser, Guid company,
        params string[] expected)
    {
        using var client = factory.CreateClientFor(developmentUser, company);
        Assert.Equal(expected, Ip27Only(await ReadAsync(client)));
    }

    private static string[] Ip27Only(GoymenERP.Api.Shell.ShellCapabilitySnapshot snapshot) =>
        [.. snapshot.Capabilities.Where(capability => Ip27Capabilities.Contains(capability, StringComparer.Ordinal)).Order(StringComparer.Ordinal)];
}
