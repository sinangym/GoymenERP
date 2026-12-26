using GoymenERP.Api.Shell;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 decision (a): the first admission Sales makes on its official cancellation path carries the official invoice's
/// date like any other offer — no exemption. Through the real Sales host adapter and Finance's admission and cancellation
/// services against a REAL SQL Server: a dated offer enters against a found cut-off and is cancelled in the same flow; a
/// dateless one stops with <c>finance_invoice_date_required_for_opening_cutoff</c> and writes nothing; the same request sent
/// again with its date enters once. SENTETIK Cari, amounts and dates only.
/// </summary>
public sealed partial class FinanceInvoiceOpenItemCancellationSqlServerRelationalAcceptanceTests
{
    private static readonly DateOnly CutoffThirtiethNovember = new(2026, 11, 30);
    private static readonly DateOnly OfficialSecondDecember = new(2026, 12, 2);

    [SqlServerFact]
    public async Task The_official_cancellation_path_admits_a_dated_offer_once_and_cancels_it_and_a_dateless_one_stops_without_a_row()
    {
        await using var run = await Run.StartAsync();
        var cutoff = SyntheticFinanceOpeningCutoffDate.Found(CutoffThirtiethNovember);

        // (1) Dated: admitted against the found cut-off, then cancelled in the same flow — Cancelled, reversed once.
        var dated = CancellationPathOffer("cancel-path-dated", "700.00", OfficialSecondDecember);
        Assert.Equal(new SalesFinanceAdmissionAnswerV1(SalesFinanceAdmissionOutcomeV1.Admitted, "admitted"),
            await run.AdmitThroughSalesHostAsync(dated, cutoff));
        var cancellation = new FinanceInvoiceOpenItemCancellationV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, dated.InvoiceId,
            dated.InvoiceVersion, "SENTETIK resmi iptal");
        Assert.Equal(CommandOutcome.Succeeded, (await run.CancelAsync("cancel-path-dated", cancellation)).Outcome);
        Assert.True((await run.CancelAsync("cancel-path-dated", cancellation)).IsReplay);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id AND Status = 3", ("@id", dated.InvoiceId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.InvoiceCancellations WHERE InvoiceId = @id", ("@id", dated.InvoiceId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.InvoiceCancellationItems WHERE CancellationId = @id", ("@id", cancellation.CancellationId)));

        // (2) The same path without the official date: stops with the date-required code, nothing written.
        var undated = CancellationPathOffer("cancel-path-undated", "800.00", null);
        Assert.Equal(new SalesFinanceAdmissionAnswerV1(SalesFinanceAdmissionOutcomeV1.Refused,
            "finance_invoice_date_required_for_opening_cutoff"), await run.AdmitThroughSalesHostAsync(undated, cutoff));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", undated.AdmissionId)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id", ("@id", undated.InvoiceId)));

        // (3) The same request again with its date: admitted, exactly one receipt and one open item.
        var redated = undated with { DocumentDate = OfficialSecondDecember };
        Assert.Equal(SalesFinanceAdmissionOutcomeV1.Admitted, (await run.AdmitThroughSalesHostAsync(redated, cutoff)).Outcome);
        Assert.Equal(SalesFinanceAdmissionOutcomeV1.Admitted, (await run.AdmitThroughSalesHostAsync(redated, cutoff)).Outcome);
        Assert.Equal("2026-12-02", await run.ScalarAsync<string>(
            "SELECT CONVERT(nvarchar(10), DocumentDate, 23) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", undated.AdmissionId)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItemSourceBatches WHERE Id = @id", ("@id", undated.AdmissionId)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId = @id", ("@id", undated.InvoiceId)));
    }

    private static SalesFinanceAdmissionRequestV1 CancellationPathOffer(string key, string amount, DateOnly? documentDate) =>
        new(CompanyA, Actor, $"SENTETIK-{key}", null, $"SENTETIK-{key}", Guid.NewGuid(), Guid.NewGuid(), "invoice-v1", Party,
            Account, Lira, null, [new SalesFinanceInstalmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2027, 1, 15), amount, null)],
            EconomicDate: OfficialSecondDecember, DocumentDate: documentDate);

    private sealed partial class Run
    {
        /// <summary>The Sales host adapter over Finance's real admission service, with the given cut-off and no date filled in.</summary>
        public async Task<SalesFinanceAdmissionAnswerV1> AdmitThroughSalesHostAsync(SalesFinanceAdmissionRequestV1 request,
            IFinanceOpeningCutoffDateReadPortV1 cutoff)
        {
            var (companyContext, collector) = Scope(request.CompanyId);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var finance = new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(request.ActorId, request.CompanyId), new SyntheticParty(), new SyntheticAdmissionAuthority(),
                collector, new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, cutoff);
            return await new SalesFinanceAdmissionAdapterV1(finance).AdmitAsync(request, CancellationToken.None);
        }
    }
}
