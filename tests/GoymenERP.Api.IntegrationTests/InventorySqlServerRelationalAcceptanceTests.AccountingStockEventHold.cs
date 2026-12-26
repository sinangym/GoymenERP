using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>Real producer to real reader (K-110): what Inventory wrote is read from its own source and kept by Accounting's consumer.</summary>
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>Delivers each named event twice; Accounting keeps one waiting document per event and writes no voucher or journal.</summary>
    private static async Task AssertAccountingKeepsStockEventsAsync(Run run, params (string EventType, string Reason)[] expected)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        IReadOnlyList<WorkOutboxEventV1> published;
        await using (var inventory = run.Context(CompanyA))
            published = await new InventoryOutboxEventSource(inventory, company).ReadAfterAsync(null, 500, CancellationToken.None);
        var subscribed = AccountingStockEventHoldInboxV1.Subscriptions.Select(item => item.EventType).ToHashSet(StringComparer.Ordinal);
        var events = published.Where(item => subscribed.Contains(item.EventType)).ToArray();
        Assert.Equal(expected.Select(item => item.EventType).Order(StringComparer.Ordinal),
            events.Select(item => item.EventType).Order(StringComparer.Ordinal));

        AccountingDbContext Accounting() => new(new DbContextOptionsBuilder<AccountingDbContext>().UseSqlServer(
            run.Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema)).Options, company);
        await using (var database = Accounting()) await database.Database.MigrateAsync();
        foreach (var item in events.Concat(events))
        {
            await using var database = Accounting();
            var consumer = new AccountingStockEventHoldInboxConsumerV1(
                new AccountingStockEventHoldStoreV1(database, company, new AuditEventCollector(), TimeProvider.System), company);
            await consumer.HandleAsync(new WorkInboxEventV1(InventoryOutboxContractV1.SourceName, item.EventId, item.CompanyId, item.EventType,
                item.Version, item.PayloadJson, item.OccurredAtUtc, item.CorrelationId, item.CausationId), CancellationToken.None);
        }

        await using var kept = Accounting();
        Assert.Equal(expected.Select(item => item.Reason).Order(StringComparer.Ordinal),
            (await kept.SourceDocumentAdmissions.AsNoTracking().ToListAsync()).Select(row => row.ReasonCode).Order(StringComparer.Ordinal));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT (SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDrafts) + (SELECT COUNT(*) FROM accounting.Journals)"));
    }
}
