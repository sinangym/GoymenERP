using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Fixtures;
using GoymenERP.Modules.Finance.Infrastructure.Fixtures;
using GoymenERP.Modules.Identity.Infrastructure.Fixtures;
using GoymenERP.Modules.Logistics.Infrastructure.Fixtures;
using GoymenERP.Modules.Product.Infrastructure.Fixtures;
using GoymenERP.Modules.Product.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Fixtures;
using GoymenERP.Modules.Sales.Infrastructure.Fixtures;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.Shell;

/// <summary>
/// BROWSER-CI stage 2 (a2 part 2, coordinator decision W1): the gated fixture writers, for owner write
/// ports that have no endpoint. They are registered only inside the browser-suite fixture runner's
/// in-process host, which alone sets the BrowserSuiteFixture:* keys (as in-memory configuration; the
/// validator never allows them in a compose file): Testing, Host=CONFIRMED, the exact tested commit, the
/// numeric runner id and the goymen-c01-&lt;run&gt;-&lt;attempt&gt; project, the C-01 identity chain's own
/// rules. No key present: nothing is registered. Any key present but the gate not holding: startup fails.
/// </summary>
internal static class C01E2eFixtureWriterActivation
{
    internal const string HostConfigurationKey = "BrowserSuiteFixture:Host";
    internal const string TestedCommitConfigurationKey = "BrowserSuiteFixture:TestedCommit";
    internal const string RunIdConfigurationKey = "BrowserSuiteFixture:RunId";
    internal const string ComposeProjectConfigurationKey = "BrowserSuiteFixture:ComposeProject";
    internal const string ConfirmedValue = "CONFIRMED";

    private static readonly string[] ConfigurationKeys =
    [
        HostConfigurationKey,
        TestedCommitConfigurationKey,
        RunIdConfigurationKey,
        ComposeProjectConfigurationKey,
    ];

    /// <summary>Registers the writers when the gate holds; returns whether it did.</summary>
    internal static bool Configure(
        IServiceCollection services,
        IHostEnvironment environment,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);

        if (!ConfigurationKeys.Any(key => configuration[key] is not null))
        {
            return false;
        }

        RequireGate(environment, configuration);
        services.AddProductMasterAssignmentFixtureStore();
        services.AddScoped<C01E2eProductMasterAssignmentFixtureWriter>();
        // u02 (#331): Product's code-group port (ÜRÜN's), behind the same gate.
        services.AddProductCodeGroupFixtureStore();
        services.AddScoped<C01E2eProductCodeGroupFixtureWriter>();
        // u02 technical-card continuation: Product's fixed synthetic family/template/dictionary fixture,
        // behind the same complete runner-bound gate. The port accepts no caller-selected values.
        services.AddProductTechnicalCardFixtureStore();
        services.AddScoped<C01E2eProductTechnicalCardFixtureWriter>();
        // s04 E1: Product's fixed Active+Sellable candidate whose stock display resolves only from the
        // released technical definition prepared by the preceding registry scope.
        services.AddProductStockDisplayQualifiedFixtureStore(CreateProductFixtureUnitProfiles);
        services.AddScoped<C01E2eProductStockDisplayQualifiedFixtureWriter>();
        // pur01 P-04: Product's separate fixed Active+Purchasable candidate. It shares only the
        // approved Settings adapter and complete runner gate; the s04 record is never upgraded.
        services.AddProductPurchaseCandidateFixtureStore(CreateProductFixtureUnitProfiles);
        services.AddScoped<C01E2eProductPurchaseCandidateFixtureWriter>();
        // r14: Product's fixed Active stock candidate. It is not made Sellable or Purchasable.
        services.AddProductStockCandidateFixtureStore(CreateProductFixtureUnitProfiles);
        services.AddScoped<C01E2eProductStockCandidateFixtureWriter>();
        // l04: Product's separate fixed Active+Purchasable+Sellable card, shared by the purchase,
        // stock and sales readers only inside this complete runner-bound fixture gate.
        services.AddProductPurchaseSalesStockJourneyFixtureStore(CreateProductFixtureUnitProfiles);
        services.AddScoped<C01E2eProductPurchaseSalesStockJourneyFixtureWriter>();
        // s04 (SALES-A1 browser acceptance): Sales's draft port (SİPARİŞ's), behind the same gate.
        services.AddSalesDraftFixtureStore();
        services.AddScoped<C01E2eSalesDraftFixtureWriter>();
        // l04 (LOG-4b browser acceptance): Logistics's line-block port (SİPARİŞ's), behind the same gate.
        services.AddLogisticsLineBlockFixtureStore();
        services.AddScoped<C01E2eLogisticsLineBlockFixtureWriter>();
        // fin01 FIN-T05/T06: one fixed synthetic Open Accounting period. No API grant or caller-selected row.
        services.AddAccountingOpenPeriodFixtureStore();
        services.AddScoped<C01E2eAccountingOpenPeriodFixtureWriter>();
        // acc01 ACC01-09: Accounting's fixed SENTETIK posted journal in the fin01 Open period above, through the owner's
        // posting path. The seed's host scope has no request user, so its amount check reads Settings as the fixture identity.
        services.AddAccountingPostedJournalFixtureStore(CreateAccountingFixtureSettings);
        // ACC01-10: one recorded Finance source plus one exact approved Accounting mirror/rule. Both
        // exist only behind this complete gate. The writer prepares and activates the binding through
        // Accounting's durable catalog; neither this host nor the read host replaces its resolver.
        services.AddFinanceRecordedReceiptFixtureStore();
        services.AddScoped<C01E2eFinanceNormalJournalSourceFixtureWriter>();
        // pur01: one synthetic Draft Purchasing order. Approval and replay remain real API commands.
        services.AddPurchaseOrderFixtureStore();
        services.AddScoped<C01E2ePurchaseOrderFixtureWriter>();
        // mfg01: an explicitly disposable 5% tolerance exists only inside the complete runner gate.
        // Production keeps ApprovedSettingsPrerequisiteProvider and its intentionally empty catalog.
        services.RemoveAll<ISettingsManufacturingToleranceProviderV1>();
        services.AddScoped<ISettingsManufacturingToleranceProviderV1,
            C01E2eManufacturingToleranceFixtureProvider>();
        return true;
    }

    private static ISettingsPrerequisiteProvider CreateAccountingFixtureSettings(IServiceProvider provider)
    {
        var identity = new S04ProductFixtureIdentity(AccountingPostedJournalFixture.FixtureActorId);
        return new ApprovedSettingsPrerequisiteProvider(identity, identity);
    }

    private static ProductUnitProfileAdapter CreateProductFixtureUnitProfiles(IServiceProvider provider)
    {
        var issuer = provider.GetRequiredService<ProductRuntimeOptions>().Issuer
            ?? throw new InvalidOperationException("The s04 Product fixture requires the bound disposable Product issuer.");
        var identity = new S04ProductFixtureIdentity(issuer.LocalUserId);
        return new ProductUnitProfileAdapter(new ApprovedSettingsPrerequisiteProvider(identity, identity), identity);
    }

    /// <summary>The gate itself; throws unless every condition holds.</summary>
    internal static void RequireGate(IHostEnvironment environment, IConfiguration configuration)
    {
        if (!environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException(
                "Browser suite fixture writers exist only in the Testing environment.");
        }

        if (!string.Equals(configuration[HostConfigurationKey], ConfirmedValue, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Browser suite fixture writers require BrowserSuiteFixture:Host=CONFIRMED.");
        }

        var testedCommit = configuration[TestedCommitConfigurationKey] ?? string.Empty;
        if (testedCommit.Length != 40
            || testedCommit.Any(character => character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
        {
            throw new InvalidOperationException(
                "Browser suite fixture writers require the exact lowercase tested commit.");
        }

        var runId = configuration[RunIdConfigurationKey] ?? string.Empty;
        if (runId.Length == 0 || runId.Any(character => character is < '0' or > '9'))
        {
            throw new InvalidOperationException(
                "Browser suite fixture writers require a numeric runner id.");
        }

        var composeProject = configuration[ComposeProjectConfigurationKey] ?? string.Empty;
        var expectedPrefix = $"goymen-c01-{runId}-";
        var attempt = composeProject.StartsWith(expectedPrefix, StringComparison.Ordinal)
            ? composeProject[expectedPrefix.Length..]
            : string.Empty;
        if (attempt.Length == 0 || attempt.Any(character => character is < '0' or > '9'))
        {
            throw new InvalidOperationException(
                "Browser suite fixture writers require the runner-bound compose project.");
        }
    }

    /// <summary>
    /// Disposable fixture-only Settings identity. It reuses the bound Product issuer and can access only
    /// Settings' approved GDC catalog; it creates no Identity assignment, permission or production grant.
    /// </summary>
    private sealed class S04ProductFixtureIdentity(Guid userId) : ICompanyContext, ICurrentUser
    {
        private static readonly IReadOnlySet<Guid> Companies =
            new HashSet<Guid> { ApprovedUnitProfileCatalog.GdcCompanyId };

        public bool IsResolved => true;
        public Guid CompanyId { get; private set; } = ApprovedUnitProfileCatalog.GdcCompanyId;
        public bool IsAuthenticated => true;
        public string UserId => userId.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds => Companies;
        public bool CanAccessCompany(Guid companyId) => Companies.Contains(companyId);

        public void Set(Guid companyId)
        {
            if (!CanAccessCompany(companyId))
            {
                throw new InvalidOperationException("The s04 Product fixture identity is bound only to GDC.");
            }
            CompanyId = companyId;
        }
    }
}

public static class C01E2eApprovedNormalJournalSourceBindingCatalog
{
    internal static readonly Guid PackageId = Guid.Parse("b2100000-0000-4000-8000-00000000ac10");
    internal static readonly Guid ApprovedBy = Guid.Parse("b2100000-0000-4000-8000-00000000ac02");
    private static readonly Guid DebitAccountId = Guid.Parse("b7000000-0000-4000-8000-000000000711");
    private static readonly Guid CreditAccountId = Guid.Parse("b7000000-0000-4000-8000-000000000712");
    internal static readonly DateTimeOffset ApprovedAt =
        new(2026, 9, 24, 12, 0, 0, TimeSpan.Zero);
    internal const string AccountPlanSourceVersion = "SENTETIK-ACC01-MIRROR-V1";

    internal static ApprovedAccountingSourcePackagePreviewV1 CreatePreview(
        FinanceRecordedReceiptFixtureOutput source,
        IApprovedAccountingSourcePackageParserV1 parser)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(parser);
        var accounts = Encoding.UTF8.GetBytes(string.Join("\n",
        [
            ApprovedAccountingSourcePackageTemplateV1.AccountsHeader,
            $"{DebitAccountId:D},SENTETIK-100,Sentetik borc hesabi",
            $"{CreditAccountId:D},SENTETIK-120,Sentetik alacak hesabi",
            string.Empty,
        ]));
        var mappings = Encoding.UTF8.GetBytes(string.Join("\n",
        [
            ApprovedAccountingSourcePackageTemplateV1.MappingsHeader,
            $"{source.SourceId:D},{NormalJournalSourceKindsV1.RecordedManualReceipt},{source.SourceVersion}," +
            $"{source.OwnerProfileId},{source.OwnerProfileVersion},{source.CurrencyId:D},finance.approved-normal-journal," +
            $"SENTETIK-ACC01-RULE-V1,approved-debit,Debit,{DebitAccountId:D}",
            $"{source.SourceId:D},{NormalJournalSourceKindsV1.RecordedManualReceipt},{source.SourceVersion}," +
            $"{source.OwnerProfileId},{source.OwnerProfileVersion},{source.CurrencyId:D},finance.approved-normal-journal," +
            $"SENTETIK-ACC01-RULE-V1,approved-credit,Credit,{CreditAccountId:D}",
            string.Empty,
        ]));
        var preview = parser.Preview(
            new TrustedAccountingSourceApprovalContextV1(source.CompanyId, ApprovedBy, ApprovedAt),
            new ApprovedAccountingSourcePackagePreviewRequestV1(AccountPlanSourceVersion, accounts, mappings));
        if (!preview.IsValid)
        {
            throw new InvalidOperationException("The ACC01 durable source package is invalid.");
        }
        return preview;
    }

    internal static void RequireExact(
        ApprovedAccountingSourceCatalogRecordV1 record,
        FinanceRecordedReceiptFixtureOutput source,
        ApprovedAccountingSourcePackagePreviewV1 preview)
    {
        var binding = record.Package.Bindings.Count == 1 ? record.Package.Bindings[0] : null;
        if (record.PackageId != PackageId || record.CompanyId != source.CompanyId
            || !string.Equals(record.TemplateVersion, preview.TemplateVersion, StringComparison.Ordinal)
            || !string.Equals(record.AccountPlanSourceVersion, AccountPlanSourceVersion, StringComparison.Ordinal)
            || !string.Equals(record.AccountsSourceSha256, preview.AccountsSourceSha256,
                StringComparison.OrdinalIgnoreCase)
            || !string.Equals(record.PostingMappingsSourceSha256, preview.PostingMappingsSourceSha256,
                StringComparison.OrdinalIgnoreCase)
            || binding is null || binding.CompanyId != source.CompanyId || binding.SourceId != source.SourceId
            || binding.CurrencyId != source.CurrencyId
            || !string.Equals(binding.SourceKind, NormalJournalSourceKindsV1.RecordedManualReceipt,
                StringComparison.Ordinal)
            || !string.Equals(binding.SourceVersion, source.SourceVersion, StringComparison.Ordinal)
            || !string.Equals(binding.OwnerProfileId, source.OwnerProfileId, StringComparison.Ordinal)
            || !string.Equals(binding.OwnerProfileVersion, source.OwnerProfileVersion, StringComparison.Ordinal))
        {
            throw new InvalidOperationException("The ACC01 durable catalog is bound to another source or package.");
        }
    }
}

public sealed class C01E2eFinanceNormalJournalSourceFixtureWriter
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly IFinanceRecordedReceiptFixtureStore _finance;
    private readonly IApprovedAccountingSourcePackageParserV1 _parser;
    private readonly IApprovedAccountingSourceCatalogStoreV1 _catalog;
    private readonly IHostEnvironment _environment;
    private readonly IConfiguration _configuration;

    public C01E2eFinanceNormalJournalSourceFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IFinanceRecordedReceiptFixtureStore finance,
        IApprovedAccountingSourcePackageParserV1 parser,
        IApprovedAccountingSourceCatalogStoreV1 catalog)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _environment = environment;
        _configuration = configuration;
        _finance = finance;
        _parser = parser;
        _catalog = catalog;
    }

    public async Task EnsureAsync(CancellationToken cancellationToken)
    {
        var source = await _finance.EnsureAsync(cancellationToken);
        var preview = C01E2eApprovedNormalJournalSourceBindingCatalog.CreatePreview(source, _parser);
        var record = await _catalog.ReadAsync(
            C01E2eApprovedNormalJournalSourceBindingCatalog.PackageId, cancellationToken);
        if (record is null)
        {
            (record, _) = await _catalog.PrepareAsync(
                C01E2eApprovedNormalJournalSourceBindingCatalog.PackageId,
                preview,
                C01E2eApprovedNormalJournalSourceBindingCatalog.ApprovedBy,
                C01E2eApprovedNormalJournalSourceBindingCatalog.ApprovedAt,
                FenceAsync,
                Metadata(ApprovedAccountingSourceCatalogPermissionNamesV1.Prepare,
                    ApprovedAccountingSourceCatalogCommandNamesV1.Prepare, "acc01-source-catalog-prepare"),
                cancellationToken);
        }

        C01E2eApprovedNormalJournalSourceBindingCatalog.RequireExact(record, source, preview);
        if (record.Status == ApprovedAccountingSourceCatalogStatusV1.Prepared)
        {
            record = await _catalog.ActivateAsync(
                record.PackageId,
                record.Version,
                0,
                C01E2eApprovedNormalJournalSourceBindingCatalog.ApprovedBy,
                C01E2eApprovedNormalJournalSourceBindingCatalog.ApprovedAt,
                FenceAsync,
                Metadata(ApprovedAccountingSourceCatalogPermissionNamesV1.Activate,
                    ApprovedAccountingSourceCatalogCommandNamesV1.Activate, "acc01-source-catalog-activate"),
                cancellationToken);
        }

        C01E2eApprovedNormalJournalSourceBindingCatalog.RequireExact(record, source, preview);
        if (record.Status != ApprovedAccountingSourceCatalogStatusV1.Active || record.CatalogVersion != 1)
        {
            throw new InvalidOperationException("The ACC01 durable source package is not the first active catalog.");
        }
    }

    private Task FenceAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        C01E2eFixtureWriterActivation.RequireGate(_environment, _configuration);
        return Task.CompletedTask;
    }

    private static AccountingCommandMetadata Metadata(string permission, string command, string key)
    {
        var actor = C01E2eApprovedNormalJournalSourceBindingCatalog.ApprovedBy.ToString("D");
        var correlation = $"c01-{key}";
        return new AccountingCommandMetadata(
            actor,
            permission,
            Array.Empty<string>(),
            correlation,
            null,
            key,
            "browser-suite-fixture",
            Completion: result => new AccountingCommandRecord(
                command,
                Sha(key),
                actor,
                Sha($"{command}|{C01E2eApprovedNormalJournalSourceBindingCatalog.PackageId:D}"),
                JsonSerializer.Serialize(result, Json),
                correlation));
    }

    private static string Sha(string value) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value)));
}

/// <summary>
/// Opens fixed read-only reference data in the disposable browser API only. This is deliberately
/// separate from the in-process fixture-writer gate: no writer key or writer service reaches the web API.
/// </summary>
internal static class BrowserSuiteApiReadFixtureActivation
{
    internal const string ProfileConfigurationKey = "BrowserSuiteApi:Profile";
    internal const string DisposableConfigurationKey = "BrowserSuiteApi:Disposable";
    internal const string TestedCommitConfigurationKey = "BrowserSuiteApi:TestedCommit";
    internal const string RunIdConfigurationKey = "BrowserSuiteApi:RunId";
    internal const string ComposeProjectConfigurationKey = "BrowserSuiteApi:ComposeProject";
    internal const string ManufacturingProfile = "mfg";
    internal const string AccountingProfile = "acc01";

    private static readonly string[] ConfigurationKeys =
    [
        ProfileConfigurationKey,
        DisposableConfigurationKey,
        TestedCommitConfigurationKey,
        RunIdConfigurationKey,
        ComposeProjectConfigurationKey,
    ];

    internal static bool Configure(
        IServiceCollection services,
        IHostEnvironment environment,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(configuration);

        if (!ConfigurationKeys.Any(key => configuration[key] is not null))
        {
            return false;
        }

        RequireGate(environment, configuration);
        var profile = configuration[ProfileConfigurationKey];
        if (string.Equals(profile, ManufacturingProfile, StringComparison.Ordinal))
        {
            services.RemoveAll<ISettingsManufacturingToleranceProviderV1>();
            services.AddScoped<ISettingsManufacturingToleranceProviderV1,
                C01E2eManufacturingToleranceFixtureProvider>();
        }
        else if (string.Equals(profile, AccountingProfile, StringComparison.Ordinal))
        {
            // The disposable API consumes Finance and Accounting through their normal production
            // readers. The fixture writer has already persisted and activated the exact package.
        }

        return true;
    }

    private static void RequireGate(IHostEnvironment environment, IConfiguration configuration)
    {
        var profile = configuration[ProfileConfigurationKey];
        if (!environment.IsEnvironment("Testing")
            || profile is not (ManufacturingProfile or AccountingProfile)
            || !string.Equals(configuration[DisposableConfigurationKey], "CONFIRMED", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                "Browser-suite API read fixtures require a confirmed supported Testing profile.");
        }

        var testedCommit = configuration[TestedCommitConfigurationKey] ?? string.Empty;
        if (testedCommit.Length != 40
            || testedCommit.Any(character => character is not (>= '0' and <= '9') and not (>= 'a' and <= 'f')))
        {
            throw new InvalidOperationException(
                "Browser-suite API read fixtures require the exact lowercase tested commit.");
        }

        var runId = configuration[RunIdConfigurationKey] ?? string.Empty;
        if (runId.Length == 0 || runId.Any(character => character is < '0' or > '9'))
        {
            throw new InvalidOperationException(
                "Browser-suite API read fixtures require a numeric runner id.");
        }

        var composeProject = configuration[ComposeProjectConfigurationKey] ?? string.Empty;
        var expectedPrefix = $"goymen-c01-{runId}-";
        var attempt = composeProject.StartsWith(expectedPrefix, StringComparison.Ordinal)
            ? composeProject[expectedPrefix.Length..]
            : string.Empty;
        if (attempt.Length == 0 || attempt.Any(character => character is < '0' or > '9'))
        {
            throw new InvalidOperationException(
                "Browser-suite API read fixtures require the runner-bound compose project.");
        }
    }
}

/// <summary>
/// Browser-suite-only Manufacturing tolerance reference. It is a fixed fixture snapshot, not a fallback,
/// production catalog, permission or close authority.
/// </summary>
internal sealed class C01E2eManufacturingToleranceFixtureProvider(
    ICompanyContext companyContext,
    ICurrentUser currentUser) : ISettingsManufacturingToleranceProviderV1
{
    private static readonly Guid ProfileId = Guid.Parse("7f100000-0000-4000-8000-000000000005");

    public Task<ManufacturingToleranceProfileV1> GetManufacturingToleranceAsync(
        string process,
        DateOnly effectiveOn,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!currentUser.IsAuthenticated
            || string.IsNullOrWhiteSpace(currentUser.UserId)
            || !companyContext.IsResolved
            || companyContext.CompanyId != ApprovedUnitProfileCatalog.GdcCompanyId
            || !currentUser.CanAccessCompany(companyContext.CompanyId))
        {
            throw new SettingsPrerequisiteException("settings_access_denied");
        }

        if (!SettingsManufacturingProcessesV1.IsCanonical(process))
        {
            throw new SettingsPrerequisiteException(
                SettingsPrerequisiteCodesV1.ManufacturingToleranceProfileNotFound);
        }

        return Task.FromResult(new ManufacturingToleranceProfileV1(
            companyContext.CompanyId,
            process,
            new ProfileVersionV1(ProfileId, 1),
            5m,
            true,
            new DateOnly(2026, 1, 1),
            new DateOnly(2026, 12, 31)));
    }
}

/// <summary>
/// Writes an explicit synthetic ProductMasterAssignment through Identity's fixture port. Constructing it
/// outside the gate fails even if someone registers it by hand. The decision reference must name the
/// suite (SENTETIK browser-suite:&lt;suite&gt; …), so every such row is traceable to its fixture.
/// </summary>
public sealed class C01E2eProductMasterAssignmentFixtureWriter
{
    public const string DecisionReferencePrefix = "SENTETIK browser-suite:";

    private readonly IProductMasterAssignmentFixtureStore _store;

    public C01E2eProductMasterAssignmentFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductMasterAssignmentFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task EnsureAsync(ProductMasterAssignmentFixtureRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.DecisionReference.StartsWith(DecisionReferencePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"A fixture decision reference must start '{DecisionReferencePrefix}'.");
        }

        if (!Enum.IsDefined(row.Operation))
        {
            throw new InvalidOperationException("Unknown Product master operation.");
        }

        return _store.EnsureAsync(row, cancellationToken);
    }
}

/// <summary>
/// Writes an explicit synthetic Product code group through Product's fixture port (coordinator decision
/// W1/C, u02). The sibling of <see cref="C01E2eProductMasterAssignmentFixtureWriter"/>: constructing it
/// outside the gate fails even if someone registers it by hand, and the group's name must name its suite
/// (SENTETIK browser-suite:&lt;suite&gt; …), so every such row is traceable to its fixture. Registered only by
/// <see cref="C01E2eFixtureWriterActivation"/>; written by ÜRÜN (#331), kept in this file by CARİ so the
/// activation stays named in this file and Program.cs only.
/// </summary>
public sealed class C01E2eProductCodeGroupFixtureWriter
{
    public const string NamePrefix = "SENTETIK browser-suite:";

    private readonly IProductCodeGroupFixtureStore _store;

    public C01E2eProductCodeGroupFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductCodeGroupFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task EnsureAsync(ProductCodeGroupFixtureRow row, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.Name.StartsWith(NamePrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A fixture code group name must start '{NamePrefix}'.");
        }

        return _store.EnsureAsync(row, cancellationToken);
    }
}

/// <summary>
/// Exposes Product's fixed u02 technical-card fixture only inside the browser runner's complete gate.
/// The Product-owned port has no input, so the host cannot turn this into a general data writer.
/// </summary>
public sealed class C01E2eProductTechnicalCardFixtureWriter
{
    private readonly IProductTechnicalCardFixtureStore _store;

    public C01E2eProductTechnicalCardFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductTechnicalCardFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task EnsureAsync(CancellationToken cancellationToken) =>
        _store.EnsureAsync(cancellationToken);
}

/// <summary>
/// Exposes Product's fixed s04 sales candidate only inside the complete browser-runner gate. The
/// Product-owned port accepts no caller-selected identity or business value and returns the exact
/// persisted Product/Settings tuple for the suite binding.
/// </summary>
public sealed class C01E2eProductStockDisplayQualifiedFixtureWriter
{
    private readonly IProductStockDisplayQualifiedFixtureStore _store;

    public C01E2eProductStockDisplayQualifiedFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductStockDisplayQualifiedFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<ProductStockDisplayQualifiedFixtureOutput> EnsureAsync(CancellationToken cancellationToken) =>
        _store.EnsureAsync(cancellationToken);
}

/// <summary>
/// Exposes Product's fixed pur01 purchase candidate only inside the complete browser-runner gate.
/// The Product-owned port accepts no caller-selected identity or business value.
/// </summary>
public sealed class C01E2eProductPurchaseCandidateFixtureWriter
{
    private readonly IProductPurchaseCandidateFixtureStore _store;

    public C01E2eProductPurchaseCandidateFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductPurchaseCandidateFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<ProductPurchaseCandidateFixtureOutput> EnsureAsync(CancellationToken cancellationToken) =>
        _store.EnsureAsync(cancellationToken);
}

/// <summary>
/// Exposes Product's fixed r14 stock candidate only inside the complete browser-runner gate. The
/// Product-owned port accepts no caller-selected identity, product, role or business value.
/// </summary>
public sealed class C01E2eProductStockCandidateFixtureWriter
{
    private readonly IProductStockCandidateFixtureStore _store;

    public C01E2eProductStockCandidateFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductStockCandidateFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<ProductStockCandidateFixtureOutput> EnsureAsync(CancellationToken cancellationToken) =>
        _store.EnsureAsync(cancellationToken);
}

/// <summary>
/// Exposes Product's fixed l04 purchase-to-delivery card only inside the complete browser-runner gate.
/// The Product-owned port accepts no caller-selected identity, product, role or business value.
/// </summary>
public sealed class C01E2eProductPurchaseSalesStockJourneyFixtureWriter
{
    private readonly IProductPurchaseSalesStockJourneyFixtureStore _store;

    public C01E2eProductPurchaseSalesStockJourneyFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IProductPurchaseSalesStockJourneyFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<ProductPurchaseSalesStockJourneyFixtureOutput> EnsureAsync(
        CancellationToken cancellationToken) => _store.EnsureAsync(cancellationToken);
}

/// <summary>
/// Writes ONE explicit synthetic Preparing sales order draft through Sales's fixture port (coordinator
/// decision W1/C, s04). The sibling of <see cref="C01E2eProductCodeGroupFixtureWriter"/>: constructing it
/// outside the gate fails even if someone registers it by hand, and the request's label must name its suite
/// (SENTETIK browser-suite:&lt;suite&gt; …), which the port requires on the document number and every product
/// name. Registered only by <see cref="C01E2eFixtureWriterActivation"/>; written by SİPARİŞ (s04), kept in this
/// file by CARİ so the activation stays named in this file and Program.cs only.
/// </summary>
public sealed class C01E2eSalesDraftFixtureWriter
{
    public const string LabelPrefix = "SENTETIK browser-suite:";

    private readonly ISalesDraftFixtureStore _store;

    public C01E2eSalesDraftFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        ISalesDraftFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<SalesDraftFixtureOutcome> EnsureAsync(SalesDraftFixtureRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Label.StartsWith(LabelPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A fixture draft label must start '{LabelPrefix}'.");
        }

        return _store.EnsureAsync(request, cancellationToken);
    }
}

/// <summary>
/// Blocks ONE line of an ISSUED synthetic loading instruction through Logistics's fixture port (decision W1/C, l04):
/// the only suite state no LOG-4a route produces. The sibling of <see cref="C01E2eSalesDraftFixtureWriter"/>: constructing
/// it outside the gate fails, and the request's label must name its suite. Registered only by
/// <see cref="C01E2eFixtureWriterActivation"/>; written by SİPARİŞ (l04), kept in this file by CARİ.
/// </summary>
public sealed class C01E2eLogisticsLineBlockFixtureWriter
{
    public const string LabelPrefix = "SENTETIK browser-suite:";

    private readonly ILogisticsLineBlockFixtureStore _store;

    public C01E2eLogisticsLineBlockFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        ILogisticsLineBlockFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<LogisticsLineBlockFixtureOutcome> BlockAsync(LogisticsLineBlockFixtureRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Label.StartsWith(LabelPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A fixture block label must start '{LabelPrefix}'.");
        }

        return _store.BlockAsync(request, cancellationToken);
    }
}

/// <summary>
/// Exposes Accounting's fixed fin01 Open-period fixture only inside the browser runner's complete gate.
/// The owner port accepts no caller-selected identity, date, status or actor.
/// </summary>
public sealed class C01E2eAccountingOpenPeriodFixtureWriter
{
    private readonly IAccountingOpenPeriodFixtureStore _store;

    public C01E2eAccountingOpenPeriodFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IAccountingOpenPeriodFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task EnsureAsync(CancellationToken cancellationToken) =>
        _store.EnsureAsync(cancellationToken);
}

/// <summary>
/// Writes one explicit synthetic Draft purchase order through Purchasing's typed fixture port. The
/// fixture is only the pur01 precondition; approval, the lost response and same-key replay use the real
/// API. Construction and registration are both restricted to the complete browser-runner gate.
/// </summary>
public sealed class C01E2ePurchaseOrderFixtureWriter
{
    public const string LabelPrefix = "SENTETIK browser-suite:";

    private readonly IPurchaseOrderFixtureStore _store;

    public C01E2ePurchaseOrderFixtureWriter(
        IHostEnvironment environment,
        IConfiguration configuration,
        IPurchaseOrderFixtureStore store)
    {
        C01E2eFixtureWriterActivation.RequireGate(environment, configuration);
        _store = store;
    }

    public Task<PurchaseOrderFixtureOutcome> EnsureAsync(
        PurchaseOrderFixtureRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (!request.Label.StartsWith(LabelPrefix, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"A fixture purchase order label must start '{LabelPrefix}'.");
        }

        return _store.EnsureAsync(request, cancellationToken);
    }
}
