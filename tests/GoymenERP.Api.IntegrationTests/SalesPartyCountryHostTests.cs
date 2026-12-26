using GoymenERP.Api.SalesRuntime;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D540: only a card whose active addresses are all in Turkey is domestic.</summary>
public sealed class SalesPartyCountryHostTests
{
    [Theory]
    [InlineData(SalesPartyCountryV1.Missing, new string[0], new bool[0])]
    [InlineData(SalesPartyCountryV1.Domestic, new[] { "TR", "tr" }, new[] { true, true })]
    [InlineData(SalesPartyCountryV1.Foreign, new[] { "TR", "DE" }, new[] { true, true })]
    [InlineData(SalesPartyCountryV1.Domestic, new[] { "TR", "DE" }, new[] { true, false })]
    [InlineData(SalesPartyCountryV1.Missing, new[] { "DE" }, new[] { false })]
    [InlineData(SalesPartyCountryV1.Missing, new[] { "TR", " " }, new[] { true, true })]
    public void Active_addresses_decide_the_country(SalesPartyCountryV1 expected, string[] codes, bool[] active)
    {
        var addresses = codes.Select((code, index) => new SalesPartyAddressV1(Guid.NewGuid(), "1", active[index], "Billing", code,
            "SENTETIK", null, null, null, null)).ToArray();

        Assert.Equal(expected, SalesPartyCountryHost.Classify(addresses));
    }
}
