namespace GoymenERP.Modules.Counterparty.Application.Contracts;

/// <summary>ALS-D131. Only the NOPO form and command may consume this bounded supplier identity projection.
/// No generic Cari read, tax/contact/bank data, prices, balances or role grant is implied.</summary>
public interface ICounterpartyUnorderedSupplierSelectionV1
{
    Task<CounterpartyUnorderedSupplierPageV1> SearchAsync(string? query, int limit, CancellationToken token = default);
    Task<CounterpartyUnorderedSupplierV1?> ReadAsync(Guid partyId, Guid accountId, CancellationToken token = default);
}
public sealed record CounterpartyUnorderedSupplierV1(Guid PartyId, Guid CompanyAccountId, Guid CompanyId,
    string Code, string Name, string PartyVersion, string AccountVersion);
public sealed record CounterpartyUnorderedSupplierPageV1(IReadOnlyList<CounterpartyUnorderedSupplierV1> Items, bool SearchWindowFull);
