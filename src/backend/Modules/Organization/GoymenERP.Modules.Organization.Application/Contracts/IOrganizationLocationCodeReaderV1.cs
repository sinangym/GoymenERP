namespace GoymenERP.Modules.Organization.Application.Contracts;

/// <summary>
/// W5-MIGRASYON/CUTOVER P2-b (YOL-D54): a bounded Organization-owned read that resolves location codes of one company to
/// their identities for another module's already-authorized opening-data preview. It applies no Organization user
/// permission or eligibility filter: inactive and external locations are returned as facts and the consumer decides.
/// A code with no location is simply absent from the answer.
/// </summary>
public interface IOrganizationLocationCodeReaderV1
{
    Task<IReadOnlyList<OrganizationLocationCodeV1>> ReadAsync(
        Guid companyId,
        IReadOnlyCollection<string> locationCodes,
        CancellationToken cancellationToken = default);
}

/// <summary>The location a code names in its company, with the facts an opening import must check.</summary>
public sealed record OrganizationLocationCodeV1(
    Guid LocationId,
    string LocationCode,
    bool IsActive,
    bool IsExternal);

/// <summary>
/// The batch must contain 1..1000 distinct, non-empty codes of at most 64 characters. Malformed batches fail closed before
/// any Organization row is read.
/// </summary>
public sealed class OrganizationLocationCodeQueryException : ArgumentException
{
    public const string ErrorCode = "organization_location_code_invalid_query";

    public OrganizationLocationCodeQueryException()
        : base("Lokasyon kodu okuması geçersiz.")
    {
    }

    public string Code => ErrorCode;
}
