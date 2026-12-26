using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 reverse side: an opening invoice line is judged against the opening cut-off and the invoices the ERP admitted
/// (same company, Cari and mapped side; numbers compared normalised). SENTETIK numbers, Cari and amounts only.
/// </summary>
public sealed partial class FinanceOpenItemOpeningBatchSqlServerRelationalAcceptanceTests
{
    private const string PayablesKind = FinanceOpenItemOpeningBatchFormatV1.PayablesKind;
    private const string ReceivablesKind = FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind;

    [SqlServerFact]
    public async Task An_opening_invoice_line_with_the_normalised_number_of_an_admitted_sales_invoice_is_refused_on_the_receivable_side_only()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000301", "SENTETIK GAMA TICARET", salesCode: "120.01.SNT301", purchaseCode: "320.01.SNT301",
            isCustomer: true, isSupplier: true);
        var other = run.Party("CAR-000302", "SENTETIK DELTA TICARET", salesCode: "120.01.SNT302", isCustomer: true);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, "sales-301",
            new DateOnly(2027, 1, 5), "10.00", officialNo: "SNT2026000000001")).Outcome);

        await using var scope = run.Open(CompanyA, Preparer);
        var receivables = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-erp.csv", Csv(
            // The same number written with spaces and in lower case is the same document.
            "MIKRO,R-301,120.01.SNT301,Fatura,snt 2026 000000001,2026-12-30,,TRY,99,99,,",
            "MIKRO,R-302,120.01.SNT301,Fatura,SNT2026000000302,2026-12-30,,TRY,11,11,,",
            // Our own number is one document company-wide (FNS-D293): refused on another Cari too.
            "MIKRO,R-303,120.01.SNT302,Fatura,SNT2026000000001,2026-12-30,,TRY,10,10,,"), default);
        // Both are true of both lines: the file writes the number on two customers, and the ERP already has the invoice.
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty),
                (2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp),
                (4, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentOnOtherParty),
                (4, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            receivables.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.NotEqual(customer.CompanyAccountId, other.CompanyAccountId);

        // T4: a sales invoice is a receivable; a payable line of the same Cari with that number is not refused by it.
        var payables = await scope.Service.PreviewAsync(PayablesKind, "SENTETIK-erp-borc.csv", Csv(
            "MIKRO,P-301,320.01.SNT301,Fatura,SNT2026000000001,2026-12-30,,TRY,99,99,,"), default);
        Assert.Empty(payables.Issues);
    }

    [SqlServerFact]
    public async Task A_purchase_invoice_with_its_supplier_document_number_blocks_the_payable_opening_line_and_not_the_receivable_one()
    {
        await using var run = await Run.StartAsync();
        var both = run.Party("CAR-000311", "SENTETIK TETA TICARET", salesCode: "120.01.SNT311", purchaseCode: "320.01.SNT311",
            isCustomer: true, isSupplier: true);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(both, FinanceInvoiceProducerV1.Purchasing, "purchase-311",
            new DateOnly(2027, 1, 6), "25.00", sourceDocumentNo: " abc-2026/77 ")).Outcome);

        await using var scope = run.Open(CompanyA, Preparer);
        var payables = await scope.Service.PreviewAsync(PayablesKind, "SENTETIK-tedarikci.csv", Csv(
            "MIKRO,P-311,320.01.SNT311,Fatura,ABC-2026/77,2026-12-20,,TRY,80,80,,"), default);
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            payables.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        var receivables = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-musteri.csv", Csv(
            "MIKRO,R-311,120.01.SNT311,Fatura,ABC-2026/77,2026-12-20,,TRY,80,80,,"), default);
        Assert.Empty(receivables.Issues);
    }

    [SqlServerFact]
    public async Task Without_a_number_match_the_same_currency_and_amount_on_the_same_date_or_with_no_stored_date_needs_review_and_is_not_submitted()
    {
        await using var run = await Run.StartAsync();
        var dated = run.Party("CAR-000321", "SENTETIK IOTA TICARET", salesCode: "120.01.SNT321", isCustomer: true);
        var undated = run.Party("CAR-000322", "SENTETIK KAPPA TICARET", salesCode: "120.01.SNT322", isCustomer: true);
        // Admitted before the cut-off moved: a numberless invoice dated on the line's day, and one whose date was never stored.
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(dated, FinanceInvoiceProducerV1.Sales, "dated-321",
            new DateOnly(2026, 12, 10), "150.00")).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(undated, FinanceInvoiceProducerV1.Sales, "undated-322",
            new DateOnly(2026, 6, 1), "75.50")).Outcome);
        await run.ForgetDocumentDatesAsync(undated);

        await using var scope = run.Open(CompanyA, Preparer);
        var file = Csv(
            "MIKRO,V-1,120.01.SNT321,Fatura,SNT-RV-1,2026-12-10,,TRY,150,150,,",
            "MIKRO,V-2,120.01.SNT321,Fatura,SNT-RV-2,2026-12-11,,TRY,150,150,,",
            "MIKRO,V-3,120.01.SNT321,Fatura,SNT-RV-3,2026-12-10,,TRY,151,151,,",
            "MIKRO,V-4,120.01.SNT322,Fatura,SNT-RV-4,2026-01-02,,TRY,75.5,20,,",
            // The same amount and date in another currency is another document: no review.
            "MIKRO,V-5,120.01.SNT321,Fatura,SNT-RV-5,2026-12-10,,EUR,150,150,35,5250.00");
        var preview = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-inceleme.csv", file, default);
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentReviewRequired),
                (5, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentReviewRequired)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        var refused = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.SubmitAsync(ReceivablesKind,
            "SENTETIK-inceleme.csv", file, preview.ContentSha256, scope.Context, Key("review"), default));
        Assert.Equal((422, FinanceOpenItemOpeningBatchCodesV1.HasIssues), Refusal(refused));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItemOpeningBatches"));
    }

    [SqlServerFact]
    public async Task An_invoice_line_after_the_cutoff_is_refused_and_without_a_found_cutoff_an_invoice_file_is_unavailable()
    {
        await using var run = await Run.StartAsync();
        run.Party("CAR-000331", "SENTETIK LAMBDA TICARET", salesCode: "120.01.SNT331", isCustomer: true);
        var invoices = Csv("MIKRO,C-1,120.01.SNT331,Fatura,SNT-C-1,2026-12-31,,TRY,10,10,,",
            "MIKRO,C-2,120.01.SNT331,Fatura,SNT-C-2,2027-01-01,,TRY,10,10,,");
        await using (var scope = run.Open(CompanyA, Preparer))
        {
            var preview = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-kesim.csv", invoices, default);
            Assert.Equal([(3, "documentDate", FinanceOpenItemOpeningBatchCodesV1.DocumentAfterOpeningCutoff)],
                preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        var round = 0;
        foreach (var answer in new[]
                 {
                     SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.NotConfigured),
                     SyntheticFinanceOpeningCutoffDate.Answer(FinanceOpeningCutoffDateStatusV1.Unavailable, null,
                         FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable),
                 })
        {
            run.Cutoff = answer;
            await using var scope = run.Open(CompanyA, Preparer);
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-kesim.csv", invoices, default))));
            var preview = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-avans.csv",
                Csv("MIKRO,C-3,120.01.SNT331,Avans,SNT-AV-3,2027-01-01,,TRY,10,10,,"), default);
            Assert.Empty(preview.Issues);
            Assert.Equal((503, FinanceOpenItemOpeningBatchCodesV1.OwnerUnavailable), Refusal(await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(
                () => scope.Service.SubmitAsync(ReceivablesKind, "SENTETIK-kesim.csv", invoices, preview.ContentSha256, scope.Context,
                    Key($"cutoff-{++round}"), default))));
        }
    }

    [SqlServerFact]
    public async Task Under_one_cutoff_admission_takes_only_later_invoices_and_the_opening_only_earlier_lines_and_a_shared_number_is_refused()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000351", "SENTETIK NU TICARET", salesCode: "120.01.SNT351", isCustomer: true);
        var cutoff = SyntheticFinanceOpeningCutoffDate.Found(OpeningCutoff);

        // Admission: on the cut-off day refused, the day after admitted.
        var onCutoff = await run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, "disjoint-on", OpeningCutoff, "10.00",
            officialNo: "SNT2026000000351", cutoff: cutoff);
        Assert.Equal((CommandOutcome.ValidationFailed, "finance_invoice_before_opening_cutoff"),
            (onCutoff.Outcome, Assert.Single(onCutoff.Issues).Code));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, "disjoint-after",
            OpeningCutoff.AddDays(1), "10.00", officialNo: "SNT2027000000351", cutoff: cutoff)).Outcome);

        // Opening: on the cut-off day valid, the day after refused. The one overlap left — the same number on both sides with
        // different dates — is caught by the number (README: the race between the two writes is a known limit).
        await using var scope = run.Open(CompanyA, Preparer);
        var preview = await scope.Service.PreviewAsync(ReceivablesKind, "SENTETIK-ayrik.csv", Csv(
            "MIKRO,S-1,120.01.SNT351,Fatura,SNT2026000000352,2026-12-31,,TRY,20,20,,",
            "MIKRO,S-2,120.01.SNT351,Fatura,SNT2026000000353,2027-01-01,,TRY,20,20,,",
            "MIKRO,S-3,120.01.SNT351,Fatura,SNT2027000000351,2026-12-30,,TRY,30,30,,"), default);
        Assert.Equal([(3, "documentDate", FinanceOpenItemOpeningBatchCodesV1.DocumentAfterOpeningCutoff),
                (4, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
    }

    [SqlServerFact]
    public async Task Line_apply_refuses_an_invoice_admitted_between_submission_and_apply()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000341", "SENTETIK MU TICARET", salesCode: "120.01.SNT341", isCustomer: true);
        // FNS-D293: an invoice that starts after the submission meets the waiting line and is refused, so this one is already on its
        // way: it passed its last check, holding the document's lock, before the file was submitted and is saved later.
        var pause = new Pause(LastCheckBeforeTheSalesSave);
        var invoice = run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, "t3b-erp", new DateOnly(2027, 1, 2), "40.00",
            officialNo: "SNT2026000000341", onAuthority: pause.At);
        await pause.Reached(invoice);
        var submitted = await run.SubmitAsync(ReceivablesKind, Csv(
            "MIKRO,T-1,120.01.SNT341,Fatura,SNT2026000000341,2026-12-01,,TRY,40,40,,",
            "MIKRO,T-2,120.01.SNT341,Fatura,SNT2026000000342,2026-12-01,,TRY,60,60,,"), "t3b");

        // The invoice is saved after the approval's own re-check and after the apply's line check, right before line 2 is
        // recorded: the line apply itself refuses it in its transaction.
        run.OnResolve(async calls =>
        {
            if (calls != 2) return;
            pause.Release();
            Assert.Equal(CommandOutcome.Succeeded, (await invoice).Outcome);
        });
        await using var scope = run.Open(CompanyA, Approver);
        var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => scope.Service.DecideAsync(submitted.BatchId,
            new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), scope.Context, Key("t3b-approve"),
            default));
        Assert.Equal((409, FinanceOpenItemOpeningBatchCodesV1.ApplyRefused), Refusal(stopped));
        Assert.Equal([(2, "*", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            stopped.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        var view = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
        Assert.Equal((1, FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp), (view.AppliedLines, view.ApplyFailureCode));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE SourceKind = N'opening.receivable-invoice.v1' AND OriginalAmountText = N'40'"));
        // The blocked line can be excluded by the approver: the pending view shows the same block.
        var pending = await scope.Service.ReadPendingLinesAsync(submitted.BatchId, default);
        Assert.Equal([(2, "documentNumber", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            pending.Items.SelectMany(line => line.Blocks.Select(block => (line.LineNumber, block.Field, block.Code))));
    }

    [SqlServerFact]
    public async Task A_line_waits_for_the_invoice_being_saved_with_its_number_and_leaves_one_debt()
    {
        await using var run = await Run.StartAsync();
        var customer = run.Party("CAR-000342", "SENTETIK NU TICARET", salesCode: "120.01.SNT342", isCustomer: true);
        var pause = new Pause(LastCheckBeforeTheSalesSave);
        var invoice = run.AdmitInvoiceAsync(customer, FinanceInvoiceProducerV1.Sales, "race-erp", new DateOnly(2027, 1, 2), "40.00",
            officialNo: "SNT2026000000343", onAuthority: pause.At);
        await pause.Reached(invoice);
        var submitted = await run.SubmitAsync(ReceivablesKind, Csv(
            "MIKRO,W-1,120.01.SNT342,Fatura,SNT2026000000343,2026-12-01,,TRY,40,40,,"), "race");

        // Every check of the line is behind it, but the invoice is not saved: without the document's lock both would be recorded.
        await using var scope = run.Open(CompanyA, Approver);
        var approval = scope.Service.DecideAsync(submitted.BatchId,
            new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), scope.Context, Key("race-approve"),
            default);
        for (var round = 0; await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_tran_locks WHERE resource_type = N'APPLICATION' "
                 + "AND request_status = N'WAIT' AND resource_database_id = DB_ID()") == 0; round++)
        {
            Assert.False(approval.IsCompleted || round > 100, "The line did not wait for the document's lock.");
            await Task.Delay(100);
        }

        pause.Release();
        Assert.Equal(CommandOutcome.Succeeded, (await invoice).Outcome);
        var stopped = await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => approval);
        Assert.Equal([(2, "*", FinanceOpenItemOpeningBatchCodesV1.DocumentAdmittedInErp)],
            stopped.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems"));
    }

    /// <summary>
    /// The sales admission's authority checks: at the start, twice in the first opening check, twice for the official number,
    /// twice in the opening check under the document's lock, and this one right before the save.
    /// </summary>
    private const int LastCheckBeforeTheSalesSave = 8;

    /// <summary>Stops the admission at one of its authority checks until it is released.</summary>
    private sealed class Pause(int check)
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource released = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task At(int number)
        {
            if (number != check) return;
            reached.TrySetResult();
            await released.Task.WaitAsync(TimeSpan.FromSeconds(60));
        }

        public async Task Reached(Task admission) =>
            Assert.Same(reached.Task, await Task.WhenAny(reached.Task, admission).WaitAsync(TimeSpan.FromSeconds(60)));

        public void Release() => released.TrySetResult();
    }

    private sealed partial class Run
    {
        /// <summary>A receipt written before its document date was kept (SENTETIK): the account's admissions lose theirs.</summary>
        public Task ForgetDocumentDatesAsync(Party party) => ExecuteAsync("""
            UPDATE finance.OpenItemSourceBatches SET DocumentDate = NULL
            WHERE Id IN (SELECT SourceBatchId FROM finance.OpenItems WHERE CompanyAccountId = @account);
            """, ("@account", party.CompanyAccountId));

        /// <summary>
        /// Admits a SENTETIK TL invoice of <paramref name="party"/> as Sales or Purchasing would, under the SENTETIK early cut-off
        /// (as if admitted before the opening cut-off was set later).
        /// </summary>
        public async Task<FinanceOpenItemAdmissionResult> AdmitInvoiceAsync(Party party, FinanceInvoiceProducerV1 producer, string key,
            DateOnly documentDate, string amount, string? officialNo = null, string? sourceDocumentNo = null,
            IFinanceOpeningCutoffDateReadPortV1? cutoff = null, Func<int, Task>? onAuthority = null)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(CompanyA);
            var collector = new AuditEventCollector();
            var options = new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString,
                    sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext));
            if (GuardServices is not null) options.AddInterceptors(new FinanceOpeningCutoffGuard(GuardServices));
            await using var dbContext = new FinanceDbContext(options.Options, companyContext);
            var service = new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser("SENTETIK-invoice-finaliser", CompanyA), new AdmittedParty(party), new AllowedAdmission(onAuthority), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"), TimeProvider.System,
                cutoff ?? SyntheticFinanceOpeningCutoffDate.Default);
            var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), producer, Guid.NewGuid(), "invoice-v1",
                party.PartyId, party.CompanyAccountId, Try, null,
                [new FinanceInvoiceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2027, 2, 1), amount, null)],
                OfficialInvoiceNo: officialNo, Ettn: officialNo is null ? null : Guid.NewGuid().ToString("D"),
                EconomicDate: GuardServices is null ? null : documentDate, DocumentDate: documentDate,
                SourceDocumentNo: sourceDocumentNo);
            return await service.AdmitAsync(new FinanceContext(CompanyA, "SENTETIK-invoice-finaliser", $"erp-{Guid.NewGuid():N}", null),
                new CommandMetadata($"erp-{key}"), invoice, CancellationToken.None);
        }
    }

    private sealed class AdmittedParty(Party party) : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) =>
            Task.FromResult(partyId == party.PartyId && companyAccountId == party.CompanyAccountId
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(party.PartyId, party.CompanyAccountId, context.CompanyId, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK: the host-owned authority answer. Not a grant.</summary>
    private sealed class AllowedAdmission(Func<int, Task>? onCheck = null) : IFinanceInvoiceOpenItemAdmissionAuthorityV1
    {
        private int checks;

        public async Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer, Guid invoiceId,
            CancellationToken cancellationToken)
        {
            if (onCheck is not null) await onCheck(++checks);
            return PermissionDecision.Allowed;
        }
    }
}
