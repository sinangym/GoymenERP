using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// KT-16 / SAT-D545 on a REAL SQL Server through the host's registered read: Logistics asks, per shipment whose returned goods
/// entered stock, whether Sales credited the customer for ALL of it. A shipment without a return document is left out; a draft or
/// a Finance-refused-and-closed return answers its state and Credited=false (the goods' fate stays open); a finalised return
/// credits only up to its quantity, only its own product and only in the exact unit; another company's read answers nothing. A box is
/// not a piece, and a line that names another shipment than its header credits neither.
/// </summary>
public sealed partial class SalesCustomerReturnSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task KT16_the_credited_read_answers_true_only_for_a_finalised_return_covering_the_whole_entered_quantity_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        WarehouseAccepted.Unit.Value = SettingsUnitIdentitiesV1.Kilogram;
        var (invoice, shipment) = await run.FinalizedInvoiceAsync("cr", unit: SettingsUnitIdentitiesV1.Kilogram);
        var line = invoice.Lines.Single(item => item.LineNo == 1);
        var refusals = new SyntheticFinanceRefusals();
        var finance = new FinancePort();
        await using var scope = run.SalesStore(CompanyA);
        var preparer = run.Service(scope.Store, CompanyA, Preparer, finance);
        var approver = run.Service(scope.Store, CompanyA, Approver, finance);
        var closer = run.Service(scope.Store, CompanyA, FinanceCloser, finance).WithFinanceRefusals(refusals);
        var finalizer = run.Service(scope.Store, CompanyA, Finalizer, finance);

        // The real store and tables; the invoice lines are in the Settings kilogram identity.
        Task<IReadOnlyDictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>?> ReadAsync(Guid company, params SalesReturnCreditQueryV1[] queries) =>
            CreditAsync(run, company, queries);

        var unknownShipment = Guid.NewGuid();
        Assert.Empty((await ReadAsync(CompanyA, Asked(shipment, invoice, 1m, SettingsUnitIdentitiesV1.Kilogram),
            Asked(unknownShipment, invoice, 1m, SettingsUnitIdentitiesV1.Kilogram)))!);

        // A draft return of the shipment: its state, not credited.
        var stuck = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-CR1", Day,
            [new CreateSalesCustomerReturnLineRequest(line.Id, "1")], shipment), Metadata("k-cr-create-1"))).CustomerReturn.Id;
        Assert.Equal(new SalesReturnCreditV1("Draft", false),
            (await ReadAsync(CompanyA, Asked(shipment, invoice, 1m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single());

        // Approved, then closed after a permanent Finance refusal (SAT-D545): still not credited — the goods' fate stays open.
        await preparer.SubmitCustomerReturnAsync(stuck, new SalesDraftStateCommandRequest("1"), Metadata("k-cr-submit-1"));
        await approver.ApproveCustomerReturnAsync(stuck, new SalesDraftStateCommandRequest("2"), Metadata("k-cr-approve-1"));
        await closer.CloseCustomerReturnAfterFinanceRefusalAsync(stuck, new SalesDraftStateCommandRequest("3", "Finans reddetti"),
            Metadata("k-cr-close"));
        Assert.Equal(new SalesReturnCreditV1("FinanceRefusedClosed", false),
            (await ReadAsync(CompanyA, Asked(shipment, invoice, 1m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single());

        // The correct return finalised for 2 kg: credited for an entered 2 kg exactly (or less), not for 2.001 kg, not in pieces.
        var correct = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-CR2", Day,
            [new CreateSalesCustomerReturnLineRequest(line.Id, "2")], shipment), Metadata("k-cr-create-2"))).CustomerReturn.Id;
        await preparer.SubmitCustomerReturnAsync(correct, new SalesDraftStateCommandRequest("1"), Metadata("k-cr-submit-2"));
        await approver.ApproveCustomerReturnAsync(correct, new SalesDraftStateCommandRequest("2"), Metadata("k-cr-approve-2"));
        await finalizer.FinalizeCustomerReturnAsync(correct, new FinalizeSalesCustomerReturnRequest("3"), Metadata("k-cr-final"));
        Assert.Equal(new SalesReturnCreditV1("Finalized", true),
            (await ReadAsync(CompanyA, Asked(shipment, invoice, 2m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single());
        Assert.False((await ReadAsync(CompanyA, Asked(shipment, invoice, 2.001m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single().Credited);
        Assert.False((await ReadAsync(CompanyA, Asked(shipment, invoice, 2m, SettingsUnitIdentitiesV1.Piece)))!.Values.Single().Credited);

        // Another company than the resolved one: nothing is answered (null = unreadable).
        Assert.Null(await ReadAsync(CompanyB, Asked(shipment, invoice, 2m, SettingsUnitIdentitiesV1.Kilogram)));

        // The host registers the same read.
        await using var host = run.Factory.Services.CreateAsyncScope();
        host.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
        var registered = host.ServiceProvider.GetRequiredService<ISalesCustomerReturnCreditReadPortV1>();
        Assert.IsType<SalesCustomerReturnCreditReadPort>(registered);
        Assert.Equal(new SalesReturnCreditV1("Finalized", true),
            (await registered.ReadAsync(CompanyA, [Asked(shipment, invoice, 2m, SettingsUnitIdentitiesV1.Kilogram)]))!.Values.Single());
    }

    [SqlServerFact]
    public async Task KT16_review_C_a_box_is_not_a_piece_each_product_is_credited_on_its_own_and_another_lines_shipment_never_on_real_sql()
    {
        // Each case in its own database: the synthetic invoice carries a fixed official number (one invoice per run).

        // P2-1: 3 returned in boxes (a count unit that is not the piece) never credits an entry of 3 pieces; 3 in pieces does.
        await using (var run = await Run.StartAsync())
        {
            var box = Guid.Parse("6d2e3f40-5b6a-4c7d-8e9f-0a1b2c3d4e31");
            WarehouseAccepted.Unit.Value = box;
            var (invoice, shipment) = await run.FinalizedInvoiceAsync("cr-box", unit: box);
            await FinalizedReturnAsync(run, invoice, shipment, "cr-box", (1, "3"));
            Assert.Equal(new SalesReturnCreditV1("Finalized", false), (await CreditAsync(run, CompanyA,
                Asked(shipment, invoice, 3m, SettingsUnitIdentitiesV1.Piece)))!.Values.Single());
        }

        await using (var run = await Run.StartAsync())
        {
            WarehouseAccepted.Unit.Value = SettingsUnitIdentitiesV1.Piece;
            var (invoice, shipment) = await run.FinalizedInvoiceAsync("cr-piece", unit: SettingsUnitIdentitiesV1.Piece);
            await FinalizedReturnAsync(run, invoice, shipment, "cr-piece", (1, "3"));
            Assert.True((await CreditAsync(run, CompanyA, Asked(shipment, invoice, 3m, SettingsUnitIdentitiesV1.Piece)))!.Values.Single().Credited);
            Assert.False((await CreditAsync(run, CompanyA, Asked(shipment, invoice, 3m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single().Credited);
        }

        // KT-16 v2: one shipment of two products, A 3 kg and B 1 kg, both returned and finalised: each product answers for its own
        // quantity only. An invoice takes a shipment once, so B's line is added to the finalised return's stored lines (raw SQL, the
        // row guard set aside for that one write).
        await using (var run = await Run.StartAsync())
        {
            WarehouseAccepted.Unit.Value = SettingsUnitIdentitiesV1.Kilogram;
            var (invoice, shipment) = await run.FinalizedInvoiceAsync("cr-two", unit: SettingsUnitIdentitiesV1.Kilogram);
            await FinalizedReturnAsync(run, invoice, shipment, "cr-two", (1, "3"));
            Assert.True((await CreditAsync(run, CompanyA, Asked(shipment, invoice, 3m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single().Credited);
            var other = System.Text.Json.JsonSerializer.Serialize(new
            {
                shipmentId = shipment,
                productId = Guid.Parse("6d2e3f40-5b6a-4c7d-8e9f-0a1b2c3d4e32"),
                unitId = SettingsUnitIdentitiesV1.Kilogram,
                quantity = 1m,
            });
            // The stored-row guard is set aside for this one synthetic write in the throwaway test database only.
            Assert.Equal(1, await run.ScalarAsync<int>("DISABLE TRIGGER [sales].[TR_CustomerReturns_Guard] ON [sales].[CustomerReturns]; "
                + "UPDATE [sales].[CustomerReturns] SET [LinesJson] = JSON_MODIFY([LinesJson], 'append $', "
                + "JSON_QUERY(@line)) WHERE [ShipmentId] = @shipment AND [State] = @finalized; DECLARE @n int = @@ROWCOUNT; "
                + "ENABLE TRIGGER [sales].[TR_CustomerReturns_Guard] ON [sales].[CustomerReturns]; SELECT @n;",
                ("@line", other), ("@shipment", shipment), ("@finalized", (int)GoymenERP.Modules.Sales.Domain.CustomerReturns.SalesCustomerReturnState.Finalized)));
            var first = Asked(shipment, invoice, 3m, SettingsUnitIdentitiesV1.Kilogram);
            var second = first with { ProductId = Guid.Parse("6d2e3f40-5b6a-4c7d-8e9f-0a1b2c3d4e32"), EnteredQuantity = 1m };
            var both = (await CreditAsync(run, CompanyA, first, second))!;
            Assert.Equal((true, true), (both[first.Key].Credited, both[second.Key].Credited));
            Assert.False((await CreditAsync(run, CompanyA, first with { EnteredQuantity = 4m }))![first.Key].Credited);
            Assert.False((await CreditAsync(run, CompanyA, second with { EnteredQuantity = 1.001m }))![second.Key].Credited);
            // Two entries of one key are covered together or not at all; a product nobody returned has no document.
            Assert.False((await CreditAsync(run, CompanyA, first, first with { EnteredQuantity = 1m }))![first.Key].Credited);
            Assert.Empty((await CreditAsync(run, CompanyA, first with { ProductId = Guid.NewGuid() }))!);
        }

        // A return whose header names shipment 1 but whose line belongs to shipment 2: either the return refuses it, or it credits
        // neither shipment — never the header's.
        await using (var run = await Run.StartAsync())
        {
            WarehouseAccepted.Unit.Value = SettingsUnitIdentitiesV1.Kilogram;
            var (invoice, shipment) = await run.FinalizedInvoiceAsync("cr-mix", unit: SettingsUnitIdentitiesV1.Kilogram);
            var refused = await Record.ExceptionAsync(() => FinalizedReturnAsync(run, invoice, shipment, "cr-mix", (2, "1")));
            if (refused is null)
            {
                Assert.False((await CreditAsync(run, CompanyA, Asked(shipment, invoice, 1m, SettingsUnitIdentitiesV1.Kilogram)))!.Values.Single().Credited);
            }
            else
            {
                Assert.IsType<SalesDraftServiceException>(refused);
            }
        }
    }

    /// <summary>The question for line 1's product.</summary>
    private static SalesReturnCreditQueryV1 Asked(Guid shipment, GoymenERP.Modules.Sales.Domain.Invoices.SalesInvoice invoice, decimal entered,
        Guid unit) => new(shipment, invoice.Lines.Single(line => line.LineNo == 1).Share.ProductId, unit, entered);

    private static async Task<IReadOnlyDictionary<SalesReturnCreditKeyV1, SalesReturnCreditV1>?> CreditAsync(Run run, Guid company, params SalesReturnCreditQueryV1[] queries)
    {
        await using var context = run.SalesContext(CompanyA);
        return await new SalesCustomerReturnCreditReadPort(context, run.Company(CompanyA)).ReadAsync(company, queries);
    }

    /// <summary>A return of the invoice's lines (line no, quantity) with <paramref name="shipment"/> on its header, finalised.</summary>
    private static async Task FinalizedReturnAsync(Run run, GoymenERP.Modules.Sales.Domain.Invoices.SalesInvoice invoice, Guid shipment,
        string key, params (int LineNo, string Quantity)[] lines)
    {
        var finance = new FinancePort();
        await using var scope = run.SalesStore(CompanyA);
        var preparer = run.Service(scope.Store, CompanyA, Preparer, finance);
        var id = (await preparer.CreateCustomerReturnAsync(new CreateSalesCustomerReturnRequest(invoice.Id, "IADE-SENTETIK-" + key.ToUpperInvariant(), Day,
            [.. lines.Select(item => new CreateSalesCustomerReturnLineRequest(invoice.Lines.Single(line => line.LineNo == item.LineNo).Id, item.Quantity))],
            shipment), Metadata("k-" + key + "-create"))).CustomerReturn.Id;
        await preparer.SubmitCustomerReturnAsync(id, new SalesDraftStateCommandRequest("1"), Metadata("k-" + key + "-submit"));
        await run.Service(scope.Store, CompanyA, Approver, finance).ApproveCustomerReturnAsync(id, new SalesDraftStateCommandRequest("2"),
            Metadata("k-" + key + "-approve"));
        await run.Service(scope.Store, CompanyA, Finalizer, finance).FinalizeCustomerReturnAsync(id, new FinalizeSalesCustomerReturnRequest("3"),
            Metadata("k-" + key + "-final"));
    }
}
