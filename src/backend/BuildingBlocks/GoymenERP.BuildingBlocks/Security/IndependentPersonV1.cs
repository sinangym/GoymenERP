namespace GoymenERP.BuildingBlocks.Security;

/// <summary>
/// The one answer to "may this PERSON decide": the decider must be somebody else than everyone who prepared or changed the work. People are
/// compared, never duties or roles, so holding a second duty does not open the way. It grants nothing: the caller has already required the
/// deciding permission, and still names every person who touched the work (all of them, not only the last one).
/// Whatever is not known stays closed: an unknown decider, no named worker or an unknown worker is never called independent.
/// </summary>
public static class IndependentPersonV1
{
    /// <summary>True when both name the same person, in whatever text form the identifier was stored. An unknown person is nobody.</summary>
    public static bool IsSame(string? person, string? other)
    {
        if (!IsKnown(person) || !IsKnown(other))
        {
            return false;
        }

        return Guid.TryParse(person, out var left) && Guid.TryParse(other, out var right)
            ? left == right
            : string.Equals(person!.Trim(), other!.Trim(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True only when the decider and every worker are known and the decider is none of the workers.</summary>
    /// <param name="workers">Everyone who prepared or changed the work.</param>
    public static bool MayDecide(string? decider, IEnumerable<string?> workers)
    {
        ArgumentNullException.ThrowIfNull(workers);
        var people = workers.ToArray();
        return IsKnown(decider) && people.Length > 0 && people.All(worker => IsKnown(worker) && !IsSame(decider, worker));
    }

    /// <summary>The first of the named deciders who may decide, in the caller's order; null when no independent decider is left.</summary>
    public static Guid? FirstIndependent(IEnumerable<Guid> deciders, IEnumerable<string?> workers)
    {
        ArgumentNullException.ThrowIfNull(deciders);
        ArgumentNullException.ThrowIfNull(workers);
        var people = workers.ToArray();
        foreach (var decider in deciders)
        {
            if (MayDecide(decider.ToString("D"), people))
            {
                return decider;
            }
        }

        return null;
    }

    private static bool IsKnown(string? person) =>
        !string.IsNullOrWhiteSpace(person) && !(Guid.TryParse(person, out var id) && id == Guid.Empty);
}
