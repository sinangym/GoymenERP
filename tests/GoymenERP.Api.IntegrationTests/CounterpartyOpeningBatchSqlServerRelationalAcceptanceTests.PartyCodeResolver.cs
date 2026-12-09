using GoymenERP.Api.Endpoints;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// YOL-D76 on real SQL: the Cari opening code resolver answers an ERP code (CAR-…) by the card and a Mikro sales code by
    /// this company's account only (another company's account with the same code is invisible), returns the owner's facts
    /// (activity, roles) as stored, leaves an unknown or non-canonical code out, and the Finance host port maps the Customer
    /// role and the match kind. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_party_code_resolver_answers_erp_and_mikro_sales_codes_inside_the_company_only() =>
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            await ExecuteAsync(connection, """
                UPDATE [counterparty].[CompanyPartyAccounts] SET [ExternalIntegrationCode] = N'120.01.SNT9001'
                WHERE [Id] = @MappedAccount;
                UPDATE [counterparty].[CompanyPartyAccounts] SET [ExternalIntegrationCode] = N'120.01.SNT9002'
                WHERE [PartyId] = @Linked AND [CompanyId] = @CompanyB;
                """, ("@MappedAccount", MappedAccount), ("@Linked", LinkedParty), ("@CompanyB", TestCompanyIds.CompanyB));

            await using var scope = factory.Services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var context = Assert.IsType<CompanyContext>(provider.GetRequiredService<ICompanyContext>());
            context.Set(TestCompanyIds.CompanyA);
            var user = new TestUser(Preparer.ToString("D"), new HashSet<Guid> { TestCompanyIds.CompanyA, TestCompanyIds.CompanyB });
            var resolver = new CounterpartyOpeningPartyCodeResolverV1(provider.GetRequiredService<CounterpartyDbContext>(), context, user,
                new TestPermissions(approves: false, readsCompanyB: true));

            var answers = await resolver.ResolveAsync(["CAR-990101", "120.01.SNT9001", "120.01.SNT9002", "CAR-990102", "car-990101",
                "CAR-0099999", "120.01.YOK"]);
            Assert.Equal([
                    ("120.01.SNT9001", CounterpartyOpeningPartyCodeV1.MatchedBySalesIntegrationCode, MappedParty, MappedAccount),
                    ("CAR-990101", CounterpartyOpeningPartyCodeV1.MatchedByPartyCode, MappedParty, MappedAccount)],
                answers.Select(answer => (answer.Code, answer.MatchedBy, answer.PartyId, answer.CompanyAccountId)));
            Assert.All(answers, answer => Assert.Equal(("CAR-990101", true, true, "Customer"),
                (answer.PartyCode, answer.PartyIsActive, answer.AccountIsActive, string.Join('|', answer.Roles))));
            await Assert.ThrowsAsync<ArgumentException>(() => resolver.ResolveAsync(["CAR-990101", "CAR-990101"]));

            var port = new FinanceOpeningPartyCodePortV1(resolver);
            var finance = await port.ResolveAsync(["120.01.SNT9001", "CAR-990101"], CancellationToken.None);
            Assert.Equal([(true, true), (false, true)], finance.Select(answer => (answer.MatchedBySalesCode, answer.IsCustomer)));
        });

    /// <summary>
    /// P2-e on real SQL (review B P2-2): a Mikro purchase code on this company's account answers as a purchase match, a code
    /// written as both one account's sales code and another account's purchase code answers once per field, another company's
    /// purchase code is invisible, and the Finance host port maps the purchase match kind. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_party_code_resolver_answers_a_mikro_purchase_code_inside_the_company_and_names_the_field() =>
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            await ExecuteAsync(connection, """
                UPDATE [counterparty].[CompanyPartyAccounts] SET [ExternalPurchaseIntegrationCode] = N'320.01.SNT9101',
                    [ExternalIntegrationCode] = N'120.01.SNT9103'
                WHERE [Id] = @MappedAccount;
                UPDATE [counterparty].[CompanyPartyAccounts] SET [ExternalPurchaseIntegrationCode] = N'320.01.SNT9102'
                WHERE [PartyId] = @Linked AND [CompanyId] = @CompanyB;
                """, ("@MappedAccount", MappedAccount), ("@Linked", LinkedParty), ("@CompanyB", TestCompanyIds.CompanyB));

            await using var scope = factory.Services.CreateAsyncScope();
            var provider = scope.ServiceProvider;
            var context = Assert.IsType<CompanyContext>(provider.GetRequiredService<ICompanyContext>());
            context.Set(TestCompanyIds.CompanyA);
            var user = new TestUser(Preparer.ToString("D"), new HashSet<Guid> { TestCompanyIds.CompanyA, TestCompanyIds.CompanyB });
            var resolver = new CounterpartyOpeningPartyCodeResolverV1(provider.GetRequiredService<CounterpartyDbContext>(), context, user,
                new TestPermissions(approves: false, readsCompanyB: true));

            var answers = await resolver.ResolveAsync(["320.01.SNT9101", "320.01.SNT9102", "120.01.SNT9103"]);
            Assert.Equal([
                    ("120.01.SNT9103", CounterpartyOpeningPartyCodeV1.MatchedBySalesIntegrationCode, MappedAccount),
                    ("320.01.SNT9101", CounterpartyOpeningPartyCodeV1.MatchedByPurchaseIntegrationCode, MappedAccount)],
                answers.OrderBy(answer => answer.Code, StringComparer.Ordinal)
                    .Select(answer => (answer.Code, answer.MatchedBy, answer.CompanyAccountId)));

            var finance = await new FinanceOpeningPartyCodePortV1(resolver).ResolveAsync(["320.01.SNT9101"], CancellationToken.None);
            Assert.Equal([(FinanceOpeningPartyCodeMatchV1.PurchaseCode, false)],
                finance.Select(answer => (answer.MatchedBy, answer.MatchedBySalesCode)));
        });
}
