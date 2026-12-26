using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.BuildingBlocks.Quantities;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Quantity = GoymenERP.BuildingBlocks.Quantities.Quantity<GoymenERP.Modules.Purchasing.Domain.Quantities.PurchasingQuantityRefusals>;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D9 with ALS-D18 on real SQL: an order approved without a price gets one after its goods came. Unit price 10 of the shared invoice
/// fixture; the settings answers are synthetic, everything Purchasing reads and writes is not.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    private const string PriceAsker = "SENTETIK-fiyat-giren";

    [SqlServerFact]
    public async Task Goods_received_without_a_price_are_invoiced_once_after_another_person_approves_the_price()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, ordered: 20m, accepted: "20");
        var invoice = await StoreRateInvoiceAsync(run, receipt, 20m, 35m, finalize: false, recordedOnly: true);
        await using var scope = run.Store(CompanyA); var finance = new InvoiceWorkflowFinanceProbe(_ => Task.CompletedTask);
        var workflow = InvoiceWorkflow(run, scope, finance, InvoiceMatchSource(scope, new()));
        var match = new PurchaseIncomingInvoiceMatchRequestV1("1", [new(invoice.Lines.Single().Id, receipt.OrderId, receipt.AcceptanceId, "20")]);
        await RefusedAsync(409, PurchaseIncomingInvoice.OrderPricePending, () => workflow.MatchAsync(invoice.Id, match, Meta(run, "price-wait")));
        Assert.Equal(PurchaseIncomingInvoice.OrderPricePending, await CandidateCodeAsync(run, scope, invoice, workflow));

        var before = await RevisionsAsync(run, PriceAsker, receipt.OrderId);
        Assert.Equal((1, true), (before.RevisionNo, before.CanRequest));
        var line = Assert.Single(before.Lines);
        Assert.Equal(("20", "20", true, null, "Open"), (line.Ordered, line.Accepted, line.PricePending, line.Price, line.State));
        var asked = await AskPriceAsync(run, receipt.OrderId, before.OrderVersion, "price-ask", receipt.OrderLineId);
        var item = Assert.Single(asked.Order.Revisions);
        Assert.Equal((2, "Requested", false, "200", true), (item.RevisionNo, item.State, item.CanApprove, item.Prices[0].Price!.LineAmount, item.Prices[0].WasPending));
        // The approved revision stays in force: nothing moved and the invoice still waits.
        Assert.Equal((before.OrderVersion, 1, false), (asked.Order.OrderVersion, asked.Order.RevisionNo, asked.Order.CanRequest));
        await RefusedAsync(409, PurchaseIncomingInvoice.OrderPricePending, () => workflow.MatchAsync(invoice.Id, match, Meta(run, "price-wait-2")));

        // Neither the person who entered the price nor the one who prepared the order.
        await RefusedAsync(409, PurchaseOrder.RevisionSamePerson, () => DecidePriceAsync(run, PriceAsker, receipt.OrderId, asked.RevisionId, "price-self"));
        await RefusedAsync(409, PurchaseOrder.RevisionSamePerson, () => DecidePriceAsync(run, run.Actor, receipt.OrderId, asked.RevisionId, "price-maker"));
        Assert.True(Assert.Single((await RevisionsAsync(run, OrderApprover, receipt.OrderId)).Revisions).CanApprove);
        var done = await DecidePriceAsync(run, OrderApprover, receipt.OrderId, asked.RevisionId, "price-yes");
        Assert.Equal((2, "Approved", "10", false), (done.Order.RevisionNo, done.Order.Revisions[0].State, done.Order.Lines[0].Price!.UnitPrice, done.Order.Lines[0].PricePending));
        var replay = await DecidePriceAsync(run, OrderApprover, receipt.OrderId, asked.RevisionId, "price-yes");
        Assert.True(replay.IsReplay);
        Assert.Equal((2, 1), (await RevisionStepsAsync(run, receipt.OrderId), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.PurchaseOrders WHERE Id=@id AND JSON_VALUE(RevisionHistoryJson,'$[0].RequestedBy')=@who", ("@id", receipt.OrderId), ("@who", PriceAsker))));

        // The invoice that waited matches and is a debt once.
        Assert.Null(await CandidateCodeAsync(run, scope, invoice, workflow));
        var matched = await workflow.MatchAsync(invoice.Id, match, Meta(run, "price-match"));
        Assert.Equal((PurchaseIncomingInvoiceStatus.Matched, 200m), (matched.Invoice.Status, matched.Invoice.Matches.Single().ExpectedNet));
        var finalized = await workflow.FinalizeAsync(invoice.Id, new(matched.Invoice.Version.ToString(CultureInfo.InvariantCulture)), Meta(run, "price-final"));
        _ = await workflow.FinalizeAsync(invoice.Id, new(matched.Invoice.Version.ToString(CultureInfo.InvariantCulture)), Meta(run, "price-final"));
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinanceAccepted, finalized.Invoice.Status);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.IncomingInvoiceRevisions WHERE InvoiceId=@id AND Version=@v",
            ("@id", invoice.Id), ("@v", finalized.Invoice.Version)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceReceiptBindings WHERE OrderId=@id", ("@id", receipt.OrderId)));

        // From here on the line has its price: said with the reason, not with a general refusal.
        var closed = await RevisionsAsync(run, PriceAsker, receipt.OrderId);
        Assert.Equal(("Invoiced", false), (closed.Lines[0].State, closed.CanRequest));
        await RefusedAsync(409, PurchaseOrder.RevisionLineInvoiced, () => AskPriceAsync(run, receipt.OrderId, closed.OrderVersion, "price-late", receipt.OrderLineId, "31"));
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => RevisionsAsync(run, OrderApprover, receipt.OrderId, CompanyB))).Status);
    }

    [SqlServerFact]
    public async Task A_waiting_price_lets_goods_in_and_an_invoice_matched_meanwhile_or_a_refusal_keeps_the_old_one()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(9m, AcceptanceUnit), ordered: 20m, accepted: "4");
        var order = receipt.OrderId; var line = receipt.OrderLineId;
        var asked = await AskPriceAsync(run, order, receipt.OrderVersion.ToString(CultureInfo.InvariantCulture), "wait-ask", line);
        await RefusedAsync(409, PurchaseOrder.RevisionPending, () => AskPriceAsync(run, order, asked.Order.OrderVersion, "wait-second", line, "11"));

        // Goods keep coming in under the approved revision and the proposal is still good.
        await StageAndCommitAsync(run, CompanyA, AcceptanceRequest(new AcceptanceSeed(order, line, AcceptanceUnit, receipt.OrderVersion), Guid.NewGuid(), "6"),
            Envelope("SENTETIK-wait-receipt", "SENTETIK-wait-receipt"));
        var item = Assert.Single((await RevisionsAsync(run, OrderApprover, order)).Revisions);
        Assert.Equal((false, true, "9", "10"), (item.Changed, item.CanApprove, item.Prices[0].PreviousPrice!.UnitPrice, item.Prices[0].Price!.UnitPrice));

        // Refused: the old price, the old number, and a new proposal may follow.
        var refused = await DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, "wait-no", approved: false);
        Assert.Equal((1, "Refused", "9", true), (refused.Order.RevisionNo, refused.Order.Revisions[0].State, refused.Order.Lines[0].Price!.UnitPrice,
            (await RevisionsAsync(run, PriceAsker, order)).CanRequest));
        await RefusedAsync(409, PurchaseOrder.RevisionNotPending, () => DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, "wait-again"));

        // An invoice that matches while the next one waits has used the old price.
        var next = await AskPriceAsync(run, order, refused.Order.OrderVersion, "wait-next", line);
        _ = await StoreRateInvoiceAsync(run, receipt with { OrderVersion = receipt.OrderVersion + 1 }, 4m, 35m, finalize: false);
        var stale = Assert.Single((await RevisionsAsync(run, OrderApprover, order)).Revisions, revision => revision.State == "Requested");
        Assert.Equal((true, false, true), (stale.Changed, stale.CanApprove, stale.CanRefuse));
        await RefusedAsync(409, PurchaseOrder.RevisionOrderChanged, () => DecidePriceAsync(run, OrderApprover, order, next.RevisionId, "wait-late"));
        Assert.Equal((3, "9", 1), (await RevisionStepsAsync(run, order), (await RevisionsAsync(run, PriceAsker, order)).Lines[0].Price!.UnitPrice,
            (await RevisionsAsync(run, PriceAsker, order)).RevisionNo));
    }

    [SqlServerFact]
    public async Task An_order_without_a_currency_gets_lira_with_its_price_and_a_foreign_currency_waits_for_a_rate()
    {
        await using var run = await Run.StartAsync();
        var (order, line, version) = await InvoiceCostRateOrderAsync(run, null, Day, ordered: 20m); var text = version.ToString(CultureInfo.InvariantCulture);
        var lira = SettingsCurrencyIdentitiesV1.TurkishLira;
        await RefusedAsync(422, PurchaseOrder.RevisionCurrencyRequired, () => AskPriceAsync(run, order, text, "currency-ask", line));
        await RefusedAsync(422, PurchaseOrder.RevisionRateRequired, () => AskPriceAsync(run, order, text, "currency-ask", line, currency: InvoiceCostRateCurrency));
        // Neither refusal was kept under the key: the same key takes the corrected form.
        var asked = await AskPriceAsync(run, order, text, "currency-ask", line, currency: lira);
        Assert.Equal((null, "TRY"), (asked.Order.Currency, asked.Order.Revisions[0].CurrencyCode));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders WHERE Id=@id AND CurrencyId IS NOT NULL", ("@id", order)));

        var done = await DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, "currency-yes");
        Assert.Equal(("TRY", "200"), (done.Order.Currency!.CurrencyCode, done.Order.Lines[0].Price!.LineAmount));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrders WHERE Id=@id AND CurrencyId=@lira AND CurrencyCode='TRY' AND MoneyScale=2",
            ("@id", order), ("@lira", lira)));
        await using var scope = run.Store(CompanyA); var company = new CompanyContext(); company.Set(CompanyA);
        var cost = await new PurchaseOrderLineCostReadPort(scope.Context, company).GetAsync(CompanyA, order, line);
        Assert.Equal((PurchaseOrderLineCostOutcomeV1.Known, version + 1), (cost.Outcome, cost.OrderVersion));
    }

    [SqlServerFact]
    public async Task Revisions_before_and_after_a_supplier_revision_are_rebuilt_in_their_order()
    {
        await using var run = await Run.StartAsync();
        var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day, ordered: 20m);
        await ReviseAsync(version, "chain-1", "12", 2);
        // "Make it 15" is asked of the first supplier; the order goes to another one at the same 12.
        var old = await AskPriceAsync(run, order, (version + 1).ToString(CultureInfo.InvariantCulture), "chain-old", line, "15");
        await using (var scope = run.Store(CompanyA))
        {
            var store = (IPurchasingSupplierRevisionStoreV1)scope.Store;
            Assert.NotNull(await store.ReviseSupplierAsync(order, version + 1, Guid.NewGuid(), Guid.NewGuid(), "SENTETIK", run.Envelope("chain-supplier"),
                Hash("chain-supplier"), _ => Task.CompletedTask));
        }

        await using (var scope = run.Store(CompanyA))
        {
            var reopened = (await scope.Store.FindOrderAsync(order))!.Order;
            Assert.Equal((PurchaseOrderStatus.Draft, version + 2, 3), (reopened.Status, reopened.Version, reopened.RevisionNo));
            await scope.Store.MutateOrderAsync(run.Envelope("chain-price"), Hash("chain-price"), PurchasingCommands.OrderSupplierRevisionPriceV1, order,
                (item, at) => item.SetSupplierRevisionPrice(item.Version, line, new PurchaseOrderLinePrice(12m, AcceptanceUnit), PriceAsker, at),
                new("SENTETIK", "SENTETIK", "SENTETIK"));
            await scope.Store.MutateOrderAsync(run.Envelope("chain-approve"), Hash("chain-approve"), PurchasingCommands.OrderApproveV1, order,
                (item, at) => item.Approve(item.Version, OrderApprover, at), Approved);
        }

        var view = await RevisionsAsync(run, OrderApprover, order); var stale = Assert.Single(view.Revisions, item => item.State == "Requested");
        Assert.Equal(("12", true, false, true), (view.Lines[0].Price!.UnitPrice, stale.Changed, stale.CanApprove, stale.CanRefuse));
        await RefusedAsync(409, PurchaseOrder.RevisionOrderChanged, () => DecidePriceAsync(run, OrderApprover, order, old.RevisionId, "chain-old-yes"));
        Assert.Equal((3, "12"), (await RevisionsAsync(run, OrderApprover, order)) is var kept ? (kept.RevisionNo, kept.Lines[0].Price!.UnitPrice) : default);
        _ = await DecidePriceAsync(run, OrderApprover, order, old.RevisionId, "chain-old-no", approved: false);
        await ReviseAsync(version + 4, "chain-2", "13", 4);
        await using var last = run.Store(CompanyA); var rebuilt = (await last.Store.FindOrderAsync(order))!.Order;
        Assert.Equal((version + 5, 13m, 1), (rebuilt.Version, rebuilt.Lines[0].Price!.UnitPrice, rebuilt.SupplierRevision));
        Assert.Equal([null, 12m], rebuilt.OrderRevisions.Select(item => item.Plan.Prices[0].PreviousPrice?.UnitPrice));

        async Task ReviseAsync(long at, string key, string price, int number)
        {
            var asked = await AskPriceAsync(run, order, at.ToString(CultureInfo.InvariantCulture), key + "-ask", line, price);
            Assert.Equal(number, (await DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, key + "-yes")).Order.RevisionNo);
        }
    }

    [SqlServerFact]
    public async Task An_invoice_match_during_the_approval_is_turned_away_and_then_reads_the_new_price()
    {
        await using var run = await Run.StartAsync();
        var receipt = await InvoiceRateReceiptAsync(run, new PurchaseOrderLinePrice(9m, AcceptanceUnit), ordered: 20m, accepted: "4");
        var asked = await AskPriceAsync(run, receipt.OrderId, receipt.OrderVersion.ToString(CultureInfo.InvariantCulture), "race-ask", receipt.OrderLineId);
        var invoice = await StoreRateInvoiceAsync(run, receipt, 4m, 35m, finalize: false, recordedOnly: true);
        await using var matching = run.Store(CompanyA);
        var workflow = InvoiceWorkflow(run, matching, new(_ => Task.CompletedTask), InvoiceMatchSource(matching, new()));
        var request = new PurchaseIncomingInvoiceMatchRequestV1("1", [new(invoice.Lines.Single().Id, receipt.OrderId, receipt.AcceptanceId, "4")]);
        await using (var scope = run.Store(CompanyA))
            Assert.NotNull(await ((IPurchaseOrderRevisionStoreV1)scope.Store).DecideOrderRevisionAsync(receipt.OrderId, asked.RevisionId, new(true, null),
                run.Envelope("race-yes", actor: OrderApprover), Hash("race-yes"), async (_, _, _) =>
                    Assert.True((await Assert.ThrowsAsync<PurchasingServiceException>(() => workflow.MatchAsync(invoice.Id, request, Meta(run, "race-match")))).Status is 409 or 503),
                _ => Task.CompletedTask));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.InvoiceReceiptBindings WHERE OrderId=@id", ("@id", receipt.OrderId)));
        // The same request passes afterwards, at 10 and not at the 9 the order had when the approval began.
        Assert.Equal(40m, (await workflow.MatchAsync(invoice.Id, request, Meta(run, "race-match"))).Invoice.Matches.Single().ExpectedNet);
    }

    [SqlServerFact]
    public async Task The_price_of_a_mixed_orders_own_line_moves_without_its_service_document()
    {
        await using var run = await Run.StartAsync();
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var order = await OrderAsync(run, f); var line = order.Lines[0]; var service = await ServiceAsync(run, f);
        var materials = new UnreturnedMaterials();
        var closing = await RequestAsync(run, f, await JointAsync(run, run.Actor, materials, item => item.GetJointClosureAsync(order.Id)), "mixed-close", line.Id, materials);
        var asked = await AskPriceAsync(run, order.Id, order.Version.ToString(CultureInfo.InvariantCulture), "mixed-ask", line.Id, "17");
        _ = await DecidePriceAsync(run, OrderApprover, order.Id, asked.RevisionId, "mixed-yes");
        var after = await OrderAsync(run, f);
        Assert.Equal((order.Version + 1, 17m, 6m, PurchaseOrderStatus.Approved), (after.Version, after.Lines[0].Price!.UnitPrice, after.Lines[0].AcceptedQuantity.Value, after.Status));
        Assert.Equal(service.Version, (await ServiceAsync(run, f)).Version);
        // The closure asked for before the revision has the same balances, but the order is another one now.
        await RefusedAsync(409, PurchaseJointClosure.BalanceChanged, () => DecideAsync(run, f, closing.ClosureId, "mixed-close-yes", OrderApprover, materials));
        Assert.False((await OrderAsync(run, f)).Lines[0].IsClosed);
    }

    [SqlServerFact]
    public async Task An_expense_line_that_is_approved_line_by_line_is_not_repriced_past_its_approvers()
    {
        await using var run = await Run.StartAsync(); var (orderId, lineId) = (Guid.NewGuid(), Guid.NewGuid());
        await using (var scope = run.Store(CompanyA))
        {
            var order = PurchaseOrder.Create(orderId, CompanyA, AcceptanceSupplier, SupplierRevisionMoney(), AcceptanceTime);
            order.AddLine(order.Version, lineId, AcceptanceProduct, AcceptanceUnit, Quantity.Of(20m, QuantityUnit.Kilogram), null, null, isService: true, AcceptanceTime);
            await scope.Store.StoreOrderAsync(run.Envelope("expense-create"), Hash("expense-create"), AcceptanceAccount, Day, () => order,
                new Dictionary<Guid, string> { [lineId] = "product-v1" });
            await scope.Store.MutateOrderAsync(run.Envelope("expense-approve"), Hash("expense-approve"), PurchasingCommands.OrderApproveV1, orderId,
                (item, at) => item.Approve(item.Version, OrderApprover, at), Approved);
        }

        RevisionLinePolicy on = new(true), off = new(false);
        var view = await RevisionCallAsync(run, PriceAsker, service => service.GetOrderRevisionsAsync(orderId), policy: on);
        Assert.Equal(("NeedsLineApproval", "NeedsLineApproval", false), (view.Lines[0].State, view.RateState, view.CanRequest));
        await RefusedAsync(422, PurchaseOrder.RevisionNeedsLineApproval, () => RevisionCallAsync(run, PriceAsker, service => service.RequestOrderRevisionAsync(orderId,
            new(view.OrderVersion, [], "SENTETIK", ExchangeRate: new("36", Day)), Meta(run, "expense-rate")), policy: on));
        Task<PurchaseOrderRevisionResponseV1> Ask(RevisionLinePolicy policy) => RevisionCallAsync(run, PriceAsker, service =>
            service.RequestOrderRevisionAsync(orderId, new(view.OrderVersion, [new(lineId, new("10"))], "SENTETIK"), Meta(run, "expense-ask")), policy: policy);
        await RefusedAsync(422, PurchaseOrder.RevisionNeedsLineApproval, () => Ask(on));
        // The company turned the setting on while a proposal waited: the approval is measured again.
        var asked = await Ask(off);
        Task<PurchaseOrderRevisionResponseV1> Decide(RevisionLinePolicy policy) => RevisionCallAsync(run, OrderApprover, service =>
            service.DecideOrderRevisionAsync(orderId, asked.RevisionId, new(true, null), Meta(run, "expense-yes")), policy: policy);
        await RefusedAsync(422, PurchaseOrder.RevisionNeedsLineApproval, () => Decide(on));
        Assert.Equal((1, true), (await RevisionStepsAsync(run, orderId), (await RevisionsAsync(run, PriceAsker, orderId)).Lines[0].PricePending));
        Assert.Equal(2, (await Decide(off)).Order.RevisionNo);
    }

    [SqlServerFact]
    public async Task Goods_received_before_a_certificate_revision_keep_their_request_and_the_next_ones_carry_the_new_one()
    {
        await using var run = await Run.StartAsync(); var (order, line) = await ForeignRevisionOrderAsync(run);
        async Task<PurchaseOrder> Now() { await using var scope = run.Store(CompanyA); return (await scope.Store.FindOrderAsync(order))!.Order; }
        async Task ReceiveAsync(string quantity) => await StageAndCommitAsync(run, CompanyA,
            AcceptanceRequest(new AcceptanceSeed(order, line, AcceptanceUnit, (await Now()).Version), Guid.NewGuid(), quantity), Envelope("SENTETIK-cert-" + quantity, "SENTETIK-cert-" + quantity));
        await ReceiveAsync("4");
        var asked = await ReviseAsync(run, order, (await Now()).Version, "cert-ask", new() { Certificates = [new(line, MaterialCertificateRequestsV1.Type32)] });
        var item = Assert.Single(asked.Order.Revisions);
        Assert.Equal((2, "Type31", "Type32", 0, null), (item.RevisionNo, item.Certificates.Single().Previous, item.Certificates.Single().Current, item.Prices.Count, item.ExchangeRate));
        await ReceiveAsync("5");
        await RefusedAsync(409, PurchaseOrder.RevisionSamePerson, () => DecidePriceAsync(run, run.Actor, order, asked.RevisionId, "cert-maker"));
        var done = await DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, "cert-yes");
        Assert.Equal((2, "Type32", "10"), (done.Order.RevisionNo, done.Order.Lines[0].CertificateRequest, done.Order.Lines[0].Price!.UnitPrice));
        await ReceiveAsync("6");

        // Every rebuild, the receipt's own included, says which goods came under which request.
        var after = await Now();
        Assert.Equal([(4m, "Type31"), (5m, "Type31"), (6m, "Type32")], after.Acceptances.Select(share => (share.Quantity.Value, share.CertificateRequest)));
        Assert.Equal((PurchaseOrderStatus.Approved, 1), (after.Status, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM purchasing.PurchaseOrderLines WHERE LineId=@id AND CertificateRequest='Type32' AND CertificateFromRequest=0", ("@id", line))));
        await using (var scope = run.Store(CompanyA))
        {
            var row = await scope.Context.OrderLines.SingleAsync(item => item.LineId == line); row.CertificateRequest = MaterialCertificateRequestsV1.NotRequired;
            Assert.Contains("onaylanan revizyonla", (await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Context.SaveChangesAsync())).Message, StringComparison.Ordinal);
        }
    }

    [SqlServerFact]
    public async Task A_revised_rate_is_read_by_everyone_and_is_closed_once_an_invoice_is_matched()
    {
        await using var run = await Run.StartAsync(); var (order, line) = await ForeignRevisionOrderAsync(run);
        var view = await RevisionsAsync(run, PriceAsker, order); var day = new DateOnly(2026, 12, 5);
        Assert.Equal((new("34.5", Day), "Open"), (view.ExchangeRate, view.RateState));
        var version = long.Parse(view.OrderVersion, CultureInfo.InvariantCulture);
        await RefusedAsync(422, PurchaseOrder.RevisionNothingChanged, () => ReviseAsync(run, order, version, "rate-ask", new() { Rate = new("34.50", Day) }));
        await RefusedAsync(422, PurchasingProblemCodesV1.OrderExchangeRateInvalid, () => ReviseAsync(run, order, version, "rate-ask", new() { Rate = new("0", Day) }));
        var asked = await ReviseAsync(run, order, version, "rate-ask", new() { Rate = new("36.25", day) });
        Assert.Equal(new(new("34.5", Day), new("36.25", day)), asked.Order.Revisions[0].ExchangeRate);
        Assert.Equal(34.5m, await RateAsync());
        _ = await DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, "rate-yes");
        Assert.Equal(36.25m, await RateAsync());
        Assert.Equal((2, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderExchangeRateChanges WHERE OrderId=@id", ("@id", order)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.PurchaseOrderExchangeRateChanges WHERE OrderId=@id AND Rate=36.25 AND OrderVersionAfter=@v AND RecordedBy=@who",
                ("@id", order), ("@v", version + 1), ("@who", PriceAsker))));

        var receipt = Guid.NewGuid();
        await StageAndCommitAsync(run, CompanyA, AcceptanceRequest(new AcceptanceSeed(order, line, AcceptanceUnit, version + 1), receipt, "4"), Envelope("SENTETIK-rate-receipt", "SENTETIK-rate-receipt"));
        _ = await StoreRateInvoiceAsync(run, new(CompanyA, Guid.Empty, receipt, order, line, version + 2, AcceptanceSupplier, AcceptanceAccount, InvoiceCostRateCurrency,
            AcceptanceUnit, 4m, 40m, 35m, Day), 4m, 35m, finalize: false);
        var closed = await RevisionsAsync(run, PriceAsker, order);
        // The certificate of the goods still to come may be revised; the price and the rate may not.
        Assert.Equal(("Invoiced", "Invoiced", "Type31", true), (closed.RateState, closed.Lines[0].State, closed.Lines[0].CertificateRequest, closed.CanRequest));
        await RefusedAsync(409, PurchaseOrder.RevisionRateInvoiced, () => ReviseAsync(run, order, version + 2, "rate-late", new() { Rate = new("37", day) }));

        async Task<decimal> RateAsync()
        {
            await using var scope = run.Store(CompanyA); var company = new CompanyContext(); company.Set(CompanyA);
            var answer = await new PurchaseOrderExchangeRateReadPort(scope.Context, company).GetAsync(CompanyA, order);
            Assert.Equal(answer.Rate!.Value.Rate, (await scope.Store.FindOrderAsync(order))!.Order.ExchangeRate!.Rate);
            return answer.Rate.Value.Rate;
        }
    }

    [SqlServerFact]
    public async Task An_invoiced_service_document_of_the_order_holds_the_rate_but_not_the_price_of_the_goods()
    {
        await using var run = await Run.StartAsync(); var (f, slit, _) = await SixReceivedFourSlitAsync(run); var order = f.Parent.Order;
        Assert.Empty(await InvoicedAsync());
        var invoice = await StoreRateInvoiceAsync(run, await InvoiceRateReceiptAsync(run), 4m, 35m, finalize: false, recordedOnly: true);
        await run.ExecuteAsync($"INSERT purchasing.ServiceInvoiceBindings (CompanyId, InvoiceId, InvoiceLineId, OrderId, LineId, AcceptanceId, Quantity) VALUES "
            + $"('{CompanyA}', '{invoice.Id}', '{invoice.Lines.Single().Id}', '{f.Service.OrderId}', '{f.Service.Lines[0].LineId}', '{slit}', 4)");
        Assert.Equal([f.Service.Lines[0].LineId], await InvoicedAsync());
        Assert.DoesNotContain(order.Lines[0].Id, await InvoicedAsync());

        async Task<IReadOnlySet<Guid>> InvoicedAsync()
        {
            await using var scope = run.Store(CompanyA);
            return (await ((IPurchaseOrderRevisionStoreV1)scope.Store).ReadOrderRevisionsAsync(order.Id))!.InvoicedLineIds;
        }
    }

    [SqlServerFact]
    public async Task An_order_without_a_currency_gets_a_foreign_one_with_its_price_and_its_rate_at_once()
    {
        await using var run = await Run.StartAsync(); var (order, line, version) = await InvoiceCostRateOrderAsync(run, null, Day, ordered: 20m);
        await RefusedAsync(422, PurchasingProblemCodesV1.OrderExchangeRateNotApplicable, () => ReviseAsync(run, order, version, "foreign-ask",
            new() { Prices = [new(line, new("10"))], Currency = SettingsCurrencyIdentitiesV1.TurkishLira, Rate = new("36.25", Day) }));
        var asked = await ReviseAsync(run, order, version, "foreign-ask", new() { Prices = [new(line, new("10"))], Currency = InvoiceCostRateCurrency, Rate = new("36.25", Day) });
        var done = await DecidePriceAsync(run, OrderApprover, order, asked.RevisionId, "foreign-yes");
        Assert.Equal(("USD", "200", new("36.25", Day)), (done.Order.Currency!.CurrencyCode, done.Order.Lines[0].Price!.LineAmount, done.Order.ExchangeRate));
        await using var scope = run.Store(CompanyA); var stored = (await scope.Store.FindOrderAsync(order))!.Order;
        Assert.Equal((version + 1, 36.25m, null), (stored.Version, stored.ExchangeRate!.Rate, stored.LastExchangeRateChange!.Previous));
    }

    [SqlServerFact]
    public async Task A_person_who_may_not_see_prices_neither_proposes_nor_approves_one()
    {
        await using var run = await Run.StartAsync();
        var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day, ordered: 20m); var text = version.ToString(CultureInfo.InvariantCulture);
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => AskPriceAsync(run, order, text, "blind-ask", line, blind: true))).Status);
        var asked = await AskPriceAsync(run, order, text, "blind-ask", line);
        var seen = await RevisionCallAsync(run, OrderApprover, service => service.GetOrderRevisionsAsync(order), blind: true);
        Assert.Equal(("Withheld", true, null, false, true), (seen.PriceDisclosure, seen.Lines[0].PricePending, seen.Revisions[0].Prices[0].Price,
            seen.Revisions[0].CanApprove, seen.Revisions[0].CanRefuse));
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => RevisionCallAsync(run, OrderApprover, service =>
            service.DecideOrderRevisionAsync(order, asked.RevisionId, new(true, null), Meta(run, "blind-yes")), blind: true))).Status);
        Assert.Equal((1, 1), (await RevisionStepsAsync(run, order), (await RevisionsAsync(run, OrderApprover, order)).RevisionNo));
    }

    [SqlServerFact]
    public async Task The_AddOrderRevisions_migrations_Down_passes_with_ordinary_orders_and_refuses_while_a_revision_exists()
    {
        await using var run = await Run.StartAsync(); var guard = Assert.IsType<SqlOperation>(new AddOrderRevisions().DownOperations[0]).Sql;
        var (order, line, version) = await InvoiceCostRateOrderAsync(run, SupplierRevisionMoney(), Day);
        await run.ExecuteAsync(guard);
        _ = await AskPriceAsync(run, order, version.ToString(CultureInfo.InvariantCulture), "down-ask", line);
        Assert.Equal(52778, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await RevisionStepsAsync(run, order));
    }

    private static async Task<string?> CandidateCodeAsync(Run run, StoreScope scope, PurchaseIncomingInvoice invoice, PurchaseIncomingInvoiceWorkflow workflow)
    {
        var company = new CompanyContext(); company.Set(CompanyA);
        var page = await new PurchaseIncomingInvoiceWorkspace(scope.Context, company, new NumberTestUser { UserId = run.Actor }, new NumberTestAuthority(), workflow)
            .CandidatesAsync(invoice.Id, invoice.Lines.Single().Id, 0);
        return Assert.Single(page.Items).BlockedCode;
    }

    [SqlServerFact]
    public async Task The_rate_of_an_order_with_a_bound_service_document_does_not_pass_that_documents_line_approvals()
    {
        await using var run = await Run.StartAsync(); var f = await ForeignMixedAsync(run); var (order, day) = (f.Parent.Order.Id, Day.AddDays(1));
        RevisionLinePolicy on = new(true), off = new(false);
        Task<PurchaseOrderRevisionResponseV1> Ask(string key, RevisionLinePolicy policy) => RevisionCallAsync(run, PriceAsker, service => service.RequestOrderRevisionAsync(order,
            new("5", [], "SENTETIK", ExchangeRate: new("80", day)), Meta(run, key)), policy: policy);
        Task<PurchaseOrderRevisionResponseV1> Decide(Guid revision, string key, RevisionLinePolicy policy) => RevisionCallAsync(run, OrderApprover, service =>
            service.DecideOrderRevisionAsync(order, revision, new(true, null), Meta(run, key)), policy: policy);

        Assert.Equal("NeedsLineApproval", (await RevisionCallAsync(run, PriceAsker, service => service.GetOrderRevisionsAsync(order), policy: on)).RateState);
        await RefusedAsync(422, PurchaseOrder.RevisionNeedsLineApproval, () => Ask("bound-rate", on));
        Assert.Equal(0, await RevisionStepsAsync(run, order));

        // The setting is turned on while the request waits: the approver does not pass it either, and the request is still there.
        Assert.Equal("Open", (await RevisionCallAsync(run, PriceAsker, service => service.GetOrderRevisionsAsync(order), policy: off)).RateState);
        var asked = await Ask("bound-rate", off);
        await RefusedAsync(422, PurchaseOrder.RevisionNeedsLineApproval, () => Decide(asked.RevisionId, "bound-yes", on));
        Assert.Equal((1, 40m), (await RevisionStepsAsync(run, order), (await OrderAsync(run, f)).ExchangeRate!.Rate));
        _ = await Decide(asked.RevisionId, "bound-yes", off);
        Assert.Equal((2, 80m), (await RevisionStepsAsync(run, order), (await OrderAsync(run, f)).ExchangeRate!.Rate));
    }

    [SqlServerFact]
    public async Task The_rate_of_an_order_with_a_bound_service_document_is_changed_through_a_draft_and_its_line_approvals()
    {
        await using var run = await Run.StartAsync(); var f = await ForeignMixedAsync(run); var (order, service) = (f.Parent.Order.Id, f.Service.Lines[0].LineId);
        await using (var price = MixedApprovalScope(run))
            _ = await MixedPriceRevise(price, f, PriceRequest(f, "5", "2", "3"), AdmissionEnvelope(run, "bound-draft"));
        await SetMixedRateAsync(run, order, 80m, "bound-draft-rate");
        await ClassifyAsync(run, "bound-kind", order, service);
        await DecideAsync(run, "bound-goods", order, f.Parent.Order.Lines[0].Id, OrderApprover, approved: true);
        var request = MixedRequest(f) with { ExpectedVersion = "9", MixedServices = [new(f.Service.OrderId, "3", [service])] };
        Assert.False(await LinesDecidedAsync()); // What the approval asks first while lines are decided one by one.
        await DecideAsync(run, "bound-line", order, service, LineDepartmentApprover, approved: true);
        Assert.True(await LinesDecidedAsync());
        await using (var complete = MixedApprovalScope(run))
            _ = await MixedApprove(complete, f, request with { ExpectedVersion = "10" }, run.Envelope("bound-complete", actor: OrderApprover));
        var after = await OrderAsync(run, f);
        Assert.Equal((PurchaseOrderStatus.Approved, 80m), (after.Status, after.ExchangeRate!.Rate));

        async Task<bool> LinesDecidedAsync()
        {
            await using var scope = run.Store(CompanyA); var stored = (await scope.Store.FindOrderWithServiceLinesAsync(order))!.Order;
            return stored.AreLinesDecided(new(1000m, 5000m), stored.Money!.CurrencyId);
        }
    }

    /// <summary>10 kg of goods and a slitting document in the same foreign currency, at 40, approved in one step: version 5.</summary>
    private static async Task<MembershipSources> ForeignMixedAsync(Run run)
    {
        var f = await MembershipSourcesAsync(run, CompanyA, quantity: 10m);
        await SetMixedRateAsync(run, f.Parent.Order.Id, 40m, "bound-first-rate");
        await using (var bind = MixedApprovalScope(run)) _ = await AdmitMembership(bind, f, AdmissionRequest(f) with { ExpectedVersion = "3" }, AdmissionEnvelope(run, "bound-bind"));
        await using (var approve = MixedApprovalScope(run))
            _ = await MixedApprove(approve, f, MixedRequest(f) with { ExpectedVersion = "4" }, run.Envelope("bound-approve", actor: OrderApprover));
        return f;
    }

    private static async Task SetMixedRateAsync(Run run, Guid order, decimal rate, string key)
    {
        await using var scope = run.Store(CompanyA);
        _ = await scope.Store.MutateOrderAsync(run.Envelope(key), Hash(key), PurchasingCommands.OrderExchangeRateChangeV1, order, (item, now) => item.SetExchangeRate(item.Version,
            new(rate, SettingsCurrencyIdentitiesV1.TurkishLira, PurchaseOrderExchangeRateKind.TcmbForexSelling, Day, PurchaseOrderExchangeRateSource.Manual, null),
            run.Actor, "SENTETIK", now), new("purchasing.purchase-order.exchange-rate-set.v1", "SetExchangeRate", "SENTETIK"));
    }

    private static Task<PurchaseOrderRevisionsViewV1> RevisionsAsync(Run run, string actor, Guid order, Guid? company = null) =>
        RevisionCallAsync(run, actor, service => service.GetOrderRevisionsAsync(order), company);

    private static Task<PurchaseOrderRevisionResponseV1> AskPriceAsync(Run run, Guid order, string version, string key, Guid line, string price = "10",
        Guid? currency = null, bool blind = false) => RevisionCallAsync(run, PriceAsker, service => service.RequestOrderRevisionAsync(order,
            new(version, [new(line, new(price))], "SENTETIK fiyat belli oldu", currency), Meta(run, key)), blind: blind);

    private sealed record RevisionChanges
    {
        public IReadOnlyList<PurchaseOrderRevisionPriceRequestV1> Prices { get; init; } = [];
        public IReadOnlyList<PurchaseOrderRevisionCertificateRequestV1>? Certificates { get; init; }
        public PurchaseOrderRevisionRateRequestV1? Rate { get; init; }
        public Guid? Currency { get; init; }
    }

    private static Task<PurchaseOrderRevisionResponseV1> ReviseAsync(Run run, Guid order, long version, string key, RevisionChanges changes) =>
        RevisionCallAsync(run, PriceAsker, service => service.RequestOrderRevisionAsync(order, new(version.ToString(CultureInfo.InvariantCulture), changes.Prices, "SENTETIK",
            changes.Currency, changes.Certificates, changes.Rate), Meta(run, key)));

    /// <summary>20 in a foreign currency at 10 and 34.5, asked with a 3.1 certificate and approved.</summary>
    private static async Task<(Guid Order, Guid Line)> ForeignRevisionOrderAsync(Run run)
    {
        var (orderId, lineId) = (Guid.NewGuid(), Guid.NewGuid());
        await using var scope = run.Store(CompanyA);
        var order = PurchaseOrder.Create(orderId, CompanyA, AcceptanceSupplier,
            PurchaseOrderMoney.Of(InvoiceCostRateCurrency, "USD", InvoiceCostRateProfile, 1, 2, null), AcceptanceTime);
        order.AddLine(order.Version, lineId, AcceptanceProduct, AcceptanceUnit, Quantity.Of(20m, QuantityUnit.Kilogram), null, new PurchaseOrderLinePrice(10m, AcceptanceUnit),
            isService: false, AcceptanceTime, MaterialCertificateRequestsV1.Type31);
        order.AssignDefaultExchangeRate(new(34.5m, SettingsCurrencyIdentitiesV1.TurkishLira, PurchaseOrderExchangeRateKind.TcmbForexSelling, Day,
            PurchaseOrderExchangeRateSource.Automatic, Day.AddDays(-1)), run.Actor, AcceptanceTime);
        await scope.Store.StoreOrderAsync(run.Envelope("foreign-create"), Hash("foreign-create"), AcceptanceAccount, Day, () => order,
            new Dictionary<Guid, string> { [lineId] = "product-v1" });
        await scope.Store.MutateOrderAsync(run.Envelope("foreign-approve"), Hash("foreign-approve"), PurchasingCommands.OrderApproveV1, orderId,
            (item, at) => item.Approve(item.Version, OrderApprover, at, SettingsCurrencyIdentitiesV1.TurkishLira), Approved);
        return (orderId, lineId);
    }

    private static Task<PurchaseOrderRevisionResponseV1> DecidePriceAsync(Run run, string actor, Guid order, Guid revision, string key, bool approved = true) =>
        RevisionCallAsync(run, actor, service => service.DecideOrderRevisionAsync(order, revision, new(approved, approved ? null : "SENTETIK ret"), Meta(run, key)));

    private static Task<int> RevisionStepsAsync(Run run, Guid order) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OrderRevisionSteps WHERE OrderId = @id", ("@id", order));

    private static async Task<T> RevisionCallAsync<T>(Run run, string actor, Func<IPurchaseOrderRevisionServiceV1, Task<T>> call, Guid? company = null, bool blind = false,
        IPurchaseOrderLineApprovalPolicyPortV1? policy = null)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var context = services.GetRequiredService<ICompanyContext>(); context.Set(company ?? CompanyA);
        var correlation = services.GetRequiredService<ICorrelationContext>(); correlation.Set(run.Correlation, null, SourceChannels.Web, "127.0.0.1", "SENTETIK-agent");
        return await call(new PurchasingService(context, new NumberTestUser { UserId = actor }, new RevisionAuthority(blind), correlation,
            services.GetRequiredService<IPurchasingPartyAccountPortV1>(), null, services.GetRequiredService<PurchaseUnitVerifier>(),
            services.GetRequiredService<IPurchasingStore>(), new PurchasingServiceBindings(), TimeProvider.System, moneyProfiles: new RevisionMoney(),
            lineApprovalPolicies: policy));
    }

    private sealed class RevisionAuthority(bool blind) : IErpAuthorityRevalidationService
    {
        private readonly NumberTestAuthority inner = new();
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId,
            CancellationToken cancellationToken = default) => inner.RevalidatePermissionScopesAsync(permissions, companyId, cancellationToken);
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            var allowed = !blind || permission != PurchasingPermissionManifestV1.OrdersPriceRead;
            return Task.FromResult(new PermissionScope(allowed, allowed, new HashSet<string> { "SENTETIK" }, new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }

    private sealed class RevisionLinePolicy(bool enabled) : IPurchaseOrderLineApprovalPolicyPortV1
    {
        public Task<PurchaseOrderLineApprovalPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(PurchaseOrderLineApprovalPolicyV1.Disabled(companyId) with { Enabled = enabled, Version = enabled ? 1 : 0 });
    }

    private sealed class RevisionMoney : ISettingsPrerequisiteProvider
    {
        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) => throw new NotSupportedException();
        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            Task.FromResult(new MoneyProfileV1(CompanyA, currencyId, currencyId == SettingsCurrencyIdentitiesV1.TurkishLira ? "TRY" : "USD", operation,
                new(InvoiceCostRateProfile, 1), 2, true, effectiveOn, null));
    }
}
