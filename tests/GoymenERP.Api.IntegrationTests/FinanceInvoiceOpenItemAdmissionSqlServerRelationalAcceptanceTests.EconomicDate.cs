using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Verified_invoice_economic_dates_drive_historical_read_and_replay_without_backfilling_unknown_admissions()
    {
        await using var run = await Run.StartAsync();
        var economicDate = new DateOnly(2000, 1, 1);
        var invoice = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "100.00"))
            with { EconomicDate = economicDate };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "economic-date", invoice)).Outcome);
        Assert.True((await run.AdmitAsync(CompanyA, "economic-date", invoice)).IsReplay);
        Assert.Equal(CommandOutcome.IdempotencyConflict,
            (await run.AdmitAsync(CompanyA, "economic-date", invoice with { EconomicDate = economicDate.AddDays(1) })).Outcome);
        await using (var db = run.EconomicDateContext())
        {
            var row = await db.OpenItems.AsNoTracking().SingleAsync(item => item.Id == invoice.Installments[0].OpenItemId);
            Assert.Equal(economicDate, row.EconomicDate);
            Assert.NotEqual(economicDate, DateOnly.FromDateTime(row.CreatedAtUtc.UtcDateTime));
            var company = new CompanyContext(); company.Set(CompanyA);
            var owner = new FinanceOpenItemReadService(db, company, new FixedCurrentUser(Actor, CompanyA), new HistoricalReadPermission());
            var context = new FinanceContext(CompanyA, Actor, "SENTETIK-historical-read", null);
            var before = await owner.ListAsOfAuthorizedAsync(context, economicDate.AddDays(-1), FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, before.Outcome); Assert.Empty(before.Resource!.Items);
            var atDate = await owner.ListAsOfAuthorizedAsync(context, economicDate, FinanceOpenItemDirectionV1.Receivable,
                new SourceListRequest(null), CancellationToken.None);
            Assert.Equal(ReadOutcome.Found, atDate.Outcome);
            Assert.Equal("100.00", Assert.Single(atDate.Resource!.Items).OutstandingAmount.Money!.Amount);
        }
        var legacy = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "10.00"));
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "unknown-economic-date", legacy)).Outcome);
        Assert.True((await run.AdmitAsync(CompanyA, "unknown-economic-date", legacy with { EconomicDate = economicDate })).IsReplay);
        await using (var db = run.EconomicDateContext())
        {
            var row = await db.OpenItems.SingleAsync(item => item.Id == legacy.Installments[0].OpenItemId);
            Assert.Null(row.EconomicDate);
            var company = new CompanyContext(); company.Set(CompanyA);
            var owner = new FinanceOpenItemReadService(db, company, new FixedCurrentUser(Actor, CompanyA), new HistoricalReadPermission());
            var read = await owner.ListAsOfAuthorizedAsync(new(CompanyA, Actor, "SENTETIK-unknown-date", null), economicDate,
                FinanceOpenItemDirectionV1.Receivable, new SourceListRequest(null), CancellationToken.None);
            Assert.Equal(ReadOutcome.Unavailable, read.Outcome); Assert.Null(read.Resource);
            row.EconomicDate = economicDate;
            await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE SourceId IN (@a,@b)",
            ("@a", invoice.InvoiceId), ("@b", legacy.InvoiceId)));
    }

    private sealed partial class Run
    {
        public FinanceDbContext EconomicDateContext() => Context(CompanyA, null);
    }

    private sealed class HistoricalReadPermission : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }
}
