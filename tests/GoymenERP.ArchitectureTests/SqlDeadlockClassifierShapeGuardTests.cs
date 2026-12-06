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
    /// <summary>Not yet reviewed for the two wrapped shapes; each entry is removed when its owner names all four.</summary>
    private static readonly string[] KnownPartialClassifiers =
    [
        "src/backend/GoymenERP.Api/PurchasingRuntime/PurchaseUnorderedPhysicalReceiptHostV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingFiscalClassificationSharesStoreV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingInventoryCostStoreV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingPostingAccountMappingStoreV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingSourceDocumentAdmissionStoreV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingSourceInvoiceCancellationStoreV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingSourceVoucherStoreV1.Reversal.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/ApprovedAccountingSourceCatalogStoreV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/InvoiceLineCogsCorrectionStoreV1.ApprovalSafety.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/ManufacturingCostDifferenceStoreV1.cs",
        "src/backend/Modules/AiKnowledge/GoymenERP.Modules.AiKnowledge.Infrastructure/AiFeedbackPersistenceV1.cs",
        "src/backend/Modules/Manufacturing/GoymenERP.Modules.Manufacturing.Infrastructure/Persistence/ManufacturingStore.ManualQueues.cs",
        "src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchaseSupplierConfirmationServiceV1.cs",
        "src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchaseUnorderedCommercialReviewServiceV1.cs",
        "src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Persistence/PurchaseUnorderedServiceControlServiceV1.cs",
        "src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/Persistence/SalesStore.SubcontractTransaction.cs",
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

        var added = partial.Except(KnownPartialClassifiers, StringComparer.Ordinal).ToArray();
        var completed = KnownPartialClassifiers.Except(partial, StringComparer.Ordinal).ToArray();
        Assert.True(added.Length == 0,
            "These files classify SQL 1205 without all four shapes (raw, DbUpdateException, and both inside "
            + "InvalidOperationException). Name all four or call the module's reviewed classifier: " + string.Join(", ", added));
        Assert.True(completed.Length == 0,
            "These files no longer classify SQL 1205 partially; remove them from KnownPartialClassifiers: " + string.Join(", ", completed));
        Assert.Equal(KnownPartialClassifiers.Order(StringComparer.Ordinal), KnownPartialClassifiers);
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root was not found.");
    }
}
