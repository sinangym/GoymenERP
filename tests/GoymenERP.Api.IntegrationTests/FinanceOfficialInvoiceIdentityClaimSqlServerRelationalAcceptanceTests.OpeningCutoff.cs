using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 / FNS-D293 for the official invoice file: its invoices obey the opening cut-off and the one
/// document, one debt rule like every other admission. A file is admitted all or nothing. SENTETIK data only.
/// </summary>
public sealed partial class FinanceOfficialInvoiceIdentityClaimSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly FileCutoff = new(2026, 12, 31);
    private static readonly IFinanceOpeningCutoffDateReadPortV1 FileCutoffPort = SyntheticFinanceOpeningCutoffDate.Found(FileCutoff);

    [SqlServerFact]
    public async Task A_file_with_one_opening_number_and_one_early_date_is_refused_whole_naming_each_row()
    {
        await using var run = await Run.StartAsync();
        // The opening line belongs to another Cari: our own sales number is one document company-wide.
        var opening = await run.SeedOpeningLineAsync("SNT-2026 000000201", FileCutoff.AddDays(-20));
        var inOpening = Guid.NewGuid();
        var file = await run.ApproveAsync(Guid.NewGuid(), Csv(
            Row(Guid.NewGuid(), Guid.NewGuid(), 1, "SNT2026000000200", NewEttn(), FileCutoff.AddDays(1)),
            Row(Guid.NewGuid(), inOpening, 1, "SNT2026000000201", EttnA, FileCutoff.AddDays(2)),
            Row(Guid.NewGuid(), inOpening, 2, "SNT2026000000201", EttnA, FileCutoff.AddDays(2)),
            Row(Guid.NewGuid(), Guid.NewGuid(), 1, "SNT2026000000202", EttnB, FileCutoff)));

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var refused = await run.AdmitAsync(file, "file-opening", openingCutoff: FileCutoffPort);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal([new("rows[1].officialNo", "finance_invoice_in_opening"),
                new("rows[3].invoiceDate", "finance_invoice_before_opening_cutoff")], refused.Issues);
            Assert.Null(refused.OpeningCandidates);
        }
        await AssertNothingAdmittedAsync(run, file.BatchId);

        // The opening line is withdrawn by the opening's own step; the early invoice still holds the whole file back.
        await run.ExecuteAsync($"UPDATE finance.OpenItemOpeningBatchLines SET Released = 1 WHERE BatchId = '{opening}'");
        Assert.Equal(new ValidationIssue("rows[3].invoiceDate", "finance_invoice_before_opening_cutoff"),
            Assert.Single((await run.AdmitAsync(file, "file-opening", openingCutoff: FileCutoffPort)).Issues));
        await AssertNothingAdmittedAsync(run, file.BatchId);
    }

    [SqlServerFact]
    public async Task A_file_waits_for_a_documents_lock_and_sees_the_opening_line_or_the_moved_cutoff()
    {
        await using var run = await Run.StartAsync();
        const string number = "SNT2026000000211";
        var resource = FinanceInvoiceDocumentIdentity.Of(Company, receivable: true, Party, number)!.Value.LockResource;
        var file = await run.ApproveAsync(Guid.NewGuid(), Csv(
            Row(Guid.NewGuid(), Guid.NewGuid(), 1, "SNT2026000000210", NewEttn(), FileCutoff.AddDays(1)),
            Row(Guid.NewGuid(), Guid.NewGuid(), 1, number, NewEttn(), FileCutoff.AddDays(1))));

        // Never granted: unavailable, nothing written, the same key is judged again.
        await using (await run.HoldLockAsync(resource))
        {
            var stuck = await run.AdmitAsync(file, "file-race", openingCutoff: FileCutoffPort);
            Assert.Equal(CommandOutcome.Unavailable, stuck.Outcome);
            Assert.Equal(new ValidationIssue("source", "finance_invoice_document_lock_unavailable"), Assert.Single(stuck.Issues));
        }

        // The cut-off is approved between the two reads: the second one, under the locks, decides.
        var moved = await run.AdmitAsync(file, "file-race", openingCutoff: new MovingCutoff(FileCutoff, FileCutoff.AddDays(1)));
        Assert.Equal([new("rows[0].invoiceDate", "finance_invoice_before_opening_cutoff"),
            new("rows[1].invoiceDate", "finance_invoice_before_opening_cutoff")], moved.Issues);

        // The opening side writes the line while the file, already past its first check, waits for that document.
        var holder = await run.HoldLockAsync(resource);
        var save = run.AdmitAsync(file, "file-race", openingCutoff: FileCutoffPort);
        await run.WaitForApplicationLockAsync();
        Assert.False(save.IsCompleted, "The file did not wait for the document's lock.");
        var opening = await run.SeedOpeningLineAsync(number, FileCutoff);
        await holder.DisposeAsync();
        Assert.Equal(new ValidationIssue("rows[1].officialNo", "finance_invoice_in_opening"), Assert.Single((await save).Issues));
        await AssertNothingAdmittedAsync(run, file.BatchId);

        await run.ExecuteAsync($"UPDATE finance.OpenItemOpeningBatchLines SET Released = 1 WHERE BatchId = '{opening}'");
        var answers = await Task.WhenAll(Enumerable.Range(0, 2)
            .Select(_ => run.AdmitAsync(file, "file-race", openingCutoff: FileCutoffPort)));
        Assert.All(answers, answer => Assert.Equal(CommandOutcome.Succeeded, answer.Outcome));
        Assert.Single(answers, answer => !answer.IsReplay);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceBatchId = @id", ("@id", file.BatchId)));
    }

    [SqlServerFact]
    public async Task An_admitted_file_stores_the_invoice_date_and_an_unknown_cutoff_admits_nothing()
    {
        await using var run = await Run.StartAsync();
        var first = Guid.NewGuid();
        var file = await run.ApproveAsync(Guid.NewGuid(), Csv(
            Row(Guid.NewGuid(), first, 1, "SNT2026000000220", EttnA, FileCutoff.AddDays(1)),
            Row(Guid.NewGuid(), first, 2, "SNT2026000000220", EttnA, FileCutoff.AddDays(1)),
            Row(Guid.NewGuid(), Guid.NewGuid(), 1, "SNT2026000000221", EttnB, FileCutoff.AddDays(5))));

        foreach (var (status, outcome, code) in new[]
                 {
                     (FinanceOpeningCutoffDateStatusV1.NotConfigured, CommandOutcome.ValidationFailed, "finance_invoice_opening_cutoff_not_configured"),
                     (FinanceOpeningCutoffDateStatusV1.Unavailable, CommandOutcome.Unavailable, "finance_invoice_opening_cutoff_unavailable"),
                 })
        {
            var refused = await run.AdmitAsync(file, "file-dates", openingCutoff: SyntheticFinanceOpeningCutoffDate.Answer(status));
            Assert.Equal((outcome, code), (refused.Outcome, Assert.Single(refused.Issues).Code));
        }
        await AssertNothingAdmittedAsync(run, file.BatchId);

        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(file, "file-dates", openingCutoff: FileCutoffPort)).Outcome);
        Assert.Equal("2027-01-01|2027-01-01|2027-01-05", await run.ScalarAsync<string>(
            "SELECT STRING_AGG(CONVERT(char(10), EconomicDate, 23), '|') WITHIN GROUP (ORDER BY EconomicDate) "
            + "FROM finance.OpenItems WHERE SourceBatchId = @id", ("@id", file.BatchId)));
        // A replay is the stored answer even when the cut-off is no longer readable.
        Assert.True((await run.AdmitAsync(file, "file-dates",
            openingCutoff: SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.Unavailable))).IsReplay);
    }

    private static string NewEttn() => Guid.NewGuid().ToString("D");

    private static async Task AssertNothingAdmittedAsync(Run run, Guid batchId)
    {
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceBatchId = @id", ("@id", batchId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", batchId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OfficialInvoiceIdentityClaims WHERE HolderBatchId = @id", ("@id", batchId)));
    }

    /// <summary>SENTETIK: the cut-off day approved between the admission's two reads.</summary>
    private sealed class MovingCutoff(DateOnly first, DateOnly then) : IFinanceOpeningCutoffDateReadPortV1
    {
        private int reads;

        public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken ct = default) =>
            Task.FromResult(new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.Found, reads++ == 0 ? first : then, null));
    }

    private sealed partial class Run
    {
        /// <summary>One live receivable opening line of another SENTETIK Cari.</summary>
        public async Task<Guid> SeedOpeningLineAsync(string number, DateOnly date)
        {
            var batchId = Guid.NewGuid();
            await using var db = Context();
            db.OpenItemOpeningBatches.Add(new FinanceOpenItemOpeningBatchRow
            {
                CompanyId = Company, Id = batchId, TemplateKind = 1, Status = 1, FileName = "SENTETIK-acilis.csv",
                ContentSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(batchId.ToByteArray())),
                LineCount = 1, SubmittedBy = "SENTETIK-opening", SubmittedAtUtc = DateTimeOffset.UtcNow, Version = 1,
                CorrelationId = "SENTETIK-opening",
            });
            db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
            {
                CompanyId = Company, BatchId = batchId, LineNumber = 2, SourceSystem = "MIKRO", SourceId = $"SENTETIK-{batchId:N}",
                PartyCodeAsWritten = "120.01.SNT002", PartyCode = "CAR-SNT002", LegalName = "SENTETIK BETA", PartyId = Guid.NewGuid(),
                CompanyAccountId = Guid.NewGuid(), ItemKind = "Fatura", OpenItemSourceKind = FinanceOpenItemSourceKinds.OpeningReceivableInvoice,
                DocumentNumber = number, DocumentDate = date, CurrencyId = Currency, CurrencyCode = "TRY", OriginalAmountText = "1200.00",
                OutstandingAmountText = "1200.00", OpenItemId = Guid.NewGuid(),
            });
            await db.SaveChangesAsync();
            return batchId;
        }

        /// <summary>Another session holding <paramref name="resource"/> until disposed.</summary>
        public async Task<IAsyncDisposable> HoldLockAsync(string resource)
        {
            var connection = new SqlConnection(Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            var transaction = (SqlTransaction)await connection.BeginTransactionAsync();
            await using var command = new SqlCommand("DECLARE @r int; EXEC @r = sp_getapplock @Resource = @resource, "
                + "@LockMode = N'Exclusive', @LockOwner = N'Transaction', @LockTimeout = 5000; SELECT @r;", connection, transaction);
            command.Parameters.AddWithValue("@resource", resource);
            Assert.True((int)(await command.ExecuteScalarAsync())! >= 0, "The SENTETIK holder did not get the lock.");
            return new LockHolder(connection, transaction);
        }

        /// <summary>Returns once a session of this test's database is waiting for an application lock.</summary>
        public async Task WaitForApplicationLockAsync()
        {
            for (var round = 0; round < 100; round++)
            {
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
                        + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()") > 0) return;
                await Task.Delay(100);
            }

            Assert.Fail("No session waited for the document's lock.");
        }

        private sealed class LockHolder(SqlConnection connection, SqlTransaction transaction) : IAsyncDisposable
        {
            public async ValueTask DisposeAsync()
            {
                await transaction.CommitAsync();
                await transaction.DisposeAsync();
                await connection.DisposeAsync();
            }
        }
    }
}
