using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string MigrationBeforeServiceRemoval = "20261204202344_AddCompanyPartyAccountPurchaseIntegrationCode";
    private static readonly Guid ServiceSupplierAccount = Guid.Parse("72000000-0000-0000-0000-0000000001a1");
    private static readonly Guid ServiceTollingCustomerAccount = Guid.Parse("72000000-0000-0000-0000-0000000001a2");
    private static readonly Guid PlainCustomerAccount = Guid.Parse("72000000-0000-0000-0000-0000000001a3");
    private static readonly Guid ServiceOnlyAccount = Guid.Parse("72000000-0000-0000-0000-0000000001a4");
    private static readonly Guid ServiceTollingAccount = Guid.Parse("72000000-0000-0000-0000-0000000001a5");

    /// <summary>
    /// KIM-D114/KIM-D118 (Sinan, 2026-12-05) on real SQL: the RemoveServicePartyRole Up guard stops (52546) while an account
    /// carries Service (8) without Customer or Supplier and lists those accounts, changing nothing; then it stops (52547)
    /// for such an opening batch line and lists it. With every direction given, the clearing statement drops flag 8 and
    /// keeps Customer, Supplier and Tolling; only a cleared account gets a new version, and a second run changes nothing.
    /// The narrowed checks then hold every row and refuse 8.
    /// </summary>
    [SqlServerFact]
    public async Task The_service_role_migration_stops_and_lists_rows_without_a_direction_and_clears_the_flag_on_the_rest()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            // An opening batch with one Customer line, written through the real service.
            var file = Csv("MIKRO,H-1,,Person,SENTETIK HIZMET SATIRI,,,,,,Customer,,,,,,,,,");
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-hizmet.csv", file, default);
                Assert.Empty(preview.Issues);
                submitted = (await scope.Service.SubmitAsync("SENTETIK-hizmet.csv", file, preview.ContentSha256,
                    Metadata(Preparer, "service-role-submit"), default)).View;
            }

            // The two checks switched off stand for a store written before KIM-D114, when 8 was the Service role.
            await ExecuteAsync(connection, """
                ALTER TABLE [counterparty].[CompanyPartyAccounts] NOCHECK CONSTRAINT [CK_CompanyPartyAccounts_Roles];
                ALTER TABLE [counterparty].[OpeningBatchLines] NOCHECK CONSTRAINT [CK_OpeningBatchLines_Identity];
                """);
            (Guid Account, int Roles)[] accounts =
            [
                (ServiceSupplierAccount, 10), (ServiceTollingCustomerAccount, 13), (PlainCustomerAccount, 1),
                (ServiceOnlyAccount, 8), (ServiceTollingAccount, 12),
            ];
            for (var index = 0; index < accounts.Length; index++)
            {
                await ExecuteAsync(connection, """
                    DECLARE @Party uniqueidentifier = NEWID();
                    INSERT INTO [counterparty].[Parties]
                        ([Id], [Code], [Kind], [LegalName], [TradeName], [TaxIdentityNumber], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES (@Party, @PartyCode, N'LegalEntity', CONCAT(N'SENTETIK HIZMET ROLU ', @PartyCode), NULL, NULL, 1, 1, @Now, @Now);
                    INSERT INTO [counterparty].[CompanyPartyAccounts]
                        ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES (@Account, @CompanyA, @Party, @Roles, NULL, 1, 3, @Now, @Now);
                    """,
                    ("@PartyCode", $"CAR-{990401 + index:D6}"), ("@Account", accounts[index].Account),
                    ("@Roles", accounts[index].Roles), ("@CompanyA", TestCompanyIds.CompanyA),
                    ("@Now", new DateTimeOffset(2026, 12, 5, 8, 0, 0, TimeSpan.Zero)));
            }

            await ExecuteAsync(connection, "UPDATE [counterparty].[OpeningBatchLines] SET [Roles] = 8 WHERE [SourceId] = N'H-1';");

            var migration = new RemoveServicePartyRole();
            var guard = Assert.IsType<SqlOperation>(migration.UpOperations[0]).Sql;
            var clear = Assert.IsType<SqlOperation>(migration.UpOperations[1]).Sql;
            async Task<string> StateAsync() => await ScalarAsync<string>(connection, """
                SELECT STRING_AGG(CONCAT(CONVERT(nvarchar(36), [Id]), N'=', [Roles], N' v', [Version]), N';')
                       WITHIN GROUP (ORDER BY [Id])
                FROM [counterparty].[CompanyPartyAccounts] WHERE [Id] IN (@A1, @A2, @A3, @A4, @A5);
                """, ("@A1", ServiceSupplierAccount), ("@A2", ServiceTollingCustomerAccount), ("@A3", PlainCustomerAccount),
                ("@A4", ServiceOnlyAccount), ("@A5", ServiceTollingAccount));
            Task<int> LineRolesAsync() => ScalarAsync<int>(connection,
                "SELECT [Roles] FROM [counterparty].[OpeningBatchLines] WHERE [SourceId] = N'H-1';");
            var before = await StateAsync();

            // KIM-D118: Service alone and Service with Tolling have no direction; the guard lists both and changes nothing.
            var accountsStopped = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection, guard));
            Assert.Equal(52546, accountsStopped.Number);
            Assert.Contains("2 company party account(s)", accountsStopped.Message, StringComparison.Ordinal);
            Assert.Contains(ServiceOnlyAccount.ToString("D"), accountsStopped.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains(ServiceTollingAccount.ToString("D"), accountsStopped.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(ServiceSupplierAccount.ToString("D"), accountsStopped.Message, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain(ServiceTollingCustomerAccount.ToString("D"), accountsStopped.Message,
                StringComparison.OrdinalIgnoreCase);
            Assert.Equal(before, await StateAsync());
            Assert.Equal(8, await LineRolesAsync());

            // Sinan gives the two directions (a hand correction); the opening line still stops the migration and is listed.
            await ExecuteAsync(connection, """
                UPDATE [counterparty].[CompanyPartyAccounts] SET [Roles] = 10 WHERE [Id] = @ServiceOnly;
                UPDATE [counterparty].[CompanyPartyAccounts] SET [Roles] = 13 WHERE [Id] = @ServiceTolling;
                """, ("@ServiceOnly", ServiceOnlyAccount), ("@ServiceTolling", ServiceTollingAccount));
            var corrected = await StateAsync();
            var lineStopped = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection, guard));
            Assert.Equal(52547, lineStopped.Number);
            Assert.Contains($"batch {submitted.BatchId:D} line 2".ToUpperInvariant(), lineStopped.Message.ToUpperInvariant(),
                StringComparison.Ordinal);
            Assert.Equal(corrected, await StateAsync());
            Assert.Equal(8, await LineRolesAsync());

            await ExecuteAsync(connection, "UPDATE [counterparty].[OpeningBatchLines] SET [Roles] = 9 WHERE [SourceId] = N'H-1';");
            await ExecuteAsync(connection, guard);
            for (var run = 0; run < 2; run++)
            {
                await ExecuteAsync(connection, clear);
                Assert.Equal(string.Join(';', new[]
                    {
                        $"{ServiceSupplierAccount:D}=2 v4", $"{ServiceTollingCustomerAccount:D}=5 v4", $"{PlainCustomerAccount:D}=1 v3",
                        $"{ServiceOnlyAccount:D}=2 v4", $"{ServiceTollingAccount:D}=5 v4",
                    }).ToUpperInvariant(), (await StateAsync()).ToUpperInvariant());
                Assert.Equal(1, await LineRolesAsync());
            }

            // The narrowed checks hold every row again and refuse the former Service flag.
            await ExecuteAsync(connection, """
                ALTER TABLE [counterparty].[CompanyPartyAccounts] WITH CHECK CHECK CONSTRAINT [CK_CompanyPartyAccounts_Roles];
                ALTER TABLE [counterparty].[OpeningBatchLines] WITH CHECK CHECK CONSTRAINT [CK_OpeningBatchLines_Identity];
                """);
            var refused = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection,
                "UPDATE [counterparty].[CompanyPartyAccounts] SET [Roles] = 10 WHERE [Id] = @Id;", ("@Id", PlainCustomerAccount)));
            Assert.Equal(547, refused.Number);
            Assert.Contains("CK_CompanyPartyAccounts_Roles", refused.Message, StringComparison.Ordinal);
            var refusedLine = await Assert.ThrowsAsync<SqlException>(() => ExecuteAsync(connection,
                "UPDATE [counterparty].[OpeningBatchLines] SET [Roles] = 9 WHERE [SourceId] = N'H-1';"));
            Assert.Equal(547, refusedLine.Number);
            Assert.Contains("CK_OpeningBatchLines_Identity", refusedLine.Message, StringComparison.Ordinal);
        });
    }

    /// <summary>
    /// KIM-D114 on real SQL through the EF migrator: Down only widens the two checks back to 0..15 and 1..15 and passes with
    /// stored rows (a forward fix: the cleared flag is not restored). Up again clears a Service flag written meanwhile beside
    /// a direction role and narrows the checks to 0..7 and 1..7, trusted.
    /// </summary>
    [SqlServerFact]
    public async Task The_service_role_migrations_Down_widens_the_checks_and_Up_again_clears_the_flag_and_narrows_them()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            Assert.Contains("<=(7)", await RolesCheckAsync(connection, "CompanyPartyAccounts", "CK_CompanyPartyAccounts_Roles"),
                StringComparison.Ordinal);

            await MigrateCounterpartyAsync(factory.DatabaseConnectionString, MigrationBeforeServiceRemoval);
            Assert.Contains("<=(15)", await RolesCheckAsync(connection, "CompanyPartyAccounts", "CK_CompanyPartyAccounts_Roles"),
                StringComparison.Ordinal);
            Assert.Contains("[Roles]<=(15)", await RolesCheckAsync(connection, "OpeningBatchLines", "CK_OpeningBatchLines_Identity"),
                StringComparison.Ordinal);
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT [Roles] FROM [counterparty].[CompanyPartyAccounts] WHERE [Id] = @Id;", ("@Id", MappedAccount)));

            // Under the widened check the former Service flag is storable again, beside a direction role.
            await ExecuteAsync(connection,
                "UPDATE [counterparty].[CompanyPartyAccounts] SET [Roles] = 9 WHERE [Id] = @Id;", ("@Id", MappedAccount));
            var versionBefore = await ScalarAsync<long>(connection,
                "SELECT [Version] FROM [counterparty].[CompanyPartyAccounts] WHERE [Id] = @Id;", ("@Id", MappedAccount));

            await MigrateCounterpartyAsync(factory.DatabaseConnectionString, null);
            Assert.Equal((1, versionBefore + 1), (
                await ScalarAsync<int>(connection,
                    "SELECT [Roles] FROM [counterparty].[CompanyPartyAccounts] WHERE [Id] = @Id;", ("@Id", MappedAccount)),
                await ScalarAsync<long>(connection,
                    "SELECT [Version] FROM [counterparty].[CompanyPartyAccounts] WHERE [Id] = @Id;", ("@Id", MappedAccount))));
            Assert.Contains("<=(7)", await RolesCheckAsync(connection, "CompanyPartyAccounts", "CK_CompanyPartyAccounts_Roles"),
                StringComparison.Ordinal);
            Assert.Contains("[Roles]<=(7)", await RolesCheckAsync(connection, "OpeningBatchLines", "CK_OpeningBatchLines_Identity"),
                StringComparison.Ordinal);
            Assert.Equal(2, await ScalarAsync<int>(connection, """
                SELECT COUNT(*) FROM sys.check_constraints
                WHERE (([parent_object_id] = OBJECT_ID(N'[counterparty].[CompanyPartyAccounts]')
                        AND [name] = N'CK_CompanyPartyAccounts_Roles')
                    OR ([parent_object_id] = OBJECT_ID(N'[counterparty].[OpeningBatchLines]')
                        AND [name] = N'CK_OpeningBatchLines_Identity'))
                  AND [is_disabled] = 0 AND [is_not_trusted] = 0;
                """));
        });
    }

    private static Task<string> RolesCheckAsync(SqlConnection connection, string table, string name) =>
        ScalarAsync<string>(connection, """
            SELECT [definition] FROM sys.check_constraints
            WHERE [parent_object_id] = OBJECT_ID(CONCAT(N'[counterparty].[', @Table, N']')) AND [name] = @Name;
            """, ("@Table", table), ("@Name", name));

    private static async Task MigrateCounterpartyAsync(string connectionString, string? migration)
    {
        var options = new DbContextOptionsBuilder<CounterpartyDbContext>()
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", "counterparty"))
            .Options;
        await using var context = new CounterpartyDbContext(options, new CompanyContext());
        await context.GetService<IMigrator>().MigrateAsync(migration);
    }
}
