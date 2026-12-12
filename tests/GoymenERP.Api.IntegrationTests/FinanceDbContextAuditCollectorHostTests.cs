using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// P2-e3 (#1325 review B P3): the host's DI gives FinanceDbContext the request's scoped audit collector — the same instance
/// the scope's audit interceptor (wired into the context's options) attaches at save — so the dishonoured instrument step's
/// audit event rides the triggering save. Another scope gets its own collector. In-memory host, no SQL Server. SENTETIK.
/// </summary>
public sealed class FinanceDbContextAuditCollectorHostTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    [Fact]
    public void The_host_gives_the_finance_context_the_scoped_audit_collector_its_audit_interceptor_uses()
    {
        using var scope = factory.Services.CreateScope();
        var context = scope.ServiceProvider.GetRequiredService<FinanceDbContext>();
        var collector = scope.ServiceProvider.GetRequiredService<IAuditEventCollector>();
        Assert.NotNull(context.AuditEvents);
        Assert.Same(collector, context.AuditEvents);
        Assert.Same(scope.ServiceProvider.GetRequiredService<AuditEventCollector>(), context.AuditEvents);

        // The interceptor in the context's options is the scope's own, which drains that same scoped collector.
        var interceptor = scope.ServiceProvider.GetRequiredService<AuditSaveChangesInterceptor>();
        var options = context.GetService<IDbContextOptions>().FindExtension<CoreOptionsExtension>();
        Assert.Contains(options!.Interceptors!, registered => ReferenceEquals(registered, interceptor));

        using var another = factory.Services.CreateScope();
        Assert.NotSame(context.AuditEvents, another.ServiceProvider.GetRequiredService<FinanceDbContext>().AuditEvents);
    }
}
