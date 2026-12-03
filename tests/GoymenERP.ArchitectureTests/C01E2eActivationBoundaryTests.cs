namespace GoymenERP.ArchitectureTests;

public sealed class C01E2eActivationBoundaryTests
{
    private const string ActivationType = "C01E2eShellCapabilityActivation";
    private const string DisposableKey = "GOYMEN_ERP_C01_E2E_DISPOSABLE";

    [Fact]
    public void CanonicalCounterpartyProvider_PublishesNormalCapabilitiesButKeepsLinkStaged()
    {
        var source = ReadRepositoryFile(
            "src/backend/Modules/Counterparty/"
            + "GoymenERP.Modules.Counterparty.Infrastructure/Shell/"
            + "CounterpartyShellCapabilityProvider.cs");

        // The two native WP8 identity-change purpose cards join list/create/detail, and the two P2-c
        // opening batch screens (prepare, approve) follow. The company-link declaration remains staged;
        // publishing a card still grants nothing.
        Assert.Equal(7, Count(source, "ImplementationAvailable: true"));
        Assert.Contains("[ErpPermissions.CounterpartyOpeningBatchesApprove, ErpPermissions.CounterpartyPartiesRead]", source);
        Assert.Contains("[CounterpartyTaxIdentityPermissionsV1.Approve, ErpPermissions.CounterpartyPartiesRead]", source);
        Assert.Contains("[CounterpartyLegalNamePermissionsV1.Approve, ErpPermissions.CounterpartyPartiesRead]", source);
        Assert.Equal(1, Count(source, "ImplementationAvailable: false"));
        Assert.DoesNotContain("C01E2e", source, StringComparison.Ordinal);
    }

    [Fact]
    public void BackendActivationSeam_IsRestrictedToProgramAndExactAdapter()
    {
        var backendRoot = Path.Combine(FindRepositoryRoot(), "src", "backend");
        var references = Directory
            .EnumerateFiles(backendRoot, "*.cs", SearchOption.AllDirectories)
            .Where(path => File.ReadAllText(path).Contains(ActivationType, StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(FindRepositoryRoot(), path)
                .Replace(Path.DirectorySeparatorChar, '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Program.cs",
                "src/backend/GoymenERP.Api/Shell/C01E2eShellCapabilityActivation.cs",
            ],
            references);
    }

    [Fact]
    public void ProductionRuntimeConfiguration_DoesNotCarryDisposableInterlock()
    {
        foreach (var path in new[]
                 {
                     "infra/docker-compose.yml",
                     "src/backend/GoymenERP.Api/Dockerfile",
                     "src/backend/GoymenERP.Api/appsettings.json",
                     "src/backend/GoymenERP.Api/appsettings.Development.json",
                 })
        {
            var source = ReadRepositoryFile(path);
            Assert.DoesNotContain(DisposableKey, source, StringComparison.Ordinal);
            Assert.DoesNotContain("C01E2e__EnableListCapability", source, StringComparison.Ordinal);
        }
    }

    // BROWSER-CI a2 part 2 (decision W1): the gated fixture writers. Their keys, their activation and
    // Identity's fixture port registration are named nowhere else in the backend; only the fixture runner
    // (tests/GoymenERP.BrowserSuiteFixtureTool) sets the keys.
    [Fact]
    public void FixtureWriterKeys_AreNamedOnlyByTheGatedActivation()
    {
        Assert.Equal(
            ["src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs"],
            BackendFilesContaining("BrowserSuiteFixture:"));
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Program.cs",
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
            ],
            BackendFilesContaining("C01E2eFixtureWriterActivation"));
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Identity/GoymenERP.Modules.Identity.Infrastructure/Fixtures/"
                + "ProductMasterAssignmentFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductMasterAssignmentFixtureStore"));
        // u02 (#331): Product's code-group port, the same shape.
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductCodeGroupFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductCodeGroupFixtureStore"));
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductStockDisplayQualifiedFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductStockDisplayQualifiedFixtureStore"));
        Assert.Equal(
            [
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductSalesCandidateFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductSalesCandidateFixtureStore"));
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductPurchaseCandidateFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductPurchaseCandidateFixtureStore"));
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductStockCandidateFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductStockCandidateFixtureStore"));
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductPurchaseSalesStockJourneyFixtureStore.cs",
            ],
            BackendFilesContaining("AddProductPurchaseSalesStockJourneyFixtureStore"));
        // s04: Sales's draft port, the same shape. SalesDbContext has no second save path: the store saves
        // through the context's public SaveChangesAsync under its own write guards.
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Sales/GoymenERP.Modules.Sales.Infrastructure/Fixtures/"
                + "SalesDraftFixtureStore.cs",
            ],
            BackendFilesContaining("AddSalesDraftFixtureStore"));
        // l04: Logistics's line-block port, the same shape (the store saves through LogisticsDbContext's public
        // SaveChangesAsync under its own write guards; no second save path).
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Infrastructure/Fixtures/"
                + "LogisticsLineBlockFixtureStore.cs",
            ],
            BackendFilesContaining("AddLogisticsLineBlockFixtureStore"));
        // pur01: Purchasing's synthetic Draft order port, registered only behind the same complete gate.
        Assert.Equal(
            [
                "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs",
                "src/backend/Modules/Purchasing/GoymenERP.Modules.Purchasing.Infrastructure/Fixtures/"
                + "PurchaseOrderFixtureStore.cs",
            ],
            BackendFilesContaining("AddPurchaseOrderFixtureStore"));
    }

    // u02 (#331): ProductDbContext refuses every public save; AddFixtureCodeGroupAsync is a second write path
    // into it. It has exactly one caller, the code-group fixture store, and that store is registered only
    // by the gated activation (its registration method's call sites are pinned above).
    [Fact]
    public void ProductFixtureCodeGroupSave_HasOneCallerBehindTheGatedActivation()
    {
        Assert.Equal(
            [
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductCodeGroupFixtureStore.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Persistence/"
                + "ProductDbContext.cs",
            ],
            BackendFilesContaining("AddFixtureCodeGroupAsync"));
        var store = ReadRepositoryFile(
            "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
            + "ProductCodeGroupFixtureStore.cs");
        Assert.Equal(1, Count(store, "AddFixtureCodeGroupAsync("));
        var context = ReadRepositoryFile(
            "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Persistence/ProductDbContext.cs");
        Assert.Equal(1, Count(context, "AddFixtureCodeGroupAsync("));
        Assert.Contains("internal Task<int> AddFixtureCodeGroupAsync(", context, StringComparison.Ordinal);
        Assert.Equal(
            ["src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs"],
            BackendFilesContaining("AddProductCodeGroupFixtureStore(")
                .Where(path => !path.EndsWith("ProductCodeGroupFixtureStore.cs", StringComparison.Ordinal))
                .ToArray());
    }

    [Fact]
    public void ProductStockDisplayQualifiedFixtureSave_HasOneCallerBehindTheGatedActivation()
    {
        Assert.Equal(
            [
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductStockDisplayQualifiedFixtureStore.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Persistence/"
                + "ProductDbContext.cs",
            ],
            BackendFilesContaining("AddStockDisplayQualifiedFixtureAsync"));
        Assert.Equal(
            ["src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs"],
            BackendFilesContaining("AddProductStockDisplayQualifiedFixtureStore(")
                .Where(path => !path.EndsWith(
                    "ProductStockDisplayQualifiedFixtureStore.cs", StringComparison.Ordinal))
                .ToArray());
    }

    [Fact]
    public void ProductPurchaseCandidateFixtureSave_HasOneCallerBehindTheGatedActivation()
    {
        Assert.Equal(
            [
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductPurchaseCandidateFixtureStore.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Persistence/"
                + "ProductDbContext.cs",
            ],
            BackendFilesContaining("AddPurchaseCandidateFixtureAsync"));
        Assert.Equal(
            ["src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs"],
            BackendFilesContaining("AddProductPurchaseCandidateFixtureStore(")
                .Where(path => !path.EndsWith("ProductPurchaseCandidateFixtureStore.cs", StringComparison.Ordinal))
                .ToArray());
    }

    [Fact]
    public void ProductStockCandidateFixtureSave_HasOneCallerBehindTheGatedActivation()
    {
        Assert.Equal(
            [
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductStockCandidateFixtureStore.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Persistence/"
                + "ProductDbContext.cs",
            ],
            BackendFilesContaining("AddStockCandidateFixtureAsync"));
        Assert.Equal(
            ["src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs"],
            BackendFilesContaining("AddProductStockCandidateFixtureStore(")
                .Where(path => !path.EndsWith("ProductStockCandidateFixtureStore.cs", StringComparison.Ordinal))
                .ToArray());
    }

    [Fact]
    public void ProductPurchaseSalesStockJourneyFixtureSave_HasOneCallerBehindTheGatedActivation()
    {
        Assert.Equal(
            [
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Fixtures/"
                + "ProductPurchaseSalesStockJourneyFixtureStore.cs",
                "src/backend/Modules/Product/GoymenERP.Modules.Product.Infrastructure/Persistence/"
                + "ProductDbContext.cs",
            ],
            BackendFilesContaining("AddPurchaseSalesStockJourneyFixtureAsync"));
        Assert.Equal(
            ["src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs"],
            BackendFilesContaining("AddProductPurchaseSalesStockJourneyFixtureStore(")
                .Where(path => !path.EndsWith(
                    "ProductPurchaseSalesStockJourneyFixtureStore.cs", StringComparison.Ordinal))
                .ToArray());
    }

    [Fact]
    public void AccountingFixture_PersistsThroughTheProductionCatalogWithoutReplacingItsResolver()
    {
        var source = ReadRepositoryFile(
            "src/backend/GoymenERP.Api/Shell/C01E2eFixtureWriterActivation.cs");

        Assert.Contains("IApprovedAccountingSourceCatalogStoreV1", source, StringComparison.Ordinal);
        Assert.Equal(1, Count(source, "_catalog.PrepareAsync("));
        Assert.Equal(1, Count(source, "_catalog.ActivateAsync("));
        Assert.DoesNotContain("RemoveAll<IApprovedNormalJournalSourceBindingCatalogV1>", source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("AddFinanceRecordedReceiptFixtureReadStore", source,
            StringComparison.Ordinal);
        Assert.DoesNotContain("C01E2eApprovedNormalJournalSourceReadCatalog", source,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ProductionRuntimeConfiguration_DoesNotCarryTheFixtureWriterGate()
    {
        foreach (var path in new[]
                 {
                     "infra/docker-compose.yml",
                     "infra/docker-compose.c01-e2e.yml",
                     "infra/docker-compose.browser-normal.yml",
                     "infra/docker-compose.browser-cari-staged.yml",
                     "src/backend/GoymenERP.Api/Dockerfile",
                     "src/backend/GoymenERP.Api/appsettings.json",
                     "src/backend/GoymenERP.Api/appsettings.Development.json",
                 })
        {
            Assert.DoesNotContain("BrowserSuiteFixture", ReadRepositoryFile(path), StringComparison.Ordinal);
        }
    }

    private static string[] BackendFilesContaining(string value)
    {
        var root = FindRepositoryRoot();
        return Directory
            .EnumerateFiles(Path.Combine(root, "src", "backend"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && !path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                           && File.ReadAllText(path).Contains(value, StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'))
            .OrderBy(path => path, StringComparer.Ordinal)
            .ToArray();
    }

    private static int Count(string source, string value)
    {
        var count = 0;
        var offset = 0;
        while ((offset = source.IndexOf(value, offset, StringComparison.Ordinal)) >= 0)
        {
            count++;
            offset += value.Length;
        }

        return count;
    }

    private static string ReadRepositoryFile(string relativePath) =>
        File.ReadAllText(Path.Combine(
            FindRepositoryRoot(),
            relativePath.Replace('/', Path.DirectorySeparatorChar)));

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory);
             directory is not null;
             directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
            {
                return directory.FullName;
            }
        }

        throw new DirectoryNotFoundException("Göymen ERP repository root was not found.");
    }
}
