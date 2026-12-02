using GoymenERP.Api.ProductRuntime;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.AiKnowledge.Infrastructure;
using GoymenERP.Modules.Audit.Infrastructure;
using GoymenERP.Modules.Counterparty.Infrastructure;
using GoymenERP.Modules.Documents.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Idempotency.Infrastructure;
using GoymenERP.Modules.Identity.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Logistics.Infrastructure;
using GoymenERP.Modules.Manufacturing.Infrastructure;
using GoymenERP.Modules.Organization.Infrastructure;
using GoymenERP.Modules.Product.Infrastructure.PriceLists;
using GoymenERP.Modules.Purchasing.Infrastructure;
using GoymenERP.Modules.Reporting.Infrastructure;
using GoymenERP.Modules.Sales.Infrastructure;
using GoymenERP.Modules.SecurityEvents.Infrastructure;
using GoymenERP.Modules.Settings.Infrastructure;
using GoymenERP.Modules.Work.Infrastructure;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace GoymenERP.Api.Startup;

/// <summary>
/// <c>database migrate --backup-confirmed</c> (W1-ORG/BOOTSTRAP, CANLI_ORTAM_KURULUM_REHBERI E2): the one explicit operator
/// command that applies the owned EF Core migrations of every module to the configured database, in the reviewed order,
/// from the deployed API binary. The web host is never started. Production still never migrates at start-up; running this
/// command is the human deployment gate, after a fresh full backup.
/// <para>Each module applies its own migrations through its own public migration entry point (the modules keep their
/// persistence types). Schema only: no development seed, company, role, grant, user or policy row is written; Organization
/// and Identity use their migration-only entry points, never their development seeders. The Product steps follow the
/// Product runtime gate exactly like the development initialisation. RCSI must already be on: the Identity authority
/// readiness check refuses before any migration. Afterwards the readiness schema check must report every checked context
/// equal to its source migrations. The SQL scripts of the production schema package are review copies, not for apply.</para>
/// Exit codes: 0 completed, 1 refused or failed, 2 usage.
/// </summary>
internal static class DatabaseCommandLine
{
    internal const string CommandGroup = "database";
    internal const string MigrateCommand = "migrate";
    internal const string BackupConfirmedFlag = "--backup-confirmed";

    internal const int ExitCompleted = 0;
    internal const int ExitRefused = 1;
    internal const int ExitUsage = 2;

    /// <summary>The reviewed apply order; the same order as tools/generate_production_migration_package.py.</summary>
    internal static IReadOnlyList<(string Module, bool ProductRuntime, Func<IServiceProvider, CancellationToken, Task> Apply)> Steps { get; } =
    [
        ("Organization", false, (services, token) => services.MigrateOrganizationSchemaAsync(token)),
        ("Settings", false, (services, token) => services.InitializeSettingsModuleAsync(token)),
        ("Identity", false, (services, token) => services.MigrateIdentitySchemaAsync(token)),
        ("Audit", false, (services, token) => services.InitializeAuditModuleAsync(token)),
        // Labelled with a space: the bare module name is the table name only its model builder maps.
        ("Security events", false, (services, token) => services.InitializeSecurityEventsModuleAsync(token)),
        ("Idempotency", false, (services, token) => services.InitializeIdempotencyModuleAsync(token)),
        ("Counterparty", false, (services, token) => services.InitializeCounterpartyModuleAsync(token)),
        ("Inventory", false, (services, token) => services.InitializeInventoryModuleAsync(token)),
        // Product and its group-shared command terminals; the method itself returns while the runtime is off.
        ("Product", true, (services, token) => services.InitializeProductRuntimeAsync(token)),
        ("ProductPriceList", true, (services, token) => services.InitializeProductPriceListsAsync(token)),
        ("Finance", false, (services, token) => services.InitializeFinancePersistenceAsync(token)),
        ("Sales", false, (services, token) => services.InitializeSalesModuleAsync(token)),
        ("Manufacturing", false, (services, token) => services.InitializeManufacturingModuleAsync(token)),
        ("Logistics", false, (services, token) => services.InitializeLogisticsModuleAsync(token)),
        ("Purchasing", false, (services, token) => services.InitializePurchasingModuleAsync(token)),
        ("Accounting", false, (services, token) => services.InitializeAccountingModuleAsync(token)),
        ("Work", false, (services, token) => services.InitializeWorkModuleAsync(token)),
        ("Reporting", false, (services, token) => services.InitializeReportingModuleAsync(token)),
        ("AiKnowledge", false, (services, token) => services.InitializeAiKnowledgeModuleAsync(token)),
        ("Documents", false, (services, token) => services.InitializeDocumentsModuleAsync(token)),
    ];

    internal static bool IsDatabaseCommand(IReadOnlyList<string> args) =>
        args.Count > 0 && string.Equals(args[0], CommandGroup, StringComparison.Ordinal);

    internal static async Task<int> RunAsync(IServiceProvider services, IReadOnlyList<string> args, TextWriter output,
        TextWriter error, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(error);
        if (args.Count != 3 || !string.Equals(args[0], CommandGroup, StringComparison.Ordinal)
            || !string.Equals(args[1], MigrateCommand, StringComparison.Ordinal)
            || !string.Equals(args[2], BackupConfirmedFlag, StringComparison.Ordinal))
        {
            await error.WriteLineAsync(DatabaseCommandTexts.Usage);
            return ExitUsage;
        }

        try
        {
            await services.GetRequiredService<IIdentityAuthorizationDatabaseReadiness>().EnsureReadyAsync(cancellationToken);
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            await error.WriteLineAsync(DatabaseCommandTexts.RcsiOff);
            return ExitRefused;
        }

        var productRuntime = services.GetRequiredService<ProductRuntimeOptions>().IsEnabled;
        var step = "";
        try
        {
            foreach (var (module, needsProductRuntime, apply) in Steps)
            {
                step = module;
                if (needsProductRuntime && !productRuntime)
                {
                    await output.WriteLineAsync(DatabaseCommandTexts.Skipped(module));
                    continue;
                }

                await apply(services, cancellationToken);
                await output.WriteLineAsync(DatabaseCommandTexts.Applied(module));
            }
        }
        catch (Exception failure) when (failure is not OperationCanceledException)
        {
            // The migrator rolls back the failing migration's transaction; earlier modules stay applied (forward fix).
            await error.WriteLineAsync(DatabaseCommandTexts.Failed(step));
            return ExitRefused;
        }

        // The registered readiness schema check (the same one /health/ready runs) must find every checked context at its
        // source migrations.
        var report = await services.GetRequiredService<HealthCheckService>().CheckHealthAsync(
            registration => string.Equals(registration.Name, DatabaseSchemaCompatibilityHealthCheck.Name, StringComparison.Ordinal),
            cancellationToken);
        if (report.Entries.Count != 1 || report.Status != HealthStatus.Healthy)
        {
            var description = report.Entries.Values.Select(entry => entry.Description).FirstOrDefault(text => text is not null);
            await error.WriteLineAsync(DatabaseCommandTexts.SchemaNotReady(description ?? ""));
            return ExitRefused;
        }

        await output.WriteLineAsync(DatabaseCommandTexts.Completed);
        return ExitCompleted;
    }
}

/// <summary>Operator-facing Turkish texts of <see cref="DatabaseCommandLine"/>.</summary>
internal static class DatabaseCommandTexts
{
    internal const string Usage =
        "Kullanım: dotnet GoymenERP.Api.dll database migrate --backup-confirmed (önce hedef veritabanının tam yedeğini alın).";
    internal const string RcsiOff =
        "Hedef veritabanı okuma tutarlılığı (READ_COMMITTED_SNAPSHOT) hazır değil; migration uygulanmadı. SQL_SERVER_RCSI_READINESS_RUNBOOK.md izlenmeli.";
    internal const string Completed =
        "Tamamlandı: şema uygulama kaynağıyla uyumlu. Seed, rol, yetki veya şirket kaydı yazılmadı; bu, işletme kabulü değildir.";

    internal static string Skipped(string module) => $"{module}: ürün çalışma zamanı kapalı; atlandı.";
    internal static string Applied(string module) => $"{module}: bekleyen migration'lar uygulandı.";
    internal static string Failed(string module) =>
        $"{module}: migration başarısız; başarısız migration geri alındı, önceki modüller uygulanmış kalır (ileri düzeltme). Ayrıntı uygulama logundadır.";
    internal static string SchemaNotReady(string description) => $"Migration sonrası şema denetimi başarısız: {description}";
}
