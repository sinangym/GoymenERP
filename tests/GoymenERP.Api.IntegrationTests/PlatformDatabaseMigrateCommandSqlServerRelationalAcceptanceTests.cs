using System.Net;
using GoymenERP.Api.ProductRuntime;
using GoymenERP.Api.Startup;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// W1-ORG/BOOTSTRAP (CANLI_ORTAM_KURULUM_REHBERI E2): <c>database migrate --backup-confirmed</c> on a fresh RCSI database
/// applies every owned migration of every context in the reviewed order, seeds nothing, leaves the schema ready for the
/// ValidateOnly readiness check and applies nothing on a second run; a database without RCSI is refused before any
/// migration. Creates only disposable synthetic databases (SENTETIK); no fixture, permission or grant.
/// </summary>
public sealed class PlatformDatabaseMigrateCommandSqlServerRelationalAcceptanceTests
{
    private static readonly string[] Migrate = [DatabaseCommandLine.CommandGroup, DatabaseCommandLine.MigrateCommand,
        DatabaseCommandLine.BackupConfirmedFlag];

    [SqlServerFact]
    public async Task Migrate_applies_every_owned_migration_once_seeds_nothing_and_leaves_a_ready_schema()
    {
        var baseConnection = BaseConnection();
        var database = NewDatabase("goymen_erp_migrate_command");
        try
        {
            await database.CreateAsync(rcsiEnabled: true);
            await using var host = ValidateOnlyHost(baseConnection, database);
            var services = host.Services;
            var productRuntime = services.GetService<ProductRuntimeOptions>()?.IsEnabled == true;

            var usage = await RunAsync(services, [DatabaseCommandLine.CommandGroup, DatabaseCommandLine.MigrateCommand]);
            Assert.Equal((DatabaseCommandLine.ExitUsage, DatabaseCommandTexts.Usage), (usage.ExitCode, usage.Error.Trim()));
            Assert.Equal(0, await ScalarAsync(database.ConnectionString,
                "SELECT COUNT(*) FROM sys.tables WHERE name LIKE N'__EFMigrationsHistory%'"));

            var first = await RunAsync(services, Migrate);
            Assert.True(first.ExitCode == DatabaseCommandLine.ExitCompleted, first.Error);
            foreach (var (module, needsProductRuntime, _) in DatabaseCommandLine.Steps)
                Assert.Contains(needsProductRuntime && !productRuntime ? DatabaseCommandTexts.Skipped(module) : DatabaseCommandTexts.Applied(module),
                    first.Output, StringComparison.Ordinal);
            Assert.Contains(DatabaseCommandTexts.Completed, first.Output, StringComparison.Ordinal);
            // Every one of the 21 contexts that the step list covers is exactly at its source migrations.
            var contexts = DatabaseSchemaCompatibilityHealthCheck.CheckedContexts.Select(item => item.ContextType)
                .Concat([typeof(GoymenERP.Modules.SecurityEvents.Infrastructure.Persistence.SecurityEventsDbContext),
                    typeof(GoymenERP.Modules.Reporting.Infrastructure.Persistence.ReportingDbContext),
                    typeof(GoymenERP.Modules.AiKnowledge.Infrastructure.Persistence.AiKnowledgeDbContext)])
                .ToArray();
            Assert.Equal(21, contexts.Distinct().Count());
            foreach (var contextType in contexts)
            {
                if (!productRuntime && DatabaseSchemaCompatibilityHealthCheck.IsProductRuntimeContext(contextType)) continue;
                await using var scope = services.CreateAsyncScope();
                var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
                var all = context.Database.GetMigrations().ToArray();
                Assert.NotEmpty(all);
                Assert.Equal(all, (await context.Database.GetAppliedMigrationsAsync()).ToArray());
            }

            // No seeder ran: no development user, role assignment, site or location exists.
            foreach (var table in new[] { "[identity].[Users]", "[identity].[RoleAssignments]", "[identity].[Roles]", "[organization].[Sites]",
                         "[organization].[Locations]" })
                Assert.Equal(0, await ScalarAsync(database.ConnectionString, $"SELECT COUNT(*) FROM {table}"));

            // Idempotent: a second run applies nothing.
            var second = await RunAsync(services, Migrate);
            Assert.True(second.ExitCode == DatabaseCommandLine.ExitCompleted, second.Error);
            Assert.Contains(DatabaseCommandTexts.Completed, second.Output, StringComparison.Ordinal);

            await using var readiness = ValidateOnlyHost(baseConnection, database);
            using var client = readiness.CreateClient();
            using var ready = await client.GetAsync("/health/ready");
            Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        }
        finally
        {
            await database.DropAsync();
        }
    }

    [SqlServerFact]
    public async Task Migrate_refuses_a_database_without_read_committed_snapshot_before_any_migration()
    {
        var database = NewDatabase("goymen_erp_migrate_command_rcsi_off");
        try
        {
            await database.CreateAsync(rcsiEnabled: false);
            await using var host = ValidateOnlyHost(BaseConnection(), database);
            var run = await RunAsync(host.Services, Migrate);
            Assert.Equal(DatabaseCommandLine.ExitRefused, run.ExitCode);
            Assert.Contains(DatabaseCommandTexts.RcsiOff, run.Error, StringComparison.Ordinal);
            Assert.Equal(string.Empty, run.Output);
            Assert.Equal(0, await ScalarAsync(database.ConnectionString,
                "SELECT COUNT(*) FROM sys.tables WHERE name LIKE N'__EFMigrationsHistory%'"));
        }
        finally
        {
            await database.DropAsync();
        }
    }

    private static async Task<(int ExitCode, string Output, string Error)> RunAsync(IServiceProvider services, string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        var exitCode = await DatabaseCommandLine.RunAsync(services, args, output, error, CancellationToken.None);
        return (exitCode, output.ToString(), error.ToString());
    }

    private static SqlServerRelationalApiFactory ValidateOnlyHost(string baseConnection, SqlServerTestDatabase database) =>
        new(baseConnection, databaseName: database.Name, testDatabase: database,
            configurationOverrides: new Dictionary<string, string?> { ["DatabaseStartup:Mode"] = "ValidateOnly" });

    private static async Task<int> ScalarAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static string BaseConnection() =>
        Environment.GetEnvironmentVariable(SqlServerRelationalAcceptanceTests.ConnectionStringEnvironmentVariable)!;

    private static SqlServerTestDatabase NewDatabase(string prefix) =>
        new(BaseConnection(), $"{prefix}_{Guid.NewGuid():N}", Environment.GetEnvironmentVariable("GOYMEN_ERP_TEST_SQLSERVER_DATA_DIRECTORY"));
}
