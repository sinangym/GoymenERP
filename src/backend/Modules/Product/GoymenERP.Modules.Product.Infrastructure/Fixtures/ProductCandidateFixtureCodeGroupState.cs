using GoymenERP.Modules.Product.Infrastructure.Persistence;

namespace GoymenERP.Modules.Product.Infrastructure.Fixtures;

/// <summary>
/// Keeps disposable candidate fixtures compatible with the reviewed normal Product code-group releases.
/// A released baseline is the exact set one migration step leaves: SAC alone
/// (<c>ReleaseInitialProductCodeGroup</c>) or SAC plus the opening groups
/// (<c>ReleaseOpeningProductCodeGroups</c>). Either may coexist unchanged; no other pre-existing group
/// is adopted or repaired.
/// </summary>
internal static class ProductCandidateFixtureCodeGroupState
{
    private static readonly IReadOnlyList<IReadOnlyList<ProductCodeGroupRow>> ReleasedBaselines =
        [[ProductInitialCodeGroupV1.Sac()], ProductInitialCodeGroupV1.Released()];

    public static bool IsEmptyOrExactReleasedBaseline(IReadOnlyCollection<ProductCodeGroupRow> groups) =>
        groups.Count == 0 || IsExactReleasedBaseline(groups);

    public static bool MatchesFixtureWithOptionalReleasedBaseline(
        IReadOnlyCollection<ProductCodeGroupRow> groups,
        ProductCodeGroupRow fixture)
    {
        if (!ContainsExact(groups, fixture)) return false;
        var others = groups.Where(group => group.ToContract() != fixture.ToContract()).ToArray();
        return others.Length == groups.Count - 1 && (others.Length == 0 || IsExactReleasedBaseline(others));
    }

    private static bool IsExactReleasedBaseline(IReadOnlyCollection<ProductCodeGroupRow> groups) =>
        ReleasedBaselines.Any(baseline => groups.Count == baseline.Count
            && baseline.All(expected => ContainsExact(groups, expected)));

    private static bool ContainsExact(IEnumerable<ProductCodeGroupRow> groups, ProductCodeGroupRow expected) =>
        groups.Any(group => group.ToContract() == expected.ToContract());
}
