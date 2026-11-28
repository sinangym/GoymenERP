using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Collaboration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Modules.Work.Infrastructure;

public static class WorkMorningSummaryModuleExtensions
{
    /// <summary>Read/generate composition only. Reuses the Work collaboration owner ports and schedule;
    /// does not register a job, hosted service, model, write command or external delivery.</summary>
    public static IServiceCollection AddWorkMorningSummaryV1(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddScoped<WorkMorningSummaryReadV1>();
        services.TryAddScoped<IWorkMorningSummaryReadV1>(provider => provider.GetRequiredService<WorkMorningSummaryReadV1>());
        services.TryAddScoped<IWorkScheduledMorningReceiptReadV1>(provider => provider.GetRequiredService<WorkMorningSummaryReadV1>());
        services.TryAddScoped<IWorkScheduledMorningGroundingReadV1>(provider => provider.GetRequiredService<WorkMorningSummaryReadV1>());
        return services;
    }
}
