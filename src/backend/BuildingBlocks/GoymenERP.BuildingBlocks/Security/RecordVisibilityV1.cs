namespace GoymenERP.BuildingBlocks.Security;

/// <summary>What part of a company's records of one kind the actor may see (ROL-D60).</summary>
public enum RecordVisibilityKindV1
{
    /// <summary>Nothing: the default value, so an unset answer never opens a record.</summary>
    None = 0,

    /// <summary>Only the records the actor prepared or is responsible for.</summary>
    Own = 1,

    /// <summary>Every record of the resolved company.</summary>
    All = 2,
}

/// <summary>
/// AG-006 / ROL-D60 — the one answer to "whose records does this actor see": none, own, or all of the company. It narrows a
/// read permission the caller has ALREADY required; it never replaces that permission nor the CompanyId filter. It knows no
/// role name: "all" is a permission of its own (one name per module) that a role may hold.
/// A list applies the answer in SQL before it counts and pages; a single record that <see cref="Sees"/> refuses is answered
/// exactly like a record that does not exist.
/// </summary>
public sealed record RecordVisibilityV1
{
    private RecordVisibilityV1(RecordVisibilityKindV1 kind, string? actorId, bool isEnforced)
    {
        Kind = kind;
        ActorId = actorId;
        IsEnforced = isEnforced;
    }

    public static RecordVisibilityV1 None { get; } = new(RecordVisibilityKindV1.None, null, true);

    public static RecordVisibilityV1 All { get; } = new(RecordVisibilityKindV1.All, null, true);

    /// <summary>
    /// The module's "all records" name is not in the central catalogue yet, so no role could hold it: the separation is not in
    /// force and the read permission alone decides, as before AG-006. It ends by itself when the name is catalogued.
    /// </summary>
    public static RecordVisibilityV1 NotActivated { get; } = new(RecordVisibilityKindV1.All, null, false);

    public RecordVisibilityKindV1 Kind { get; }

    /// <summary>The actor whose records are visible; set only for <see cref="RecordVisibilityKindV1.Own"/>.</summary>
    public string? ActorId { get; }

    /// <summary>False only for <see cref="NotActivated"/>.</summary>
    public bool IsEnforced { get; }

    /// <summary>The actor's own records; an unknown actor owns nothing.</summary>
    public static RecordVisibilityV1 Own(string? actorId) =>
        string.IsNullOrWhiteSpace(actorId) ? None : new(RecordVisibilityKindV1.Own, actorId, true);

    /// <summary>True when the record may be shown; <paramref name="owners"/> are its preparer and, where one exists, its responsible.</summary>
    public bool Sees(params ReadOnlySpan<string?> owners)
    {
        if (Kind != RecordVisibilityKindV1.Own)
        {
            return Kind == RecordVisibilityKindV1.All;
        }

        foreach (var owner in owners)
        {
            if (string.Equals(owner, ActorId, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// Measures the "all records" name freshly for an actor whose read permission was already required. Anything short of a
    /// company-wide grant leaves the actor with their own records; a failing authority read is not answered here, it propagates.
    /// </summary>
    /// <param name="allRecordsPermission">The module's name; null or blank is an unbound name and stays narrow (own).</param>
    public static async Task<RecordVisibilityV1> MeasureAsync(IErpAuthorityRevalidationService authority, string? allRecordsPermission,
        Guid companyId, string? actorId, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(authority);
        if (companyId == Guid.Empty || string.IsNullOrWhiteSpace(actorId))
        {
            return None;
        }

        if (string.IsNullOrWhiteSpace(allRecordsPermission))
        {
            return Own(actorId);
        }

        if (!ErpPermissions.IsKnown(allRecordsPermission))
        {
            return NotActivated;
        }

        var scope = await authority.RevalidatePermissionScopeAsync(allRecordsPermission, companyId, cancellationToken);
        return scope.IsGranted && scope.IsCompanyWide ? All : Own(actorId);
    }

    /// <summary>The names of <paramref name="allRecordsPermissions"/> that are not catalogued: the host warns about them at start-up.</summary>
    public static IReadOnlyList<string> NotActivatedNames(IEnumerable<string> allRecordsPermissions)
    {
        ArgumentNullException.ThrowIfNull(allRecordsPermissions);
        return [.. allRecordsPermissions.Where(name => !ErpPermissions.IsKnown(name)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
    }
}
