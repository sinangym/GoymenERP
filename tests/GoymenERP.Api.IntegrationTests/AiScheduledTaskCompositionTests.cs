using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.AiKnowledge.Domain;
using GoymenERP.Modules.AiKnowledge.Infrastructure;
using GoymenERP.Modules.AiKnowledge.Infrastructure.ScheduledTasks;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

public sealed class AiScheduledTaskCompositionTests
{
    [Fact]
    public async Task Owner_module_composes_scoped_lifecycle_but_unconfigured_dependencies_do_not_execute()
    {
        var services = new ServiceCollection();
        var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
        services.AddScoped<ICompanyContext>(_ => company);
        services.AddScoped<ICurrentUser, User>();
        services.AddAiKnowledgeModule(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            // No connection is opened: missing Audit/authority/Settings must fail closed before SQL execution.
            ["DB_CONNECTION_STRING"] = "Server=unused;Database=unused;Integrated Security=true;TrustServerCertificate=true",
        }).Build());
        using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateScopes = true });
        using var first = provider.CreateScope(); using var second = provider.CreateScope();
        var lifecycle = first.ServiceProvider.GetRequiredService<IAiScheduledTaskServiceV1>();
        Assert.IsType<AiScheduledTaskServiceV1>(lifecycle);
        Assert.Same(lifecycle, first.ServiceProvider.GetRequiredService<IAiScheduledTaskServiceV1>());
        Assert.NotSame(lifecycle, second.ServiceProvider.GetRequiredService<IAiScheduledTaskServiceV1>());
        var persistence = first.ServiceProvider.GetRequiredService<IAiScheduledTaskPersistenceV1>();
        Assert.IsType<AiScheduledTaskPersistenceV1>(persistence);
        Assert.Same(persistence, first.ServiceProvider.GetRequiredService<IAiScheduledTaskPersistenceV1>());
        Assert.NotSame(persistence, second.ServiceProvider.GetRequiredService<IAiScheduledTaskPersistenceV1>());
        Assert.False(persistence.IsAvailable);
        Assert.Null(first.ServiceProvider.GetService<IAiScheduledTaskSettingsV1>());
        Assert.Null(first.ServiceProvider.GetService<IAiScheduledTaskAuthorityV1>());
        Assert.Empty(first.ServiceProvider.GetServices<IHostedService>());
        var failure = await Assert.ThrowsAsync<AiScheduledTaskException>(() => lifecycle.CreateAsync(Guid.NewGuid(),
            new(AiScheduledTaskPurposesV1.MorningSummary, AiScheduledTaskEffectV1.Read, "SENTETIK-schedule"),
            new("SENTETIK-key", "SENTETIK-correlation")));
        Assert.Equal(503, failure.Status);
        Assert.Equal("ai_scheduled_task_unavailable", failure.Code);
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "8e1dd6ee-1a8d-44af-829b-7a6efdf6235c";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { TestCompanyIds.CompanyA };
        public bool CanAccessCompany(Guid id) => id == TestCompanyIds.CompanyA;
    }
}
