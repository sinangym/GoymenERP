using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D293: one invoice document is one debt, whichever way it came in and whatever dates the two records
/// carry. Admission compares the document (company, side, issuer, number) with the live opening lines, once before the save
/// and again under the document's lock; there is no way past it. SENTETIK numbers, Cari and amounts only.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task An_invoice_after_the_cutoff_with_an_opening_lines_number_is_refused_with_that_line_until_the_line_is_withdrawn()
    {
        await using var run = await Run.StartAsync();
        var batch = await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningPayableInvoice,
            (2, "SNT-2026/0005", Cutoff.AddDays(-1), "120000.00", "120000.00"));
        var invoice = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "120000.00"))
            with { DocumentDate = Cutoff.AddDays(3), SourceDocumentNo = " snt 2026/0005 " };

        // The same request again (a replay, a double click) is judged the same way: never a second answer, never a debt.
        for (var attempt = 0; attempt < 2; attempt++)
        {
            var refused = await run.AdmitAsync(CompanyA, "one-document", invoice, openingCutoff: FoundCutoff);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal(("sourceDocumentNo", "finance_invoice_in_opening"), Single(refused.Issues));
            var line = Assert.Single(refused.OpeningCandidates!);
            Assert.Equal((batch, 2, "SNT-2026/0005"), (line.BatchId, line.LineNumber, line.DocumentNumber));
        }

        // Only the number decides: the same amount after the cut-off is another invoice, and so is a number that differs by a
        // leading zero or a slash.
        foreach (var (number, key) in new[] { ("SNT-2026/0006", "other"), ("SNT-2026/00005", "zero"), ("SNT-20260005", "slash") })
            Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "one-document-" + key,
                Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "120000.00"))
                    with { DocumentDate = Cutoff.AddDays(3), SourceDocumentNo = number }, openingCutoff: FoundCutoff)).Outcome);
        // The other side with that number is another document too: our own sales invoice.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "one-document-side",
            OfficialInvoice("SNT-2026/0005", Cutoff.AddDays(3), "120000.00"), openingCutoff: FoundCutoff)).Outcome);

        await using var db = run.EconomicDateContext();
        Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == invoice.InvoiceId));
        Assert.Equal(1, await db.OpenItemOpeningBatchLines.CountAsync(line => line.BatchId == batch && !line.Released));
        // Withdrawn by the opening's own approved step (not by admission): nothing of the refusal was recorded, the same key passes.
        await run.ExecuteAsync($"UPDATE finance.OpenItemOpeningBatchLines SET Released = 1 WHERE BatchId = '{batch}'");
        Assert.Equal((CommandOutcome.Succeeded, false), Outcome(await run.AdmitAsync(CompanyA, "one-document", invoice, openingCutoff: FoundCutoff)));
        Assert.Equal((CommandOutcome.Succeeded, true), Outcome(await run.AdmitAsync(CompanyA, "one-document", invoice, openingCutoff: FoundCutoff)));
        Assert.Equal(1, await db.OpenItems.CountAsync(item => item.SourceId == invoice.InvoiceId));
    }

    [SqlServerFact]
    public async Task An_opening_line_stored_while_the_same_invoice_is_being_saved_is_seen_under_the_documents_lock()
    {
        await using var run = await Run.StartAsync();
        var number = "SNT2027000000905";
        var resource = FinanceInvoiceDocumentIdentity.Of(CompanyA, receivable: true, Party, number)!.Value.LockResource;
        var invoice = OfficialInvoice(number, Cutoff.AddDays(2), "120000.00");

        // The opening side holds the document while it writes its line; the admission has already passed its first check.
        var opening = await run.HoldCutoffLockAsync(resource, "Exclusive");
        var save = run.AdmitAsync(CompanyA, "race", invoice, openingCutoff: FoundCutoff);
        await run.WaitForDocumentLockAsync();
        Assert.False(save.IsCompleted, "The admission did not wait for the document's lock.");
        // Another document is not held up by it.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "race-other",
            OfficialInvoice("SNT2027000000906", Cutoff.AddDays(2), "120000.00"), openingCutoff: FoundCutoff)).Outcome);
        await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningReceivableInvoice, (2, number, Cutoff, "120000.00", "120000.00"));
        await opening.DisposeAsync();

        var refused = await save;
        Assert.Equal(("officialInvoiceNo", "finance_invoice_in_opening"), Single(refused.Issues));
        await using var db = run.EconomicDateContext();
        Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == invoice.InvoiceId));
        Assert.Equal(0, await db.OpenItemSourceBatches.CountAsync(receipt => receipt.Id == invoice.AdmissionId));
        Assert.Equal(0, await db.OfficialInvoiceIdentityClaims.CountAsync(claim => claim.HolderSourceDocumentId == invoice.InvoiceId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id",
            ("@id", invoice.AdmissionId.ToString("D"))));

        // Never granted: unavailable, nothing written, and the same request passes once the document is free.
        var stuck = OfficialInvoice("SNT2027000000907", Cutoff.AddDays(2), "10.00");
        await using (await run.HoldCutoffLockAsync(
                         FinanceInvoiceDocumentIdentity.Of(CompanyA, true, Party, "SNT2027000000907")!.Value.LockResource, "Exclusive"))
        {
            var unavailable = await run.AdmitAsync(CompanyA, "race-stuck", stuck, openingCutoff: FoundCutoff);
            Assert.Equal(CommandOutcome.Unavailable, unavailable.Outcome);
            Assert.Equal(("officialInvoiceNo", "finance_invoice_document_lock_unavailable"), Single(unavailable.Issues));
        }

        Assert.Equal((CommandOutcome.Succeeded, false), Outcome(await run.AdmitAsync(CompanyA, "race-stuck", stuck, openingCutoff: FoundCutoff)));
    }

    [SqlServerFact]
    public async Task A_cutoff_day_that_moves_while_the_invoice_is_being_saved_is_read_again_and_two_equal_requests_make_one_debt()
    {
        await using var run = await Run.StartAsync();
        // The first check still sees the old day; the one in the save sees the day approved meanwhile.
        var invoice = OfficialInvoice("SNT2026000000911", Cutoff, "50.00");
        var moved = await run.AdmitAsync(CompanyA, "moved", invoice, openingCutoff: new MovingCutoff(Cutoff.AddDays(-1), Cutoff));
        Assert.Equal(("documentDate", "finance_invoice_before_opening_cutoff"), Single(moved.Issues));
        await using var db = run.EconomicDateContext();
        Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == invoice.InvoiceId));

        var twice = OfficialInvoice("SNT2027000000912", Cutoff.AddDays(1), "120000.00");
        var answers = await Task.WhenAll(Enumerable.Range(0, 2).Select(_ => run.AdmitAsync(CompanyA, "twice", twice, openingCutoff: FoundCutoff)));
        Assert.All(answers, answer => Assert.Equal(CommandOutcome.Succeeded, answer.Outcome));
        Assert.Single(answers, answer => !answer.IsReplay);
        Assert.Equal(1, await db.OpenItems.CountAsync(item => item.SourceId == twice.InvoiceId));
    }

    private static (CommandOutcome Outcome, bool IsReplay) Outcome(FinanceOpenItemAdmissionResult result) => (result.Outcome, result.IsReplay);

    /// <summary>SENTETIK: the cut-off day approved between the admission's two reads.</summary>
    private sealed class MovingCutoff(DateOnly first, DateOnly then) : IFinanceOpeningCutoffDateReadPortV1
    {
        private int reads;

        public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken ct = default) =>
            Task.FromResult(new FinanceOpeningCutoffDateAnswerV1(FinanceOpeningCutoffDateStatusV1.Found, reads++ == 0 ? first : then, null));
    }

    private sealed partial class Run
    {
        /// <summary>Returns once a session of this test's database is waiting for an application lock.</summary>
        public async Task WaitForDocumentLockAsync()
        {
            for (var round = 0; round < 100; round++)
            {
                if (await ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
                        + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()") > 0) return;
                await Task.Delay(100);
            }

            Assert.Fail("No session waited for the document's lock.");
        }
    }
}
