using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// A save that fails must not cost the next save of the same scope its audit row. EF Core reports an optimistic
/// concurrency conflict on its own hook, never as SaveChangesFailed. Own synthetic database, no host.
/// </summary>
public sealed class AuditConcurrencyRetrySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_retry_in_the_same_scope_after_a_concurrency_conflict_keeps_exactly_its_own_audit_row()
    {
        await using var run = await Run.StartAsync();
        var probe = await run.SeedAsync();

        var stale = await run.Context.Probes.SingleAsync(row => row.Id == probe);
        await run.ExecuteAsync("UPDATE dbo.AuditRetryProbes SET Version = 2, Name = N'SENTETIK-baskasi'");
        stale.Change("SENTETIK-kaybeden");
        run.Enqueue("conflicted");
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => run.Context.SaveChangesAsync());
        Assert.Equal(0, await run.AuditCountAsync());

        run.Context.ChangeTracker.Clear();
        (await run.Context.Probes.SingleAsync(row => row.Id == probe)).Change("SENTETIK-tekrar");
        run.Enqueue("retried");
        await run.Context.SaveChangesAsync();

        Assert.Equal("SENTETIK-tekrar|3|retried", await run.StateAsync());
    }

    [SqlServerFact]
    public async Task A_retry_in_the_same_scope_after_a_cancelled_or_refused_save_keeps_exactly_its_own_audit_row()
    {
        await using var run = await Run.StartAsync();
        var probe = await run.SeedAsync();

        (await run.Context.Probes.SingleAsync(row => row.Id == probe)).Change("SENTETIK-iptal");
        run.Enqueue("cancelled");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => run.Context.SaveChangesAsync(new CancellationToken(canceled: true)));
        run.Context.ChangeTracker.Clear();

        run.Context.Probes.Add(new Probe(probe, "SENTETIK-ayni-kimlik"));
        run.Enqueue("refused");
        await Assert.ThrowsAsync<DbUpdateException>(() => run.Context.SaveChangesAsync());
        run.Context.ChangeTracker.Clear();
        Assert.Equal(0, await run.AuditCountAsync());

        (await run.Context.Probes.SingleAsync(row => row.Id == probe)).Change("SENTETIK-tekrar");
        run.Enqueue("retried");
        await run.Context.SaveChangesAsync();

        Assert.Equal("SENTETIK-tekrar|2|retried", await run.StateAsync());
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly AuditEventCollector _collector = new();
        private readonly Guid _companyId = Guid.NewGuid();
        private readonly string _connectionString;

        private Run()
        {
            _connectionString = new SqlConnectionStringBuilder(Environment.GetEnvironmentVariable(
                SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!)
            {
                InitialCatalog = "SentetikDenetimTekrar_" + Guid.NewGuid().ToString("N")[..12],
            }.ConnectionString;
            var company = new CompanyContext();
            company.Set(_companyId);
            Context = new ProbeContext(new DbContextOptionsBuilder<ProbeContext>().UseSqlServer(_connectionString)
                .AddInterceptors(new AuditSaveChangesInterceptor(_collector, company)).Options);
        }

        internal ProbeContext Context { get; }

        internal static async Task<Run> StartAsync()
        {
            var run = new Run();
            await run.Context.Database.EnsureCreatedAsync();
            return run;
        }

        internal async Task<Guid> SeedAsync()
        {
            var probe = new Probe(Guid.NewGuid(), "SENTETIK-ilk");
            Context.Probes.Add(probe);
            await Context.SaveChangesAsync();
            Context.ChangeTracker.Clear();
            return probe.Id;
        }

        internal void Enqueue(string correlationId) => _collector.Enqueue(new AuditEventDraft(
            _companyId, "test.event.v1", "Test.Entity", Guid.NewGuid().ToString("D"), "Update", 1, 2,
            AuditActorTypes.System, "audit-retry-test", "test.permission", ["TEST_ROLE"], "{}", "{}",
            "SENTETIK denetim tekrar olgusu", null, AuditAiInvolvement.None, null, SourceChannels.System, null, null,
            correlationId, null, "idempotency-" + correlationId));

        internal Task<int> AuditCountAsync() => ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents");

        internal async Task<string> StateAsync() => string.Join('|',
            await ScalarAsync<string>("SELECT CONCAT(Name, '|', Version) FROM dbo.AuditRetryProbes"),
            await ScalarAsync<string>("SELECT STRING_AGG(CorrelationId, ',') FROM audit.AuditEvents"));

        internal async Task ExecuteAsync(string sql)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            Assert.Equal(1, await command.ExecuteNonQueryAsync());
        }

        private async Task<T> ScalarAsync<T>(string sql)
        {
            await using var connection = new SqlConnection(_connectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            return await command.ExecuteScalarAsync() is T value ? value : throw new InvalidOperationException("No value: " + sql);
        }

        public async ValueTask DisposeAsync()
        {
            await Context.Database.EnsureDeletedAsync();
            await Context.DisposeAsync();
        }
    }

    private sealed class ProbeContext(DbContextOptions<ProbeContext> options) : DbContext(options)
    {
        internal DbSet<Probe> Probes => Set<Probe>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.ConfigureAuditEvent(excludeFromMigrations: false);
            modelBuilder.Entity<Probe>(entity =>
            {
                entity.ToTable("AuditRetryProbes", "dbo");
                entity.HasKey(x => x.Id);
                entity.Property(x => x.Id).ValueGeneratedNever();
                entity.Property(x => x.Name).HasMaxLength(100).IsRequired();
                entity.Property(x => x.Version).IsConcurrencyToken();
            });
        }
    }

    private sealed class Probe(Guid id, string name)
    {
        public Guid Id { get; private set; } = id;

        public string Name { get; private set; } = name;

        public long Version { get; private set; } = 1;

        internal void Change(string name)
        {
            Name = name;
            Version++;
        }
    }
}
