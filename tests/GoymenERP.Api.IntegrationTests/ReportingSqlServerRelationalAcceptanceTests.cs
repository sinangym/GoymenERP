using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Reporting.Domain;
using GoymenERP.Modules.Reporting.Infrastructure;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Organization.Infrastructure.Persistence;
using GoymenERP.Modules.Reporting.Infrastructure.Persistence;
using GoymenERP.Modules.Reporting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

// WP14 real-SQL evidence for the report centre's own tables and for the Inventory owner read it uses. SENTETIK rows only: this
// is storage, constraint, tenant-filter and forward-fix evidence, not a production owner composition.
public sealed class ReportingSqlServerRelationalAcceptanceTests
{
    private static readonly Guid Owner = Guid.Parse("c1000000-0000-4000-8000-000000000001");
    private const string EmptyJson = "{}";

    [SqlServerFact]
    public async Task Reporting_Down_allows_an_empty_store_and_refuses_with_52270_while_an_export_record_exists()
    {
        await WithDatabaseAsync(async (connectionString, _) =>
        {
            var guard = Assert.IsType<SqlOperation>(new AddReportingCenter().DownOperations[0]).Sql;
            await ExecAsync(connectionString, guard);
            await ExecAsync(connectionString, Export(TestCompanyIds.CompanyA, Guid.NewGuid(), "csv", 1));
            var refusal = await Assert.ThrowsAsync<SqlException>(() => ExecAsync(connectionString, guard));
            Assert.Equal(52270, refusal.Number);
            Assert.Equal(1, await CountAsync(connectionString, "ExportRecords", TestCompanyIds.CompanyA));
        });
    }

    [SqlServerFact]
    public async Task Reporting_checks_and_the_active_name_index_refuse_bad_rows_and_the_tenant_filter_hides_other_companies()
    {
        await WithDatabaseAsync(async (connectionString, _) =>
        {
            var badFormat = Sql(await Assert.ThrowsAnyAsync<Exception>(() =>
                ExecAsync(connectionString, Export(TestCompanyIds.CompanyA, Guid.NewGuid(), "pdf", 1))));
            Assert.Equal(547, badFormat.Number);
            var pageless = Sql(await Assert.ThrowsAnyAsync<Exception>(() =>
                ExecAsync(connectionString, Export(TestCompanyIds.CompanyA, Guid.NewGuid(), "csv", null))));
            Assert.Equal(547, pageless.Number);

            await ExecAsync(connectionString, View(TestCompanyIds.CompanyA, Guid.NewGuid(), "Ayın stoku", 1));
            var duplicate = Sql(await Assert.ThrowsAnyAsync<Exception>(() =>
                ExecAsync(connectionString, View(TestCompanyIds.CompanyA, Guid.NewGuid(), "Ayın stoku", 1))));
            Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
            // A passive view keeps its name; a new active one may reuse it.
            await ExecAsync(connectionString, View(TestCompanyIds.CompanyA, Guid.NewGuid(), "Ayın stoku", 0));
            await ExecAsync(connectionString, View(TestCompanyIds.CompanyB, Guid.NewGuid(), "Ayın stoku", 1));

            await using var companyA = Db(connectionString, TestCompanyIds.CompanyA);
            Assert.Equal(2, await companyA.SavedViews.CountAsync());
            await using var companyB = Db(connectionString, TestCompanyIds.CompanyB);
            Assert.Single(await companyB.SavedViews.ToListAsync());
        });
    }

    [SqlServerFact]
    public async Task Inventory_stock_aging_port_translates_to_SQL_and_refuses_another_company_before_reading()
    {
        await WithDatabaseAsync(async (_, services) =>
        {
            await using var scope = services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(TestCompanyIds.CompanyA);
            var port = scope.ServiceProvider.GetRequiredService<IInventoryStockAgingReadPortV1>();
            var page = await port.ReadAsync(new InventoryStockAgingQueryV1(TestCompanyIds.CompanyA, 1, 50, null, null));
            Assert.Equal((InventoryStockAgingOutcomeV1.Found, TestCompanyIds.CompanyA, false), (page.Outcome, page.CompanyId, page.HasMore));
            Assert.Empty(page.Items);
            var foreign = await port.ReadAsync(new InventoryStockAgingQueryV1(TestCompanyIds.CompanyB, 1, 50, null, null));
            Assert.Equal(InventoryStockAgingOutcomeV1.Denied, foreign.Outcome);
        });
    }

    [SqlServerFact]
    public async Task Auditor_export_revoked_after_SQL_save_rolls_back_the_native_export_and_real_audit_before_releasing_any_bytes()
    {
        await WithDatabaseAsync(async (connectionString, _) =>
        {
            var company = new CompanyContext(); company.Set(TestCompanyIds.CompanyA);
            var collector = new AuditEventCollector(); var authority = new ExportAuthority();
            await using var db = new ReportingDbContext(new DbContextOptionsBuilder<ReportingDbContext>()
                .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReportingDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, company), new RevokeExportAfterSave(authority)).Options, company);
            var sources = new ReportingNotConnectedSourcesV1();
            var service = new ReportingServiceV1(db, company, new ExportUser(), authority, sources, sources, sources, sources, sources,
                sources, sources, sources, sources, sources, sources, collector, new ExportCorrelation(), TimeProvider.System);
            var error = await Assert.ThrowsAsync<ReportingException>(() => service.BuildAuditorPackageAsync(new("2026-01-01", "2026-11-22")));
            Assert.Equal(403, error.StatusCode); Assert.True(authority.Revoked);
            Assert.Equal(0, await CountAsync(connectionString, "ExportRecords", TestCompanyIds.CompanyA));
            Assert.Empty(await db.Set<GoymenERP.Modules.Audit.Domain.Events.AuditEvent>()
                .Where(x => x.CorrelationId == "report-export-late-revoke").ToListAsync());
        });
    }

    private sealed class ExportAuthority : IErpAuthorityRevalidationService
    {
        public bool Revoked { get; set; }
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions,
            Guid companyId, CancellationToken cancellationToken = default)
        {
            var revoked = Revoked;
            var scopes = permissions.ToDictionary(permission => permission, permission =>
                !revoked && companyId == TestCompanyIds.CompanyA && permission == ErpPermissions.ReportingAuditorPackageExport
                    ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-REPORT-EXPORT" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>())
                    : PermissionScope.Denied, StringComparer.Ordinal);
            return Task.FromResult<AuthorityRevalidationBatch?>(new(companyId, Owner.ToString("D"),
                new AuthorizationSnapshot("SENTETIK-export-authority", new HashSet<Guid> { TestCompanyIds.CompanyA }, scopes)));
        }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(!Revoked && companyId == TestCompanyIds.CompanyA && permission == ErpPermissions.ReportingAuditorPackageExport
                ? new PermissionScope(true, true, new HashSet<string> { "SENTETIK-REPORT-EXPORT" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()) : PermissionScope.Denied);
    }
    private sealed class RevokeExportAfterSave(ExportAuthority authority) : SaveChangesInterceptor
    {
        public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<ReportingExportRow>().Any()) authority.Revoked = true;
            return ValueTask.FromResult(result);
        }
    }
    private sealed class ExportUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => Owner.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { TestCompanyIds.CompanyA };
        public bool CanAccessCompany(Guid company) => AllowedCompanyIds.Contains(company);
    }
    private sealed class ExportCorrelation : ICorrelationContext
    {
        public bool IsResolved => true;
        public string CorrelationId => "report-export-late-revoke";
        public string? CausationId => null;
        public string SourceChannel => SourceChannels.Integration;
        public string? ClientIpAddress => null;
        public string? UserAgent => null;
        public void Set(string correlationId, string? causationId, string sourceChannel, string? clientIpAddress, string? userAgent) { }
    }

    private static string Export(Guid company, Guid id, string format, int? page) => $"""
        INSERT INTO [reporting].[ExportRecords] ([CompanyId],[Id],[ActorUserId],[Kind],[ReportId],[Format],[ParametersJson],[ColumnsJson],[Page],[PageSize],[RowCount],[ByteLength],[ContentSha256],[RecordedAtUtc],[CorrelationId],[CausationId])
        VALUES ('{company}','{id}','{Owner}',1,'stock-aging','{format}','{EmptyJson}','[]',{(page is null ? "NULL" : page.ToString())},{(page is null ? "NULL" : "50")},0,10,'{new string('a', 64)}',SYSUTCDATETIME(),'corr',NULL);
        """;

    private static string View(Guid company, Guid id, string name, int active) => $"""
        INSERT INTO [reporting].[SavedViews] ([CompanyId],[Id],[OwnerUserId],[ReportId],[Name],[ParametersJson],[ColumnsJson],[Version],[IsActive],[CreatedAtUtc],[UpdatedAtUtc])
        VALUES ('{company}','{id}','{Owner}','stock-aging',N'{name}','{EmptyJson}','["labelCode"]',1,{active},SYSUTCDATETIME(),SYSUTCDATETIME());
        """;

    private static SqlException Sql(Exception exception) => exception as SqlException
        ?? exception.InnerException as SqlException ?? throw new Xunit.Sdk.XunitException("Expected a SqlException, got " + exception.GetType());

    private static async Task ExecAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

    private static async Task<int> CountAsync(string connectionString, string table, Guid company)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = new SqlCommand($"SELECT COUNT(*) FROM [reporting].[{table}] WHERE [CompanyId] = @company", connection);
        command.Parameters.AddWithValue("@company", company);
        return (int)(await command.ExecuteScalarAsync())!;
    }

    private static ReportingDbContext Db(string connectionString, Guid company)
    {
        var context = new CompanyContext();
        context.Set(company);
        return new ReportingDbContext(new DbContextOptionsBuilder<ReportingDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReportingDbContext.Schema)).Options, context);
    }

    private static async Task WithDatabaseAsync(Func<string, IServiceProvider, Task> test)
    {
        var baseConnection = Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;
        var databaseName = $"GoymenERP_Reporting_{Guid.NewGuid():N}";
        await using var factory = new SqlServerRelationalApiFactory(baseConnection, databaseName: databaseName);
        string connectionString;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            connectionString = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>().Database.GetConnectionString()!;
        }

        try
        {
            await using (var migrate = Db(connectionString, TestCompanyIds.CompanyA))
            {
                await migrate.Database.MigrateAsync();
            }

            await test(connectionString, factory.Services);
        }
        finally
        {
            await using var cleanupScope = factory.Services.CreateAsyncScope();
            await cleanupScope.ServiceProvider.GetRequiredService<OrganizationDbContext>().Database.EnsureDeletedAsync();
        }
    }
}
