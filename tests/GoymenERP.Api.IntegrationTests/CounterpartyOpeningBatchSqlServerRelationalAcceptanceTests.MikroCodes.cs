using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    private static readonly Guid PurchaseCodeHolder = Guid.Parse("72000000-0000-0000-0000-000000000006");

    /// <summary>
    /// KIM-D92/KIM-D101 (Sinan, 2026-12-04): a line's role picks the account field of its code. A Customer line and a
    /// Supplier line of one tax number give the sales and the purchase code; one line with both roles gives both fields its
    /// one code; a mapped account gains the purchase code while its blank sales code stays blank; a code on a line without
    /// the Customer or Supplier role is recorded on the source alone with a warning. A code another account holds in its
    /// purchase field is refused for a Customer line, and one code in two groups of the file is refused.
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
                    "MIKRO,X-3,ORTAK,Person,SENTETIK ORTAK IKI,,,,,,Supplier,,,,,,,,,"), default);
                Assert.Equal([
                        (2, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeTaken),
                        (4, "integrationCode", CounterpartyOpeningBatchCodesV1.IntegrationCodeConflict)],
                    refused.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            }

            var file = Csv(
                "MIKRO,K-1,120.A,Company,SENTETIK IKI KODLU A.S.,,4567890128,,,,Customer,,,,,,,,,",
                "MIKRO,K-2,320.A,Company,SENTETIK IKI KODLU A.S.,,4567890128,,,,Supplier,,,,,,,,,",
                "MIKRO,K-3,100.B,Person,SENTETIK TEK KODLU,,,,,,Customer|Supplier,,,,,,,,,",
                "MIKRO,K-4,SRV.C,Person,SENTETIK HIZMET,,,,,,Service,,,,,,,,,",
                "MIKRO,K-5,320.M,Company,SENTETIK ESKI MUSTERI A.S.,,1234567890,,,,Supplier,,,,,,,,,");
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-mikro.csv", file, default);
                Assert.Empty(preview.Issues);
                Assert.Equal([(5, "integrationCode")], preview.Warnings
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
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Approved, 5, 5),
                    (approved.Result.Batch.Status, approved.Result.AppliedLines, approved.Result.TotalLines));
            }

            async Task<string> CodesAsync(string legalName) => await ScalarAsync<string>(connection, """
                SELECT CONCAT(ISNULL(a.ExternalIntegrationCode, N'-'), N'/', ISNULL(a.ExternalPurchaseIntegrationCode, N'-'))
                FROM counterparty.CompanyPartyAccounts a JOIN counterparty.Parties p ON p.Id = a.PartyId
                WHERE p.LegalName = @name AND a.CompanyId = @company
                """, ("@name", legalName), ("@company", TestCompanyIds.CompanyA));
            Assert.Equal("120.A/320.A", await CodesAsync("SENTETIK IKI KODLU A.S."));
            Assert.Equal("100.B/100.B", await CodesAsync("SENTETIK TEK KODLU"));
            Assert.Equal("-/-", await CodesAsync("SENTETIK HIZMET"));
            Assert.Equal("-/320.M", await CodesAsync("SENTETIK ESKI MUSTERI A.S."));
            // Every source record keeps the file's code, also the one no field took.
            Assert.Equal("SRV.C", await ScalarAsync<string>(connection,
                "SELECT IntegrationCode FROM counterparty.PartySourceIdentities WHERE SourceId = N'K-4'"));
        });
    }
}
