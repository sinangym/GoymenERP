using GoymenERP.Api.SalesRuntime;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Invoices;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using System.Reflection;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class SalesInvoiceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_real_invoice_service_approves_only_with_a_recorded_domestic_address_and_only_once_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var invoiceId = Guid.NewGuid();
        await using (var preparer = run.Store(CompanyA))
        {
            await preparer.Invoices.StoreInvoiceAsync(run.Envelope("country-create"), Hash('a'),
                number => Invoice(invoiceId, number, run.Actor, Guid.NewGuid(), Guid.NewGuid()));
        }

        var card = new CardAddresses();
        Task<SalesInvoiceCommandResult> Submit(SalesInvoiceService service, string key) =>
            service.SubmitInvoiceAsync(invoiceId, new("1"), new(key, run.Correlation, null, DateTimeOffset.UtcNow));
        Task<SalesInvoiceCommandResult> Approve(SalesInvoiceService service, string key) =>
            service.ApproveInvoiceAsync(invoiceId, new("2"), new(key, run.Correlation, null, DateTimeOffset.UtcNow));

        await using (var scope = run.Store(CompanyA))
        {
            var service = CountryService(scope.Invoices, run.Actor, card);
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => Submit(service, "country-submit-empty"));
            Assert.Equal((409, SalesInvoiceProblemCodesV1.CustomerCountryMissing), (refused.Status, refused.Code));
        }

        card.Addresses = [Address("TR")];
        await using (var scope = run.Store(CompanyA))
        {
            await Submit(CountryService(scope.Invoices, run.Actor, card), "country-submit");
        }

        // The address is removed between submission and approval.
        card.Addresses = [];
        await using (var scope = run.Store(CompanyA))
        {
            var service = CountryService(scope.Invoices, "SENTETIK-country-checker", card);
            var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => Approve(service, "country-approve-empty"));
            Assert.Equal((409, SalesInvoiceProblemCodesV1.CustomerCountryMissing), (refused.Status, refused.Code));
        }

        Assert.Equal(2L, await run.ScalarAsync<long>("SELECT Version FROM sales.Invoices WHERE Id = @id", ("@id", invoiceId)));
        card.Addresses = [Address("TR")];

        async Task<bool> Race(string checker)
        {
            await using var scope = run.Store(CompanyA);
            try
            {
                await Approve(CountryService(scope.Invoices, checker, card), "country-approve-" + checker);
                return true;
            }
            catch (SalesDraftServiceException refused) when (refused.Status == 409)
            {
                return false;
            }
        }

        var race = await Task.WhenAll(Task.Run(() => Race("SENTETIK-checker-one")), Task.Run(() => Race("SENTETIK-checker-two")));
        Assert.Equal(1, race.Count(approved => approved));
        Assert.Equal(3L, await run.ScalarAsync<long>("SELECT Version FROM sales.Invoices WHERE Id = @id", ("@id", invoiceId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'sales.invoice.approved.v1'",
            ("@id", invoiceId.ToString("D"))));
    }

    private static SalesPartyAddressV1 Address(string country) =>
        new(Guid.NewGuid(), "1", true, "Fatura", country, "SENTETIK cadde", null, "SENTETIK", null, null);

    private static SalesInvoiceService CountryService(ISalesInvoiceStore invoices, string actor, ISalesPartyCountryReadPortV1 country)
    {
        var company = new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext();
        company.Set(CompanyA);
        return new SalesInvoiceService(company, new CountryUser(actor), new CountryAuthority(actor), Correlation(), invoices,
            (ISalesOrderDraftStore)invoices, DispatchProxy.Create<ISettingsPrerequisiteProvider,
                SalesReturnStockStatusHostTests.ThrowingProxy>(), TimeProvider.System, partyCountry: country);
    }

    private static CorrelationContext Correlation()
    {
        var context = new CorrelationContext();
        context.Set("SENTETIK-country", null, "Web", "127.0.0.1", "SENTETIK-agent");
        return context;
    }

    /// <summary>Grants everything company-wide, including the one coherent batch a decision is released under.</summary>
    private sealed class CountryAuthority(string actor) : IErpAuthorityRevalidationService
    {
        private static PermissionScope Granted() =>
            new(true, true, new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(Granted());

        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions,
            Guid companyId, CancellationToken cancellationToken = default) => Task.FromResult<AuthorityRevalidationBatch?>(
                new(companyId, actor, new("SENTETIK-coherent", new HashSet<Guid> { companyId },
                    permissions.ToDictionary(permission => permission, _ => Granted(), StringComparer.Ordinal))));
    }

    private sealed class CardAddresses : ISalesPartyCountryReadPortV1
    {
        public IReadOnlyList<SalesPartyAddressV1> Addresses { get; set; } = [];

        public Task<SalesPartyCountryV1> GetAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SalesPartyCountryHost.Classify(Addresses));
    }

    private sealed class CountryUser(string actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds => new HashSet<Guid> { CompanyA };
        public bool CanAccessCompany(Guid companyId) => companyId == CompanyA;
    }
}
