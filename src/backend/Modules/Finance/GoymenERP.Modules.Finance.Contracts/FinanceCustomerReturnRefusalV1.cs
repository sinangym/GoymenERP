namespace GoymenERP.Modules.Finance.Contracts;

/// <summary>KT-16: where one customer return stands at Finance.</summary>
public enum FinanceCustomerReturnStandingV1
{
    /// <summary>The newest answer is a refusal and no version of the return was ever accepted.</summary>
    Refused = 1,

    /// <summary>A version of the return was accepted: its reversing credit exists. Nothing takes this back here.</summary>
    Accepted = 2,
}

public enum FinanceCustomerReturnRefusalPermanenceV1
{
    /// <summary>The refused version can never be accepted; offering it again answers the same refusal.</summary>
    Permanent = 1,

    /// <summary>The same version may be accepted later. Every reason that is not known to be permanent is temporary.</summary>
    Temporary = 2,
}

/// <param name="Code">The code Finance answered the offer with.</param>
/// <param name="DocumentVersion">The version of the return the refusal judged; another version is judged anew.</param>
public sealed record FinanceCustomerReturnRefusalV1(Guid RefusalId, string Code, FinanceCustomerReturnRefusalPermanenceV1 Permanence,
    DateTimeOffset RefusedAtUtc, string DocumentVersion);

/// <param name="LatestRefusal">The newest refusal, only while <paramref name="Standing"/> is Refused.</param>
public sealed record FinanceCustomerReturnStandingAnswerV1(Guid CompanyId, Guid CustomerReturnId, FinanceCustomerReturnStandingV1 Standing,
    FinanceCustomerReturnRefusalV1? LatestRefusal);

/// <summary>
/// KT-16: Finance's own record of how it answered a customer return. In-process, read only. Null: Finance holds neither an
/// acceptance nor a refusal of it. A company other than the server context's, or a store that cannot be read, throws; the
/// caller must not take either for "no refusal".
/// </summary>
public interface IFinanceCustomerReturnStandingReadPortV1
{
    Task<FinanceCustomerReturnStandingAnswerV1?> ReadAsync(Guid companyId, Guid customerReturnId, CancellationToken cancellationToken = default);
}
