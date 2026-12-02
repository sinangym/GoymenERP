using System.Transactions;
using System.Data.Common;
using GoymenERP.Api.Ai;
using GoymenERP.Api.Ai.Pilot;
using Microsoft.Extensions.Options;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

// Native Audit registrations, no SQL connection for these early-entry/callback canaries.
public sealed class AiExternalReadPilotAdmissionAuditTests
{
    internal static readonly Guid Company = TestCompanyIds.CompanyA;
    internal static readonly Guid Actor = Guid.Parse("c8000000-0000-4000-8000-000000000001");
    internal static AiExternalReadPilotAuditV1 Metadata() => new(Company, Actor.ToString("D"), "SENTETIK-session-not-persisted",
        "SENTETIK-c8-correlation", "SENTETIK-approved-policy", 1, new string('a', 64), "test.pilot.v1", "1", false);

    [Theory]
    [InlineData("company")] [InlineData("actor")] [InlineData("correlation")] [InlineData("digest")]
    [InlineData("tool")] [InlineData("session")] [InlineData("policy")]
    public async Task Invalid_or_foreign_metadata_does_not_invoke_the_consumer_or_open_SQL(string fault)
    {
        using var provider = Services(); using var scope = provider.CreateScope(); var adapter = Request(scope.ServiceProvider);
        var data = Metadata(); data = fault switch {
            "company" => data with { CompanyId = TestCompanyIds.CompanyB }, "actor" => data with { ActorId = Guid.NewGuid().ToString("D") },
            "correlation" => data with { CorrelationId = "other" }, "digest" => data with { PolicyDigest = new string('a', 63) + "\n" },
            "tool" => data with { ToolId = "not-a-tool" }, "session" => data with { SessionId = " " }, _ => data with { PolicyVersion = 0 } };
        var calls = 0;
        Assert.False(await adapter.RecordAdmissionAsync(data, _ => { calls++; return Task.CompletedTask; }, default));
        Assert.Equal(0, provider.GetRequiredService<NoSqlProbe>().Calls);
        Assert.Equal(0, calls); Assert.False(scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
    }

    [Theory]
    [InlineData("tracked")] [InlineData("pending")] [InlineData("ambient")]
    public async Task Caller_state_is_refused_before_any_fence_and_is_never_adopted_or_cleared(string fault)
    {
        using var provider = Services(); using var scope = provider.CreateScope(); var sp = scope.ServiceProvider; var adapter = Request(sp);
        var db = sp.GetRequiredService<AuditDbContext>(); var writer = sp.GetRequiredService<IAuditTransactionWriterV1>();
        var caller = CallerRow();
        if (fault == "tracked") db.Attach(caller);
        if (fault == "pending") sp.GetRequiredService<IAuditEventCollector>().Enqueue(CallerDraft());
        using var ambient = fault == "ambient" ? new TransactionScope(TransactionScopeAsyncFlowOption.Enabled) : null;
        var calls = 0;
        Assert.False(await adapter.RecordAdmissionAsync(Metadata(), _ => { calls++; return Task.CompletedTask; }, default));
        Assert.Equal(0, provider.GetRequiredService<NoSqlProbe>().Calls);
        Assert.Equal(0, calls); Assert.Equal(fault == "pending", writer.HasPendingDrafts);
        if (fault == "tracked") { Assert.Same(caller, Assert.Single(db.ChangeTracker.Entries()).Entity); Assert.Equal(EntityState.Unchanged, db.Entry(caller).State); }
    }

    [Theory]
    [InlineData("tracked")] [InlineData("pending")] [InlineData("membership")] [InlineData("actor")] [InlineData("correlation")]
    public async Task A_completed_first_fence_cannot_leave_foreign_caller_state_or_rebind_the_admission(string fault)
    {
        using var provider = Services(); using var scope = provider.CreateScope(); var sp = scope.ServiceProvider; var adapter = Request(sp);
        var db = sp.GetRequiredService<AuditDbContext>(); var caller = CallerRow(); var calls = 0; var completed = 0;
        Assert.False(await adapter.RecordAdmissionAsync(Metadata(), _ => {
            calls++;
            if (fault == "tracked") db.Attach(caller);
            if (fault == "pending") sp.GetRequiredService<IAuditEventCollector>().Enqueue(CallerDraft());
            if (fault == "membership") provider.GetRequiredService<PilotUser>().Member = false;
            if (fault == "actor") provider.GetRequiredService<PilotUser>().ActorId = Guid.NewGuid().ToString("D");
            if (fault == "correlation") sp.GetRequiredService<ICorrelationContext>().Set("changed", null, SourceChannels.Web, null, null);
            completed++;
            return Task.CompletedTask;
        }, default));
        Assert.Equal(0, provider.GetRequiredService<NoSqlProbe>().Calls);
        Assert.Equal(1, calls); Assert.Equal(1, completed); Assert.Null(db.Database.CurrentTransaction);
        if (fault == "correlation")
        {
            var changed = Assert.IsType<PilotCorrelation>(sp.GetRequiredService<ICorrelationContext>());
            Assert.Equal("changed", changed.CorrelationId); Assert.Equal(2, changed.SetCalls);
        }
        Assert.Equal(fault == "pending", sp.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
        if (fault == "tracked") Assert.Same(caller, Assert.Single(db.ChangeTracker.Entries()).Entity);
    }

    [Fact]
    public async Task Legacy_unfenced_and_cancelled_calls_do_not_create_admission_audit()
    {
        using var provider = Services(); using var scope = provider.CreateScope(); var adapter = Request(scope.ServiceProvider);
        Assert.False(await adapter.RecordAdmissionAsync(Metadata(), default));
        using var cts = new CancellationTokenSource(); cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.RecordAdmissionAsync(Metadata(), _ => Task.CompletedTask, cts.Token));
        using var during = new CancellationTokenSource();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => adapter.RecordAdmissionAsync(Metadata(), _ => { during.Cancel(); return Task.CompletedTask; }, during.Token));
        Assert.False(scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>().HasPendingDrafts);
        Assert.Equal(0, provider.GetRequiredService<NoSqlProbe>().Calls);
    }

    [Fact]
    public void Runtime_registers_only_the_scoped_native_admission_audit_with_activation_still_closed()
    {
        var services = Registrations("Server=unused.invalid;Database=unused;Connect Timeout=1;");
        services.AddAiRuntime(new ConfigurationBuilder().Build());
        var registration = Assert.Single(services, x => x.ServiceType == typeof(IAiExternalReadPilotAdmissionAuditV1));
        Assert.Equal(ServiceLifetime.Scoped, registration.Lifetime);
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var first = provider.CreateScope(); using var second = provider.CreateScope();
        var audit = Assert.IsType<AiExternalReadPilotAdmissionAuditV1>(first.ServiceProvider.GetRequiredService<IAiExternalReadPilotAdmissionAuditV1>());
        Assert.Same(audit, first.ServiceProvider.GetRequiredService<IAiExternalReadPilotAdmissionAuditV1>());
        Assert.NotSame(audit, second.ServiceProvider.GetRequiredService<IAiExternalReadPilotAdmissionAuditV1>());
        Assert.IsType<ConfiguredAiExternalReadPilotPolicyV1>(first.ServiceProvider.GetRequiredService<IAiExternalReadPilotPolicyV1>());
        var pilot = first.ServiceProvider.GetRequiredService<IOptions<AiExternalReadPilotOptionsV1>>().Value;
        Assert.False(pilot.Enabled); Assert.Empty(pilot.Policies);
        var options = first.ServiceProvider.GetRequiredService<IOptions<AiRuntimeOptions>>().Value;
        Assert.False(options.Enabled); Assert.Empty(options.AllowedTools);
        Assert.Equal(0, provider.GetRequiredService<NoSqlProbe>().Calls);
    }

    internal static ServiceProvider Services(string connection = "Server=unused.invalid;Database=unused;Connect Timeout=1;", params IInterceptor[] interceptors) =>
        Registrations(connection, interceptors).BuildServiceProvider(validateScopes: true);

    private static ServiceCollection Registrations(string connection, params IInterceptor[] interceptors)
    {
        // Same local placeholders as the existing actual Audit composition fixture; no production retention/default changes.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> {
            ["DB_CONNECTION_STRING"] = connection, ["Audit:RefusedAttempts:Retention:Period"] = "P2Y",
            ["Audit:RefusedAttempts:Retention:PolicyRef"] = "SENTETIK-policy-ref",
            ["Audit:RefusedAttempts:Retention:AutoDisposalEnabled"] = "false", ["Audit:RefusedAttempts:StandaloneWrite:Timeout"] = "00:00:02",
        }).Build();
        var services = new ServiceCollection(); services.AddScoped<ICompanyContext, CompanyContext>();
        services.AddScoped<ICorrelationContext, PilotCorrelation>(); services.AddSingleton<PilotUser>();
        services.AddSingleton<ICurrentUser>(sp => sp.GetRequiredService<PilotUser>());
        services.AddSingleton<PilotAuthority>(); services.AddSingleton<IErpAuthorityRevalidationService>(sp => sp.GetRequiredService<PilotAuthority>()); services.AddAuditModule(configuration);
        var noSql = new NoSqlProbe(); services.AddSingleton(noSql);
        if (connection.Contains("unused.invalid", StringComparison.Ordinal)) services.AddDbContext<AuditDbContext>(options => options.AddInterceptors(noSql));
        if (interceptors.Length != 0) services.AddDbContext<AuditDbContext>(options => options.AddInterceptors(interceptors));
        return services;
    }
    internal static AiExternalReadPilotAdmissionAuditV1 Request(IServiceProvider sp)
    {
        sp.GetRequiredService<ICompanyContext>().Set(Company);
        sp.GetRequiredService<ICorrelationContext>().Set(Metadata().CorrelationId, "SENTETIK-causation", SourceChannels.Web, null, null);
        return new(sp.GetRequiredService<AuditDbContext>(), sp.GetRequiredService<IAuditTransactionWriterV1>(),
            sp.GetRequiredService<ICompanyContext>(), sp.GetRequiredService<ICurrentUser>(), sp.GetRequiredService<ICorrelationContext>(),
            sp.GetRequiredService<IErpAuthorityRevalidationService>(), sp.GetRequiredService<IServiceScopeFactory>());
    }
    internal static AuditEventDraft CallerDraft() => new(Company, "synthetic.caller.audit.v1", "Synthetic.Caller", "caller", "Record",
        null, null, AuditActorTypes.User, Actor.ToString("D"), ErpPermissions.AiPanelUse, [], "{}", "{}", "SENTETIK caller draft",
        null, AuditAiInvolvement.None, null, SourceChannels.Web, null, null, Metadata().CorrelationId, null, "SENTETIK-caller-key");
    internal static AuditEvent CallerRow()
    {
        var envelope = new AuditEventEnvelope(Guid.NewGuid(), Company, DateTimeOffset.UtcNow, "synthetic.caller.audit.v1", "Synthetic.Caller", "caller",
            "Record", null, null, AuditActorTypes.User, Actor.ToString("D"), ErpPermissions.AiPanelUse, "[]", "{}", "{}", "SENTETIK caller row", null,
            AuditAiInvolvement.None, null, SourceChannels.Web, null, null, Metadata().CorrelationId, null, new string('A', 64), AuditOutcomes.Succeeded, 1);
        return AuditEvent.Create(new(envelope, AuditEventIntegrity.Compute(envelope)));
    }
    // Synthetic mutable boundary only: the actual host CorrelationContext remains write-once.
    internal sealed class PilotCorrelation : ICorrelationContext
    {
        public PilotCorrelation() { }
        public int SetCalls { get; private set; }
        public bool IsResolved { get; private set; }
        public string CorrelationId { get; private set; } = string.Empty;
        public string? CausationId { get; private set; }
        public string SourceChannel { get; private set; } = string.Empty;
        public string? ClientIpAddress { get; private set; }
        public string? UserAgent { get; private set; }
        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent)
        {
            SetCalls++; IsResolved = true; CorrelationId = correlationId; CausationId = causationId;
            SourceChannel = sourceChannel; ClientIpAddress = clientIpAddress; UserAgent = userAgent;
        }
    }
    internal sealed class PilotUser : ICurrentUser
    {
        public PilotUser() { }
        public string ActorId { get; set; } = Actor.ToString("D"); public bool Member { get; set; } = true;
        public bool IsAuthenticated => true; public string? UserId => ActorId;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([Company]);
        public bool CanAccessCompany(Guid companyId) => Member && companyId == Company;
    }
    internal sealed class PilotAuthority : IErpAuthorityRevalidationService
    {
        public PilotAuthority() { }
        public bool Allowed { get; set; } = true;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new PermissionScope(Allowed && permission == ErpPermissions.AiPanelUse && companyId == Company, true,
                new HashSet<string>(["SENTETIK-AI-USER"]), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
    }
    internal sealed class NoSqlProbe : DbConnectionInterceptor
    {
        public int Calls { get; private set; }
        public override ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData,
            InterceptionResult result, CancellationToken cancellationToken = default)
        { Calls++; throw new InvalidOperationException("No-SQL entry canary was crossed."); }
        public override InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result)
        { Calls++; throw new InvalidOperationException("No-SQL entry canary was crossed."); }
    }

}
