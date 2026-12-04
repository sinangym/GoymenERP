using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class CounterpartyOpeningBatchSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// KIM-D81: a placeholder foreign number is stored as blank with a warning, and the card opens with its country alone.
    /// KIM-D79: a line giving a VKN/TCKN and a foreign identity is refused in the preview; a stored line that holds both
    /// (as a line stored before the rule could) makes the approval stale and opens nothing, and a stored placeholder number
    /// (stored before KIM-D81) still gives the card its country alone.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_takes_a_placeholder_foreign_number_as_blank_and_never_applies_a_line_with_both_tax_identity_kinds()
    {
        await WithDatabaseAsync(async (factory, connection) =>
        {
            await SeedAsync(connection);
            await using (var scope = Service(factory, Preparer))
            {
                var mixed = await scope.Service.PreviewAsync("SENTETIK-kimlik-turu.csv", Csv(
                    "STOKERP,K-1,,Company,SENTETIK INGILIZ YER TUTUCU,,,,GB,1111111111,Customer,,,,,,,,,",
                    "STOKERP,K-2,,Company,SENTETIK IKI KIMLIK,,4567890128,,DE,,Customer,,,,,,,,,",
                    "STOKERP,K-3,,Company,SENTETIK VKN YER TUTUCU,,1111111111,,GB,,Customer,,,,,,,,,"), default);
                // A placeholder VKN is its own issue only: blanking it leaves the foreign identity.
                Assert.Equal([
                        (3, "foreignCountryCode", CounterpartyOpeningBatchCodesV1.TaxIdentityKindConflict),
                        (4, "taxId", CounterpartyOpeningBatchCodesV1.TaxIdentityPlaceholder)],
                    mixed.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
                Assert.Equal([(2, "foreignTaxNumber", CounterpartyOpeningBatchCodesV1.ForeignTaxNumberPlaceholderIgnored)],
                    mixed.Warnings.Select(warning => (warning.LineNumber, warning.Field, warning.Code)));
            }

            var file = Csv(
                "STOKERP,P-1,,Company,SENTETIK INGILIZ LTD,,,,GB,2222222222,Customer,,,,,,,,,",
                "STOKERP,P-2,,Company,SENTETIK FRANSIZ SARL,,,,FR,,Customer,,,,,,,,,");
            CounterpartyOpeningBatchViewV1 submitted;
            await using (var scope = Service(factory, Preparer))
            {
                var preview = await scope.Service.PreviewAsync("SENTETIK-yer-tutucu.csv", file, default);
                Assert.Empty(preview.Issues);
                submitted = (await scope.Service.SubmitAsync("SENTETIK-yer-tutucu.csv", file, preview.ContentSha256,
                    Metadata(Preparer, "placeholder-submit"), default)).View;
            }

            // The placeholder is never stored; the line keeps its country and the warning.
            Assert.Equal(1, await ScalarAsync<int>(connection, """
                SELECT COUNT(*) FROM counterparty.OpeningBatchLines
                WHERE SourceId = N'P-1' AND ForeignTaxCountryCode = 'GB' AND ForeignTaxNumber IS NULL
                """));
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var lines = await scope.Service.ReadLinesAsync(submitted.BatchId, forDecision: true, 0, 10, default);
                Assert.Equal([CounterpartyOpeningBatchCodesV1.ForeignTaxNumberPlaceholderIgnored], lines.Items[0].Warnings);
                Assert.Empty(lines.Items[1].Warnings);
            }

            // A stored line holding both kinds is not applied: the approval is stale with that line and opens nothing.
            await ExecuteAsync(connection,
                "UPDATE counterparty.OpeningBatchLines SET TaxIdentityNumber = '4567890128' WHERE SourceId = N'P-2'");
            var approve = new DecideCounterpartyOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var stale = await Assert.ThrowsAsync<CounterpartyOpeningBatchException>(
                    () => scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "kind-approve"), default));
                Assert.Equal((409, CounterpartyOpeningBatchCodesV1.Stale), Problem(stale));
                Assert.Equal([(3, CounterpartyOpeningBatchCodesV1.TaxIdentityKindConflict)],
                    stale.Issues.Select(issue => (issue.LineNumber, issue.Code)));
            }

            Assert.Equal((3, 0), (await CountAsync(connection, "counterparty.Parties"),
                await CountAsync(connection, "counterparty.PartySourceIdentities")));

            // A placeholder stored before KIM-D81 still gives the card its country alone.
            await ExecuteAsync(connection, """
                UPDATE counterparty.OpeningBatchLines SET TaxIdentityNumber = NULL WHERE SourceId = N'P-2';
                UPDATE counterparty.OpeningBatchLines SET ForeignTaxNumber = '1111111111' WHERE SourceId = N'P-1';
                """);
            await using (var scope = Service(factory, Approver, approves: true))
            {
                var approved = await scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(Approver, "placeholder-approve"),
                    default);
                Assert.Equal((CounterpartyOpeningBatchStatusesV1.Approved, 2, 2),
                    (approved.Result.Batch.Status, approved.Result.AppliedLines, approved.Result.TotalLines));
            }

            Assert.Equal((1, 1, 0), (
                await ScalarAsync<int>(connection, """
                    SELECT COUNT(*) FROM counterparty.Parties
                    WHERE LegalName = N'SENTETIK INGILIZ LTD' AND ForeignTaxCountryCode = 'GB' AND ForeignTaxNumber IS NULL
                      AND TaxIdentityNumber IS NULL
                    """),
                await ScalarAsync<int>(connection, """
                    SELECT COUNT(*) FROM counterparty.Parties
                    WHERE LegalName = N'SENTETIK FRANSIZ SARL' AND ForeignTaxCountryCode = 'FR' AND TaxIdentityNumber IS NULL
                    """),
                await ScalarAsync<int>(connection,
                    "SELECT COUNT(*) FROM counterparty.Parties WHERE ForeignTaxNumber IN ('1111111111', '2222222222', '11111111111')")));
        });
    }
}
