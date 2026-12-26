namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// SAT-D540 (temporary): where the Cari card says the customer is. <c>Foreign</c>: a foreign tax country or any active address
/// outside Turkey. <c>Domestic</c>: at least one active address and all of them in Turkey, no foreign tax country.
/// <c>Missing</c>: no country is recorded. <c>Unreadable</c>: the owner did not answer.
/// </summary>
public enum SalesPartyCountryV1
{
    Unreadable = 0,
    Missing = 1,
    Domestic = 2,
    Foreign = 3,
}

public interface ISalesPartyCountryReadPortV1
{
    Task<SalesPartyCountryV1> GetAsync(Guid partyId, Guid companyAccountId, CancellationToken cancellationToken = default);
}
