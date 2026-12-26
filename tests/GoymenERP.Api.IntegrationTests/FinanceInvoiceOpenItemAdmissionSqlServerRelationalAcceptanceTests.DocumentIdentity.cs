using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259: the admission receipt keeps the invoice's document date and its normalised document number; the migration
/// that adds them is not rolled back while a receipt carries either (THROW 52752, forward fix). SENTETIK values only.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_document_identity_migrations_Down_passes_with_bare_receipts_and_refuses_while_a_receipt_carries_its_date_or_number()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddInvoiceAdmissionDocumentIdentity().DownOperations[0]).Sql;
        var bare = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "10.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "identity-bare", bare)).Outcome);
        // A receipt as written before this migration (every new admission now carries its document date).
        await run.ClearDocumentIdentityAsync();
        await run.ExecuteAsync(guard);

        var numbered = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "20.00")) with
        {
            DocumentDate = new DateOnly(2026, 12, 5), SourceDocumentNo = " snt 2026 000000001 ",
        };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "identity-numbered", numbered)).Outcome);
        Assert.Equal("SNT2026000000001", await run.ScalarAsync<string>(
            "SELECT SourceDocumentNo FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", numbered.AdmissionId)));
        Assert.Equal(new DateTime(2026, 12, 5), await run.ScalarAsync<DateTime>(
            "SELECT DocumentDate FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", numbered.AdmissionId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id AND (DocumentDate IS NOT NULL OR SourceDocumentNo IS NOT NULL)",
            ("@id", bare.AdmissionId)));

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52752, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id AND SourceDocumentNo IS NOT NULL",
            ("@id", numbered.AdmissionId)));
    }

    [SqlServerFact]
    public async Task The_opening_lane_reads_the_admitted_live_invoices_and_their_stored_document_date_range()
    {
        await using var run = await Run.StartAsync();
        var early = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "10.00"), Installment(2, "5.00"))
            with { DocumentDate = new DateOnly(2027, 1, 3) };
        var late = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "20.00"))
            with { DocumentDate = new DateOnly(2027, 2, 14), SourceDocumentNo = "SNT-P-1" };
        var legacy = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "30.00"));
        foreach (var (invoice, key) in new[] { (early, "dependent-early"), (late, "dependent-late"), (legacy, "dependent-legacy") })
            Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, key, invoice)).Outcome);
        // A receipt written before its document date was kept (SENTETIK): counted, but not in the range.
        await run.ExecuteAsync($"UPDATE finance.OpenItemSourceBatches SET DocumentDate = NULL WHERE Id = '{legacy.AdmissionId:D}'");

        var company = new CompanyContext();
        company.Set(CompanyA);
        await using var db = run.EconomicDateContext();
        var port = new FinanceOpeningCutoffDependentAcceptanceReadPort(db, company);
        Assert.Equal(new FinanceCutoffDependentAcceptancesV1(true, 3, new DateOnly(2027, 1, 3), new DateOnly(2027, 2, 14)),
            await port.ReadAsync(CompanyA, null));
        Assert.False((await port.ReadAsync(CompanyB, null)).Known);
    }

    private sealed partial class Run
    {
        /// <summary>Makes every admission receipt bare, as written before the document identity migration (SENTETIK).</summary>
        public Task ClearDocumentIdentityAsync() =>
            ExecuteAsync("UPDATE finance.OpenItemSourceBatches SET DocumentDate = NULL, SourceDocumentNo = NULL");

        public async Task ExecuteAsync(string sql)
        {
            await using var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var command = new SqlCommand(sql, connection);
            await command.ExecuteNonQueryAsync();
        }
    }
}
