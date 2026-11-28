using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Work.Domain;
using GoymenERP.Modules.Work.Infrastructure.Collaboration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace GoymenERP.Work.UnitTests;

public sealed class WorkCollaborationSchedulerPostDigestTests
{
    [Fact]
    public async Task Optional_AI_failure_occurs_after_native_Work_and_does_not_stop_other_company_cycles()
    {
        var companies = new[] { Guid.NewGuid(), Guid.NewGuid() }; var calls = new List<(Guid Company, string Kind)>();
        var services = new ServiceCollection();
        services.AddScoped<ICompanyContext, CompanyContext>();
        services.AddSingleton<IOutboxCompanyDirectoryV1>(new Companies(companies));
        services.AddScoped<IWorkCollaborationMaintenanceV1>(sp => new Maintenance(sp.GetRequiredService<ICompanyContext>(), calls));
        services.AddScoped<IWorkPostDigestCycleV1>(sp => new UnavailableAi(sp.GetRequiredService<ICompanyContext>(), calls));
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        var scheduler = new WorkCollaborationScheduler(provider.GetRequiredService<IServiceScopeFactory>(), NullLogger<WorkCollaborationScheduler>.Instance);
        Assert.Equal(2, await scheduler.RunOnceAsync(default));
        Assert.Equal(new[] { (companies[0], "work"), (companies[0], "ai"), (companies[1], "work"), (companies[1], "ai") }, calls);
    }

    private sealed class Companies(IReadOnlyList<Guid> values) : IOutboxCompanyDirectoryV1
    { public Task<IReadOnlyList<Guid>> ListCompanyIdsAsync(CancellationToken token) => Task.FromResult(values); }
    private sealed class Maintenance(ICompanyContext company, List<(Guid Company, string Kind)> calls) : IWorkCollaborationMaintenanceV1
    {
        public Task<WorkCollaborationCycleV1> RunCycleAsync(CancellationToken token = default)
        { calls.Add((company.CompanyId, "work")); return Task.FromResult(new WorkCollaborationCycleV1(0, 1, 1, true)); }
    }
    private sealed class UnavailableAi(ICompanyContext company, List<(Guid Company, string Kind)> calls) : IWorkPostDigestCycleV1
    {
        public Task RunAsync(CancellationToken token = default)
        { calls.Add((company.CompanyId, "ai")); throw new InvalidOperationException("SENTETIK unavailable AI, native Work already completed."); }
    }
}
