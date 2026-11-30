using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceInvoiceOpenItemAdmissionSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Verified_invoice_economic_dates_drive_historical_read_and_replay_without_backfilling_unknown_admissions()
    {
        await using var run = await Run.StartAsync();
        var rollbackGuard = Assert.IsType<SqlOperation>(new RetainInvoiceEconomicDates().DownOperations[0]).Sql;
        Assert.Equal(1, await run.ScalarAsync<int>(rollbackGuard + "\nSELECT 1;"));
        var economicDate = new DateOnly(2000, 1, 1);
        var invoice = Invoice(FinanceInvoiceProducerV1.Sales, Lira, null, Installment(1, "100.00"))
            with { EconomicDate = economicDate };
        Assert.Equal(CommandOutcome.Succeeded, (await run.AdmitAsync(CompanyA, "economic-date", invoice)).Outcome);
        var blockedRollback = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(rollbackGuard + "\nSELECT 1;"));
        Assert.Equal(52450, blockedRollback.Number);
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
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReturnWithEconomicDateAsync(invoice, "25.25", economicDate.AddDays(10))).Outcome);
        Assert.Equal(CommandOutcome.Succeeded, (await run.ReturnWithEconomicDateAsync(invoice, "74.75", economicDate.AddDays(20))).Outcome);
        await using (var db = run.EconomicDateContext())
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var owner = new FinanceOpenItemReadService(db, company, new FixedCurrentUser(Actor, CompanyA), new HistoricalReadPermission());
            var context = new FinanceContext(CompanyA, Actor, "SENTETIK-dated-credit-proof", null);
            foreach (var (days, amount, status) in new[]
            {
                (0, "100.00", FinanceOpenItemStatusV1.Open), (10, "74.75", FinanceOpenItemStatusV1.Open),
                (20, "0.00", FinanceOpenItemStatusV1.Closed),
            })
            {
                var historical = await owner.ListAsOfAuthorizedAsync(context, economicDate.AddDays(days), FinanceOpenItemDirectionV1.Receivable,
                    new SourceListRequest(null), CancellationToken.None);
                Assert.Equal(ReadOutcome.Found, historical.Outcome);
                var item = Assert.Single(historical.Resource!.Items);
                Assert.Equal(amount, item.OutstandingAmount.Money!.Amount); Assert.Equal(status, item.Status);
            }
            var retained = await db.OpenItems.AsNoTracking().SingleAsync(row => row.Id == invoice.Installments[0].OpenItemId);
            Assert.Equal("0.00", retained.OutstandingAmountText); Assert.Equal(3, retained.Version);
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
        public async Task<FinanceInvoiceAcceptanceResultV2> ReturnWithEconomicDateAsync(FinanceInvoiceOpenItemAdmissionV1 invoice,
            string amount, DateOnly businessDate)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var audit = new AuditEventCollector();
            await using var db = new FinanceDbContext(Options(company, audit), company);
            var owner = new FinanceInvoiceAcceptanceService(db, company, new FixedCurrentUser(Actor, CompanyA),
                new EconomicReturnAuthority(), audit, new FinanceAuditEnvelope("synthetic.finance.invoice-acceptances.accept",
                    ["SENTETIK-FINANCE"], "Web"), TimeProvider.System);
            return await owner.AcceptAsync(new(CompanyA, Actor, "SENTETIK-return-date", null),
                new CommandMetadata($"economic-date-credit-{Guid.NewGuid():N}"),
                new FinanceInvoiceAcceptanceV2(Guid.NewGuid(), FinanceInvoiceProducerV1.Sales, FinanceInvoiceAcceptanceKindV2.CustomerReturn,
                    Guid.NewGuid(), "1", invoice.InvoiceId, invoice.InvoiceVersion, invoice.PartyId, invoice.CompanyAccountId,
                    invoice.CurrencyId, amount, null, businessDate), CancellationToken.None);
        }
    }

    private sealed class EconomicReturnAuthority : IFinanceInvoiceAcceptanceAuthorityV2
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceInvoiceProducerV1 producer,
            FinanceInvoiceAcceptanceKindV2 kind, Guid documentId, CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class HistoricalReadPermission : IFinancePermissionPort
    {
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Equal(CompanyA, context.CompanyId); Assert.Equal(Actor, context.ActorId);
            // Explicit synthetic metadata+amount image for the actual owner read; no generic action fallback.
            return Task.FromResult<FinanceOpenItemReadAuthorityV1?>(new(context.CompanyId, context.ActorId,
                PermissionDecision.Allowed, PermissionDecision.Allowed));
        }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }
}
