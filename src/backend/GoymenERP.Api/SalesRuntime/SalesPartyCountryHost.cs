using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.SalesRuntime;

/// <summary>SAT-D540: the Cari owner's foreign tax country and addresses, read under the caller's own Cari permissions.</summary>
internal sealed class SalesPartyCountryHost(ICounterpartyTaxIdentityService taxIdentities,
    ISalesPartyContactInformationPortV1 contacts) : ISalesPartyCountryReadPortV1
{
    private const string Turkey = "TR";

    public async Task<SalesPartyCountryV1> GetAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default)
    {
        CounterpartyTaxIdentityView? identity;
        try
        {
            identity = await taxIdentities.GetTaxIdentityAsync(partyId, cancellationToken);
        }
        catch (UnauthorizedAccessException)
        {
            return SalesPartyCountryV1.Unreadable;
        }

        if (identity is null || identity.PartyId != partyId) return SalesPartyCountryV1.Unreadable;
        if (!string.IsNullOrWhiteSpace(identity.ForeignTaxCountryCode)) return SalesPartyCountryV1.Foreign;
        var answer = await contacts.GetContactInformationAsync(partyId, companyAccountId, cancellationToken);
        if (answer.Outcome != SalesPartyContactInformationOutcomeV1.Found || answer.Information is null)
            return SalesPartyCountryV1.Unreadable;
        return Classify(answer.Information.Addresses);
    }

    internal static SalesPartyCountryV1 Classify(IReadOnlyList<SalesPartyAddressV1> addresses)
    {
        var active = addresses.Where(address => address.IsActive).Select(address => address.CountryCode?.Trim()).ToArray();
        if (active.Any(code => !string.IsNullOrEmpty(code) && !string.Equals(code, Turkey, StringComparison.OrdinalIgnoreCase)))
            return SalesPartyCountryV1.Foreign;
        return active.Length == 0 || active.Any(string.IsNullOrEmpty) ? SalesPartyCountryV1.Missing : SalesPartyCountryV1.Domestic;
    }
}
