using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinancePaymentAllocationSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Release_before_known_allocation_date_refuses_without_poisoning_historical_SQL_snapshot()
    {
        await using var run = await Run.StartAsync();
        var invoice = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, new(2026, 11, 1), "500.00");
        var payment = await run.RecordPaymentAsync("800.00");
        var request = Allocate(payment, invoice.Installments[0].OpenItemId, "300.00") with { EconomicDate = new(2026, 11, 30) };
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("chronology-create", request)).Outcome);
        var release = new ReleaseFinanceAllocationRequest(request.AllocationId, "1", "2", "SENTETIK", new(2026, 11, 29));

        Assert.Equal(CommandOutcome.ValidationFailed, (await run.ReleaseAsync("chronology-invalid-release", release)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE Version=1 AND ReleaseEconomicDate IS NULL"));
        var historical = await run.AsOfAsync(new(2026, 11, 30));
        Assert.Equal(ReadOutcome.Found, historical.Outcome);
        Assert.Equal("200.00", Assert.Single(historical.Resource!.Items).OutstandingAmount.Money!.Amount);

        var valid = release with { EconomicDate = new(2026, 11, 30) };
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReleaseAsync("chronology-valid-release", valid)).Outcome);
        Assert.True((await run.ReleaseAsync("chronology-valid-release", valid)).IsReplay);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE Version=2 AND ReleaseEconomicDate='2026-11-30'"));
        Assert.Equal("500.00", Assert.Single((await run.AsOfAsync(new(2026, 11, 30))).Resource!.Items).OutstandingAmount.Money!.Amount);
    }

    [SqlServerFact]
    public async Task Verified_allocation_and_release_economic_dates_reconstruct_one_native_SQL_snapshot_and_replay_without_changing_money_or_legacy_dates()
    {
        await using var run = await Run.StartAsync();
        var rollbackGuard = Assert.IsType<SqlOperation>(new RetainAllocationEconomicDates().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(rollbackGuard + "\nSELECT 1;"));
        var invoice = await run.AdmitDatedAsync(FinanceInvoiceProducerV1.Purchasing, new(2026, 11, 1), "500.00");
        var payment = await run.RecordPaymentAsync("800.00");
        var request = Allocate(payment, invoice.Installments[0].OpenItemId, "300.00") with { EconomicDate = new(2026, 11, 30) };
        var created = await run.CreateAsync("dated-create", request);
        Assert.Equal(CommandOutcome.Succeeded, created.Outcome); Assert.Equal(request.EconomicDate, created.Resource!.EconomicDate);
        var refusedRollback = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(rollbackGuard + "\nSELECT 1;"));
        Assert.Equal(52453, refusedRollback.Number);
        var beforeRelease = await run.AsOfAsync(new(2026, 11, 30));
        Assert.Equal(ReadOutcome.Found, beforeRelease.Outcome);
        Assert.Equal("200.00", Assert.Single(beforeRelease.Resource!.Items).OutstandingAmount.Money!.Amount);
        var release = new ReleaseFinanceAllocationRequest(request.AllocationId, "1", "2", "SENTETIK dated release", new(2026, 12, 5));
        var released = await run.ReleaseAsync("dated-release", release);
        Assert.Equal(CommandOutcome.Succeeded, released.Outcome);
        Assert.Equal(request.EconomicDate, released.Resource!.EconomicDate); Assert.Equal(release.EconomicDate, released.Resource.ReleaseEconomicDate);
        foreach (var (date, amount) in new[] { (new DateOnly(2026, 11, 29), "500.00"), (new DateOnly(2026, 11, 30), "200.00"), (new DateOnly(2026, 12, 5), "500.00") })
        {
            var historical = await run.AsOfAsync(date); Assert.Equal(ReadOutcome.Found, historical.Outcome);
            Assert.Equal(amount, Assert.Single(historical.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
        var original = await run.CreateAsync("dated-create", request);
        Assert.True(original.IsReplay); Assert.Equal(created.Resource, original.Resource); Assert.Null(original.Resource!.ReleaseEconomicDate);
        Assert.True((await run.ReleaseAsync("dated-release", release)).IsReplay);
        Assert.Equal(CommandOutcome.IdempotencyConflict, (await run.CreateAsync("dated-create", request with { EconomicDate = new(2026, 12, 1) })).Outcome);
        Assert.Equal(CommandOutcome.IdempotencyConflict, (await run.ReleaseAsync("dated-release", release with { EconomicDate = new(2026, 12, 6) })).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutgoingMoneyEvents"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE EconomicDate='2026-11-30' AND ReleaseEconomicDate='2026-12-05' AND Version=2"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.Commands WHERE CommandName IN ('finance.payment-allocation.create.v1','finance.payment-allocation.release.v1')"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType IN ('finance.payment-allocation.created.v1','finance.payment-allocation.released.v1')"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE OutstandingAmountText='500.00' AND Version=3"));
        var legacy = Allocate(payment, invoice.Installments[0].OpenItemId, "1.00") with { ExpectedOpenItemVersion = "3" };
        Assert.Equal(CommandOutcome.Succeeded, (await run.CreateAsync("legacy-date-unknown", legacy)).Outcome);
        Assert.Equal(ReadOutcome.Unavailable, (await run.AsOfAsync(new(2026, 11, 30))).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.PaymentAllocations WHERE EconomicDate IS NULL AND ReleaseEconomicDate IS NULL"));
    }
}
