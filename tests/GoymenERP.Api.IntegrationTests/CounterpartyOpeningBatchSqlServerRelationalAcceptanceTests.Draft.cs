using GoymenERP.Modules.Counterparty.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// KIM-D127 / KIM-D63: a cari the opening file opens without what an official document needs (an
    /// address) stays a draft; one with its identity and address opens active. Synthetic isolated SQL only.
    /// </summary>
    [SqlServerFact]
    public async Task An_opening_file_cari_without_an_address_opens_as_a_draft_and_a_complete_one_opens_active()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            var file = Csv(
                "STOKERP,T-1,,Company,SENTETIK TAM YABANCI GMBH,,,,DE,DE987654321,Customer,billing,SENTETIK Str. 1,,Mitte,Berlin,10115,DE,,",
                "STOKERP,T-2,,Company,SENTETIK ADRESSIZ GMBH,,,,AT,ATU12345678,Customer,,,,,,,,,");
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-taslak.csv", file, default);
                Assert.Empty(preview.Issues);
                submitted = (await scope.Service.SubmitAsync("SENTETIK-taslak.csv", file, preview.ContentSha256,
                    Metadata(Preparer, "draft-submit"), default)).View;
            }
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var approved = await scope.Service.DecideAsync(submitted.BatchId,
                    new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), Metadata(Approver, "draft-approve"), default);
                Assert.Equal((2, 2), (approved.Result.AppliedLines, approved.Result.TotalLines));
            }
            Assert.Equal(0, await ScalarAsync<int>(connection,
                "SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE LegalName = N'SENTETIK TAM YABANCI GMBH'"));
            // The draft keeps its draft state until the separate, permissioned activation (an address entered later does not end it).
            Assert.Equal(1, await ScalarAsync<int>(connection,
                "SELECT CONVERT(int, IsDraft) FROM counterparty.Parties WHERE LegalName = N'SENTETIK ADRESSIZ GMBH'"));
        });
    }
}
