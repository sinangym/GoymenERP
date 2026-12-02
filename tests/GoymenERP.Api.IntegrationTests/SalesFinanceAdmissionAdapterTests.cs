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
        Assert.Equal(new DateOnly(2026, 12, 31), capture.Invoice.Installments[0].DueOn);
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
