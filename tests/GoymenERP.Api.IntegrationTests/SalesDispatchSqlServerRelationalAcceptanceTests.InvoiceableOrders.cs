using System.Text.Json;
using GoymenERP.Api.Endpoints;
using GoymenERP.Api.Security;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D101 / AG-062 on real SQL: two shipped orders of one customer with the same due terms, a price, a resolved tax and the
/// customer's acceptance are ONE invoiceable candidate; an order the customer has not accepted waits in its own group. The orders
/// come from SENTETIK owner snapshots through the real Sales store, the shipments and notes through the real Logistics store.
/// </summary>
public sealed partial class SalesDispatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Two_shipped_accepted_orders_with_the_same_terms_price_and_resolved_tax_are_one_invoiceable_candidate_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var customer = await run.CustomerAsync(CompanyA, "SENTETIK Birlikte Fatura A.Ş.");
        var first = await PricedOrderAsync(run, customer, "v1", "6");
        var second = await PricedOrderAsync(run, customer, "v2", "2");
        await AcceptAsync(run, first, "v1");
        foreach (var (order, key, shipped) in new[] { (first, "v1", 6m), (second, "v2", 2m) })
        {
            var instruction = await run.ShippedAsync(CompanyA, order, Assert.Single(order.Lines), key, shipped);
            await run.ApproveNoteAsync(CompanyA, instruction, await run.DraftNoteAsync(CompanyA, instruction, key), key);
        }

        var invoicer = await run.GrantAsync(TestUsers.CompanyAViewer, CompanyA, SalesPermissionManifestV1.InvoicesRead);
        using var client = run.Client(invoicer, CompanyA);
        var before = await run.EffectsAsync();

        // The second order's customer acceptance is missing: its share waits apart and is not invoiceable.
        Assert.Equal([(first.DocumentNo, true, "SATIS"), (second.DocumentNo, false, null)], (await GroupsAsync()).Select(group =>
            (Orders(group).Single(), group.GetProperty("invoiceable").GetBoolean(), group.GetProperty("key").GetProperty("invoiceType").GetString())));

        Assert.Equal(before, await run.EffectsAsync());
        await AcceptAsync(run, second, "v2");

        var one = Assert.Single(await GroupsAsync());
        Assert.True(one.GetProperty("invoiceable").GetBoolean());
        Assert.False(one.GetProperty("dueDateMissing").GetBoolean());
        Assert.Empty(one.GetProperty("unresolvedKeyParts").EnumerateArray());
        Assert.Equal([first.DocumentNo, second.DocumentNo], Orders(one));
        Assert.Equal("8", Assert.Single(one.GetProperty("quantityTotals").EnumerateArray()).GetProperty("quantity").GetString());

        async Task<JsonElement[]> GroupsAsync() =>
            [.. (await run.ReadAsync(client, SalesEndpoints.InvoiceCandidatesPath)).GetProperty("groups").EnumerateArray()
                .OrderBy(group => Orders(group)[0], StringComparer.Ordinal)];

        static string[] Orders(JsonElement group) => [.. group.GetProperty("shares").EnumerateArray()
            .Select(share => share.GetProperty("salesOrderDocumentNo").GetString()!).Order(StringComparer.Ordinal)];
    }

    /// <summary>One internally approved order of one kilogram line at 10 with 20 % VAT, as the pricing and tax owners resolved it.</summary>
    private static async Task<SalesOrderDraft> PricedOrderAsync(Run run, Customer customer, string key, string quantity)
    {
        await using var scope = run.SalesStore(CompanyA);
        var draft = (await scope.Store.StoreDraftAsync(run.SalesEnvelope($"{key}-create"), Hash($"{key}-create"), documentNo =>
        {
            // Q9: a new order needs the customer's own acceptance; the file's older helper makes orders from before that rule.
            var priced = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, documentNo,
                new SalesDraftHeader(customer.PartyId, customer.AccountId, Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30),
                new MoneyProfileSnapshot(CompanyA, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2), T0,
                customerAcceptanceRequired: true);
            var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
            var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
            priced.AddLine(priced.Version, new SalesDraftLineInput(Guid.NewGuid(),
                new ProductSnapshot(Product, "7", "GDC-001", "Sentetik bant", Day, binding, binding, binding), unit, quantity,
                decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), Day.AddDays(3),
                Commercial: SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("10", KgUnit, null), SalesDiscountLimit.Undefined, run.Actor, T0),
                Tax: new SalesLineTaxSnapshot(Product, Day, "Normal", "Steel", "Resolved", null, "Record", Guid.NewGuid(), 1, "Resolved", 20m,
                    "NotRequired", null, null, "NotApplied", null, "NotRequired", null, null, null, 0, "Normal", false)), T0);
            return priced;
        })).Draft;
        // A price without a list and a limit needs a second person's approval before the order is submitted (SAT-D2).
        var priced = await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope($"{key}-price", actor: "SENTETIK-price-checker"), Hash($"{key}-price"),
            SalesDraftCommands.ApproveDiscountExceptionsV1, draft.Id, (d, now) =>
            {
                d.ApproveDiscountExceptions(d.Version, [new(Assert.Single(d.Lines).Id, "SENTETIK fiyat")], "SENTETIK-price-checker", now);
                return null;
            }, new("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"), _ => Task.CompletedTask,
            default, SalesRiskCheckSqlServerRelationalAcceptanceTests.SecondShipmentReplayProjection);
        var submitted = await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-submit"), Hash($"{key}-submit"),
            SalesDraftCommands.SubmitV1, draft.Id, (d, now) => d.Submit(priced!.Draft.Version, run.Actor, now), Submitted);
        return (await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-approve", actor: "SENTETIK-approver"), Hash($"{key}-approve"),
            SalesDraftCommands.ApproveV1, draft.Id, (d, now) => d.Approve(submitted!.Draft.Version, "SENTETIK-approver", now), ApprovedAudit))!.Draft;
    }

    private static async Task AcceptAsync(Run run, SalesOrderDraft order, string key)
    {
        await using var scope = run.SalesStore(CompanyA);
        await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope($"{key}-accept"), Hash($"{key}-accept"),
            SalesDraftCommands.RecordCustomerAcceptanceV1, order.Id, (d, now) => d.RecordCustomerAcceptance(order.Version, run.Actor, now),
            new SalesDraftStateAudit("sales.order-draft.customer-accepted.v1", "Accept", "SENTETIK müşteri kabul etti"));
    }
}
