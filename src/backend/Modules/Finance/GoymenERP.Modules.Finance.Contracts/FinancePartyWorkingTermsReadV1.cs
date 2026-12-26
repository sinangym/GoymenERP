namespace GoymenERP.Modules.Finance.Contracts;

// Peşin müşteri kuralı, Adım 1. The Sales read port of an account's
// working terms; the contract is fixed with the proje and the Sales lane (A2) word for word.

/// <summary>The working terms as the Sales read port answers them.</summary>
public enum FinancePartyWorkingTermsV1 { NotSelected = 0, Credit = 1, Cash = 2 }

/// <summary>
/// One account's working terms. <see cref="Version"/> is the account's working terms revision; 0 = nothing was ever recorded,
/// and then <see cref="Terms"/> is NotSelected and <see cref="DecidedAtUtc"/> is null.
/// </summary>
public sealed record FinancePartyWorkingTermsAnswerV1(Guid CompanyId, Guid CompanyAccountId,
    FinancePartyWorkingTermsV1 Terms, long Version, DateTimeOffset? DecidedAtUtc);

/// <summary>
/// Finance-owned read port for Sales (no authority, no write).
/// <list type="bullet">
/// <item>null: the company id is empty or not the server-resolved company, or Finance's records in this company do not know
/// the account.</item>
/// <item>NotSelected (version 0): the account is known but no working terms were chosen.</item>
/// <item>An exception: the answer could not be read (fail-closed).</item>
/// </list>
/// </summary>
public interface IFinancePartyWorkingTermsReadV1
{
    Task<FinancePartyWorkingTermsAnswerV1?> ReadAsync(Guid companyId, Guid companyAccountId, CancellationToken cancellationToken);
}
