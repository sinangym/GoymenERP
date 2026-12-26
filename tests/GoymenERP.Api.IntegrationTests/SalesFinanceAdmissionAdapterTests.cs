using GoymenERP.Api.Shell;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;

namespace GoymenERP.Api.IntegrationTests;

// API-36: the host adapter maps Finance's command outcome onto Sales' small answer; only a succeeded admission is "admitted".
public sealed class SalesFinanceAdmissionAdapterTests
{
    [Theory]
    [InlineData(CommandOutcome.Succeeded, SalesFinanceAdmissionOutcomeV1.Admitted)]
    [InlineData(CommandOutcome.Denied, SalesFinanceAdmissionOutcomeV1.Refused)]
    [InlineData(CommandOutcome.ValidationFailed, SalesFinanceAdmissionOutcomeV1.Refused)]
    [InlineData(CommandOutcome.IdempotencyConflict, SalesFinanceAdmissionOutcomeV1.KeyConflict)]
    [InlineData(CommandOutcome.VersionConflict, SalesFinanceAdmissionOutcomeV1.Retry)]
    [InlineData(CommandOutcome.Unavailable, SalesFinanceAdmissionOutcomeV1.Unavailable)]
    public void A_finance_outcome_maps_onto_the_sales_answer_and_only_success_admits(CommandOutcome outcome,
        SalesFinanceAdmissionOutcomeV1 expected)
    {
        var answer = SalesFinanceAdmissionAdapterV1.Map(new FinanceOpenItemAdmissionResult(outcome, [], false, "synthetic-correlation", []));

        Assert.Equal(expected, answer.Outcome);
    }
    [Fact]
    public void Finance_waiting_for_an_approved_opening_cutoff_is_an_unavailable_answer_with_its_reason_not_a_refusal()
    {
        var answer = SalesFinanceAdmissionAdapterV1.Map(new FinanceOpenItemAdmissionResult(CommandOutcome.Unavailable, [], false,
            "synthetic-correlation", [new ValidationIssue("documentDate", "finance_invoice_opening_cutoff_not_configured")]));
        Assert.Equal(new SalesFinanceAdmissionAnswerV1(SalesFinanceAdmissionOutcomeV1.Unavailable,
            "finance_invoice_opening_cutoff_not_configured"), answer);
        // Any other unavailable answer keeps its plain reason.
        Assert.Equal(SalesFinanceAdmissionAnswerV1.Unavailable, SalesFinanceAdmissionAdapterV1.Map(new FinanceOpenItemAdmissionResult(
            CommandOutcome.Unavailable, [], false, "synthetic-correlation",
            [new ValidationIssue("documentDate", "finance_invoice_opening_cutoff_unavailable")])));
    }

    [Theory]
    [InlineData("finance_invoice_before_opening_cutoff", SalesFinanceAdmissionOutcomeV1.Retry)]
    [InlineData("finance_invoice_in_opening", SalesFinanceAdmissionOutcomeV1.Refused)]
    [InlineData("finance_invoice_opening_cutoff_not_configured", SalesFinanceAdmissionOutcomeV1.Retry)]
    [InlineData("finance_invoice_date_required_for_opening_cutoff", SalesFinanceAdmissionOutcomeV1.Refused)]
    public void Cutoff_refusals_wait_except_already_in_the_opening_and_the_code_is_carried(string code,
        SalesFinanceAdmissionOutcomeV1 expected)
    {
        var answer = SalesFinanceAdmissionAdapterV1.Map(new FinanceOpenItemAdmissionResult(CommandOutcome.ValidationFailed,
            [], false, "synthetic-correlation", [new ValidationIssue("documentDate", code)]));

        Assert.Equal((expected, code), (answer.Outcome, answer.Reason));
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task Verified_native_economic_date_is_forwarded_without_deriving_an_unknown_date_from_due_or_recording_time(bool dated)
    {
        var capture = new EconomicDateCapture();
        var adapter = new SalesFinanceAdmissionAdapterV1(capture);
        var request = new SalesFinanceAdmissionRequestV1(Guid.NewGuid(), "SENTETIK", "SENTETIK-correlation", null,
            "SENTETIK-key", Guid.NewGuid(), Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 31), "100.00", null)],
            EconomicDate: dated ? new DateOnly(2026, 11, 30) : null);
        await adapter.AdmitAsync(request, CancellationToken.None);
        Assert.Equal(request.EconomicDate, capture.Invoice!.EconomicDate);
        // YOL-D259: the economic date is never the document date: an offer without its own document date carries none.
        Assert.Equal(((DateOnly?)null, (string?)null), (capture.Invoice.DocumentDate, capture.Invoice.SourceDocumentNo));
        Assert.Equal(new DateOnly(2026, 12, 31), capture.Invoice.Installments[0].DueOn);
    }

    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task Only_the_sales_offer_own_document_date_reaches_finance_and_the_economic_date_never_stands_in(bool dated)
    {
        var capture = new EconomicDateCapture();
        var request = new SalesFinanceAdmissionRequestV1(Guid.NewGuid(), "SENTETIK", "SENTETIK-correlation", null,
            "SENTETIK-key", Guid.NewGuid(), Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 31), "100.00", null)],
            EconomicDate: new DateOnly(2026, 11, 30), DocumentDate: dated ? new DateOnly(2026, 12, 2) : null);
        await new SalesFinanceAdmissionAdapterV1(capture).AdmitAsync(request, CancellationToken.None);
        Assert.Equal((new DateOnly(2026, 11, 30), dated ? new DateOnly(2026, 12, 2) : (DateOnly?)null),
            (capture.Invoice!.EconomicDate, capture.Invoice.DocumentDate));
    }

    /// <summary>ALS-D99 (3): Sales' own statement that the invoice closes an earlier document reaches Finance unchanged, never assumed.</summary>
    [Theory]
    [InlineData(false)][InlineData(true)]
    public async Task The_statement_that_an_invoice_closes_an_earlier_document_reaches_finance_as_sales_made_it(bool closes)
    {
        var capture = new EconomicDateCapture();
        var request = new SalesFinanceAdmissionRequestV1(Guid.NewGuid(), "SENTETIK", "SENTETIK-correlation", null,
            "SENTETIK-key", Guid.NewGuid(), Guid.NewGuid(), "1", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), null,
            [new(Guid.NewGuid(), Guid.NewGuid(), 1, new(2026, 12, 31), "100.00", null)], ClosesEarlierDocument: closes);
        await new SalesFinanceAdmissionAdapterV1(capture).AdmitAsync(request, CancellationToken.None);
        Assert.Equal(closes, capture.Invoice!.ClosesEarlierDocument);
    }

    private sealed class EconomicDateCapture : IFinanceInvoiceOpenItemAdmissionPortV1
    {
        public FinanceInvoiceOpenItemAdmissionV1? Invoice { get; private set; }
        public Task<FinanceOpenItemAdmissionResult> AdmitAsync(FinanceContext context, CommandMetadata metadata,
            FinanceInvoiceOpenItemAdmissionV1 invoice, CancellationToken cancellationToken)
        {
            Invoice = invoice;
            return Task.FromResult(new FinanceOpenItemAdmissionResult(CommandOutcome.Succeeded, [], false, context.CorrelationId, []));
        }
    }

}
