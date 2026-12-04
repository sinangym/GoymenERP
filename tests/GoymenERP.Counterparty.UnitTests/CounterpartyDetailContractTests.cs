using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Domain.Accounts;
using GoymenERP.Modules.Counterparty.Domain.Parties;

namespace GoymenERP.Counterparty.UnitTests;

public sealed class CounterpartyDetailContractTests
{
    [Fact]
    public void Detail_contract_is_narrow_and_uses_lossless_version_strings()
    {
        AssertPropertyContract(
            typeof(CounterpartyDetailView),
            new Dictionary<string, Type>(StringComparer.Ordinal)
            {
                [nameof(CounterpartyDetailView.Id)] = typeof(Guid),
                [nameof(CounterpartyDetailView.Code)] = typeof(string),
                [nameof(CounterpartyDetailView.Kind)] = typeof(PartyKind),
                [nameof(CounterpartyDetailView.LegalName)] = typeof(string),
                [nameof(CounterpartyDetailView.TradeName)] = typeof(string),
                [nameof(CounterpartyDetailView.IsActive)] = typeof(bool),
                [nameof(CounterpartyDetailView.Version)] = typeof(string),
                [nameof(CounterpartyDetailView.CompanyAccounts)] =
                    typeof(IReadOnlyList<CounterpartyDetailAccountView>),
            });
        AssertPropertyContract(
            typeof(CounterpartyDetailAccountView),
            new Dictionary<string, Type>(StringComparer.Ordinal)
            {
                [nameof(CounterpartyDetailAccountView.Id)] = typeof(Guid),
                [nameof(CounterpartyDetailAccountView.CompanyId)] = typeof(Guid),
                [nameof(CounterpartyDetailAccountView.Roles)] = typeof(PartyRole),
                [nameof(CounterpartyDetailAccountView.IsActive)] = typeof(bool),
                [nameof(CounterpartyDetailAccountView.Version)] = typeof(string),
                // KIM-D60: the account's integration code is shown on the card with the Cari read permission.
                [nameof(CounterpartyDetailAccountView.ExternalIntegrationCode)] = typeof(string),
                // KIM-D92: the Mikro purchase (supplier) code is shown the same way, beside the sales code.
                [nameof(CounterpartyDetailAccountView.ExternalPurchaseIntegrationCode)] = typeof(string),
            });

        // The party itself carries no integration code; it is per company account.
        Assert.DoesNotContain(
            typeof(CounterpartyDetailView).GetProperties(),
            property => property.Name.Contains("IntegrationCode", StringComparison.OrdinalIgnoreCase));
    }

    private static void AssertPropertyContract(
        Type type,
        IReadOnlyDictionary<string, Type> expected)
    {
        var actual = type.GetProperties()
            .ToDictionary(
                property => property.Name,
                property => property.PropertyType,
                StringComparer.Ordinal);

        Assert.Equal(expected.Count, actual.Count);
        foreach (var (propertyName, propertyType) in expected)
        {
            Assert.True(actual.TryGetValue(propertyName, out var actualType));
            Assert.Equal(propertyType, actualType);
        }
    }
}
