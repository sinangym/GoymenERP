using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259: an invoice dated on or before the opening cut-off is Mikro's; it never enters through
/// admission. The cut-off comes only from its port (no other date stands in). SENTETIK numbers, Cari and amounts only.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly Cutoff = new(2026, 12, 31);
    private static readonly IFinanceOpeningCutoffDateReadPortV1 FoundCutoff = SyntheticFinanceOpeningCutoffDate.Found(Cutoff);

    [SqlServerFact]
    public async Task An_invoice_on_or_before_the_cutoff_is_refused_with_its_candidates_and_a_later_one_is_admitted()
    {
        await using var run = await Run.StartAsync();
        var batch = await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningReceivableInvoice,
            (2, " snt 2026 000000001 ", Cutoff, "100.00", "40.00"),
            (3, "SENTETIK-17", new DateOnly(2026, 11, 2), "50.00", "50.00"),
            (4, "SNT2026000000009", new DateOnly(2026, 12, 20), "70.00", "70.00"));
        await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningPayableInvoice,
            (2, "abc-77", new DateOnly(2026, 12, 1), "70.00", "70.00"));
        // The same date and amount, and a number not in the e-invoice shape, in another currency: never a candidate.
        await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningReceivableInvoice, Dollar,
            (2, "SENTETIK-USD-1", new DateOnly(2026, 12, 20), "70.00", "70.00"));

        // The official number equals a live opening line of the same Cari and side once both are normalised.
        var inOpening = OfficialInvoice("SNT2026000000001", new DateOnly(2026, 12, 15), "100.00");
        var refused = await run.AdmitAsync(CompanyA, "cutoff-in-opening", inOpening, openingCutoff: FoundCutoff);
        Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        Assert.Equal(("officialInvoiceNo", "finance_invoice_in_opening"), Single(refused.Issues));
        var exact = Assert.Single(refused.OpeningCandidates!);
        Assert.Equal((batch, 2, "100.00", "40.00"), (exact.BatchId, exact.LineNumber, exact.OriginalAmount, exact.OutstandingAmount));

        // Another number on or before the cut-off: only through a late opening batch. The candidates are the line whose
        // number is not in the e-invoice format and the one with the same date and amount; the third is not shown.
        var other = OfficialInvoice("SNT2026000000002", new DateOnly(2026, 12, 20), "30.00", "40.00");
        var before = await run.AdmitAsync(CompanyA, "cutoff-before", other, openingCutoff: FoundCutoff);
        Assert.Equal(("documentDate", "finance_invoice_before_opening_cutoff"), Single(before.Issues));
        Assert.Equal([3, 4], before.OpeningCandidates!.Select(candidate => candidate.LineNumber));
        Assert.Equal(("documentDate", "finance_invoice_before_opening_cutoff"), Single((await run.AdmitAsync(CompanyA, "cutoff-on-day",
            OfficialInvoice("SNT2026000000003", Cutoff, "5.00"), openingCutoff: FoundCutoff)).Issues));

        // A purchase invoice carries the supplier's number: equal to a payable opening line, it is in the opening.
        var purchase = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "70.00"))
            with { DocumentDate = Cutoff, SourceDocumentNo = " abc -77" };
        var purchaseRefused = await run.AdmitAsync(CompanyA, "cutoff-purchase", purchase, openingCutoff: FoundCutoff);
        Assert.Equal(("sourceDocumentNo", "finance_invoice_in_opening"), Single(purchaseRefused.Issues));
        Assert.Equal("abc-77", Assert.Single(purchaseRefused.OpeningCandidates!).DocumentNumber);

        // Without a document date the invoice cannot be placed against a known cut-off (the economic date does not count).
        var undated = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "5.00"))
            with { DocumentDate = null, EconomicDate = new DateOnly(2027, 1, 1) };
        Assert.Equal(("documentDate", "finance_invoice_date_required_for_opening_cutoff"),
            Single((await run.AdmitAsync(CompanyA, "cutoff-undated", undated, openingCutoff: FoundCutoff)).Issues));

        // The day after: not checked, admitted.
        var later = OfficialInvoice("SNT2027000000001", Cutoff.AddDays(1), "100.00");
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "cutoff-later", later, openingCutoff: FoundCutoff)).Outcome);

        await using var db = run.EconomicDateContext();
        var refusedItems = new[] { inOpening, other, purchase, undated }.SelectMany(invoice => invoice.Installments)
            .Select(installment => installment.OpenItemId).ToArray();
        Assert.Equal(0, await db.OpenItems.CountAsync(item => refusedItems.Contains(item.Id)));
        Assert.Equal(1, await db.OpenItems.CountAsync(item => item.SourceId == later.InvoiceId));
    }

    [SqlServerFact]
    public async Task Without_a_found_cutoff_nothing_is_admitted_and_the_same_request_is_admitted_once_the_cutoff_is_found()
    {
        await using var run = await Run.StartAsync();
        // A live opening line dated later than the invoice is no stand-in for the cut-off.
        await run.SeedOpeningLinesAsync(FinanceOpenItemSourceKinds.OpeningReceivableInvoice,
            (2, "SNT2026000000501", new DateOnly(2027, 3, 1), "10.00", "10.00"));
        var invoice = OfficialInvoice("SNT2027000000101", Cutoff.AddDays(2), "10.00");

        var notConfigured = await run.AdmitAsync(CompanyA, "cutoff-retry", invoice,
            openingCutoff: SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured));
        // inceleme: a cut-off not yet approved is a wait (Unavailable), never a permanent refusal.
        Assert.Equal(CommandOutcome.Unavailable, notConfigured.Outcome);
        Assert.Equal(("documentDate", "finance_invoice_opening_cutoff_not_configured"), Single(notConfigured.Issues));

        foreach (var unavailable in new[]
                 {
                     SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.Unavailable, null,
                         FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable),
                     new UnavailableFinanceOpeningCutoffDateReadPort(), new FailingCutoff(),
                 })
        {
            var answer = await run.AdmitAsync(CompanyA, "cutoff-retry", invoice, openingCutoff: unavailable);
            Assert.Equal(CommandOutcome.Unavailable, answer.Outcome);
            Assert.Equal(("documentDate", "finance_invoice_opening_cutoff_unavailable"), Single(answer.Issues));
        }

        await using (var db = run.EconomicDateContext())
        {
            Assert.Equal(0, await db.OpenItems.CountAsync(item => item.SourceId == invoice.InvoiceId));
            Assert.Equal(0, await db.OpenItemSourceBatches.CountAsync(receipt => receipt.Id == invoice.AdmissionId));
        }

        // No refusal was recorded: the same key and payload is judged again and admitted once the cut-off is found.
        var admitted = await run.AdmitAsync(CompanyA, "cutoff-retry", invoice, openingCutoff: FoundCutoff);
        Assert.Equal((CommandOutcome.Succeeded, false), (admitted.Outcome, admitted.IsReplay));
        Assert.True((await run.AdmitAsync(CompanyA, "cutoff-retry", invoice, openingCutoff: FoundCutoff)).IsReplay);
    }

    [SqlServerFact]
    public async Task A_replay_with_another_document_date_or_number_than_the_receipt_stored_is_an_idempotency_conflict()
    {
        await using var run = await Run.StartAsync();
        var invoice = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "12.00"))
            with { DocumentDate = new DateOnly(2027, 1, 10), SourceDocumentNo = "SNT-A1" };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "identity-replay", invoice)).Outcome);

        foreach (var changed in new[]
                 {
                     invoice with { DocumentDate = new DateOnly(2027, 1, 11) }, invoice with { DocumentDate = null },
                     invoice with { SourceDocumentNo = "SNT-A2" }, invoice with { SourceDocumentNo = null },
                 })
            Assert.Equal(CommandOutcome.IdempotencyConflict, (await run.AdmitAsync(CompanyA, "identity-replay", changed)).Outcome);

        // The same number written another way is the same stored value: a replay.
        var same = await run.AdmitAsync(CompanyA, "identity-replay", invoice with { SourceDocumentNo = " snt-a1 " });
        Assert.Equal((CommandOutcome.Succeeded, true), (same.Outcome, same.IsReplay));
        // The same admission under a new key with another date is refused, not answered with the stored result.
        Assert.Equal(("admissionId", "finance_invoice_admission_identity_conflict"), Single((await run.AdmitAsync(CompanyA,
            "identity-resend", invoice with { DocumentDate = new DateOnly(2027, 1, 12) })).Issues));
        Assert.Equal("2027-01-10|SNT-A1", await run.ScalarAsync<string>(
            "SELECT CONVERT(nvarchar(10), DocumentDate, 23) + N'|' + SourceDocumentNo FROM finance.OpenItemSourceBatches WHERE Id = @id",
            ("@id", invoice.AdmissionId)));

        // Additive: a receipt that never stored them (written before the extension) replays with a date and number and is
        // not back-filled — as the economic date and the official identity proof.
        var legacy = Invoice(FinanceInvoiceProducerV1.Purchasing, Lira, null, Installment(1, "13.00"))
            with { DocumentDate = new DateOnly(2027, 1, 10), SourceDocumentNo = "SNT-L1" };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "identity-legacy", legacy)).Outcome);
        await run.ExecuteAsync(
            $"UPDATE finance.OpenItemSourceBatches SET DocumentDate = NULL, SourceDocumentNo = NULL WHERE Id = '{legacy.AdmissionId}'");
        var legacyReplay = await run.AdmitAsync(CompanyA, "identity-legacy", legacy);
        Assert.Equal((CommandOutcome.Succeeded, true), (legacyReplay.Outcome, legacyReplay.IsReplay));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id AND (DocumentDate IS NOT NULL OR SourceDocumentNo IS NOT NULL)",
            ("@id", legacy.AdmissionId)));
    }

    private static readonly DateOnly EconomicThirtiethNovember = new(2026, 11, 30);
    private static readonly DateOnly OfficialSecondDecember = new(2026, 12, 2);
    private static readonly IFinanceOpeningCutoffDateReadPortV1 NotApprovedCutoff =
        SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured);

    [SqlServerFact]
    public async Task Offers_before_the_cutoff_is_approved_wait_without_a_row_and_the_same_dated_request_enters_once_it_is()
    {
        await using var run = await Run.StartAsync();
        var dated = OfficialInvoice("SNT2026000000701", OfficialSecondDecember, "10.00") with { EconomicDate = EconomicThirtiethNovember };
        var undated = OfficialInvoice("SNT2026000000702", OfficialSecondDecember, "11.00")
            with { DocumentDate = null, EconomicDate = EconomicThirtiethNovember };
        foreach (var (invoice, key) in new[] { (dated, "wait-dated"), (undated, "wait-undated") })
        {
            var waiting = await run.AdmitAsync(CompanyA, key, invoice, openingCutoff: NotApprovedCutoff);
            Assert.Equal((CommandOutcome.Unavailable, ("documentDate", "finance_invoice_opening_cutoff_not_configured")),
                (waiting.Outcome, Single(waiting.Issues)));
        }
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id IN (@a, @b)", ("@a", dated.AdmissionId), ("@b", undated.AdmissionId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId IN (@a, @b)", ("@a", dated.InvoiceId), ("@b", undated.InvoiceId)));

        // The cut-off is approved (30 November): the same request enters by itself — exactly one receipt with the real date.
        var cutoff = SyntheticFinanceOpeningCutoffDate.Found(EconomicThirtiethNovember);
        var admitted = await run.AdmitAsync(CompanyA, "wait-dated", dated, openingCutoff: cutoff);
        Assert.Equal((CommandOutcome.Succeeded, false), (admitted.Outcome, admitted.IsReplay));
        Assert.True((await run.AdmitAsync(CompanyA, "wait-dated", dated, openingCutoff: cutoff)).IsReplay);
        Assert.Equal("2026-12-02", await run.ScalarAsync<string>(
            "SELECT CONVERT(nvarchar(10), DocumentDate, 23) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", dated.AdmissionId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", dated.AdmissionId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id", ("@id", dated.InvoiceId)));
    }

    [SqlServerFact]
    public async Task Against_a_found_cutoff_an_offer_without_a_document_date_is_refused_and_its_economic_date_never_stands_in()
    {
        await using var run = await Run.StartAsync();
        var undated = OfficialInvoice("SNT2026000000703", OfficialSecondDecember, "12.00")
            with { DocumentDate = null, EconomicDate = OfficialSecondDecember };
        var refused = await run.AdmitAsync(CompanyA, "found-undated", undated,
            openingCutoff: SyntheticFinanceOpeningCutoffDate.Found(EconomicThirtiethNovember));
        Assert.Equal((CommandOutcome.ValidationFailed, ("documentDate", "finance_invoice_date_required_for_opening_cutoff")),
            (refused.Outcome, Single(refused.Issues)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", undated.AdmissionId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id", ("@id", undated.InvoiceId)));
    }

    [SqlServerFact]
    public async Task A_receipt_stored_without_a_date_replays_a_later_dated_request_and_its_date_stays_null()
    {
        await using var run = await Run.StartAsync();
        var invoice = OfficialInvoice("SNT2026000000704", OfficialSecondDecember, "13.00") with { EconomicDate = EconomicThirtiethNovember };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "null-replay", invoice)).Outcome);
        // SENTETIK: the receipt as one stored without a date (before the migration, or from an offer without one).
        await run.ExecuteAsync($"UPDATE finance.OpenItemSourceBatches SET DocumentDate = NULL WHERE Id = '{invoice.AdmissionId:D}'");

        var replay = await run.AdmitAsync(CompanyA, "null-replay", invoice);
        Assert.Equal((CommandOutcome.Succeeded, true), (replay.Outcome, replay.IsReplay));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id AND DocumentDate IS NULL", ("@id", invoice.AdmissionId)));
    }

    [SqlServerFact]
    public async Task A_receipt_stored_with_2_December_and_a_replay_with_30_November_is_an_idempotency_conflict()
    {
        await using var run = await Run.StartAsync();
        var invoice = OfficialInvoice("SNT2026000000705", OfficialSecondDecember, "14.00") with { EconomicDate = EconomicThirtiethNovember };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "dated-replay", invoice)).Outcome);
        Assert.Equal(CommandOutcome.IdempotencyConflict,
            (await run.AdmitAsync(CompanyA, "dated-replay", invoice with { DocumentDate = EconomicThirtiethNovember })).Outcome);
        Assert.Equal("2026-12-02", await run.ScalarAsync<string>(
            "SELECT CONVERT(nvarchar(10), DocumentDate, 23) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", invoice.AdmissionId)));
    }

    private static (string Field, string Code) Single(IReadOnlyList<ValidationIssue> issues)
    {
        var issue = Assert.Single(issues);
        return (issue.Field, issue.Code);
    }

    private static FinanceInvoiceOpenItemAdmissionV1 OfficialInvoice(string number, DateOnly date, params string[] amounts) =>
        Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, [.. amounts.Select((amount, index) => Installment(index + 1, amount))])
            with { OfficialInvoiceNo = number, Ettn = Guid.NewGuid().ToString("D"), DocumentDate = date };

    /// <summary>SENTETIK: a cut-off source that fails to answer.</summary>
    private sealed class FailingCutoff : IFinanceOpeningCutoffDateReadPortV1
    {
        public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken ct = default) =>
            throw new InvalidOperationException("SENTETIK cut-off source failure");
    }

    private sealed partial class Run
    {
        /// <summary>Seeds one submitted (pending) opening batch of the test Cari with the given invoice lines of one side.</summary>
        public Task<Guid> SeedOpeningLinesAsync(string sourceKind,
            params (int Line, string Number, DateOnly Date, string Original, string Outstanding)[] lines) =>
            SeedOpeningLinesAsync(sourceKind, Lira, lines);

        public async Task<Guid> SeedOpeningLinesAsync(string sourceKind, Guid currency,
            params (int Line, string Number, DateOnly Date, string Original, string Outstanding)[] lines)
        {
            var batchId = Guid.NewGuid();
            var receivable = sourceKind == FinanceOpenItemSourceKinds.OpeningReceivableInvoice;
            await using var db = Context(CompanyA, null);
            db.OpenItemOpeningBatches.Add(new FinanceOpenItemOpeningBatchRow
            {
                CompanyId = CompanyA, Id = batchId, TemplateKind = receivable ? 1 : 2, Status = 1, FileName = "SENTETIK-acilis.csv",
                ContentSha256 = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(batchId.ToByteArray())), LineCount = lines.Length, SubmittedBy = "SENTETIK-hazirlayan",
                SubmittedAtUtc = DateTimeOffset.UtcNow, Version = 1, CorrelationId = "SENTETIK-opening",
            });
            foreach (var line in lines)
                db.OpenItemOpeningBatchLines.Add(new FinanceOpenItemOpeningBatchLineRow
                {
                    CompanyId = CompanyA, BatchId = batchId, LineNumber = line.Line, SourceSystem = "MIKRO",
                    SourceId = $"SENTETIK-{batchId:N}-{line.Line}", PartyCodeAsWritten = receivable ? "120.01.SNT001" : "320.01.SNT001",
                    PartyCode = "CAR-SNT001", LegalName = "SENTETIK ALFA", PartyId = Party, CompanyAccountId = Account, ItemKind = "Fatura",
                    OpenItemSourceKind = sourceKind, DocumentNumber = line.Number, DocumentDate = line.Date, CurrencyId = currency,
                    CurrencyCode = currency == Lira ? "TRY" : "USD", OriginalAmountText = line.Original, OutstandingAmountText = line.Outstanding, OpenItemId = Guid.NewGuid(),
                });
            await db.SaveChangesAsync();
            return batchId;
        }
    }
}
