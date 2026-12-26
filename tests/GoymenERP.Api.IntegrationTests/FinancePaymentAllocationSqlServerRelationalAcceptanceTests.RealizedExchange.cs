using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    private static readonly Guid FxDollar = Guid.Parse("7c3f1f72-8d4c-4e9f-a021-3c4d5e6f70d1");

    [SqlServerFact]
    public async Task A_foreign_payment_allocation_records_one_immutable_realized_difference_and_the_Down_refuses_while_facts_exist()
    {
        // FX-C (FNS-D158, FNS-D160, FNS-D164): actual Finance admission of a USD purchase invoice at 34.25, a recorded USD
        // payment and the actual allocation service in SQL Server, with a synthetic TCMB rate of 35 on the payment day.
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddRealizedExchangeDifferences().DownOperations[0]).Sql;
        await run.ScalarAsync<int>(guard + "\nSELECT 1;");

        var invoice = await run.AdmitForeignPayableAsync("1000.00", "34.25", "34250.00");
        var payment = await run.RecordPaymentAsync("1000.00", currency: FxDollar);
        var request = Allocate(payment, invoice.Installments[0].OpenItemId, "400.00");
        var created = await run.CreateWithRatesAsync("fx-realized", request);
        Assert.Equal(CommandOutcome.Succeeded, created.Outcome);

        // 400 × 34.25 = 13700.00 base; 400 × 35 = 14000.00 settled; a payable worth more is a loss of 300.00.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences WHERE AllocationId = @id AND SourceKind = 2 "
            + "AND EventKind = 1 AND State = 1 AND AmountText = '400.00' AND InvoiceRateText = '34.25' "
            + "AND SettlementRateText = '35' AND BaseTryText = '13700.00' AND SettledTryText = '14000.00' "
            + "AND Effect = 2 AND DifferenceText = '300.00'", ("@id", request.AllocationId)));
        // The allocation is the money-side change; no second outgoing money event exists.
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OutgoingMoneyEvents WHERE PaymentId = @id", ("@id", payment)));

        var update = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE finance.RealizedExchangeDifferences SET DifferenceText = '1.00'; SELECT 1;"));
        Assert.Equal(52580, update.Number);
        var delete = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "DELETE FROM finance.RealizedExchangeDifferences; SELECT 1;"));
        Assert.Equal(52580, delete.Number);
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(guard + "\nSELECT 1;"));
        Assert.Equal(52581, refused.Number);

        var released = await run.ReleaseWithRatesAsync("fx-realized-release",
            new ReleaseFinanceAllocationRequest(request.AllocationId, "1", "2", "SENTETIK release", null));
        Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences r JOIN finance.RealizedExchangeDifferences o "
            + "ON r.ReversesId = o.Id AND r.CompanyId = o.CompanyId WHERE r.EventKind = 2 AND r.AllocationId = @id "
            + "AND r.DifferenceText = o.DifferenceText AND r.Effect = o.Effect", ("@id", request.AllocationId)));

        // A fact is superseded at most once: a completion of the already reversed fact (a release racing a completion)
        // cannot commit beside the reversal (filtered unique ReversesId index).
        var raced = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "INSERT INTO finance.RealizedExchangeDifferences (Id, CompanyId, SourceKind, AllocationId, EventKind, ReversesId, "
            + "OpenItemId, PartyId, CompanyAccountId, CurrencyId, AmountText, State, InvoiceRateText, SettlementDay, "
            + "SettlementRateText, BaseTryText, SettledTryText, Effect, DifferenceText, EconomicDate, CreatedBy, CreatedAtUtc) "
            + "SELECT NEWID(), CompanyId, SourceKind, AllocationId, 3, Id, OpenItemId, PartyId, CompanyAccountId, CurrencyId, "
            + "AmountText, 1, InvoiceRateText, SettlementDay, SettlementRateText, BaseTryText, SettledTryText, Effect, "
            + "DifferenceText, EconomicDate, CreatedBy, CreatedAtUtc FROM finance.RealizedExchangeDifferences "
            + "WHERE AllocationId = @id AND EventKind = 1; SELECT 1;", ("@id", request.AllocationId)));
        Assert.Equal(2601, raced.Number);

        // SAT-D96 confirmed invoice cancellation releases the allocation; its realized difference is reversed in the same save.
        var secondPayment = await run.RecordPaymentAsync("400.00", currency: FxDollar);
        var second = Allocate(secondPayment, invoice.Installments[0].OpenItemId, "400.00") with { ExpectedOpenItemVersion = "3" };
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateWithRatesAsync("fx-realized-2", second)).Outcome);
        Assert.Equal(CommandOutcome.Succeeded,
            (await run.CancelAsync("fx-realized-cancel", invoice, releaseActiveAllocations: true)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.RealizedExchangeDifferences r JOIN finance.RealizedExchangeDifferences o "
            + "ON r.ReversesId = o.Id AND r.CompanyId = o.CompanyId WHERE r.EventKind = 2 AND o.EventKind = 1 "
            + "AND r.AllocationId = @id AND r.DifferenceText = '300.00' AND r.Effect = 2", ("@id", second.AllocationId)));
    }

    private sealed class FxSqlRates : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => Lira;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            Task.FromResult(currencyId == FxDollar
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, 35m)
                : FinanceTryRateAnswerV1.None);
    }

    private sealed partial class Run
    {
        public async Task<FinanceInvoiceOpenItemAdmissionV1> AdmitForeignPayableAsync(string amount, string rate, string functional,
            DateOnly? economicDate = null)
        {
            var invoice = new FinanceInvoiceOpenItemAdmissionV1(Guid.NewGuid(), FinanceInvoiceProducerV1.Purchasing,
                Guid.NewGuid(), "invoice-v1", Party, Account, FxDollar, rate,
                [new FinanceInvoiceInstallmentV1(Guid.NewGuid(), Guid.NewGuid(), 1, new DateOnly(2026, 12, 1), amount, functional)],
                EconomicDate: economicDate);
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = SyntheticFinanceOpeningCutoffDate.Dated(new FinanceInvoiceOpenItemAdmissionService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticParty(), new SyntheticAdmissionAuthority(), collector,
                new FinanceAuditEnvelope("synthetic.finance.invoice-open-items.admit", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, SyntheticFinanceOpeningCutoffDate.Default));
            var result = await service.AdmitAsync(new FinanceContext(CompanyA, Actor, $"fx-{Guid.NewGuid():N}", null),
                new CommandMetadata($"fx-admit-{invoice.InvoiceId:N}"), invoice, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return invoice;
        }

        public Task<FinancePaymentAllocationCommandResult> CreateWithRatesAsync(string key,
            CreateFinancePaymentAllocationRequest request) =>
            WithRatesAsync((service, context) =>
                service.CreateAsync(context, new CommandMetadata($"fx-{key}"), request, CancellationToken.None));

        public Task<FinancePaymentAllocationCommandResult> ReleaseWithRatesAsync(string key,
            ReleaseFinanceAllocationRequest request) =>
            WithRatesAsync((service, context) =>
                service.ReleaseAsync(context, new CommandMetadata($"fx-{key}"), request, CancellationToken.None));

        private async Task<FinancePaymentAllocationCommandResult> WithRatesAsync(
            Func<FinancePaymentAllocationService, FinanceContext, Task<FinancePaymentAllocationCommandResult>> call)
        {
            var (companyContext, collector) = Scope(CompanyA);
            await using var dbContext = new FinanceDbContext(Options(companyContext, collector), companyContext);
            var service = new FinancePaymentAllocationService(dbContext, companyContext,
                new FixedCurrentUser(Actor, CompanyA), new SyntheticPermissions([PermissionDecision.Allowed]), collector,
                new FinanceAuditEnvelope("synthetic.finance.allocations.write", ["SENTETIK-FINANCE"], "Web"),
                TimeProvider.System, new FxSqlRates());
            return await call(service, new FinanceContext(CompanyA, Actor, $"fx-{Guid.NewGuid():N}", null));
        }
    }
}
