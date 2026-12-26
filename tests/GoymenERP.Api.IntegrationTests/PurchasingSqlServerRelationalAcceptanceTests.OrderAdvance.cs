using GoymenERP.Api.PurchasingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Returns;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Settings.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using System.Data.Common;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-043 (FNS-D144) on real SQL Server: what Finance is told about the purchase order an advance is linked to, read through the
/// host adapter from the orders Purchasing's own commands stored. SENTETIK owners.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Order_advance_read_opens_only_an_approved_order_that_can_still_be_invoiced_and_hides_another_company()
    {
        await using Run run = await Run.StartAsync();
        var (orderId, lineId) = await AdvanceOrderAsync(run, "SENTETIK-open");

        var draft = await ReadAdvanceOrderAsync(run, CompanyA, orderId);
        Assert.Equal((FinancePurchaseOrderReadOutcomeV1.Found, FinancePurchaseOrderStateV1.NotApproved), (draft.Outcome, draft.Order!.State));

        long approved = await MutateAdvanceOrderAsync(run, orderId, PurchasingCommands.OrderApproveV1, OrderApprover,
            (order, now) => order.Approve(order.Version, OrderApprover, now), Approved);
        var attempts = await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAttempts");
        var open = await ReadAdvanceOrderAsync(run, CompanyA, orderId);
        Assert.Equal(new FinancePurchaseOrderV1(CompanyA, orderId, approved.ToString(System.Globalization.CultureInfo.InvariantCulture),
            open.Order!.OrderNumber, AcceptanceSupplier, AcceptanceAccount, OrderExchangeRateCurrency, FinancePurchaseOrderStateV1.Open), open.Order);
        Assert.Equal(await run.ScalarAsync<string>("SELECT DocumentNumber FROM purchasing.PurchaseOrders WHERE Id=@id", ("@id", orderId)),
            open.Order.OrderNumber);

        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.NotFound, (await ReadAdvanceOrderAsync(run, CompanyB, orderId)).Outcome);
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.NotFound, (await ReadAdvanceOrderAsync(run, CompanyA, Guid.NewGuid())).Outcome);
        // Asked for a company other than the resolved one: no answer, never "not found".
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.Unavailable, (await ReadAdvanceOrderAsync(run, CompanyB, orderId, asked: CompanyA)).Outcome);

        await MutateAdvanceOrderAsync(run, orderId, PurchasingCommands.OrderLineCloseV1, run.Actor,
            (order, now) => order.CloseLine(order.Version, lineId, run.Actor, "SENTETIK kalan gelmeyecek", now), LineClosed);
        Assert.Equal(FinancePurchaseOrderStateV1.Closed, (await ReadAdvanceOrderAsync(run, CompanyA, orderId)).Order!.State);

        var (cancelled, _) = await AdvanceOrderAsync(run, "SENTETIK-cancel");
        await MutateAdvanceOrderAsync(run, cancelled, PurchasingCommands.OrderApproveV1, OrderApprover,
            (order, now) => order.Approve(order.Version, OrderApprover, now), Approved);
        await MutateAdvanceOrderAsync(run, cancelled, PurchasingCommands.OrderCancelV1, run.Actor,
            (order, now) => order.Cancel(order.Version, run.Actor, "SENTETIK", now), OrderRemainderCancelled);
        Assert.Equal(FinancePurchaseOrderStateV1.Cancelled, (await ReadAdvanceOrderAsync(run, CompanyA, cancelled)).Order!.State);
        // Only the commands wrote: two approvals' orders, one closure, one cancellation; the seven reads wrote nothing.
        Assert.Equal(attempts + 4, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseAttempts"));
    }

    [SqlServerFact]
    public async Task Order_advance_read_answers_a_mixed_order_and_its_service_and_names_the_parent_of_an_invoiced_service()
    {
        await using var run = await Run.StartAsync(); var f = await MixedApprovalSourcesAsync(run);
        Assert.Equal(FinancePurchaseOrderStateV1.NotApproved, (await ReadAdvanceOrderAsync(run, CompanyA, f.Service.OrderId)).Order!.State);
        await using (var approval = MixedApprovalScope(run))
            await MixedApprove(approval, f, MixedRequest(f), run.Envelope("advance-mixed-approval", actor: OrderApprover));

        var parent = await ReadAdvanceOrderAsync(run, CompanyA, f.Parent.Order.Id);
        var service = await ReadAdvanceOrderAsync(run, CompanyA, f.Service.OrderId);
        Assert.Equal((FinancePurchaseOrderStateV1.Open, FinancePurchaseOrderStateV1.Open), (parent.Order!.State, service.Order!.State));
        Assert.Equal((parent.Order.PartyId, parent.Order.CompanyAccountId, parent.Order.CurrencyId),
            (service.Order.PartyId, service.Order.CompanyAccountId, service.Order.CurrencyId));
        Assert.Equal(FinancePurchaseOrderReadOutcomeV1.NotFound, (await ReadAdvanceOrderAsync(run, CompanyB, f.Service.OrderId)).Outcome);

        var unrelated = Guid.NewGuid();
        await using var context = AdvanceContext(run, CompanyA, out var company);
        var port = new PurchaseOrderAdvanceReadPort(context, company);
        Assert.Equal(new[] { f.Parent.Order.Id, f.Service.OrderId, unrelated }.Order(),
            await port.WithParentOrdersAsync(CompanyA, [f.Service.OrderId, unrelated, f.Service.OrderId]));
        await using var other = AdvanceContext(run, CompanyB, out var otherCompany);
        Assert.Equal([f.Service.OrderId], await new PurchaseOrderAdvanceReadPort(other, otherCompany).WithParentOrdersAsync(CompanyB, [f.Service.OrderId]));
    }

    [SqlServerFact]
    public async Task Order_advance_read_gives_the_payable_remainder_until_a_finalised_invoice_covers_the_whole_order()
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var (orderId, _) = await AdvanceOrderAsync(run, "SENTETIK-remainder");
        Assert.Equal((PurchaseOrderAdvanceStateV1.NotApproved, null), await ReadRemainderAsync(run, orderId, 20m));
        await MutateAdvanceOrderAsync(run, orderId, PurchasingCommands.OrderApproveV1, OrderApprover,
            (order, now) => order.Approve(order.Version, OrderApprover, now), Approved);
        // 12.3456 less 10 %, plus 2 % = 11.33326...; ten kilograms are 113.33, with 20 % VAT 136.00.
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 136.00m), await ReadRemainderAsync(run, orderId, 20m));
        // The rate is not known: no amount, never the amount without VAT.
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, null), await ReadRemainderAsync(run, orderId, null));

        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        var before = await ReadRemainderAsync(run, receipt.Match.OrderId, 0m);
        Assert.Equal(PurchaseOrderAdvanceStateV1.Open, before.State);
        // A recorded and matched invoice is not final yet.
        await StoreReturnCostInvoiceAsync(run, receipt, 4m, 500000m, finalize: false, vat: 0m, withholding: 0m);
        Assert.Equal(before, await ReadRemainderAsync(run, receipt.Match.OrderId, 0m));

        var billed = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        await FinalizeIntoFinanceAsync(run, billed, 500000m);
        // Four of ten are received and invoiced: six are still to come, so the order stays open until its remainder is closed.
        Assert.Equal(PurchaseOrderAdvanceStateV1.Open, (await ReadRemainderAsync(run, billed.Match.OrderId, 0m)).State);
        await MutateAdvanceOrderAsync(run, billed.Match.OrderId, PurchasingCommands.OrderLineCloseV1, run.Actor,
            (order, now) => order.CloseLine(order.Version, billed.Match.OrderLineId, run.Actor, "SENTETIK kalan gelmeyecek", now), LineClosed);
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await ReadRemainderAsync(run, billed.Match.OrderId, 0m));
    }

    [SqlServerFact]
    public Task Order_advance_read_keeps_a_cancelled_order_open_until_its_accepted_goods_are_finally_invoiced() => AcceptedGoodsKeepTheAdvanceAsync(cancel: true);

    [SqlServerFact]
    public Task Order_advance_read_keeps_a_closed_order_open_until_its_accepted_goods_are_finally_invoiced() => AcceptedGoodsKeepTheAdvanceAsync(cancel: false);

    /// <summary>
    /// 4 of 10 received at 50, then the remainder is cancelled or closed: the 4 keep the advance locked, a matched invoice that covers them
    /// all changes nothing, and only its finalisation frees the advance.
    /// </summary>
    private static async Task AcceptedGoodsKeepTheAdvanceAsync(bool cancel)
    {
        await using var run = await Run.StartAsync();
        await MigrateBridgeFinanceAsync(run);
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitPrice = 50, PriceUnitId = UnitId WHERE LineId = @line",
            ("@line", receipt.Match.OrderLineId));
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 600m), await ReadRemainderAsync(run, receipt.Match.OrderId, 20m)); // 10 x 50 + 20 %
        var invoice = await StoreReturnCostInvoiceAsync(run, receipt, 4m, 200m, finalize: false, vat: 0m, withholding: 0m);
        await MutateAdvanceOrderAsync(run, receipt.Match.OrderId, cancel ? PurchasingCommands.OrderCancelV1 : PurchasingCommands.OrderLineCloseV1, run.Actor,
            (order, now) =>
            {
                if (cancel) order.Cancel(order.Version, run.Actor, "SENTETIK kalan gelmeyecek", now);
                else order.CloseLine(order.Version, receipt.Match.OrderLineId, run.Actor, "SENTETIK kalan gelmeyecek", now);
            }, cancel ? OrderRemainderCancelled : LineClosed);

        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 240m), await ReadRemainderAsync(run, receipt.Match.OrderId, 20m)); // 4 x 50 + 20 %
        Assert.Equal(FinancePurchaseOrderStateV1.Open, (await ReadAdvanceOrderAsync(run, CompanyA, receipt.Match.OrderId)).Order!.State);

        await FinalizeIntoFinanceAsync(run, invoice.Id);
        Assert.Equal((cancel ? PurchaseOrderAdvanceStateV1.Cancelled : PurchaseOrderAdvanceStateV1.FullyInvoiced, null),
            await ReadRemainderAsync(run, receipt.Match.OrderId, 20m));
    }

    [SqlServerFact]
    public async Task Order_advance_read_uses_the_Settings_owners_own_VAT_and_withholding()
    {
        await using var run = await Run.StartAsync();
        var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitPrice = 50, PriceUnitId = UnitId WHERE LineId = @line", ("@line", receipt.Match.OrderLineId));
        await using var context = AdvanceContext(run, CompanyA, out var company);
        await using var settings = new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", SettingsDbContext.Schema)).Options, company);
        await settings.Database.MigrateAsync();
        var taxes = new SettingsTaxMasterReader(settings, company, new ReturnCostUser(run.Actor, CompanyA), new SteelItemType());

        var port = new PurchaseOrderAdvanceReadPort(context, company, taxes);

        // The order's day is before the reviewed catalogue: no rate, so no amount.
        var early = (await port.ReadAsync(CompanyA, receipt.Match.OrderId)).Order!;
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, null), (early.State, early.UninvoicedAmount));
        await run.ExecuteAsync("UPDATE purchasing.PurchaseOrders SET EffectiveOn = @day WHERE Id = @order",
            ("@day", ApprovedTaxItemTypeDefaultCatalog.EffectiveFrom.ToDateTime(TimeOnly.MinValue)), ("@order", receipt.Match.OrderId));
        // The catalogue's steel: 500 + 20 % VAT, half of it withheld.
        var dated = (await port.ReadAsync(CompanyA, receipt.Match.OrderId)).Order!;
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 550m), (dated.State, dated.UninvoicedAmount));
    }

    private sealed class SteelItemType : ISettingsProductItemTypeSourceV1
    {
        public Task<SettingsProductItemTypeAnswerV1> GetAsync(Guid companyId, Guid productId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsProductItemTypeAnswerV1(SettingsProductItemTypeOutcomeV1.Found, TaxItemTypesV1.Steel));
    }

    [SqlServerFact]
    public async Task Order_advance_read_keeps_an_order_open_while_a_return_may_be_of_invoiced_goods()
    {
        await using var run = await Run.StartAsync();
        // 10 ordered at 50, 4 received, 3 invoiced, 1 returned, 6 closed: the third kept piece may have no invoice.
        Assert.Equal((PurchaseOrderAdvanceStateV1.Open, 60m), await ReturnedAsync(before: false));
        // The invoice itself names the return as gone before it: its 3 are the 3 that stayed.
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, null), await ReturnedAsync(before: true));

        async Task<(PurchaseOrderAdvanceStateV1, decimal?)> ReturnedAsync(bool before)
        {
            var receipt = await SeedReturnInvoiceCostReceiptAsync(run, 4m);
            var match = receipt.Match with { AcceptedQuantity = 4m, ReceiptAdjustments = [] };
            await run.ExecuteAsync("UPDATE purchasing.PurchaseOrderLines SET UnitPrice = 50, PriceUnitId = UnitId WHERE LineId = @line", ("@line", match.OrderLineId));
            if (before)
            {
                var id = await ReturnOneAsync(match);
                match = match with { ReceiptAdjustments = [new(id, 1m, true)], OrderVersion = match.OrderVersion + 1 };
            }

            await StoreReturnCostInvoiceAsync(run, receipt with { Match = match }, 3m, 150m, vat: 0m, withholding: 0m);
            if (!before) await ReturnOneAsync(match);
            await MutateAdvanceOrderAsync(run, match.OrderId, PurchasingCommands.OrderLineCloseV1, run.Actor,
                (order, now) => order.CloseLine(order.Version, match.OrderLineId, run.Actor, "SENTETIK kalan gelmeyecek", now), LineClosed);
            return await ReadRemainderAsync(run, match.OrderId, 20m);
        }

        async Task<Guid> ReturnOneAsync(PurchaseInvoiceReceiptMatch match)
        {
            var id = Guid.NewGuid();
            var key = "advance-return-" + id.ToString("N");
            var version = await run.ScalarAsync<long>("SELECT Version FROM purchasing.PurchaseOrders WHERE Id = @id", ("@id", match.OrderId));
            await using var scope = run.Factory.Services.CreateAsyncScope();
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            await using var connection = new SqlConnection(run.Factory.DatabaseConnectionString);
            await connection.OpenAsync();
            await using var transaction = (System.Data.Common.DbTransaction)await connection.BeginTransactionAsync();
            await using var owner = await PurchaseReceiptAdjustmentParticipant.EnlistAsync(connection, transaction, CompanyA,
                scope.ServiceProvider.GetRequiredService<IAuditEventCollector>(), scope.ServiceProvider.GetRequiredService<IAuditTransactionWriterV1>());
            await owner.StageAsync(new(CompanyA, id, match.OrderId, match.AcceptanceId, version.ToString(System.Globalization.CultureInfo.InvariantCulture), "1",
                ReplacementExpected: false, IsSupplierReturn: true, "SENTETIK iade", AcceptanceTime.AddMinutes(10), PurchaseReceiptAdjustmentCodesV1.CommandName, AcceptanceHash(key)),
                run.Envelope(key));
            await transaction.CommitAsync();
            return id;
        }
    }

    [SqlServerFact]
    public async Task Order_advance_read_keeps_a_cancelled_mixed_order_open_while_its_approved_service_order_is_not_invoiced()
    {
        await using var run = await Run.StartAsync(); var f = await MixedApprovalSourcesAsync(run);
        await using (var approval = MixedApprovalScope(run))
            await MixedApprove(approval, f, MixedRequest(f), run.Envelope("advance-mixed-cancel-approval", actor: OrderApprover));
        // No command cancels an approved mixed order today; the rows are written as such a cancellation would leave them.
        await run.ExecuteAsync("""
            UPDATE purchasing.PurchaseOrderLines SET Cancelled = Ordered + AcceptedExcess - Technical - Accepted - Closed - DefinitiveReturned WHERE OrderId = @order;
            UPDATE purchasing.PurchaseOrders SET Status = 3, CancelledBy = 'SENTETIK', CancelledAtUtc = SYSDATETIMEOFFSET(), CancellationReason = N'SENTETIK' WHERE Id = @order;
            """, ("@order", f.Parent.Order.Id));
        Assert.Equal(FinancePurchaseOrderStateV1.Open, (await ReadAdvanceOrderAsync(run, CompanyA, f.Parent.Order.Id)).Order!.State);
        Assert.Equal(FinancePurchaseOrderStateV1.Open, (await ReadAdvanceOrderAsync(run, CompanyA, f.Service.OrderId)).Order!.State);
    }

    private static async Task<(PurchaseOrderAdvanceStateV1 State, decimal? Uninvoiced)> ReadRemainderAsync(Run run, Guid orderId, decimal? vat)
    {
        await using var context = AdvanceContext(run, CompanyA, out var company);
        var order = (await new PurchaseOrderAdvanceReadPort(context, company, new RemainderTax(vat)).ReadAsync(CompanyA, orderId)).Order!;
        return (order.State, order.UninvoicedAmount);
    }

    private static async Task<(Guid OrderId, Guid LineId)> AdvanceOrderAsync(Run run, string label, PurchaseOrderMoney? money = null)
    {
        Guid orderId = Guid.NewGuid(), lineId = Guid.NewGuid();
        await using StoreScope scope = run.Store(CompanyA);
        PurchaseOrder order = PurchaseOrder.Create(orderId, CompanyA, AcceptanceSupplier,
            money ?? PurchaseOrderMoney.Of(OrderExchangeRateCurrency, "USD", OrderExchangeRateProfile, 1, 2, 4), AcceptanceTime);
        order.AddLine(order.Version, lineId, AcceptanceProduct, AcceptanceUnit, Quantity.Of(10m, QuantityUnit.Kilogram),
            sourceRequestLineId: null, new PurchaseOrderLinePrice(12.3456m, AcceptanceUnit, 10m, null, 2m), AcceptanceTime);
        string key = $"{label}-{orderId:N}";
        await scope.Store.StoreOrderAsync(run.Envelope(key), Hash(key), AcceptanceAccount, DateOnly.FromDateTime(AcceptanceTime.UtcDateTime),
            () => order, new Dictionary<Guid, string> { [lineId] = "product-v1" });
        return (orderId, lineId);
    }

    private static async Task<long> MutateAdvanceOrderAsync(Run run, Guid orderId, string command, string actor,
        Action<PurchaseOrder, DateTimeOffset> mutate, PurchasingMutationAudit audit)
    {
        await using StoreScope scope = run.Store(CompanyA);
        string key = $"{command}-{orderId:N}";
        var saved = await scope.Store.MutateOrderAsync(run.Envelope(key, actor: actor), Hash(key), command, orderId, mutate, audit);
        return saved!.Order.Order.Version;
    }

    private static async Task<FinancePurchaseOrderReadResultV1> ReadAdvanceOrderAsync(Run run, Guid contextCompany, Guid orderId, Guid? asked = null)
    {
        await using var context = AdvanceContext(run, contextCompany, out var company);
        IFinancePurchaseOrderReadPortV1 port = new PurchaseOrderFinanceReadPort(new PurchaseOrderAdvanceReadPort(context, company));
        return await port.ReadAsync(asked ?? contextCompany, orderId, CancellationToken.None);
    }

    private static PurchasingDbContext AdvanceContext(Run run, Guid contextCompany, out CompanyContext company, params IInterceptor[] interceptors)
    {
        company = new CompanyContext(); company.Set(contextCompany);
        return new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer(run.Factory.DatabaseConnectionString,
            sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PurchasingDbContext.Schema)).AddInterceptors(interceptors).Options, company);
    }

    /// <summary>The Settings owner's answer: one SENTETIK VAT rate for every product, or no rate.</summary>
    private sealed class RemainderTax(decimal? vat) : ISettingsLineTaxResolverV1
    {
        public Task<SettingsTaxDefaultResolutionV1> ResolveAsync(Guid productId, string buyerSituation, DateOnly on, string? exemptionCode = null,
            CancellationToken cancellationToken = default) => Task.FromResult(new SettingsTaxDefaultResolutionV1(CompanyA, productId, "SENTETIK", buyerSituation, on,
                vat is null ? TaxResolutionStatesV1.Unresolved : TaxResolutionStatesV1.Resolved, vat is null ? "SENTETIK" : null, null, null, null,
                vat is null ? null : TaxResolutionStatesV1.Resolved, vat, null, null, null, vat is null ? null : TaxResolutionStatesV1.NotApplied,
                null, null, null, null, null, null, null, false));

        public Task<SettingsTaxDefaultResolutionV1> GetItemTypeDefaultAsync(string itemType, string buyerSituation, DateOnly on,
            string? exemptionCode = null, CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<SettingsTaxBuyerSituationListResolutionV1> GetBuyerSituationsAsync(DateOnly on, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SettingsTaxCodeListResolutionV1> GetCodeListAsync(string kind, DateOnly on, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<SettingsWithholdingThresholdResolutionV1> GetWithholdingThresholdAsync(DateOnly on, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
    }
}
