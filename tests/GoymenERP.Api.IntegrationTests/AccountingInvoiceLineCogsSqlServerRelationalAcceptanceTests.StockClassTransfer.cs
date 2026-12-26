using System.Text.Json;
using GoymenERP.BuildingBlocks.Messaging;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D272/D273 in Accounting's own table. Every value is SENTETIK.</summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// A change is kept once and the undo is a second record; whoever owns the voucher, no journal is made. The other company sees nothing, the cost
    /// comparison tells the corrected sale apart from 620 and 621, and the migration does not roll back over a record.
    /// </summary>
    [SqlServerFact]
    public async Task A_changed_stock_class_is_kept_once_with_its_amounts_and_makes_no_journal_whoever_owns_the_voucher()
    {
        await using var run = await Run.Start();
        var guard = Assert.IsType<SqlOperation>(new AddStockClassTransfers().DownOperations[0]).Sql;
        Assert.Equal(1, await run.Scalar(guard + "\nSELECT 1;"));
        await using var scope = run.Open(); await Costs(scope, new CostReader(run.Source.Facts)).AcceptAsync(new CostReader(run.Source.Facts).Envelope);

        var change = Transfer("Trade", "Production", -3750, 4000, -250);
        await Deliver(change); await Deliver(change);
        var item = Assert.Single((await Read(Company)).Items);
        Assert.Equal(("Trade", "Production", "100", "-3750.00", "4000.00", "-250.00", "0.00"),
            (item.FromClass, item.ToClass, item.QuantityKg, item.ValueOut, item.ValueIn, item.SalesAdjustment, item.RoundingDifference));
        Assert.Empty((await Read(TestCompanyIds.CompanyB)).Items);

        var owners = new SyntheticVoucherOwner();
        foreach (var (holder, reason) in new[] { (AccountingVoucherOwnerV1.Mikro, AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerMikro),
            (AccountingVoucherOwnerV1.Unknown, AccountingSourceDocumentAdmissionReasonsV1.VoucherOwnerUnknown), (AccountingVoucherOwnerV1.Erp, AccountingStockClassTransferReasonsV1.RulePending) })
        {
            owners.Kinds["stock-class-transfer"] = holder;
            Assert.Equal(reason, Assert.Single((await Store(owners).ReadAsync()).Items).Reasons[0]);
        }

        // The undo is a change of its own; the first record stays as it is.
        await Deliver(Transfer("Production", "Trade", -4000, 3750, 250));
        Assert.Equal(["-250.00", "250.00"], (await Read(Company)).Items.Select(row => row.SalesAdjustment!).Order(StringComparer.Ordinal));

        var december = new DateOnly(2026, 12, 1); var cards = new ComparisonCards { Class = InvoiceLineCogsClassificationV1.TradeGoods };
        Assert.All((await Comparison(scope, cards).ReadAsync(december, december)).Rows.Skip(4),
            row => Assert.Contains(new AccountingCostComparisonNoteV1(AccountingCostComparisonNotesV1.StockClassSalesApart, 2, "0.00"), row.Notes));
        Assert.All((await Comparison(scope, cards).ReadAsync(November, November)).Rows.Skip(4),
            row => Assert.DoesNotContain(row.Notes, note => note.Code == AccountingCostComparisonNotesV1.StockClassSalesApart));

        // The same event or the same change with another content.
        var body = JsonSerializer.Deserialize<StockClassTransferredV1>(change.PayloadJson, JsonSerializerOptions.Web)!;
        foreach (var conflict in new[] { Transfer("Trade", "Production", -3751, 4001, -250, change.EventId, body.ChangeId), Transfer("Trade", "Production", -3750, 4000, -250, changeId: body.ChangeId) })
            Assert.Equal("stock_class_transfer_source_conflict", (await Assert.ThrowsAsync<OutboxPermanentFailureException>(() => Deliver(conflict))).Code);
        Assert.Equal((2, 0), (await run.Count("accounting.StockClassTransfers"), await run.Count("accounting.Journals")));

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.Scalar(guard + "\nSELECT 1;"));
        Assert.Equal((52725, 2), (refused.Number, await run.Count("accounting.StockClassTransfers")));

        AccountingStockClassTransferStoreV1 Store(IAccountingVoucherOwnerReadPortV1 owner) => new(scope.Db, scope.CompanyContext, scope.Audit, TimeProvider.System, voucherOwners: owner);

        async Task Deliver(WorkInboxEventV1 envelope)
        {
            await using var services = run.Factory.Services.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ICompanyContext>().Set(envelope.CompanyId);
            await services.ServiceProvider.GetRequiredService<AccountingStockClassTransferInboxConsumerV1>().HandleAsync(envelope, CancellationToken.None);
        }

        async Task<AccountingStockClassTransferListV1> Read(Guid company)
        {
            await using var services = run.Factory.Services.CreateAsyncScope();
            services.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
            return await services.ServiceProvider.GetRequiredService<IAccountingStockClassTransferStoreV1>().ReadAsync();
        }
    }

    private static WorkInboxEventV1 Transfer(string from, string to, int valueOut, int valueIn, int sales, Guid? id = null, Guid? changeId = null)
    {
        var eventId = id ?? Guid.NewGuid();
        return new(AccountingStockClassTransferInboxV1.SourceName, eventId, Company, AccountingStockClassTransferInboxV1.EventType, 1, JsonSerializer.Serialize(new
        {
            eventId, companyId = Company, changeId = changeId ?? Guid.NewGuid(), kind = "Correction", productId = Guid.NewGuid(), locationId = Guid.NewGuid(), fromAccountClass = from,
            toAccountClass = to, quantityKg = "100", valueOut = Tl(valueOut), valueIn = Tl(valueIn), labelIds = new[] { Guid.NewGuid() },
            shipments = new[] { new { correctionId = Guid.NewGuid(), shipmentId = Guid.NewGuid(), movementId = Guid.NewGuid(), saleDate = "2026-11-28", quantityKg = "50",
                previousUnitCostPerKg = 35m, unitCostPerKg = 30m, costOfSalesAdjustment = Tl(sales), fromAccountClass = "Trade", toAccountClass = "Trade" } },
            changedOn = "2026-12-24", changedBy = "SENTETIK", correlationId = "SENTETIK",
        }), new DateTimeOffset(2026, 12, 24, 9, 0, 0, TimeSpan.Zero), "SENTETIK", null);

        static object Tl(int amount) => new { numerator = amount.ToString(System.Globalization.CultureInfo.InvariantCulture), denominator = "1" };
    }
}
