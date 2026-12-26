namespace GoymenERP.BuildingBlocks.Security;

// Explicit allowlist, not a tenant-filter exception or a client-selectable group ID.
public enum GroupSharedMasterKind
{
    Product = 1,
}

public enum GroupSharedMasterOperation
{
    Read = 1,
    DraftCreate = 2,
    DraftBasicEdit = 3,
    // DEC-PRD-010 (#329): the Draft -> Active card approval, its own explicit global grant.
    Activate = 4,
    // DEC-CAR-003 / PRD-PERM-001 (#99): Active -> Inactive and Inactive -> Active, each its own explicit grant.
    Deactivate = 5,
    Reactivate = 6,
    // SAT-D422: explicit card accounting classification; not an existing draft-edit or company-role grant.
    SetCogsClassification = 7,
    // Z-01 (KIM-D152/D153): the card purpose profile, proposed by one person and decided by another; each its own grant.
    ProposePurposeProfile = 8,
    DecidePurposeProfile = 9,
}

// This is a trusted server service result, never an HTTP request contract.
// A granted result must come from the separately reviewed Identity authority provider.
// Its data shape cannot prove that a company assignment is global authority.
public sealed record GroupSharedMasterAuthorizationSnapshot(
    bool IsGranted,
    GroupSharedMasterKind Subject,
    GroupSharedMasterOperation Operation,
    Guid LocalActorId,
    Guid OriginCompanyId,
    string AuthorityRevision)
{
    public static GroupSharedMasterAuthorizationSnapshot Denied(
        GroupSharedMasterKind subject, GroupSharedMasterOperation operation) =>
        new(false, subject, operation, Guid.Empty, Guid.Empty, string.Empty);
}

public interface IGroupSharedMasterAuthorizationService
{
    // Resolve actor, origin and global eligibility from authoritative server state.
    // Call on every request, including before looking up a persisted command result.
    Task<GroupSharedMasterAuthorizationSnapshot> GetSnapshotAsync(
        GroupSharedMasterKind subject,
        GroupSharedMasterOperation operation,
        CancellationToken cancellationToken = default);
}

// No production registration or grant is added by this preparation contract.
// This adapter makes a missing reviewed global eligibility provider explicitly fail closed.
public sealed class UnconfiguredGroupSharedMasterAuthorizationService
    : IGroupSharedMasterAuthorizationService
{
    public Task<GroupSharedMasterAuthorizationSnapshot> GetSnapshotAsync(
        GroupSharedMasterKind subject, GroupSharedMasterOperation operation,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(GroupSharedMasterAuthorizationSnapshot.Denied(subject, operation));
    }
}

public sealed record GroupSharedMasterCommandContext
{
    private GroupSharedMasterCommandContext(GroupSharedMasterAuthorizationSnapshot snapshot)
    {
        Subject = snapshot.Subject;
        Operation = snapshot.Operation;
        LocalActorId = snapshot.LocalActorId;
        OriginCompanyId = snapshot.OriginCompanyId;
        AuthorityRevision = snapshot.AuthorityRevision;
    }

    public GroupSharedMasterKind Subject { get; }
    public GroupSharedMasterOperation Operation { get; }
    public Guid LocalActorId { get; }
    // Verified request causation only. This is NOT an owner CompanyId on Product.
    public Guid OriginCompanyId { get; }
    public string AuthorityRevision { get; }

    public static GroupSharedMasterCommandContext FromServerDecision(
        GroupSharedMasterAuthorizationSnapshot snapshot,
        GroupSharedMasterOperation expectedOperation)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.IsGranted || snapshot.Subject != GroupSharedMasterKind.Product
            || expectedOperation is not (GroupSharedMasterOperation.DraftCreate
                or GroupSharedMasterOperation.DraftBasicEdit or GroupSharedMasterOperation.Activate
                or GroupSharedMasterOperation.Deactivate or GroupSharedMasterOperation.Reactivate
                or GroupSharedMasterOperation.SetCogsClassification
                or GroupSharedMasterOperation.ProposePurposeProfile or GroupSharedMasterOperation.DecidePurposeProfile)
            || snapshot.Operation != expectedOperation
            || snapshot.LocalActorId == Guid.Empty || snapshot.OriginCompanyId == Guid.Empty
            || string.IsNullOrWhiteSpace(snapshot.AuthorityRevision)
            || snapshot.AuthorityRevision != snapshot.AuthorityRevision.Trim()
            || snapshot.AuthorityRevision.Any(char.IsControl))
            throw new UnauthorizedAccessException("Reviewed global master authority and a server origin are required.");

        return new(snapshot);
    }
}

// Read authority is not mutation authority. This only validates a trusted service
// result; it neither resolves eligibility nor turns a company role into a global grant.
public sealed record GroupSharedMasterReadContext
{
    private GroupSharedMasterReadContext(GroupSharedMasterAuthorizationSnapshot snapshot)
    {
        LocalActorId = snapshot.LocalActorId;
        OriginCompanyId = snapshot.OriginCompanyId;
        AuthorityRevision = snapshot.AuthorityRevision;
    }

    public GroupSharedMasterKind Subject => GroupSharedMasterKind.Product;
    public GroupSharedMasterOperation Operation => GroupSharedMasterOperation.Read;
    public Guid LocalActorId { get; }
    public Guid OriginCompanyId { get; }
    public string AuthorityRevision { get; }

    public static GroupSharedMasterReadContext FromServerDecision(GroupSharedMasterAuthorizationSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!snapshot.IsGranted || snapshot.Subject != GroupSharedMasterKind.Product
            || snapshot.Operation != GroupSharedMasterOperation.Read
            || snapshot.LocalActorId == Guid.Empty || snapshot.OriginCompanyId == Guid.Empty
            || string.IsNullOrWhiteSpace(snapshot.AuthorityRevision)
            || snapshot.AuthorityRevision != snapshot.AuthorityRevision.Trim()
            || snapshot.AuthorityRevision.Any(char.IsControl))
            throw new UnauthorizedAccessException("Reviewed global read authority and a server origin are required.");
        return new(snapshot);
    }
}
