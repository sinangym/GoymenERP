using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    private static readonly Guid PurchaseCodeHolder = Guid.Parse("72000000-0000-0000-0000-000000000006");

    /// <summary>
    /// KIM-D92/KIM-D101/KIM-D103 (Sinan, 2026-12-04): a line's role picks the account field of its code. A Customer line and
    /// a Supplier line of one tax number give the sales and the purchase code; one line with both roles gives both fields its
    /// one code; a Tolling line names its direction (Customer and/or Supplier) and its code follows it; a line with Tolling
    /// alone is refused, and a line naming the removed Service role is refused as an invalid role (KIM-D114); a mapped account gains the purchase code while its blank sales code stays
    /// blank; a second, different code for a field is recorded on the source alone with a warning. A code another account
    /// holds in its purchase field is refused for a Customer line, and one code in two groups of the file is refused.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_writes_each_lines_Mikro_code_into_the_field_of_its_role_and_keeps_both_fields_unique()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            await ExecuteAsync(connection, """
                INSERT INTO [counterparty].[Parties]
                    ([Id], [Code], [Kind], [LegalName], [TradeName], [TaxIdentityNumber], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                VALUES (@Holder, N'CAR-990301', N'LegalEntity', N'SENTETIK ALIS KODU SAHIBI', NULL, NULL, 1, 1, @Now, @Now);
                INSERT INTO [counterparty].[CompanyPartyAccounts]
                    ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [ExternalPurchaseIntegrationCode], [IsActive],
                     [Version], [CreatedAtUtc], [UpdatedAtUtc])
                VALUES (NEWID(), @CompanyA, @Holder, 2, NULL, N'320.DB', 1, 1, @Now, @Now);
                """,
                ("@Holder", PurchaseCodeHolder), ("@CompanyA", TestCompanyIds.CompanyA),
                ("@Now", new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero)));

            await using (var scope = Service(factory, Preparer))
            {
                var refused = await scope.Service.PreviewAsync("SENTETIK-mikro-hatali.csv", Csv(
                    "MIKRO,X-1,320.DB,Person,SENTETIK CAPRAZ,,,,,,Customer,,,,,,,,,",
                    "MIKRO,X-2,ORTAK,Person,SENTETIK ORTAK BIR,,,,,,Customer,,,,,,,,,",
                    "MIKRO,X-3,ORTAK,Person,SENTETIK ORTAK IKI,,,,,,Supplier,,,,,,,,,",
                    "MIKRO,X-4,,Person,SENTETIK YALNIZ FASON,,,,,,Tolling,,,,,,,,,",
                    "MIKRO,X-5,FSN.H,Person,SENTETIK HIZMET ALINAN,,,,,,Service|Supplier,,,,,,,,,"), default);
                Assert.Equal([
                        (2, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeTaken),
                        (4, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeConflict),
                        (5, "roles", CounterpartyOpeningBatchCodesV1.DirectionRoleRequired),
                        (6, "roles", CounterpartyOpeningBatchCodesV1.RolesInvalid)],
                    refused.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            }

            var file = Csv(
                "MIKRO,K-1,120.A,Company,SENTETIK IKI KODLU A.S.,,4567890128,,,,Customer,,,,,,,,,",
                "MIKRO,K-2,320.A,Company,SENTETIK IKI KODLU A.S.,,4567890128,,,,Supplier,,,,,,,,,",
                "MIKRO,K-3,100.B,Person,SENTETIK TEK KODLU,,,,,,Customer|Supplier,,,,,,,,,",
                "MIKRO,K-4,FSN.S,Person,SENTETIK FASONCU,,,,,,Tolling|Supplier,,,,,,,,,",
                "MIKRO,K-5,320.M,Company,SENTETIK ESKI MUSTERI A.S.,,1234567890,,,,Supplier,,,,,,,,,",
                "MIKRO,K-6,120.F,Person,SENTETIK FASON MUSTERISI,,,,,,Tolling|Customer,,,,,,,,,",
                "MIKRO,K-7,120.Z,Company,SENTETIK IKI KODLU A.S.,,4567890128,,,,Customer,,,,,,,,,");
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-mikro.csv", file, default);
                Assert.Empty(preview.Issues);
                Assert.Equal([(8, "integrationCode")], preview.Warnings
                    .Where(warning => warning.Code == CounterpartyOpeningBatchCodesV1.IntegrationCodeNotKept)
                    .Select(warning => (warning.LineNumber, warning.Field)));
                submitted = (await scope.Service.SubmitAsync("SENTETIK-mikro.csv", file, preview.ContentSha256,
                    Metadata(Preparer, "mikro-submit"), default)).View;
            }

            await using (var scope = Service(factory, Approver, approves: true))
            {
                var approved = await scope.Service.DecideAsync(submitted.BatchId,
                    new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null),
                    Metadata(Approver, "mikro-approve"), default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Approved, 7, 7),
                    (approved.Result.Batch.Status, approved.Result.AppliedLines, approved.Result.TotalLines));
            }

            async Task<string> CodesAsync(string legalName) => await ScalarAsync<string>(connection, """
                SELECT CONCAT(ISNULL(a.ExternalIntegrationCode, N'-'), N'/', ISNULL(a.ExternalPurchaseIntegrationCode, N'-'))
                FROM counterparty.CompanyPartyAccounts a JOIN counterparty.Parties p ON p.Id = a.PartyId
                WHERE p.LegalName = @name AND a.CompanyId = @company
                """, ("@name", legalName), ("@company", TestCompanyIds.CompanyA));
            Assert.Equal("120.A/320.A", await CodesAsync("SENTETIK IKI KODLU A.S."));
            Assert.Equal("100.B/100.B", await CodesAsync("SENTETIK TEK KODLU"));
            Assert.Equal("-/FSN.S", await CodesAsync("SENTETIK FASONCU"));
            Assert.Equal("-/320.M", await CodesAsync("SENTETIK ESKI MUSTERI A.S."));
            Assert.Equal("120.F/-", await CodesAsync("SENTETIK FASON MUSTERISI"));
            // Every source record keeps the file's code, also the one no field took.
            Assert.Equal("120.Z", await ScalarAsync<string>(connection,
                "SELECT IntegrationCode FROM counterparty.PartySourceIdentities WHERE SourceId = N'K-7'"));
        });
    }

    /// <summary>
    /// KIM-D103 (Sinan, 2026-12-04): a stored line carrying Tolling without Customer or Supplier (as a line stored
    /// before the rule could) is not applied: the approval is stale with that line and opens nothing. With its direction
    /// back, the same batch is approved.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_never_applies_a_stored_line_with_tolling_alone()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            var file = Csv(
                "MIKRO,Y-1,120.Y,Person,SENTETIK YONLU MUSTERI,,,,,,Customer,,,,,,,,,",
                "MIKRO,Y-2,FSN.Y,Person,SENTETIK YONLU FASON,,,,,,Tolling|Customer,,,,,,,,,");
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-yon.csv", file, default);
                Assert.Empty(preview.Issues);
                submitted = (await scope.Service.SubmitAsync("SENTETIK-yon.csv", file, preview.ContentSha256,
                    Metadata(Preparer, "direction-submit"), default)).View;
            }

            var parties = await CountAsync(connection, "counterparty.Parties");
            await ExecuteAsync(connection, "UPDATE counterparty.OpeningBatchLines SET Roles = 4 WHERE SourceId = N'Y-2'");
            var approve = new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var stale = await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "direction-approve"), default));
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.Stale), Problem(stale));
                Assert.Equal([(3, CounterpartyOpeningBatchCodesV1.DirectionRoleRequired)],
                    stale.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            }

            Assert.Equal((parties, 0), (await CountAsync(connection, "counterparty.Parties"),
                await CountAsync(connection, "counterparty.PartySourceIdentities")));

            await ExecuteAsync(connection, "UPDATE counterparty.OpeningBatchLines SET Roles = 5 WHERE SourceId = N'Y-2'");
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var approved = await scope.Service.DecideAsync(submitted.BatchId, approve,
                    Metadata(Approver, "direction-approve-again"), default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Approved, 2, 2),
                    (approved.Result.Batch.Status, approved.Result.AppliedLines, approved.Result.TotalLines));
            }

            Assert.Equal(5, await ScalarAsync<int>(connection, """
                SELECT a.Roles FROM counterparty.CompanyPartyAccounts a JOIN counterparty.Parties p ON p.Id = a.PartyId
                WHERE p.LegalName = N'SENTETIK YONLU FASON' AND a.CompanyId = @company
                """, ("@company", TestCompanyIds.CompanyA)));
        });
    }

    /// <summary>
    /// KIM-D102 (Sinan, 2026-12-04): the migration moves each stored code by the role rule of the opening file. A Customer
    /// keeps it as the sales code; a Supplier has it moved to the purchase code; an account with both roles holds it in both
    /// fields; an account with neither role (also one with no role bit) keeps it as the sales code, and an account without a
    /// code is not touched. Only a moved account gets a new version, and a second run changes nothing.
    /// </summary>
    [SqlServerFact]
    public async Task The_purchase_integration_code_migration_moves_each_stored_code_by_the_role_rule()
    {
        await WithDatabaseAsync(async (_, connection) =>
        {
            (string Label, string? Code, int Roles)[] accounts =
            [
                ("120.MC", "120.MC", 1), ("320.MS", "320.MS", 2), ("100.MCS", "100.MCS", 3), ("FSN.MT", "FSN.MT", 4),
                ("320.MTS", "320.MTS", 6), ("120.MFC", "120.MFC", 5), ("RL.M0", "RL.M0", 0), ("KODSUZ", null, 2),
            ];
            for (var index = 0; index < accounts.Length; index++)
            {
                var (label, code, roles) = accounts[index];
                await ExecuteAsync(connection, """
                    DECLARE @Party uniqueidentifier = NEWID();
                    INSERT INTO [counterparty].[Parties]
                        ([Id], [Code], [Kind], [LegalName], [TradeName], [TaxIdentityNumber], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES (@Party, @PartyCode, N'LegalEntity', CONCAT(N'SENTETIK GERI DOLDURMA ', @Label), NULL, NULL, 1, 1, @Now, @Now);
                    INSERT INTO [counterparty].[CompanyPartyAccounts]
                        ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [ExternalPurchaseIntegrationCode], [IsActive],
                         [Version], [CreatedAtUtc], [UpdatedAtUtc])
                    VALUES (NEWID(), @CompanyA, @Party, @Roles, @Code, NULL, 1, 7, @Now, @Now);
                    """,
                    ("@PartyCode", $"CAR-{990001 + index:D6}"), ("@Label", label), ("@Code", (object?)code ?? DBNull.Value),
                    ("@Roles", roles),
                    ("@CompanyA", TestCompanyIds.CompanyA),
                    ("@Now", new DateTimeOffset(2026, 12, 4, 8, 0, 0, TimeSpan.Zero)));
            }

            var move = Assert.IsType<SqlOperation>(new AddCompanyPartyAccountPurchaseIntegrationCode().UpOperations[2]).Sql;
            async Task<string> StateAsync(string label) => await ScalarAsync<string>(connection, """
                SELECT CONCAT(ISNULL(a.ExternalIntegrationCode, N'-'), N'/', ISNULL(a.ExternalPurchaseIntegrationCode, N'-'), N' v', a.Version)
                FROM counterparty.CompanyPartyAccounts a JOIN counterparty.Parties p ON p.Id = a.PartyId
                WHERE p.LegalName = CONCAT(N'SENTETIK GERI DOLDURMA ', @label)
                """, ("@label", label));

            for (var run = 0; run < 2; run++)
            {
                await ExecuteAsync(connection, move);
                Assert.Equal("120.MC/- v7", await StateAsync("120.MC"));
                Assert.Equal("-/320.MS v8", await StateAsync("320.MS"));
                Assert.Equal("100.MCS/100.MCS v8", await StateAsync("100.MCS"));
                Assert.Equal("FSN.MT/- v7", await StateAsync("FSN.MT"));
                Assert.Equal("-/320.MTS v8", await StateAsync("320.MTS"));
                Assert.Equal("120.MFC/- v7", await StateAsync("120.MFC"));
                Assert.Equal("RL.M0/- v7", await StateAsync("RL.M0"));
                Assert.Equal("-/- v7", await StateAsync("KODSUZ"));
            }
        });
    }
}
