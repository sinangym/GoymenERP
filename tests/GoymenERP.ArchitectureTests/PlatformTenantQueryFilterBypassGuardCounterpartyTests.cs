using System.Text.RegularExpressions;

namespace GoymenERP.ArchitectureTests;

public sealed partial class PlatformTenantQueryFilterBypassGuardTests
{
    private const string CounterpartyDbContextPath =
        "src/backend/Modules/Counterparty/"
        + "GoymenERP.Modules.Counterparty.Infrastructure/Persistence/CounterpartyDbContext.cs";
    // SAT-D57: + the company-filtered CustomerGroups set, its write guard (no delete, company-bound) and the
    // account's same-company composite foreign key; the CommandExecution tenant filter is unchanged.
    // SAT-D119: + the group-level, VKN-keyed CustomerEDocumentProfiles set (no CompanyId tenant key, no query filter —
    // the Party pattern), its config (unique VKN, status/override check constraints, the checking-company FK that only
    // scopes who sees the checker) and its write guard (no delete, id/VKN immutable, resolved-company required); the
    // CommandExecution tenant filter is unchanged.
    // SAT-D119 review B-P3-3: + the write guard refuses a newly written checking company other than the active one
    // (9090f0a5… -> 181bd248…); no filter, set or model change.
    private const string ReviewedCounterpartyDbContextFingerprint =
        // Re-fingerprinted for tren-1 wave 1: the seven team slices combined; reviewed tokens unchanged.
        // Re-fingerprinted for tren-1 wave 2 (trial integration): + the Counterparty outbox set (alis_cari wave 2);
        // CommandExecution tenant filter unchanged.
        // Re-fingerprinted for tren-1 wave 3 (integration): the Counterparty outbox and the deactivation/merge slices combined; token counts checked by the guard (f8ae21fd… -> 55069c28…).
        // Re-fingerprinted for tren-1 W5 (integration): ALC-SC47 legal-name change requests; values from the guard output (55069c28… -> 6d51033c…).
        // W8 SQL repair: nvarchar revision digits use two-byte length; tenant/group scopes unchanged. K3 review pending.
        // Train-2 source measured; independent K3 acceptance pending.
        // P2-c (YOL-D51, KIM-D62/D65): + the opening batch sets and write guard, tax office / foreign identity checks and
        // the company integration-code index; tenant filters unchanged; value from the guard output (acd0d1e8… -> 5ca33ae1…).
        // P2-c2 (KIM-D62): the scoped tax office edit permit in the write guard; tenant filters unchanged; value from the
        // guard output (5ca33ae1… -> ec8e8846…).
        // P2-c2 (KIM-D73): the foreign tax identity first-entry rule in the write guard; tenant filters unchanged; value
        // from the guard output (ec8e8846… -> cef5a4b6…).
        // KIM-D77: the foreign identity checks admit a country without a number (the pair checks stay for Down) and
        // the first-entry rule lets a number join a stored lone country; tenant filters unchanged; value from the guard
        // output (cef5a4b6… -> 8ad96c97…).
        // KIM-D79: the single tax identity kind check (VKN/TCKN or foreign identity, never both); tenant filters
        // unchanged; value from the guard output (8ad96c97… -> 40f927d7…).
        // P2-c3 (KIM-D80): the foreign tax identity change request set, its checks and the write guard's approved-change
        // permit (the same save approves a matching request); tenant filters unchanged; value from guard_fingerprint.py
        // (40f927d7… -> ee149a27…). Review round 1: the Differs check gives no UNKNOWN, and the request guard keeps a
        // request born pending and decided once; tenant filters unchanged (ee149a27… -> 977a09c7…).
        // KIM-D92: the account's Mikro purchase code column and its filtered unique index; tenant filters unchanged;
        // value from guard_fingerprint.py (977a09c7… -> 73240901…).
        // KIM-D114: the account roles check and the opening line identity check as named constants narrowed to 0..7 and
        // 1..7 (the Service flag 8 removed; the former checks kept for Down); tenant filters unchanged; value from
        // guard_fingerprint.py (73240901… -> 8f6e4e5d…).
        // Birlesim (Finans v7 + Pesin Adim 1 + A2 v4.1 + 2A v3.1): re-measured on the combined tree (8f6e4e5d -> 5cd6a7c0).
        "5cd6a7c0722d96772bc03da6d9238f01614e8d623f0981ae691680057ce9924d";
    private const string ReviewedCounterpartyPurchasingRecordPartyDisplaySourcePath =
        "src/backend/Modules/Counterparty/"
        + "GoymenERP.Modules.Counterparty.Infrastructure/Persistence/"
        + "CounterpartyPurchasingRecordPartyDisplaySourceV1.cs";
    private const string ReviewedCounterpartyInventoryStockOwnerDisplaySourcePath =
        "src/backend/Modules/Counterparty/"
        + "GoymenERP.Modules.Counterparty.Infrastructure/Persistence/"
        + "CounterpartyInventoryStockOwnerDisplaySourceV1.cs";
    private static readonly IReadOnlyDictionary<string, ReviewedRuntimeDatabaseBypassSource>
        ReviewedCounterpartyRuntimeDatabaseBypassSources =
            new Dictionary<string, ReviewedRuntimeDatabaseBypassSource>(StringComparer.Ordinal)
            {
                // PUR-P05: one parameterized, company-filtered record-bound Cari read. Historical same-company
                // Party/account displays survive deactivation without becoming a selection surface. The exact
                // source and database API counts keep this narrower than a general SQL or generic Party read.
                [ReviewedCounterpartyPurchasingRecordPartyDisplaySourcePath] =
                    new(
                        "0c47607b901edaf39127fcf080ab473dd8d17aa8bad1edd56b097326a807b703",
                        new Dictionary<string, int>(StringComparer.Ordinal)
                        {
                            ["System.Data.Common"] = 1,
                            ["GetDbConnection"] = 1,
                            ["CreateCommand"] = 1,
                            ["DbCommand"] = 1
                        }),
                [ReviewedCounterpartyInventoryStockOwnerDisplaySourcePath] =
                    new(
                        "6c077ce8f84b6a5544e9303d92b8662340f04009c77359a58a66ea7eeb392eb4",
                        new Dictionary<string, int>(StringComparer.Ordinal)
                        {
                            ["System.Data.Common"] = 1,
                            ["GetDbConnection"] = 1,
                            ["CreateCommand"] = 1,
                            ["DbCommand"] = 1
                        })
            };

    [Fact]
    public void Counterparty_command_execution_filter_and_no_bypass_surface_are_locked()
    {
        var repositoryRoot = FindRepositoryRoot();
        var dbContextSource = File.ReadAllText(Path.Combine(
            repositoryRoot,
            CounterpartyDbContextPath.Replace('/', Path.DirectorySeparatorChar)));

        var filterErrors = ValidateCounterpartyCommandExecutionTenantFilter(dbContextSource);
        Assert.True(filterErrors.Count == 0, string.Join("\n", filterErrors));

        var counterpartyRoot = Path.Combine(
            repositoryRoot,
            ExcludedCounterpartyPrefix.Replace('/', Path.DirectorySeparatorChar));
        var counterpartySources = Directory.EnumerateFiles(
                counterpartyRoot,
                "*.cs",
                SearchOption.AllDirectories)
            .Select(path => new
            {
                Path = NormalizeRepositoryPath(Path.GetRelativePath(repositoryRoot, path)),
                Source = File.ReadAllText(path),
            })
            .Where(file => !IsBuildOutput(file.Path))
            .ToDictionary(file => file.Path, file => file.Source, StringComparer.Ordinal);

        Assert.Empty(FindOccurrences(counterpartySources));
    }

    [Fact]
    public void Counterparty_reviewed_direct_SQL_source_matches_exact_fingerprint_and_API_inventory()
    {
        var repositoryRoot = FindRepositoryRoot();
        var exactSources = ReviewedCounterpartyRuntimeDatabaseBypassSources.Keys.ToDictionary(
            path => path,
            path => File.ReadAllText(Path.Combine(
                repositoryRoot,
                path.Replace('/', Path.DirectorySeparatorChar))),
            StringComparer.Ordinal);
        var source = exactSources[ReviewedCounterpartyPurchasingRecordPartyDisplaySourcePath];

        Assert.Empty(ValidateNoDirectDatabaseBypassCapabilities(
            exactSources,
            requireReviewedSources: true,
            reviewedSources: ReviewedCounterpartyRuntimeDatabaseBypassSources));

        exactSources[ReviewedCounterpartyPurchasingRecordPartyDisplaySourcePath] =
            source + "\n// fingerprint drift";
        Assert.Contains(
            ValidateNoDirectDatabaseBypassCapabilities(
                exactSources,
                requireReviewedSources: true,
                reviewedSources: ReviewedCounterpartyRuntimeDatabaseBypassSources),
            error => error.Contains("does not match the exact fingerprint", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(
        "x => x.CompanyId == companyContext.CompanyId",
        "x => true")]
    [InlineData(
        "x => x.CompanyId == companyContext.CompanyId",
        "x => x.CompanyId != companyContext.CompanyId")]
    [InlineData(
        ".HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);",
        ";")]
    public void Weakening_counterparty_command_execution_filter_is_rejected(
        string expectedSource,
        string replacement)
    {
        var repositoryRoot = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            repositoryRoot,
            CounterpartyDbContextPath.Replace('/', Path.DirectorySeparatorChar)));
        var commandExecutionFilterIndex = source.IndexOf(
            "modelBuilder.Entity<CommandExecution>()",
            StringComparison.Ordinal);
        Assert.True(commandExecutionFilterIndex >= 0);
        var prefix = source[..commandExecutionFilterIndex];
        var commandExecutionBlock = source[commandExecutionFilterIndex..];
        Assert.Contains(expectedSource, commandExecutionBlock, StringComparison.Ordinal);
        var mutated = prefix + commandExecutionBlock.Replace(
            expectedSource,
            replacement,
            StringComparison.Ordinal);

        var errors = ValidateCounterpartyCommandExecutionTenantFilter(mutated);

        Assert.Contains(errors, error => error.Contains(
            "CommandExecution CompanyId query filter",
            StringComparison.Ordinal));
    }

    [Fact]
    public void Adding_an_effective_filter_after_a_safe_decoy_is_rejected()
    {
        var repositoryRoot = FindRepositoryRoot();
        var source = File.ReadAllText(Path.Combine(
            repositoryRoot,
            CounterpartyDbContextPath.Replace('/', Path.DirectorySeparatorChar)));
        const string safeFilter =
            "modelBuilder.Entity<CommandExecution>()\n"
            + "            .HasQueryFilter(x => x.CompanyId == companyContext.CompanyId);";
        Assert.Contains(safeFilter, source, StringComparison.Ordinal);
        var mutated = source.Replace(
            safeFilter,
            safeFilter
            + "\n        modelBuilder.Entity<CommandExecution>()\n"
            + "            .HasQueryFilter(x => true);",
            StringComparison.Ordinal);

        var errors = ValidateCounterpartyCommandExecutionTenantFilter(mutated);

        Assert.Contains(errors, error => error.Contains(
            "reviewed fingerprint",
            StringComparison.Ordinal));
    }

    private static IReadOnlyList<string> ValidateCounterpartyCommandExecutionTenantFilter(
        string source)
    {
        var errors = new List<string>();
        var searchable = MaskCommentsAndNonInterpolatedLiterals(source);
        var compact = Regex.Replace(searchable, @"\s+", string.Empty);
        const string expectedFilter =
            "modelBuilder.Entity<CommandExecution>()"
            + ".HasQueryFilter(x=>x.CompanyId==companyContext.CompanyId);";
        var occurrenceCount = CountOrdinalOccurrences(compact, expectedFilter);
        if (occurrenceCount != 1)
        {
            errors.Add(
                "CounterpartyDbContext must contain exactly one reviewed "
                + "CommandExecution CompanyId query filter; found "
                + occurrenceCount.ToString(System.Globalization.CultureInfo.InvariantCulture)
                + ".");
        }

        var actualFingerprint = ComputeReviewedSourceFingerprint(source);
        if (!string.Equals(
                actualFingerprint,
                ReviewedCounterpartyDbContextFingerprint,
                StringComparison.Ordinal))
        {
            errors.Add(
                "CounterpartyDbContext does not match the reviewed fingerprint. Expected "
                + ReviewedCounterpartyDbContextFingerprint
                + ", found "
                + actualFingerprint
                + ".");
        }

        return errors;
    }

    private static int CountOrdinalOccurrences(string source, string value)
    {
        var count = 0;
        var index = 0;
        while ((index = source.IndexOf(value, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += value.Length;
        }

        return count;
    }
}
