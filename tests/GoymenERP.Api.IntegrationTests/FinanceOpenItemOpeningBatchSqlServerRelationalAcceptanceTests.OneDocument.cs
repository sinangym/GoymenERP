using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// FNS-D293 end to end: the approved opening file and the producers' invoice meet in either order and the
/// books carry the document's debt once. SENTETIK numbers, Cari and amounts only.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task One_invoice_is_one_debt_of_120000_whichever_of_the_opening_and_the_invoice_comes_first()
    {
        await using var run = await Run.StartAsync();
        var supplier = run.Party("CAR-000931", "SENTETIK TEDARIKCI BIR", purchaseCode: "320.01.SNT931", isSupplier: true);
        var second = run.Party("CAR-000932", "SENTETIK TEDARIKCI IKI", purchaseCode: "320.01.SNT932", isSupplier: true);
        var customer = run.Party("CAR-000933", "SENTETIK MUSTERI", salesCode: "120.01.SNT933", isCustomer: true);
        var other = run.Party("CAR-000934", "SENTETIK BASKA MUSTERI", salesCode: "120.01.SNT934", isCustomer: true);
        var cutoff = SyntheticFinanceOpeningCutoffDate.Found(OpeningCutoff);
        var after = OpeningCutoff.AddDays(4);

        // Opening first: approved and recorded; the supplier's invoice then arrives with a date after the cut-off.
        var opened = await run.SubmitAndApproveAsync(PayablesKind,
            Csv("MIKRO,P-931,320.01.SNT931,Fatura,SNT-931,2026-12-20,,TRY,120000,120000,,"), "one-payable", preview => Assert.Empty(preview.Issues));
        Assert.Equal(1, opened.AppliedLines);
        var refused = await run.AdmitInvoiceAsync(supplier, FinanceInvoiceProducerV1.Purchasing, "one-931", after, "120000",
            sourceDocumentNo: "snt 931", cutoff: cutoff);
        Assert.Equal((CommandOutcome.ValidationFailed, "finance_invoice_in_opening"), (refused.Outcome, Assert.Single(refused.Issues).Code));
        Assert.Equal((opened.Batch.BatchId, 2), (Assert.Single(refused.OpeningCandidates!).BatchId, refused.OpeningCandidates![0].LineNumber));
        Assert.Equal(("120000", 1), await run.DebtAsync(supplier));
        // Another supplier's invoice with that number is another document.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(second, FinanceInvoiceProducerV1.Purchasing, "one-932", after,
            "120000", sourceDocumentNo: "SNT-931", cutoff: cutoff)).Outcome);
        Assert.Equal(("120000", 1), await run.DebtAsync(second));

        // Our own number belongs to one invoice company-wide: also refused when it comes back on another Cari.
        Assert.Equal(1, (await run.SubmitAndApproveAsync(ReceivablesKind,
            Csv("MIKRO,R-933,120.01.SNT933,Fatura,SNT2026000000933,2026-12-20,,TRY,120000,120000,,"), "one-receivable",
            preview => Assert.Empty(preview.Issues))).AppliedLines);
        foreach (var party in new[] { customer, other })
            Assert.Equal("finance_invoice_in_opening", Assert.Single((await run.AdmitInvoiceAsync(party, FinanceInvoiceProducerV1.Sales,
                $"one-933-{party.PartyId:N}", after, "120000", officialNo: "SNT2026000000933", cutoff: cutoff)).Issues).Code);
        Assert.Equal(("120000", 1), await run.DebtAsync(customer));
        Assert.Equal((null, 0), await run.DebtAsync(other));

        // Invoice first: the opening file with the same document is stopped before it is submitted.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(supplier, FinanceInvoiceProducerV1.Purchasing, "one-935", after,
            "120000", sourceDocumentNo: "SNT-935", cutoff: cutoff)).Outcome);
        await using var scope = run.Open(CompanyA, Preparer);
        var preview = await scope.Service.PreviewAsync(PayablesKind, "SENTETIK-tek-borc.csv",
            Csv("MIKRO,P-935,320.01.SNT931,Fatura,snt-935,2026-12-20,,TRY,120000,120000,,"), default);
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.Equal(2, (await run.DebtAsync(supplier)).Count);
        // Another supplier's equal number is another document: its opening line passes.
        Assert.Empty((await scope.Service.PreviewAsync(PayablesKind, "SENTETIK-baska-tedarikci.csv",
            Csv("MIKRO,P-936,320.01.SNT932,Fatura,SNT-935,2026-12-20,,TRY,120000,120000,,"), default)).Issues);
    }

    [SqlServerFact]
    public async Task Our_own_number_admitted_on_one_customer_never_opens_a_second_debt_on_another_until_that_invoice_is_cancelled()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000941", "SENTETIK MUSTERI A", salesCode: "120.01.SNT941", isCustomer: true);
        var other = run.Party("CAR-000942", "SENTETIK MUSTERI B", salesCode: "120.01.SNT942", isCustomer: true);
        var cutoff = SyntheticFinanceOpeningCutoffDate.Found(OpeningCutoff);
        var after = OpeningCutoff.AddDays(4);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, "own-941", after,
            "120000", officialNo: "SNT2026000000941", cutoff: cutoff)).Outcome);

        // The opening file writes the same document on another customer, in another spelling: it is stopped, nothing is stored.
        var file = Csv("MIKRO,R-942,120.01.SNT942,Fatura,snt-2026 000000941,2026-12-20,,TRY,120000,120000,,");
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-baska-cari.csv", file, default);
            Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
                preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal((422, FinanceOpenItemOpeningBatchCodesV1.HasIssues), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.SubmitAsync(ReceivablesKind, "SENTETIK-baska-cari.csv", file, preview.ContentSha256, scope.Context,
                    Key("own-942"), default))));
        }

        Assert.Equal(("120000", 1), await run.DebtAsync(customer));
        Assert.Equal((null, 0), await run.DebtAsync(other));

        // As at admission, a cancelled invoice's number is free again: the opening line passes and is the only debt.
        await run.CancelAdmittedAsync(customer);
        Assert.Equal(1, (await run.SubmitAndApproveAsync(ReceivablesKind, file, "own-free", preview => Assert.Empty(preview.Issues))).AppliedLines);
        Assert.Equal((null, 0), await run.DebtAsync(customer));
        Assert.Equal(("120000", 1), await run.DebtAsync(other));
    }

    [SqlServerFact]
    public async Task One_sales_number_on_two_customers_is_refused_on_both_lines_and_against_every_earlier_opening_file()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000951", "SENTETIK MUSTERI A", salesCode: "120.01.SNT951", isCustomer: true);
        run.Party("CAR-000952", "SENTETIK MUSTERI B", salesCode: "120.01.SNT952", isCustomer: true);
        run.Party("CAR-000953", "SENTETIK TEDARIKCI A", purchaseCode: "320.01.SNT953", isSupplier: true);
        run.Party("CAR-000954", "SENTETIK TEDARIKCI B", purchaseCode: "320.01.SNT954", isSupplier: true);
        const string onA = "MIKRO,R-951,120.01.SNT951,Fatura,SNT2026-951,2026-12-20,,TRY,100,100,,";
        const string onB = "MIKRO,R-952,120.01.SNT952,Fatura,snt2026 951,2026-12-20,,TRY,100,100,,";
        await using var scope = run.Open(CompanyA, Preparer);

        // One file: both lines are named, each with the other customer and line; neither is chosen for the user.
        Assert.Equal([
                (2, FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty, 3, "CAR-000952 SENTETIK MUSTERI B"),
                (3, FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty, 2, "CAR-000951 SENTETIK MUSTERI A"),
            ], (await PreviewAsync(ReceivablesKind, onA, onB)).Select(issue => (issue.LineNumber, issue.Code, issue.OtherLineNumber, issue.OtherParty)));
        // As before on one customer: a second line of the same number (an instalment) is refused, now in any spelling.
        Assert.Equal([(3, FinanceOpenItemOpeningBatchCodesV1.DocumentDuplicate, null, null)], (await PreviewAsync(ReceivablesKind,
                "MIKRO,R-1,120.01.SNT951,Fatura,SNT-1,2026-12-20,2027-01-20,TRY,50,50,,",
                "MIKRO,R-2,120.01.SNT951,Fatura,snt 1,2026-12-20,2027-02-20,TRY,50,50,,"))
            .Select(issue => (issue.LineNumber, issue.Code, issue.OtherLineNumber, issue.OtherParty)));
        // An advance is not an invoice, and two suppliers may use one number.
        Assert.Empty(await PreviewAsync(ReceivablesKind, onA, "MIKRO,R-3,120.01.SNT952,Avans,SNT2026-951,2026-12-20,,TRY,10,10,,"));
        Assert.Empty(await PreviewAsync(PayablesKind, "MIKRO,P-1,320.01.SNT953,Fatura,SNT-7,2026-12-20,,TRY,10,10,,",
            "MIKRO,P-2,320.01.SNT954,Fatura,SNT-7,2026-12-20,,TRY,10,10,,"));

        // Another file: refused while the first one waits, and after its line is recorded; free again when it is rejected.
        var rejected = await run.SubmitAsync(ReceivablesKind, Csv(onA), "held-rejected");
        await AssertHeldAsync();
        await using (var approver = run.Open(CompanyA, Approver))
            await approver.Service.DecideAsync(rejected.BatchId, new DecideFinanceOpenItemOpeningBatchV1(false, rejected.Version,
                rejected.ContentSha256, "SENTETIK yanlış dosya"), approver.Context, Key("held-reject"), default);
        Assert.Empty(await PreviewAsync(ReceivablesKind, onB));
        Assert.Equal(1, (await run.SubmitAndApproveAsync(ReceivablesKind, Csv(onA), "held-recorded", _ => { })).AppliedLines);
        await AssertHeldAsync();

        async Task AssertHeldAsync() => Assert.Equal(
            [(2, FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherPartyInOpenBatch, 2, "CAR-000951 SENTETIK MUSTERI A")],
            (await PreviewAsync(ReceivablesKind, onB)).Select(issue => (issue.LineNumber, issue.Code, issue.OtherLineNumber, issue.OtherParty)));

        async Task<IReadOnlyList<FinanceOpenItemOpeningIssueV1>> PreviewAsync(string kind, params string[] lines) =>
            (await scope.Service.PreviewAsync(kind, "SENTETIK-iki-cari.csv", Csv(lines), default)).Issues;
    }

    [SqlServerFact]
    public async Task Two_opening_files_sent_together_with_one_sales_number_on_two_customers_store_one_and_a_repeated_send_replays()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000961", "SENTETIK MUSTERI A", salesCode: "120.01.SNT961", isCustomer: true);
        run.Party("CAR-000962", "SENTETIK MUSTERI B", salesCode: "120.01.SNT962", isCustomer: true);
        await using var gate = new SqlConnection(run.Factory.DatabaseConnectionString);
        await gate.OpenAsync();
        await using var held = (SqlTransaction)await gate.BeginTransactionAsync();
        await using (var take = new SqlCommand("EXEC sp_getapplock @Resource = @name, @LockMode = N'Exclusive', @LockOwner = N'Transaction';", gate, held))
        {
            take.Parameters.AddWithValue("@name", $"finance.opening-documents:{CompanyA:D}");
            await take.ExecuteNonQueryAsync();
        }

        // Every submission has passed its own preview before the first one is stored.
        var first = Csv("MIKRO,R-961,120.01.SNT961,Fatura,SNT-961,2026-12-20,,TRY,100,100,,");
        var second = Csv("MIKRO,R-962,120.01.SNT962,Fatura,snt961,2026-12-20,,TRY,100,100,,");
        var sends = new[] { SendAsync(first, "together-a"), SendAsync(first, "together-a"), SendAsync(second, "together-b") };
        for (var tries = 0; await WaitingAsync() < sends.Length; tries++)
        {
            Assert.True(tries < 200, "SENTETIK: three submissions should wait for the company's opening documents.");
            await Task.Delay(100);
        }

        await held.CommitAsync();
        var answers = await Task.WhenAll(sends);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatchLines"));
        Assert.All(answers.Where(answer => answer.Refused is not null), answer => Assert.Equal(
            (409, FinanceOpenItemOpeningBatchCodesV1.SourceAlreadyLoaded, FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherPartyInOpenBatch),
            (answer.Refused!.Status, answer.Refused.Code, Assert.Single(answer.Refused.Issues).Code)));
        // The same command sent twice gives one stored batch and one replay, or two refusals when the other file came first.
        Assert.Equal(answers[0].Refused is null, answers[1].Refused is null);
        Assert.NotEqual(answers[0].Refused is null, answers[2].Refused is null);
        Assert.Equal(1, answers.Count(answer => answer.Stored is { Replayed: false }));

        async Task<int> WaitingAsync()
        {
            await using var count = new SqlCommand("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = 'APPLICATION' "
                + "AND request_status = 'WAIT' AND resource_database_id = DB_ID()", gate, held);
            return (int)(await count.ExecuteScalarAsync())!;
        }

        async Task<(FinanceOpenItemOpeningSubmitResultV1? Stored, FinanceOpenItemOpeningBatchException? Refused)> SendAsync(byte[] file, string key)
        {
            await using var scope = run.Open(CompanyA, Preparer);
            try
            {
                var preview = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-birlikte.csv", file, default);
                return (await scope.Service.SubmitAsync(ReceivablesKind, "SENTETIK-birlikte.csv", file, preview.ContentSha256, scope.Context,
                    Key(key), default), null);
            }
            catch (FinanceOpenItemOpeningBatchException exception)
            {
                return (null, exception);
            }
        }
    }

    private sealed partial class Run
    {
        /// <summary>SENTETIK: the Cari's admitted items as a cancellation leaves them (status and nothing open).</summary>
        public Task CancelAdmittedAsync(Party party) => ExecuteAsync(
            "UPDATE finance.OpenItems SET Status = 3, OutstandingAmountText = N'0', Version = Version + 1 WHERE CompanyAccountId = @account;",
            ("@account", party.CompanyAccountId));

        /// <summary>The Cari's open items: their number, and the amount when there is exactly one.</summary>
        public async Task<(string? Amount, int Count)> DebtAsync(Party party)
        {
            var count = await ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyAccountId = @account AND Status <> 3",
                ("@account", party.CompanyAccountId));
            return (count == 1 ? await ScalarAsync<string>("SELECT OutstandingAmountText FROM finance.OpenItems WHERE CompanyAccountId = @account",
                ("@account", party.CompanyAccountId)) : null, count);
        }
    }
}
