using System.Text.RegularExpressions;

namespace GoymenERP.ArchitectureTests;

/// <summary>
/// A SQL Server deadlock victim (1205) reaches an owner in four shapes: SqlClient's own exception, the save's
/// DbUpdateException, and either one inside the InvalidOperationException EF Core's non-retrying execution strategy
/// adds. An owner that recognises only some of them answers the same lost race differently by timing, which is what
/// made the Finance credit-movement race test fail by chance. A backend file that classifies 1205 by exception shape
/// names all four, or it is on <see cref="KnownPartialClassifiers"/>. The list is a ratchet: it holds the sites that
/// were partial when this guard was written and have not been read yet; a new file cannot join it unnoticed, and a
/// file that is completed must leave it. Owners that read the number from the exception chain (SqlNumber,
/// ContainsSqlException, GetBaseException) do not match the shape pattern and are outside this guard.
/// </summary>
public sealed partial class SqlDeadlockClassifierShapeGuardTests
{
    /// <summary>
    /// Not yet reviewed for the two wrapped shapes; each entry is removed when its owner names all four. Empty since the
    /// sixteen sites listed when this guard was written were completed; a new partial classifier fails the guard.
    /// </summary>
    private static readonly string[] KnownPartialClassifiers = [];

    /// <summary>
    /// Owners whose 1205 check walks the whole InnerException chain, so every wrapper depth is recognised; the shape
    /// pattern matches inside the loop although nothing is missing. An entry must still contain that loop.
    /// </summary>
    private static readonly string[] ChainWalkingClassifiers =
    [
        "src/backend/GoymenERP.Api/Errors/ErpUnhandledExceptionHandler.cs",
        "src/backend/GoymenERP.Api/ProductRuntime/ProductPurposeProfileRuntime.cs",
        "src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/FinanceOpeningLedgerDay.cs",
        "src/backend/Modules/AiKnowledge/GoymenERP.Modules.AiKnowledge.Infrastructure/AiFeedbackPersistenceV1.cs",
        "src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/InventoryStore.StockCountSafety.cs",
        "src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/Persistence/SalesStore.Invoices.cs",
        // A13 DeadlockIn: walks the whole chain (and AggregateException); the four shapes are pinned by
        // SalesStoreDeadlockInTests (raw 1205 handed to the remainder boundary, which answers a lost race, never a 500).
        "src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/Persistence/SalesStore.cs",
    ];

    private const string Sql = @"(?:Microsoft\.Data\.SqlClient\.)?SqlException\s*\{\s*Number:\s*[^}]*\b1205\b[^}]*\}";

    [GeneratedRegex(Sql + @"|\.Number\s*(?:==|is)\s*[^;)&|]*\b1205\b", RegexOptions.CultureInvariant)]
    private static partial Regex ClassifiesByShape();
    [GeneratedRegex(@"DbUpdateException\s*\{\s*InnerException:\s*" + Sql, RegexOptions.CultureInvariant)]
    private static partial Regex SaveShape();
    [GeneratedRegex(@"InvalidOperationException\s*\{\s*InnerException:\s*" + Sql, RegexOptions.CultureInvariant)]
    private static partial Regex WrappedQueryShape();
    [GeneratedRegex(@"InvalidOperationException\s*\{\s*InnerException:\s*DbUpdateException\s*\{\s*InnerException:\s*" + Sql,
        RegexOptions.CultureInvariant)]
    private static partial Regex WrappedSaveShape();
    [GeneratedRegex(@"for\s*\(\s*Exception\?\s*(\w+)\s*=\s*\w+\s*;\s*\1\s+is\s+not\s+null\s*;\s*\1\s*=\s*\1\.InnerException\s*\)",
        RegexOptions.CultureInvariant)]
    private static partial Regex InnerExceptionChainWalk();

    [Fact]
    public void A_backend_file_that_classifies_SQL_1205_by_shape_names_all_four_shapes_or_is_a_known_partial_site()
    {
        var root = FindRepositoryRoot();
        var partial = Directory.EnumerateFiles(Path.Combine(root, "src", "backend"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'), Full: path))
            .Where(file => !file.Path.Contains("/bin/", StringComparison.Ordinal) && !file.Path.Contains("/obj/", StringComparison.Ordinal)
                && !file.Path.Contains("/Migrations/", StringComparison.Ordinal))
            .Where(file =>
            {
                var source = File.ReadAllText(file.Full);
                return ClassifiesByShape().IsMatch(source)
                    && !(SaveShape().IsMatch(source) && WrappedQueryShape().IsMatch(source) && WrappedSaveShape().IsMatch(source));
            })
            .Select(file => file.Path).Order(StringComparer.Ordinal).ToArray();
        foreach (var path in ChainWalkingClassifiers)
            Assert.True(InnerExceptionChainWalk().IsMatch(File.ReadAllText(Path.Combine(root, path))),
                path + " is listed as walking the InnerException chain but no longer contains that loop.");
        partial = partial.Except(ChainWalkingClassifiers, StringComparer.Ordinal).ToArray();

        var added = partial.Except(KnownPartialClassifiers, StringComparer.Ordinal).ToArray();
        var completed = KnownPartialClassifiers.Except(partial, StringComparer.Ordinal).ToArray();
        Assert.True(added.Length == 0,
            "These files classify SQL 1205 without all four shapes (raw, DbUpdateException, and both inside "
            + "InvalidOperationException). Name all four or call the module's reviewed classifier: " + string.Join(", ", added));
        Assert.True(completed.Length == 0,
            "These files no longer classify SQL 1205 partially; remove them from KnownPartialClassifiers: " + string.Join(", ", completed));
        Assert.Equal(KnownPartialClassifiers.Order(StringComparer.Ordinal), KnownPartialClassifiers);
        Assert.Equal(ChainWalkingClassifiers.Order(StringComparer.Ordinal), ChainWalkingClassifiers);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root was not found.");
    }
}
