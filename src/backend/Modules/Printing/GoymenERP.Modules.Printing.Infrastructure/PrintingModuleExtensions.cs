using GoymenERP.Modules.Printing.Application.Contracts;
using GoymenERP.Modules.Printing.Infrastructure.Dispatch;
using GoymenERP.Modules.Printing.Infrastructure.Inbox;
using GoymenERP.Modules.Printing.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Printing.Infrastructure;

/// <summary>
/// AG-112 module registration. The host calls it with the audit interceptor through <paramref name="configureDbContext"/>,
/// as for every module. The printer port is fail-closed: production gets <see cref="UnavailablePrinterDispatchAdapterV1"/>
/// (every job fails visibly until a real adapter is approved and registered — OPEN-PRINT-01); only Development/Testing
/// (<paramref name="allowDevelopmentPrinter"/>) gets the in-memory <see cref="RecordingPrinterDispatchAdapterV1"/>.
/// The inbox consumer is registered by the host's composition (it needs the Finance source to declare the event).
/// </summary>
public static class PrintingModuleExtensions
{
    public static IServiceCollection AddPrintingModule(this IServiceCollection services, IConfiguration configuration,
        Action<IServiceProvider, DbContextOptionsBuilder>? configureDbContext = null, bool allowDevelopmentPrinter = false)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var provider = configuration["DB_PROVIDER"] ?? "SqlServer";
        if (!string.Equals(provider, "SqlServer", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"Desteklenmeyen veritabanı sağlayıcısı: {provider}");
        }

        var connectionString = configuration["DB_CONNECTION_STRING"] ?? configuration.GetConnectionString("GoymenErp");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("SQL Server bağlantı dizesi DB_CONNECTION_STRING secret/env değeriyle tanımlanmalıdır.");
        }

        services.AddDbContext<PrintingDbContext>((serviceProvider, options) =>
        {
            options.UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PrintingDbContext.Schema));
            configureDbContext?.Invoke(serviceProvider, options);
        });
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton(new PrintingOptionsV1(configuration[PrintingOptionsV1.AutomaticReceiptPrinterKeyName]));
        if (allowDevelopmentPrinter)
        {
            services.TryAddSingleton<RecordingPrinterDispatchAdapterV1>();
            services.TryAddSingleton<IPrinterDispatchPortV1>(serviceProvider =>
                serviceProvider.GetRequiredService<RecordingPrinterDispatchAdapterV1>());
        }
        else
        {
            services.TryAddSingleton<IPrinterDispatchPortV1, UnavailablePrinterDispatchAdapterV1>();
        }

        services.AddScoped<PrintJobService>();
        services.AddScoped<IPrintJobServiceV1>(serviceProvider => serviceProvider.GetRequiredService<PrintJobService>());
        services.AddScoped<IAutomaticPrintIntakeV1>(serviceProvider => serviceProvider.GetRequiredService<PrintJobService>());
        services.TryAddScoped<AutomaticReceiptPrintInboxConsumerV1>();
        return services;
    }

    /// <summary>Applies the module's migrations at host start (after Organization: the foreign keys reference its tables).</summary>
    public static async Task InitializePrintingModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<PrintingDbContext>();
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
