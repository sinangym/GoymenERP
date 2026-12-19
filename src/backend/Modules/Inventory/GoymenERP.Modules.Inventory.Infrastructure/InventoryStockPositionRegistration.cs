using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Inventory.Infrastructure;

public static class InventoryStockPositionRegistration
{
    /// <summary>Registers the owner read only; route/OpenAPI/shell publication stays central-owned.</summary>
    public static IServiceCollection AddInventoryStockPositions(this IServiceCollection services)
    {
        services.AddScoped<InventoryStockPositionService>(CreateService);
        services.AddScoped<IInventoryStockPositionsV1>(provider =>
            provider.GetRequiredService<InventoryStockPositionService>());
        // YOL-D144: the report centre's ready-stock read over the same capture and component rule (authority-free owner port);
        // base-unit labels are named by Settings' unit identity (no permission; absent -> base-unit stock is unavailable).
        services.AddScoped<IInventoryReadyStockReportReadPortV1>(provider =>
        {
            var reader = provider.GetService<InventoryDbContext>() is { } db ? new SqlInventoryStockPositionReader(db) : null;
            return new InventoryReadyStockReportReadPortV1(provider.GetRequiredService<ICompanyContext>(), reader, reader,
                provider.GetService<ISettingsUnitIdentityCatalogV1>());
        });
        return services;
    }

    /// <summary>
    /// Host-owned cursor publication seam. The host supplies reviewed secret material; Inventory creates no
    /// key, grant or fallback. Without this registration, a continuation-required read fails closed.
    /// </summary>
    public static IServiceCollection AddInventoryStockPositionCursor(
        this IServiceCollection services,
        string? signingKeyBase64)
    {
        services.AddSingleton(new InventoryStockPositionCursorRuntimeOptions(signingKeyBase64));
        services.AddSingleton<IInventoryStockPositionCursorCodec, InventoryStockPositionCursorCodec>();
        services.AddSingleton<IInventoryTransferReceiptDocumentCursorV1>(provider =>
            (InventoryStockPositionCursorCodec)provider.GetRequiredService<IInventoryStockPositionCursorCodec>());
        services.AddSingleton<IInventoryTransferReceiptWorkCursorV1>(provider =>
            (InventoryStockPositionCursorCodec)provider.GetRequiredService<IInventoryStockPositionCursorCodec>());
        return services;
    }

    private static InventoryStockPositionService CreateService(IServiceProvider services) =>
        new InventoryStockPositionService(
            services.GetRequiredService<ICompanyContext>(),
            services.GetRequiredService<ICurrentUser>(),
            services.GetRequiredService<IErpAuthorityRevalidationService>(),
            services.GetService<InventoryDbContext>() is { } db
                ? new SqlInventoryStockPositionReader(db)
                : null,
            services.GetService<IInventoryStockPositionCursorCodec>(),
            services.GetService<IInventoryStockProductFilterV1>());
}
