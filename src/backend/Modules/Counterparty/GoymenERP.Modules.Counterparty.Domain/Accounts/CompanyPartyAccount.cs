namespace GoymenERP.Modules.Counterparty.Domain.Accounts;

public sealed class CompanyPartyAccount
{
    // KIM-D114: Customer, Supplier and Tolling are the only roles; the former Service flag (8) is refused.
    private const PartyRole KnownRoles = PartyRole.Customer | PartyRole.Supplier | PartyRole.Tolling;

    /// <summary>KIM-D60: the integration code column's width.</summary>
    public const int ExternalIntegrationCodeMaximumLength = 128;

    private CompanyPartyAccount()
    {
    }

    public CompanyPartyAccount(
        Guid id,
        Guid companyId,
        Guid partyId,
        PartyRole roles,
        string? externalIntegrationCode = null,
        string? externalPurchaseIntegrationCode = null)
    {
        Id = RequireId(id, nameof(id));
        CompanyId = RequireId(companyId, nameof(companyId));
        PartyId = RequireId(partyId, nameof(partyId));
        Roles = RequireRoles(roles);
        ExternalIntegrationCode = NormalizeOptionalText(
            externalIntegrationCode,
            nameof(externalIntegrationCode),
            ExternalIntegrationCodeMaximumLength);
        ExternalPurchaseIntegrationCode = NormalizeOptionalText(
            externalPurchaseIntegrationCode,
            nameof(externalPurchaseIntegrationCode),
            ExternalIntegrationCodeMaximumLength);
        var now = DateTimeOffset.UtcNow;
        CreatedAtUtc = now;
        UpdatedAtUtc = now;
    }

    public Guid Id { get; private set; }

    public Guid CompanyId { get; private set; }

    public Guid PartyId { get; private set; }

    public PartyRole Roles { get; private set; }

    /// <summary>
    /// KIM-D60/KIM-D72/KIM-D92: the accounting program (Mikro) code sales documents go out with (the customer code, e.g.
    /// 120.xx). Before KIM-D92 this was the account's only Mikro code; it keeps its column and becomes the sales code.
    /// </summary>
    public string? ExternalIntegrationCode { get; private set; }

    /// <summary>
    /// KIM-D92 (Sinan, 2026-12-04): the accounting program (Mikro) code purchase documents go out with (the supplier code,
    /// e.g. 320.xx). Empty for an account that only sells; the same value as the sales code when Mikro keeps one code for
    /// the firm (KIM-D101).
    /// </summary>
    public string? ExternalPurchaseIntegrationCode { get; private set; }

    public string? ContactInformationJson { get; private set; }

    /// <summary>
    /// SAT-D57: the company's customer (price) group this account is in, or none. A group of THIS company only (the
    /// database's composite foreign key on CompanyId + CustomerGroupId); no group means the price chain's group tier is
    /// skipped for this account.
    /// </summary>
    public Guid? CustomerGroupId { get; private set; }

    /// <summary>
    /// AG-046: the user responsible for this account in this company, or none. It feeds the "my accounts" list filter
    /// only; it never decides who may see the account.
    /// </summary>
    public Guid? ResponsibleUserId { get; private set; }

    public bool IsActive { get; private set; } = true;

    public long Version { get; private set; } = 1;

    public byte[] RowVersion { get; private set; } = [];

    public DateTimeOffset CreatedAtUtc { get; private set; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public bool HasRole(PartyRole role)
    {
        if (role == PartyRole.None || (role & ~KnownRoles) != 0)
        {
            return false;
        }

        return (Roles & role) == role;
    }

    /// <summary>
    /// Replaces the role set. KIM-D104: an edited set that carries Tolling also carries Customer and/or
    /// Supplier; an account stored before the rule keeps its roles until they are edited.
    /// </summary>
    public void SetRoles(PartyRole roles)
    {
        var validated = RequireDirection(RequireRoles(roles));
        if (Roles == validated)
        {
            return;
        }

        Roles = validated;
        Touch(DateTimeOffset.UtcNow);
    }

    /// <summary>
    /// KIM-D61 (P2-c): adds the roles this account lacks; existing roles are never removed here. Returns false and leaves
    /// the version untouched when nothing is added. KIM-D104: the resulting set carries a direction role beside Tolling.
    /// </summary>
    public bool AddRoles(PartyRole roles)
    {
        var validated = RequireRoles(roles);
        if ((Roles | validated) == Roles)
        {
            return false;
        }

        RequireDirection(Roles | validated);
        Roles |= validated;
        Touch(DateTimeOffset.UtcNow);
        return true;
    }

    /// <summary>
    /// KIM-D60/KIM-D72: sets, replaces or (with null or blank) clears the integration (accounting program) code. False when
    /// the stored value is unchanged (no version move). Uniqueness in the company is the caller's check plus the filtered
    /// unique index.
    /// </summary>
    public bool SetExternalIntegrationCode(string? externalIntegrationCode)
    {
        var normalized = NormalizeOptionalText(
            externalIntegrationCode,
            nameof(externalIntegrationCode),
            ExternalIntegrationCodeMaximumLength);
        if (string.Equals(ExternalIntegrationCode, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        ExternalIntegrationCode = normalized;
        Touch(DateTimeOffset.UtcNow);
        return true;
    }

    /// <summary>
    /// KIM-D92: sets, replaces or (with null or blank) clears the purchase (supplier) Mikro code. False when the stored value
    /// is unchanged (no version move). Uniqueness in the company is the caller's check plus the filtered unique index.
    /// </summary>
    public bool SetExternalPurchaseIntegrationCode(string? externalPurchaseIntegrationCode)
    {
        var normalized = NormalizeOptionalText(
            externalPurchaseIntegrationCode,
            nameof(externalPurchaseIntegrationCode),
            ExternalIntegrationCodeMaximumLength);
        if (string.Equals(ExternalPurchaseIntegrationCode, normalized, StringComparison.Ordinal))
        {
            return false;
        }

        ExternalPurchaseIntegrationCode = normalized;
        Touch(DateTimeOffset.UtcNow);
        return true;
    }

    public void Deactivate()
    {
        if (IsActive)
        {
            IsActive = false;
        }

        Touch(DateTimeOffset.UtcNow);
    }

    public void Reactivate()
    {
        if (!IsActive)
        {
            IsActive = true;
        }

        Touch(DateTimeOffset.UtcNow);
    }

    internal void UpdateContactInformation(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        var nextVersion = checked(Version + 1);
        ContactInformationJson = json;
        UpdatedAtUtc = DateTimeOffset.UtcNow;
        Version = nextVersion;
    }

    /// <summary>
    /// SAT-D57: assigns (or, with null, clears) the account's customer group. The caller has already proven that the
    /// group belongs to this account's company and is active; false when the value is unchanged (no version move).
    /// </summary>
    public bool AssignCustomerGroup(Guid? customerGroupId)
    {
        if (customerGroupId == Guid.Empty)
        {
            throw new ArgumentException("Müşteri grubu kimliği boş olamaz.", nameof(customerGroupId));
        }

        if (CustomerGroupId == customerGroupId)
        {
            return false;
        }

        CustomerGroupId = customerGroupId;
        Touch(DateTimeOffset.UtcNow);
        return true;
    }

    /// <summary>
    /// AG-046: assigns (or, with null, clears) the responsible user. The caller has already proven that the person is an
    /// active member of this account's company; false when the value is unchanged (no version move).
    /// </summary>
    public bool AssignResponsibleUser(Guid? responsibleUserId)
    {
        if (responsibleUserId == Guid.Empty)
        {
            throw new ArgumentException("Sorumlu temsilci kimliği boş olamaz.", nameof(responsibleUserId));
        }

        if (ResponsibleUserId == responsibleUserId)
        {
            return false;
        }

        ResponsibleUserId = responsibleUserId;
        Touch(DateTimeOffset.UtcNow);
        return true;
    }

    internal void Touch(DateTimeOffset utcNow)
    {
        UpdatedAtUtc = utcNow;
        Version++;
    }

    private static PartyRole RequireRoles(PartyRole roles)
    {
        if ((roles & ~KnownRoles) != 0)
        {
            throw new ArgumentOutOfRangeException(
                nameof(roles),
                roles,
                "CariHesap en az bir bilinen ticari rol taşımalıdır.");
        }

        return roles;
    }

    private static PartyRole RequireDirection(PartyRole roles)
    {
        return PartyRoleRules.LacksDirection(roles)
            ? throw new ArgumentException(
                "Fason rolü, Müşteri veya Tedarikçi rolü olmadan kaydedilmez.",
                nameof(roles))
            : roles;
    }

    private static Guid RequireId(Guid value, string parameterName)
    {
        return value == Guid.Empty
            ? throw new ArgumentException("Kimlik boş olamaz.", parameterName)
            : value;
    }

    private static string? NormalizeOptionalText(
        string? value,
        string parameterName,
        int maximumLength)
    {
        var normalized = value?.Trim();
        if (string.IsNullOrEmpty(normalized))
        {
            return null;
        }

        if (normalized.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(
                parameterName,
                $"Değer {maximumLength} karakterden uzun olamaz.");
        }

        return normalized;
    }
}
