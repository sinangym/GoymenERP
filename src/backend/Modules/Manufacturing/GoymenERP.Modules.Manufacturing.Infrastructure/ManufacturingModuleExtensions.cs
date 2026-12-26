using GoymenERP.BuildingBlocks.Ai;
using GoymenERP.Modules.Manufacturing.Application.Ai;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Manufacturing.Application;
using GoymenERP.Modules.Manufacturing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Manufacturing.Infrastructure;

/// <summary>
/// Manufacturing's module registration (MFG-5, MFG-API). The host calls it with the audit
/// interceptor through <paramref name="configureDbContext"/>, as for every module, and runs the
/// initializer after Organization's.
/// </summary>
public static class ManufacturingModuleExtensions
{
    public static IServiceCollection AddManufacturingModule(
        this IServiceCollection services,
        IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null)
    {
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Desteklenmeyen veritabanı sağlayıcısı: {provider}");
        }

        var connectionString = configuration["DB_CONNECTION_STRING"]
            ?? configuration.GetConnectionString("GoymenErp");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "SQL Server bağlantı dizesi DB_CONNECTION_STRING secret/env değeriyle tanımlanmalıdır.");
        }

        services.AddDbContext<ManufacturingDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(
                connectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ManufacturingDbContext.Schema));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<IManufacturingShiftSourceV1, ManufacturingShiftSourceV1>();
        services.AddScoped<ManufacturingStore>();
        services.AddScoped<IManufacturingPlanStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingPlanListStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // MFG-PLAN-EDIT: the Draft revision and the plan history, the same store and DbContext as the plan.
        services.AddScoped<IManufacturingPlanRevisionStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // Üretim U2-a: the plan's rejection and cancellation, the same store and DbContext as the plan.
        services.AddScoped<IManufacturingPlanLifecycleStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // Üretim U2-b / API-16: the plan's sales order link and Sales's linked-supply read, the same DbContext as the plan.
        services.AddScoped<IManufacturingPlanSalesOrderLinkStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // URT-D113: what waits for a planner after its sales order was cancelled, and the write Sales's cancellation asks for.
        services.AddScoped<IManufacturingShiftRecordStoreV1>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingSalesCancellationStoreV1>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingSalesCancellationParticipantV1, ManufacturingSalesCancellationParticipant>();
        services.AddScoped<IManufacturingSalesOrderSupplyReadPortV1, ManufacturingSalesOrderSupplyReadPort>();
        services.AddScoped<IManufacturingSubcontractCompletionReadPortV1, ManufacturingSubcontractCompletionReadPort>();
        services.AddScoped<IManufacturingSubcontractCompletionReadPortV2, ManufacturingSubcontractCompletionReadPortV2>();
        // URT-S20 (URT-D62, URT-D63): the output lineage edges with their shares, backward and forward; reads only.
        services.AddScoped<IManufacturingLabelLineageReadPortV1, ManufacturingLabelLineageReadPort>();
        // Üretim F-010a (URT-D29): the plan's hand-entered termin, the same store and DbContext as the plan.
        services.AddScoped<IManufacturingPlanDueDateStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingSalesOrderBindingReadPortV1, ManufacturingSalesOrderBindingReadPort>();
        services.AddScoped<IManufacturingOrderStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // URT-D66 (3): the order's own termin, the same store and DbContext as the order.
        services.AddScoped<IManufacturingOrderDueDateStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // URT-SC33 (URT-D86): the work center queue of the termin suggestion, the same store and DbContext as the plan.
        services.AddScoped<IManufacturingWorkCenterQueueStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingWorkCenterQueueOrderingStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingOrderReopeningStoreV1>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // URT-S8/SC36: these facts and immutable cost generations share the physical order's context and transaction.
        services.AddScoped<IManufacturingCostGenerationStoreV1>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingNonKgInputStoreV1>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingPlanPriorityStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // F-009 D5 (URT-D33/D34/D35): the order cancel with its plan release and the plan's re-approval, the same store.
        services.AddScoped<IManufacturingOrderCancellationStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingPlanReapprovalStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // URT-D42 (3): the read-only list of closed orders for the output-above-input report, the same store and DbContext.
        services.AddScoped<IManufacturingClosedOrderListStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // URT-S13 (URT-D47, URT-D65): the monthly scrap price entry and its read for a weighing, the same store and DbContext.
        services.AddScoped<IManufacturingMonthlyScrapPriceStore>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        services.AddScoped<IManufacturingMonthlyScrapPriceReaderV1>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // ADR-011: the command log shares the store's DbContext, so a success joins the business save.
        services.AddScoped<IManufacturingCommandLog>(serviceProvider => serviceProvider.GetRequiredService<ManufacturingStore>());
        // MFG-API (#313): the command surface. Settings' kilogram profile and the fresh authority
        // port are the host's registrations.
        services.AddScoped<ManufacturingMassVerifier>();
        services.AddScoped<ManufacturingCommandService>();
        // WP-A3b: Manufacturing READ tools over the owner's own list/queue reads (registration only; Ai:AllowedTools admits a tool).
        services.AddScoped<IManufacturingAiReadSourceV1, ManufacturingAiReadSourceV1>();
        services.AddScoped<IAiOwnerToolV1, ManufacturingOrderStatusAiTool>();
        services.AddScoped<IAiOwnerToolV1, ManufacturingPlanStatusAiTool>();
        services.AddScoped<IAiOwnerToolV1, ManufacturingWorkCenterQueueAiTool>();
        // B1 exact record reads; registering descriptors does not allowlist or activate AI.
        foreach (var kind in new[] { ManufacturingRecordKindV1.Plan, ManufacturingRecordKindV1.Order })
            services.AddScoped<IAiOwnerToolV1>(provider => new ManufacturingRecordSummaryAiToolV1(kind,
                provider.GetRequiredService<IManufacturingAiReadSourceV1>(),
                provider.GetRequiredService<GoymenERP.BuildingBlocks.Multitenancy.ICompanyContext>(),
                provider.GetRequiredService<GoymenERP.BuildingBlocks.Security.ICurrentUser>(),
                provider.GetRequiredService<GoymenERP.BuildingBlocks.Security.IErpAuthorityRevalidationService>(),
                provider.GetRequiredService<TimeProvider>()));
        // W1-A (AI-D31, AI-D32, YOL-D18): a read-only Work inbox source over Manufacturing's own plans waiting for approval.
        services.AddScoped<WorkInbox.ManufacturingWorkInboxFence>();
        services.AddScoped<IWorkInboxSourceV1, WorkInbox.ManufacturingPlanWorkInboxSourceV1>();
        return services;
    }

    /// <summary>Applies Manufacturing's migrations. Its foreign keys need Organization's tables first.</summary>
    public static async Task InitializeManufacturingModuleAsync(
        this IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<ManufacturingDbContext>();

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
