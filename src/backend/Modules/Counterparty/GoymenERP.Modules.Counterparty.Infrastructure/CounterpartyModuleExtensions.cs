using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.BuildingBlocks.Shell;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Ai;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Shell;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Counterparty.Infrastructure;

public static class CounterpartyModuleExtensions
{
    public static IServiceCollection AddCounterpartyModule(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null,
        bool allowEphemeralCursorKey = false)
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

        services.AddDbContext<CounterpartyDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsHistoryTable(
                    "__EFMigrationsHistory",
                    "counterparty"));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.AddScoped<ICounterpartyReadService, CounterpartyReadService>();
        services.AddScoped<ICounterpartyUnorderedSupplierSelectionV1, CounterpartyUnorderedSupplierSelectionV1>();
        services.AddScoped<ICounterpartyOpeningPartyCodeResolverV1, CounterpartyOpeningPartyCodeResolverV1>();
        // WP7-2 (AI-D31/AI-D32): the read-only Work inbox source(s) of Counterparty pending decisions; they decide nothing.
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddScoped<GoymenERP.BuildingBlocks.Work.WorkInboxCompanyWideFenceV1>(services);
        services.AddScoped<GoymenERP.BuildingBlocks.Work.IWorkInboxSourceV1, WorkInbox.CounterpartyTaxIdentityChangeWorkInboxSourceV1>();
        services.AddScoped<GoymenERP.BuildingBlocks.Work.IWorkInboxSourceV1, WorkInbox.CounterpartyLegalNameChangeWorkInboxSourceV1>();
        // WP-A3a: Cari owner READ tools over the authorized list/detail read (registration only; Ai:AllowedTools stays
        // empty, so the catalog admits none).
        services.AddScoped<IAiOwnerToolV1, CounterpartyPartyLookupAiTool>();
        services.AddScoped<IAiOwnerToolV1, CounterpartyPartySummaryAiTool>();
        services.AddScoped<IAiOwnerToolV1, CounterpartyRoleCountsAiTool>();
        services.AddScoped<IAiOwnerToolV1, CounterpartyPartyContactsAiTool>();
        services.AddScoped<
            ICounterpartyPartyDisplayBatchReadServiceV1,
            CounterpartyPartyDisplayBatchReadServiceV1>();
        services.AddScoped<
            ICounterpartyProductPackageStandardCustomerSourceV1,
            CounterpartyProductPackageStandardCustomerSourceV1>();
        services.AddScoped<
            ICounterpartySalesRecordPartyDisplaySourceV1,
            CounterpartySalesRecordPartyDisplaySourceV1>();
        services.AddScoped<
            ICounterpartyPurchasingRecordPartyDisplaySourceV1,
            CounterpartyPurchasingRecordPartyDisplaySourceV1>();
        services.AddScoped<
            ICounterpartyInventoryStockOwnerDisplaySourceV1,
            CounterpartyInventoryStockOwnerDisplaySourceV1>();
        services.AddScoped<
            ICounterpartyLocationOperatorEligibilitySourceV1,
            CounterpartyLocationOperatorEligibilitySourceV1>();
        services.AddScoped<
            ICounterpartyManufacturingPartyAccountSourceV1,
            CounterpartyManufacturingPartyAccountSourceV1>();
        services.AddScoped<
            ICounterpartyAccountCustomerGroupSourceV1,
            CounterpartyAccountCustomerGroupSourceV1>();
        services.AddScoped<
            ICounterpartyAccountEDocumentProfileSourceV1,
            CounterpartyAccountEDocumentProfileSourceV1>();
        services.AddScoped<
            ICounterpartyAccountIdentityAsOfSourceV1,
            CounterpartyAccountIdentityAsOfSourceV1>();
        services.AddScoped<ICounterpartyLinkCandidateReadService, CounterpartyLinkCandidateReadService>();
        services.AddScoped<ICounterpartyOpeningBatchServiceV1, CounterpartyOpeningBatchService>();
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ICounterpartyReadSqlObserver, NullCounterpartyReadSqlObserver>();
        services.TryAddSingleton<
            ICounterpartyPartyDisplayBatchSqlObserver,
            NullCounterpartyPartyDisplayBatchSqlObserver>();
        services.TryAddSingleton<
            ICounterpartySalesRecordPartyDisplaySqlObserver,
            NullCounterpartySalesRecordPartyDisplaySqlObserver>();
        services.TryAddSingleton<
            ICounterpartyPurchasingRecordPartyDisplaySqlObserver,
            NullCounterpartyPurchasingRecordPartyDisplaySqlObserver>();
        services.TryAddSingleton<
            ICounterpartyInventoryStockOwnerDisplaySqlObserver,
            NullCounterpartyInventoryStockOwnerDisplaySqlObserver>();
        services.TryAddSingleton<
            ICounterpartyLocationOperatorEligibilitySqlObserver,
            NullCounterpartyLocationOperatorEligibilitySqlObserver>();
        services.TryAddSingleton<
            ICounterpartyLinkCandidateSqlObserver,
            NullCounterpartyLinkCandidateSqlObserver>();
        services.TryAddSingleton<
            ICounterpartyActiveStateCommandProbe,
            NullCounterpartyActiveStateCommandProbe>();
        services.AddSingleton(new CounterpartyCursorRuntimeOptions(
            allowEphemeralCursorKey,
            configuration["Counterparty:CursorSigningKey"]));
        services.AddSingleton<ICounterpartyCursorCodec, CounterpartyCursorCodec>();
        services.AddScoped<CounterpartyCommandService>();
        services.AddScoped<ICounterpartyCommandService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        // KIM-D112: the document owners' approval calls this in-process port; it opens no route.
        services.AddScoped<ICounterpartyDocumentRoleWriterV1>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        // KIM-D63: read-only completeness port for the document and payment owners.
        services.AddScoped<ICounterpartyCompletenessReadPortV1, CounterpartyCompletenessReader>();
        services.AddScoped<ICounterpartyDraftActivationServiceV1>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyContactInformationService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyTaxIdentityService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyTradeNameService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        // YOL-D31 (WP14): the party ↔ group company link and its owner read port.
        services.AddScoped<ICounterpartyGroupCompanyLinkService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyGroupCompanyLinkReadPortV1, CounterpartyGroupCompanyLinkReadPortV1>();
        // YOL-D143 (WP14): every party account of the company with its party's code and names, for the party balance list.
        services.AddScoped<ICounterpartyCompanyAccountDirectoryReadPortV1, CounterpartyCompanyAccountDirectoryReadPortV1>();
        services.AddScoped<ICounterpartyLegalNameService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyPartyMergeService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyPartyMergePurposeV1>(provider =>
            (ICounterpartyPartyMergePurposeV1)provider.GetRequiredService<ICounterpartyPartyMergeService>());
        services.AddScoped<ICounterpartyCustomerGroupService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyEDocumentProfileService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyIdentityHistoryService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
        services.AddScoped<ICounterpartyCompanyAccountLinkService, CounterpartyCompanyAccountLinkService>();
        // FNS-D121: the cari IBAN list (owner commands and the read for the Finance statement matching).
        services.AddScoped<ICounterpartyPartyIbanService, CounterpartyPartyIbanService>();
        services.AddScoped<ICounterpartyPartyIbanSourceV1, CounterpartyPartyIbanSourceV1>();
        // ALS-D99/D100: owner modules register ICounterpartyDeactivationExposureSourceV1 adapters in the API host; with none
        // registered every warning line reads as unavailable (fail-closed), never as "nothing open".
        services.AddScoped<ICounterpartyDeactivationExposureReader, CounterpartyDeactivationExposureReader>();
        services.AddScoped<CounterpartyGroupDeactivationService>();
        services.AddScoped<ICounterpartyGroupDeactivationService>(provider =>
            provider.GetRequiredService<CounterpartyGroupDeactivationService>());
        services.AddScoped<
            ICounterpartyMutationRelationshipVerifier,
            CounterpartyMutationRelationshipVerifier>();
        services.AddSingleton<IShellCapabilityProvider, CounterpartyShellCapabilityProvider>();

        return services;
    }

    public static async Task InitializeCounterpartyModuleAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<CounterpartyDbContext>();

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
