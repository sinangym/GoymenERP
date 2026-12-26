using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KT-16 / YOL-D153 on a REAL SQL Server: an approved customer return Finance refused for good (SYNTHETIC Finance refusal record —
/// Finance 52702 is not built yet) is closed through the REAL Sales store by a second person with a reason. The state, the facts,
/// the attempt and the audit are one save; the guard trigger takes 3 → 7 only; the maker-checker check refuses the approver as the
/// closer even through raw SQL; a temporary refusal leaves it approved; the closed return takes no further step (51255); and the
/// migration's Down refuses with 52703 while such a closure exists.
/// </summary>
public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    private const string FinanceCloser = "SENTETIK-return-finance-closer";

    private sealed class SyntheticFinanceRefusals : ISalesCustomerReturnFinanceRefusalSourceV1
    {
        public SalesCustomerReturnFinanceRefusalPermanenceV1 Permanence { get; set; } = SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent;
        public Guid RefusalId { get; } = Guid.NewGuid();

        public Task<SalesCustomerReturnFinanceRefusalReadV1?> ReadAsync(Guid companyId, Guid salesCustomerReturnId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult<SalesCustomerReturnFinanceRefusalReadV1?>(new(companyId, salesCustomerReturnId,
                SalesCustomerReturnFinanceStateV1.Refused, new SalesCustomerReturnFinanceRefusalFactV1(RefusalId,
                    "finance_original_invoice_cancelled", Permanence, DateTimeOffset.UtcNow, 3, "SENTETIK orijinal fatura iptal")));
    }

    /// <summary>A SYNTHETIC Finance whose original invoice is cancelled: every answer refuses, and only the OFFER records the refusal.</summary>
    private sealed class CancelledInvoiceFinance : ISalesCustomerReturnFinancePortV1, ISalesCustomerReturnFinanceRefusalSourceV1
    {
        private const string Code = "finance_customer_return_invoice_cancelled";

        private SalesCustomerReturnFinanceRefusalFactV1? recorded;

        public int Offers { get; private set; }

        public Task<SalesCustomerReturnInstallmentAnswerV1> ReadInstallmentsAsync(SalesCustomerReturnInstallmentQueryV1 query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesCustomerReturnInstallmentAnswerV1(SalesCustomerReturnFinanceOutcomeV1.Refused, Code, false, null, null, []));

        public Task<SalesCustomerReturnFinanceAcceptedV1> ReadAcceptedAsync(SalesCustomerReturnFinanceAcceptedQueryV1 query,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SalesCustomerReturnFinanceAcceptedV1(SalesCustomerReturnFinanceOutcomeV1.Admitted, null, null));

        public Task<SalesCustomerReturnFinanceAnswerV1> OfferAsync(SalesCustomerReturnFinanceOfferV1 offer, CancellationToken cancellationToken = default)
        {
            Offers++;
            recorded = new(Guid.NewGuid(), Code, SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent, DateTimeOffset.UtcNow,
                long.Parse(offer.DocumentVersion, System.Globalization.CultureInfo.InvariantCulture), "SENTETIK fatura iptal");
            return Task.FromResult(new SalesCustomerReturnFinanceAnswerV1(offer.CustomerReturnId, SalesCustomerReturnFinanceOutcomeV1.Refused, Code));
        }

        public Task<SalesCustomerReturnFinanceRefusalReadV1?> ReadAsync(Guid companyId, Guid salesCustomerReturnId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(recorded is null ? null
                : (SalesCustomerReturnFinanceRefusalReadV1?)new(companyId, salesCustomerReturnId, SalesCustomerReturnFinanceStateV1.Refused, recorded));
    }

    [SqlServerFact]
    public async Task KT16_v2_a_return_of_a_cancelled_invoice_reaches_Finance_through_the_finalisation_and_is_then_closed_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("kt16v2");
        var finance = new CancelledInvoiceFinance();
        await using var scope = run.SalesStore(CompanyA);
        var preparer = run.Service(scope.Store, CompanyA, Preparer, finance);
        var finalizer = run.Service(scope.Store, CompanyA, Finalizer, finance);
        var closer = run.Service(scope.Store, CompanyA, FinanceCloser, finance).WithFinanceRefusals(finance);
        var id = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-KT16V2", Day,
            [new CreateSalesCustomerReturnLineRequest(invoice.Lines.Single(item => item.LineNo == 1).Id, "1")], shipment),
            Metadata("k-create-kt16v2"))).CustomerReturn.Id;
        await preparer.SubmitCustomerReturnAsync(id, new SalesDraftStateCommandRequest("1"), Metadata("k-submit-kt16v2"));
        await run.Service(scope.Store, CompanyA, Approver, finance).ApproveCustomerReturnAsync(id, new SalesDraftStateCommandRequest("2"),
            Metadata("k-approve-kt16v2"));
        Task<SalesCustomerReturnCommandResult> CloseAsync(string key) => closer.CloseCustomerReturnAfterFinanceRefusalAsync(id,
            new SalesDraftStateCommandRequest("3", "Asıl fatura iptal edildi"), Metadata(key));

        // Reading the installments records nothing at Finance, so the closure has no refusal to stand on.
        Assert.Equal(422, (await Assert.ThrowsAsync<SalesDraftServiceException>(() => finalizer.GetCustomerReturnInstallmentsAsync(id))).Status);
        Assert.Equal((409, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalNotPermanent),
            await Assert.ThrowsAsync<SalesDraftServiceException>(() => CloseAsync("k-close-early")) is var early ? (early.Status, early.Code) : default);
        Assert.Equal(0, finance.Offers);

        // The finalisation takes it to Finance, which refuses and records; nothing of Sales moves and the return is closed on it.
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => finalizer.FinalizeCustomerReturnAsync(id,
            new FinalizeSalesCustomerReturnRequest("3"), Metadata("k-final-kt16v2")));
        Assert.Equal((422, SalesCustomerReturnProblemCodesV1.FinanceRefused, 1), (refused.Status, refused.Code, finance.Offers));
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT [State] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", id)));
        Assert.Equal("FinanceRefusedClosed", (await CloseAsync("k-close-kt16v2")).CustomerReturn.State);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns] WHERE [FinalizationSequence] IS NOT NULL"));
    }

    [SqlServerFact]
    public async Task SAT_D545_a_return_closed_after_a_Finance_refusal_raises_no_credit_and_the_correct_return_of_the_whole_line_opens_again_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("d545");
        var line = invoice.Lines.Single(item => item.LineNo == 1);
        var refusals = new SyntheticFinanceRefusals();
        var finance = new FinancePort();
        await using var scope = run.SalesStore(CompanyA);
        var preparer = run.Service(scope.Store, CompanyA, Preparer, finance);
        var approver = run.Service(scope.Store, CompanyA, Approver, finance);
        var closer = run.Service(scope.Store, CompanyA, FinanceCloser, finance).WithFinanceRefusals(refusals);
        var stuck = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-D545", Day,
            [new CreateSalesCustomerReturnLineRequest(line.Id, "3")], shipment), Metadata("k-create-d545"))).CustomerReturn.Id;
        await preparer.SubmitCustomerReturnAsync(stuck, new SalesDraftStateCommandRequest("1"), Metadata("k-submit-d545"));
        await approver.ApproveCustomerReturnAsync(stuck, new SalesDraftStateCommandRequest("2"), Metadata("k-approve-d545"));
        var outboxBefore = await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[OutboxMessages]");

        // SAT-D545: the refusal raises NO credit for the customer — no Finance reversal call, no outbox event, no finalisation.
        await closer.CloseCustomerReturnAfterFinanceRefusalAsync(stuck,
            new SalesDraftStateCommandRequest("3", "Finans orijinal faturayı iptal etti"), Metadata("k-close-d545"));
        Assert.Equal((0, outboxBefore, 7, 0), (finance.Calls,
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[OutboxMessages]"),
            await run.ScalarAsync<int>("SELECT [State] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", stuck)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturns] WHERE [FinalizationSequence] IS NOT NULL AND [Id] = @id", ("@id", stuck))));

        // The correct return of the WHOLE line opens again and is approved: the closed one never counted as a prior return.
        var correct = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-D545-DOGRU", Day,
            [new CreateSalesCustomerReturnLineRequest(line.Id, "3")], shipment), Metadata("k-create-d545-2"))).CustomerReturn.Id;
        await preparer.SubmitCustomerReturnAsync(correct, new SalesDraftStateCommandRequest("1"), Metadata("k-submit-d545-2"));
        var approved = await approver.ApproveCustomerReturnAsync(correct, new SalesDraftStateCommandRequest("2"), Metadata("k-approve-d545-2"));
        Assert.Equal("Approved", approved.CustomerReturn.State);
        Assert.Equal(7, await run.ScalarAsync<int>("SELECT [State] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", stuck)));
    }

    [SqlServerFact]
    public async Task KT16_an_approved_return_Finance_refused_for_good_is_closed_once_by_a_second_person_and_stays_on_record_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddCustomerReturnFinanceRefusalClosure().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(guard + " SELECT 1"));
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("kt16");
        var line = invoice.Lines.Single(item => item.LineNo == 1);
        var refusals = new SyntheticFinanceRefusals { Permanence = SalesCustomerReturnFinanceRefusalPermanenceV1.Temporary };
        await using var scope = run.SalesStore(CompanyA);
        var preparer = run.Service(scope.Store, CompanyA, Preparer, null);
        var approver = run.Service(scope.Store, CompanyA, Approver, null).WithFinanceRefusals(refusals);
        var closer = run.Service(scope.Store, CompanyA, FinanceCloser, null).WithFinanceRefusals(refusals);
        var id = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-KT16", Day,
            [new CreateSalesCustomerReturnLineRequest(line.Id, "1")], shipment), Metadata("k-create-kt16"))).CustomerReturn.Id;
        await preparer.SubmitCustomerReturnAsync(id, new SalesDraftStateCommandRequest("1"), Metadata("k-submit-kt16"));
        await approver.ApproveCustomerReturnAsync(id, new SalesDraftStateCommandRequest("2"), Metadata("k-approve-kt16"));

        // A temporary refusal leaves it approved (409, not recorded); the approver never closes (recorded 409).
        var temporary = await Assert.ThrowsAsync<SalesDraftServiceException>(() => closer.CloseCustomerReturnAfterFinanceRefusalAsync(id,
            new SalesDraftStateCommandRequest("3", "Finans reddetti"), Metadata("k-close-temp")));
        Assert.Equal((409, SalesCustomerReturnFinanceRefusalProblemCodesV1.RefusalNotPermanent), (temporary.Status, temporary.Code));
        refusals.Permanence = SalesCustomerReturnFinanceRefusalPermanenceV1.Permanent;
        var self = await Assert.ThrowsAsync<SalesDraftServiceException>(() => approver.CloseCustomerReturnAfterFinanceRefusalAsync(id,
            new SalesDraftStateCommandRequest("3", "Finans reddetti"), Metadata("k-close-self")));
        Assert.Equal((409, SalesCustomerReturnProblemCodesV1.SelfApproval), (self.Status, self.Code));
        // Raw SQL cannot make the approver the closer either (CK_CustomerReturns_MakerChecker).
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE [sales].[CustomerReturns] SET [State] = 7, [FinanceClosedBy] = [ApprovedBy], [FinanceClosedAtUtc] = SYSDATETIMEOFFSET(), "
            + "[FinanceClosureReason] = N'x', [FinanceRefusalId] = NEWID(), [FinanceRefusalCode] = N'x', [Version] = 4 WHERE [Id] = @id; SELECT 1",
            ("@id", id)))).Number);
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT [State] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", id)));

        var closed = await closer.CloseCustomerReturnAfterFinanceRefusalAsync(id,
            new SalesDraftStateCommandRequest("3", "Finans orijinal faturayı iptal etti"), Metadata("k-close"));
        Assert.Equal(("FinanceRefusedClosed", "4"), (closed.CustomerReturn.State, closed.CustomerReturn.Version));
        var replay = await closer.CloseCustomerReturnAfterFinanceRefusalAsync(id,
            new SalesDraftStateCommandRequest("3", "Finans orijinal faturayı iptal etti"), Metadata("k-close"));
        Assert.True(replay.IsReplay);
        Assert.Equal((7, FinanceCloser, "finance_original_invoice_cancelled", 1, 1), (
            await run.ScalarAsync<int>("SELECT [State] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", id)),
            await run.ScalarAsync<string>("SELECT [FinanceClosedBy] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", id)),
            await run.ScalarAsync<string>("SELECT [FinanceRefusalCode] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", id)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [sales].[CustomerReturnAttempts] WHERE [CommandName] = N'"
                + SalesCustomerReturnCommands.CloseAfterFinanceRefusalV1 + "' AND [Outcome] = 1"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM [audit].[AuditEvents] WHERE [EntityType] = N'Sales.CustomerReturn' "
                + "AND [EventType] = N'sales.customer-return.closed-after-finance-refusal.v1' AND [ActorId] = @actor", ("@actor", FinanceCloser))));
        var view = await closer.GetCustomerReturnFinanceClosureAsync(id);
        Assert.Equal(("RefusedPermanent", "Unknown", refusals.RefusalId), (view.FinanceReading, view.PhysicalReceipt, view.Closure!.FinanceRefusalId));

        // Terminal: no further step, even through raw SQL (51255); the return never counted, so a new return of the line still fits.
        Assert.Equal(51255, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE [sales].[CustomerReturns] SET [FinanceClosureReason] = N'SENTETIK-other', [Version] = [Version] + 1 WHERE [Id] = @id; SELECT 1",
            ("@id", id)))).Number);
        var again = await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-KT16-2", Day,
            [new CreateSalesCustomerReturnLineRequest(line.Id, "1")], shipment), Metadata("k-create-kt16-2"));
        Assert.Equal("Draft", again.CustomerReturn.State);

        // The rollback refuses while the closure exists (52703); the row stays.
        Assert.Equal(52703, (await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + " SELECT 1"))).Number);
        Assert.Equal(7, await run.ScalarAsync<int>("SELECT [State] FROM [sales].[CustomerReturns] WHERE [Id] = @id", ("@id", id)));
    }
}
