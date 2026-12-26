using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>SAT-D544 in Accounting's own table. Every value is SENTETIK.</summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// The difference of the invoice is prepared; then the invoice is cancelled. The record is kept once, the prepared difference can no longer
    /// be approved, no journal is made, the other company sees nothing and the migration does not roll back over the record.
    /// </summary>
    [SqlServerFact]
    public async Task A_cancelled_purchase_invoice_leaves_one_record_and_its_prepared_difference_is_never_posted()
    {
        await using var run = await Run.Start(); var period = await run.Period();
        var guard = Assert.IsType<SqlOperation>(new AddPurchaseCostReversals().DownOperations[0]).Sql;
        Assert.Equal(1, await run.Scalar(guard + "\nSELECT 1;"));
        var reader = new RoundedCostReader(run.Source.Facts, new("648", "5"), purchase: true);
        await using var scope = run.Open(); var store = Costs(scope, reader);
        await store.AcceptAsync(reader.Envelope);
        var received = Assert.Single(await store.ListAsync(AccountingInventoryCostKindV1.PurchaseInvoiceDifference));
        await store.PrepareAsync(received.ProposalId, received.Kind, CostPreparation(period), Maker, Fence, Metadata(Maker));

        var cards = new ComparisonCards { Class = InvoiceLineCogsClassificationV1.TradeGoods };
        var before = (await Comparison(scope, cards).ReadAsync(November, November)).Rows;
        Assert.Contains("129.60", new[] { before[4].Erp, before[5].Erp });

        var reversed = Reversal(received.EventId, "-1296");
        await Deliver(reversed); await Deliver(reversed);
        // The cost screen no longer shows it as waiting for an approval that can only be refused.
        Assert.Equal(("Cancelled", true), Assert.Single(await store.ListAsync(received.Kind)) is var listed ? (listed.Status, listed.CancellationId is not null) : default);
        Assert.True((await store.ReadInventoryCostDecisionAsync(received.ProposalId, received.Kind, null, Fence))!.SourceCancelled);
        Assert.Equal("inventory_cost_source_cancelled", (await Assert.ThrowsAsync<AccountingStoreException>(() =>
            store.ApproveAsync(received.ProposalId, received.Kind, 2, Checker, Fence, Metadata(Checker)))).Code);
        Assert.Equal("inventory_cost_source_cancelled", (await Assert.ThrowsAsync<AccountingStoreException>(() =>
            store.PrepareAsync(received.ProposalId, received.Kind, CostPreparation(period) with { ExpectedVersion = 2 }, Maker, Fence, Metadata(Maker)))).Code);

        var item = Assert.Single((await Read(Company)).Items);
        Assert.Equal(("-129.60", "-302.40", "-432.00"), (item.ReversedDifference, item.SalesAdjustment, item.Total));
        Assert.Contains(AccountingPurchaseCostReversalReasonsV1.OwnerUndecided, item.Reasons);
        Assert.Contains(AccountingPurchaseCostReversalReasonsV1.OriginalNotPosted, item.Reasons);
        Assert.Empty((await Read(TestCompanyIds.CompanyB)).Items);

        // The month of the invoice no longer counts the difference; the month of the cancellation tells the sold part apart from both accounts.
        var range = await Comparison(scope, cards).ReadAsync(November, new DateOnly(2026, 12, 1));
        Assert.Equal(("0.00", "0.00"), (range.Rows[4].Erp, range.Rows[5].Erp));
        Assert.DoesNotContain((await Comparison(scope, cards).ReadAsync(November, November)).Rows[5].Notes, note => note.Code == AccountingCostComparisonNotesV1.PurchaseCancellationApart);
        Assert.All(range.Rows.Skip(4), row => Assert.Contains(new AccountingCostComparisonNoteV1(AccountingCostComparisonNotesV1.PurchaseCancellationApart, 1, "-302.40"), row.Notes));

        // The same event with another amount, and a second event of the same invoice or of the same difference.
        foreach (var conflict in new[] { reversed with { PayloadJson = Reversal(received.EventId, "-1297", reversed.EventId).PayloadJson }, Reversal(null, "0"), Reversal(received.EventId, "-1296", invoice: Guid.NewGuid()) })
            Assert.Equal("purchase_cost_reversal_source_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => Deliver(conflict))).Code);
        Assert.Equal((1, 0), (await run.Count("accounting.PurchaseCostReversals"), await run.Count("accounting.Journals")));

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.Scalar(guard + "\nSELECT 1;"));
        Assert.Equal((52758, 1), (refused.Number, await run.Count("accounting.PurchaseCostReversals")));

        async Task Deliver(WorkInboxEventV1 envelope)
        {
            await using var services = run.Factory.Services.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ICompanyContext>().Set(envelope.CompanyId);
            await services.ServiceProvider.GetRequiredService<AccountingPurchaseCostReversalInboxConsumerV1>().HandleAsync(envelope, CancellationToken.None);
        }

        async Task<AccountingPurchaseCostReversalListV1> Read(Guid company)
        {
            await using var services = run.Factory.Services.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            return await services.ServiceProvider.GetRequiredService<IAccountingPurchaseCostReversalStoreV1>().ReadAsync();
        }
    }

    private static readonly Guid CancelledPurchase = Guid.Parse("b5440000-0000-4000-8000-000000000004");

    private static WorkInboxEventV1 Reversal(Guid? difference, string tenths, Guid? id = null, Guid? invoice = null)
    {
        var eventId = id ?? Guid.NewGuid();
        return new(AccountingPurchaseCostReversalInboxV1.SourceName, eventId, Company, AccountingPurchaseCostReversalInboxV1.EventType, 1, JsonSerializer.Serialize(new
        {
            eventId, companyId = Company, cancellationId = Guid.NewGuid(), invoiceId = invoice ?? CancelledPurchase, invoiceCostEventId = Guid.NewGuid(), cancelledOn = "2026-12-24",
            cancelledBy = "SENTETIK", stockValueEffect = new { numerator = "-48", denominator = "1" }, reversedCostDifferenceEventId = difference,
            reversedCostDifferenceEffect = new { numerator = tenths, denominator = "10" },
            shipments = new[] { new { correctionId = Guid.NewGuid(), shipmentId = Guid.NewGuid(), movementId = Guid.NewGuid(), sequence = 1, productId = Guid.NewGuid(), saleDate = "2026-11-28",
                quantityKg = "10", previousUnitCostPerKg = 58.24m, unitCostPerKg = 28m, costOfSalesAdjustment = new { numerator = "-3024", denominator = "10" } } },
        }), new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), "SENTETIK", null);
    }
}
