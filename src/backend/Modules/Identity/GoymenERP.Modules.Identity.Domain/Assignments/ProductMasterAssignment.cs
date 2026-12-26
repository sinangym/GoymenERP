namespace GoymenERP.Modules.Identity.Domain.Assignments;

public enum ProductMasterOperation
{
    Read = 1, DraftCreate = 2, DraftBasicEdit = 3, Activate = 4, Deactivate = 5, Reactivate = 6,
    // SAT-D422: its own explicit assignment, never inferred from a draft or company grant.
    SetCogsClassification = 7,
    // Z-01: purpose profile proposal and decision, separate explicit assignments (preparer != approver).
    ProposePurposeProfile = 8,
    DecidePurposeProfile = 9,
}

// Explicit Identity-owned global assignment. A company RoleAssignment cannot substitute
// for this record. Its construction is data preparation, not an authenticated grant API.
public sealed class ProductMasterAssignment
{
    public const string RequiredRoleCode = "SYSTEM_ADMINISTRATOR";

    // Sinan 2026-12-06 (Issue #1189, setup file role catalogue): the product master-data holders are the System
    // Administrator and its backup role (ROL-D34/ROL-D43). No other role code is accepted; the role must still be an
    // active system role and the explicit assignment below is still required.
    public const string BackupRoleCode = "SYSTEM_ADMINISTRATOR_BACKUP";

    // The exact role codes a grant may name, in this order. Read-only; never widened by configuration.
    public static IReadOnlyList<string> AcceptedRoleCodes { get; } = Array.AsReadOnly(new[] { RequiredRoleCode, BackupRoleCode });

    // Ordinal, case-sensitive: SQL collation may ignore case, so callers re-check the stored code with this.
    public static bool IsAcceptedRoleCode(string? code) => code is RequiredRoleCode or BackupRoleCode;

    private ProductMasterAssignment() { }

    public ProductMasterAssignment(Guid id, Guid userId, Guid roleId, ProductMasterOperation operation,
        Guid issuerUserId, Guid issuerExternalIdentityId, Guid decisionId, string decisionReference,
        DateTimeOffset validFromUtc, DateTimeOffset? validUntilUtc)
    {
        if (new[] { id, userId, roleId, issuerUserId, issuerExternalIdentityId, decisionId }.Any(x => x == Guid.Empty)
            || operation is not (ProductMasterOperation.Read or ProductMasterOperation.DraftCreate
                or ProductMasterOperation.DraftBasicEdit or ProductMasterOperation.Activate
                or ProductMasterOperation.Deactivate or ProductMasterOperation.Reactivate
                or ProductMasterOperation.SetCogsClassification
                or ProductMasterOperation.ProposePurposeProfile or ProductMasterOperation.DecidePurposeProfile))
            throw new ArgumentException("An explicit Product assignment requires exact identities and operation.");
        ValidateReference(decisionReference);
        if (validFromUtc.Offset != TimeSpan.Zero || validUntilUtc?.Offset != TimeSpan.Zero && validUntilUtc.HasValue
            || validUntilUtc.HasValue && validUntilUtc <= validFromUtc)
            throw new ArgumentException("Explicit assignment validity must be UTC and ordered.");
        Id = id;
        UserId = userId;
        RoleId = roleId;
        Operation = operation;
        IssuerUserId = issuerUserId;
        IssuerExternalIdentityId = issuerExternalIdentityId;
        DecisionId = decisionId;
        DecisionReference = decisionReference;
        ValidFromUtc = validFromUtc;
        ValidUntilUtc = validUntilUtc;
        IsActive = true;
    }

    public Guid Id { get; private set; }
    public Guid UserId { get; private set; }
    public Guid RoleId { get; private set; }
    public ProductMasterOperation Operation { get; private set; }
    public Guid IssuerUserId { get; private set; }
    public Guid IssuerExternalIdentityId { get; private set; }
    public Guid DecisionId { get; private set; }
    public string DecisionReference { get; private set; } = null!;
    public DateTimeOffset ValidFromUtc { get; private set; }
    public DateTimeOffset? ValidUntilUtc { get; private set; }
    public bool IsActive { get; private set; }
    public Guid? RevocationDecisionId { get; private set; }
    public string? RevocationDecisionReference { get; private set; }
    public DateTimeOffset? RevokedAtUtc { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public void Revoke(Guid decisionId, string decisionReference, DateTimeOffset occurredAtUtc)
    {
        if (!IsActive || decisionId == Guid.Empty || decisionId == DecisionId || occurredAtUtc.Offset != TimeSpan.Zero)
            throw new ArgumentException("A fresh explicit revocation decision is required.");
        ValidateReference(decisionReference);
        IsActive = false;
        RevocationDecisionId = decisionId;
        RevocationDecisionReference = decisionReference;
        RevokedAtUtc = occurredAtUtc;
    }

    private static void ValidateReference(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 500 || value != value.Trim() || value.Any(char.IsControl))
            throw new ArgumentException("A canonical explicit decision reference is required.", nameof(value));
    }
}
