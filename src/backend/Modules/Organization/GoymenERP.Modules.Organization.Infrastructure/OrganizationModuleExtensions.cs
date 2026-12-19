using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Infrastructure.Seeding;
using GoymenERP.Modules.Organization.Infrastructure.Shell;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Organization.Infrastructure;

public static class OrganizationModuleExtensions
{
    public static IServiceCollection AddOrganizationModule(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null)
    {
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException(
                $"Desteklenmeyen veritabanı sağlayıcısı: {provider}");
        }

        var connectionString = configuration["DB_CONNECTION_STRING"]
            ?? configuration.GetConnectionString("GoymenErp");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "SQL Server bağlantı dizesi DB_CONNECTION_STRING secret/env değeriyle tanımlanmalıdır.");
        }

        services.Configure<OrganizationSeedOptions>(
            configuration.GetSection(OrganizationSeedOptions.SectionName));
        services.AddDbContext<OrganizationDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "organization"));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.AddScoped<OrganizationBootstrapWriteScope>();
        // WP7-2 (AI-D31/AI-D32): the read-only Work inbox source(s) of Organization pending decisions; they decide nothing.
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddScoped<GoymenERP.BuildingBlocks.Work.WorkInboxCompanyWideFenceV1>(services);
        services.AddScoped<GoymenERP.BuildingBlocks.Work.IWorkInboxSourceV1, WorkInbox.OrganizationCompanyTaxIdChangeWorkInboxSourceV1>();
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<OrganizationCompanyLifecycleReader>();
        services.AddScoped<ICompanyLifecycleReadPortV1>(sp => sp.GetRequiredService<OrganizationCompanyLifecycleReader>());
        services.AddScoped<IOutboxCompanyDirectoryV1>(sp => sp.GetRequiredService<OrganizationCompanyLifecycleReader>());
        services.AddScoped<OrganizationCompanySetupInboxConsumer>();
        services.AddScoped<IOrganizationCompanyOpeningV1, OrganizationCompanyOpeningV1>();
        services.AddScoped<IOrganizationService, OrganizationService>();
        services.AddScoped<IOrganizationMasterDataService, OrganizationMasterDataService>();
        // B-15 calendar master: the same command protocol and helpers as the master edit (one partial class).
        services.AddScoped<IOrganizationWorkCenterCalendarService, OrganizationMasterDataService>();
        services.AddScoped<IOrganizationCompanyTaxIdService>(sp =>
            ((OrganizationMasterDataService)sp.GetRequiredService<IOrganizationMasterDataService>())
                .WithCompanyTaxIdApprovalSafety(sp.GetService<GoymenERP.Modules.Audit.Application.Contracts.IAuditTransactionWriterV1>()));
        services.AddScoped<IOrganizationCompanyTaxIdDecisionReadV1>(sp =>
            (IOrganizationCompanyTaxIdDecisionReadV1)sp.GetRequiredService<IOrganizationCompanyTaxIdService>());
        services.TryAddScoped<IOrganizationLocationOperatorEligibilityPortV1, UnavailableOrganizationLocationOperatorEligibilityPortV1>();
        // İP-15 (FNS-D146): the fixed asset card; its class source defaults to fail-closed until the host wires Settings.
        services.AddScoped<IOrganizationFixedAssetServiceV1, OrganizationFixedAssetService>();
        services.TryAddScoped<IOrganizationFixedAssetClassSourceV1, UnavailableOrganizationFixedAssetClassSourceV1>();
        services.TryAddScoped<IOrganizationFixedAssetMoneySourceV1, UnavailableOrganizationFixedAssetMoneySourceV1>();
        // İP-15 (Sinan #1189 7874130749): the minimal employee list and its read port; the user link source is fail-closed
        // until the host wires Identity.
        services.AddScoped<IOrganizationEmployeeServiceV1, OrganizationEmployeeService>();
        services.AddScoped<IOrganizationEmployeeReaderV1, OrganizationEmployeeReaderV1>();
        services.TryAddScoped<IOrganizationEmployeeUserSourceV1, UnavailableOrganizationEmployeeUserSourceV1>();
        services.AddScoped<IOrganizationTransferDestinationSourceV1, OrganizationTransferDestinationSourceV1>();
        // The module read for other modules' commands: company-scoped, no user permission gate.
        services.AddScoped<IOrganizationLocationStatusReaderV1, OrganizationLocationStatusReader>();
        services.AddScoped<IOrganizationLocationCandidatesV1, OrganizationLocationCandidateReader>();
        services.AddScoped<IOrganizationTransferDestinationCandidatesV1, OrganizationTransferDestinationCandidateReader>();
        services.AddScoped<IOrganizationLocationDisplayReaderV1, OrganizationLocationDisplayReader>();
        services.AddScoped<IOrganizationLocationCodeReaderV1, OrganizationLocationCodeReader>();
        // KIM-D35: the company's "VKN girilmemiş" mark for modules that issue a VKN-bearing official document.
        services.AddScoped<IOrganizationCompanyTaxIdStatusReaderV1, OrganizationCompanyTaxIdStatusReader>();
        services.AddOrganizationWorkCenterPlanningReferences();
        services.AddScoped<OrganizationDataSeeder>();
        services.AddSingleton<IShellCapabilityProvider, OrganizationShellCapabilityProvider>();

        return services;
    }

    public static async Task InitializeOrganizationModuleAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await services.MigrateOrganizationSchemaAsync(cancellationToken);
        await using var scope = services.CreateAsyncScope();
        var seeder = scope.ServiceProvider.GetRequiredService<OrganizationDataSeeder>();
        await seeder.SeedAsync(cancellationToken);
    }

    /// <summary>
    /// Applies only the module's owned migrations, never the development seeder: the production
    /// <c>database migrate --backup-confirmed</c> operator command (W1-ORG/BOOTSTRAP) and the development initialisation share it.
    /// </summary>
    public static async Task MigrateOrganizationSchemaAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();

        if (dbContext.Database.IsRelational())
        {
            await dbContext.Database.MigrateAsync(cancellationToken);
        }
        else
        {
            await dbContext.Database.EnsureCreatedAsync(cancellationToken);
        }
    }
}
