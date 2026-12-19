namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>
/// YOL-D143 (#1189 7871425141): the Counterparty-owned list of EVERY party account of the server-resolved company (active and
/// passive, with or without movements) with its party's code and names, for the report centre's party balance list. It carries
/// no authority (the consumer measures its own before and after asking, the party read among them), reads only the context
/// company's accounts and creates nothing. The order is deterministic (account id); a list longer than the asked limit is
/// answered with <see cref="CounterpartyCompanyAccountDirectoryV1.HasMore"/> so the consumer can refuse rather than cut.
/// </summary>
public interface ICounterpartyCompanyAccountDirectoryReadPortV1
{
    /// <summary>The technical bound of one read (not a business threshold).</summary>
    const int MaximumLimit = 10_000;

    /// <summary>At most <paramref name="limit"/> accounts (1..<see cref="MaximumLimit"/>); throws when the company is not resolved.</summary>
    Task<CounterpartyCompanyAccountDirectoryV1> ListAsync(int limit, CancellationToken cancellationToken = default);
}

public sealed record CounterpartyCompanyAccountDirectoryEntryV1(
    Guid PartyId,
    Guid CompanyAccountId,
    string PartyCode,
    string LegalName,
    string? TradeName);

public sealed record CounterpartyCompanyAccountDirectoryV1(
    Guid CompanyId,
    IReadOnlyList<CounterpartyCompanyAccountDirectoryEntryV1> Items,
    bool HasMore);
