using System.Text.Json;
using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>ALS-D9, ALS-D18: what a revision of an approved order may change, and who puts it in force. SENTETIK.</summary>
public sealed class PurchaseOrderRevisionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 24, 9, 0, 0, TimeSpan.Zero);
    private static readonly Guid Unit = Guid.NewGuid();
    private static readonly PurchaseOrderMoney Lira = PurchaseOrderMoney.Of(Guid.NewGuid(), "TRY", Guid.NewGuid(), 1, 2, 4);
    private static readonly HashSet<Guid> None = [];
    private const string Reason = "SENTETIK fiyat belli oldu", Asker = "SENTETIK-fiyat", Checker = "SENTETIK-checker";

    private static Quantity Kg(decimal value) => Quantity.Of(value, QuantityUnit.Kilogram);
    private static PurchaseOrderLinePrice At(decimal price) => new(price, Unit);
    private static string CodeOf(Action act) => Assert.Throws<PurchasingRuleException>(act).Code;

    /// <summary>Two lines of 20 t, approved; the first has come in full.</summary>
    private static PurchaseOrder Approved(PurchaseOrderLinePrice? price = null, bool currency = true)
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), currency ? Lira : null, T0, "SENTETIK-maker");
        for (var i = 0; i < 2; i++) order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(20_000m), null, price, T0);
        order.Approve(order.Version, Checker, T0);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), order.Lines[0].Id, Kg(20_000m), T0);
        return order;
    }

    private static PurchaseOrderRevisionPlan Plan(PurchaseOrder order, decimal price, PurchaseOrderMoney? money = null) =>
        order.PlanRevision([(order.Lines[0].Id, At(price))], money, None);

    private static void Apply(PurchaseOrder order, PurchaseOrderRevisionPlan plan, string by = Checker, string asker = Asker) =>
        order.ApplyRevision(order.Version, Guid.NewGuid(), plan, Reason, asker, T0, None, by, T0.AddHours(1));

    [Fact]
    public void The_missing_price_comes_as_revision_two_and_the_approval_and_the_goods_stay()
    {
        var order = Approved(); var version = order.Version; var plan = Plan(order, 30m);
        Assert.Null(order.Lines[0].Price); Assert.Equal((1, version), (order.RevisionNo, order.Version));

        Apply(order, plan);

        Assert.Equal((2, version + 1, At(30m), PurchaseOrderStatus.Approved), (order.RevisionNo, order.Version, order.Lines[0].Price, order.Status));
        Assert.Equal((Checker, T0, 20_000m, null), (order.Approval!.ApprovedBy, order.Approval.ApprovedAtUtc, order.Lines[0].AcceptedQuantity.Value, order.Lines[1].Price));
        var applied = Assert.Single(order.OrderRevisions);
        Assert.Equal((2, version + 1, Asker, Checker), (applied.RevisionNo, applied.OrderVersionAfter, applied.RequestedBy, applied.ApprovedBy));
        Assert.Null(Assert.Single(applied.Plan.Prices).PreviousPrice);

        Apply(order, Plan(order, 31m));
        Assert.Equal((3, At(30m)), (order.RevisionNo, order.OrderRevisions[1].Plan.Prices[0].PreviousPrice));
    }

    [Fact]
    public void A_delivery_does_not_hold_the_proposal_up_but_another_revision_does()
    {
        var order = Approved(At(29m)); var plan = Plan(order, 30m); var second = order.PlanRevision([(order.Lines[1].Id, At(30m))], null, None);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), order.Lines[1].Id, Kg(5_000m), T0);
        Assert.True(order.StillRevises(plan, None)); Assert.True(order.StillRevises(second, None));
        Apply(order, Plan(order, 28m));
        // The second line still says 29; the order it was asked on is another one all the same.
        Assert.False(order.StillRevises(plan, None)); Assert.False(order.StillRevises(second, None));
        Assert.Equal(PurchaseOrder.RevisionOrderChanged, CodeOf(() => Apply(order, plan)));
        Assert.Equal((2, At(28m)), (order.RevisionNo, order.Lines[0].Price));
    }

    [Fact]
    public void A_proposal_does_not_follow_the_order_to_another_supplier_at_the_same_price()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Lira, T0, "SENTETIK-maker");
        order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(20_000m), null, At(28m), T0); order.Approve(order.Version, Checker, T0);
        var first = order.SupplierPartyId; var plan = Plan(order, 30m);
        Assert.True(order.StillRevises(plan, None));
        MoveTo(Guid.NewGuid());
        Assert.Equal((At(28m), 2, false), (order.Lines[0].Price, order.RevisionNo, order.StillRevises(plan, None)));
        Assert.Equal(PurchaseOrder.RevisionOrderChanged, CodeOf(() => Apply(order, plan)));
        // Nor when the order comes back to the supplier it was asked on.
        MoveTo(first);
        Assert.False(order.StillRevises(plan, None));
        Apply(order, Plan(order, 30m)); Assert.Equal((At(30m), 4), (order.Lines[0].Price, order.RevisionNo));

        void MoveTo(Guid supplier)
        {
            order.ReviseSupplier(order.Version, supplier, PurchaseOrderInvoiceHistory.None, "SENTETIK-maker", "SENTETIK", T0);
            order.SetSupplierRevisionPrice(order.Version, order.Lines[0].Id, At(28m), "SENTETIK-maker", T0); order.Approve(order.Version, Checker, T0);
        }
    }

    [Fact]
    public void A_currency_entered_meanwhile_lapses_the_proposal_that_brought_one()
    {
        var order = Approved(currency: false); var plan = Plan(order, 30m, Lira); Apply(order, Plan(order, 29m, Lira));
        Assert.False(order.StillRevises(plan with { Prices = [new(order.Lines[0].Id, At(29m), At(30m))] }, None));
    }

    [Theory]
    [InlineData("SENTETIK-maker")]
    [InlineData(Asker)]
    [InlineData("sentetik-FIYAT")]
    [InlineData("SENTETIK-earlier")]
    public void Nobody_who_worked_on_the_price_approves_it(string person)
    {
        var order = Approved(); Apply(order, Plan(order, 29m), asker: "SENTETIK-earlier");
        var version = order.Version;
        Assert.Equal(PurchaseOrder.RevisionSamePerson, CodeOf(() => Apply(order, Plan(order, 30m), person)));
        Assert.Equal((version, At(29m)), (order.Version, order.Lines[0].Price));
    }

    [Fact]
    public void Only_a_line_a_matched_invoice_prices_is_closed_to_a_revision()
    {
        var order = Approved(At(29m)); var plan = Plan(order, 30m); HashSet<Guid> invoiced = [order.Lines[0].Id];
        Assert.Equal(PurchaseOrder.RevisionLineInvoiced, CodeOf(() => order.PlanRevision([(order.Lines[0].Id, At(30m))], null, invoiced)));
        Assert.False(order.StillRevises(plan, invoiced));
        Assert.Equal(At(30m), Assert.Single(order.PlanRevision([(order.Lines[1].Id, At(30m))], null, invoiced).Prices).Price);
        Assert.Equal(PurchaseOrder.RevisionOrderChanged, CodeOf(() => order.ApplyRevision(order.Version, Guid.NewGuid(), plan, Reason, Asker, T0, invoiced, Checker, T0)));
    }

    [Fact]
    public void A_draft_an_empty_or_an_equal_proposal_and_a_foreign_line_are_refused()
    {
        var draft = PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Lira, T0, "SENTETIK-maker");
        draft.AddLine(draft.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(1m), T0);
        Assert.Equal(PurchasingRuleCodes.OrderNotApproved, CodeOf(() => Plan(draft, 30m)));
        var order = Approved(At(29m));
        Assert.Equal(PurchaseOrder.RevisionNothingChanged, CodeOf(() => order.PlanRevision([], null, None)));
        Assert.Equal(PurchaseOrder.RevisionNothingChanged, CodeOf(() => Plan(order, 29m)));
        Assert.Equal(PurchasingRuleCodes.LineNotFound, CodeOf(() => order.PlanRevision([(Guid.NewGuid(), At(30m))], null, None)));
        // The price rules of a new line hold here too: four decimals is the unit price scale of this order's currency.
        Assert.Equal(PurchasingRuleCodes.PriceScaleExceeded, CodeOf(() => Plan(order, 30.12345m)));
    }

    private static readonly PurchaseOrderMoney Dollar = PurchaseOrderMoney.Of(Guid.NewGuid(), "USD", Guid.NewGuid(), 1, 2, 4);
    private static readonly Guid Functional = Guid.NewGuid();
    private static PurchaseOrderExchangeRate Rate(decimal value, int day = 1) =>
        new(value, Functional, PurchaseOrderExchangeRateKind.TcmbForexSelling, new(2026, 12, day), PurchaseOrderExchangeRateSource.Manual, null);

    /// <summary>100 t in dollars at 40, approved, asked with 3.1; 40 t have come.</summary>
    private static PurchaseOrder Foreign()
    {
        var order = PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Dollar, T0, "SENTETIK-maker");
        order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(100_000m), null, At(1m), false, T0, MaterialCertificateRequestsV1.Type31);
        order.SetExchangeRate(order.Version, Rate(40m), "SENTETIK-kurcu", null, T0);
        order.Approve(order.Version, Checker, T0, Functional);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), order.Lines[0].Id, Kg(40_000m), T0);
        return order;
    }

    [Fact]
    public void Goods_that_came_before_keep_the_certificate_request_they_came_under()
    {
        var order = Foreign(); var line = order.Lines[0].Id;
        var plan = order.PlanRevision([], null, None, [(line, MaterialCertificateRequestsV1.Type32)]);
        // The proposal waits: another 30 t come and are still asked with 3.1.
        order.RecordAcceptance(order.Version, Guid.NewGuid(), line, Kg(30_000m), T0);
        Assert.False(order.CertificateWasRevised(line));
        Apply(order, plan);
        order.RecordAcceptance(order.Version, Guid.NewGuid(), line, Kg(30_000m), T0);
        Assert.Equal(["Type31", "Type31", "Type32"], order.Acceptances.Select(item => item.CertificateRequest));
        Assert.Equal((2, "Type32", false, At(1m), true), (order.RevisionNo, order.Lines[0].CertificateRequest, order.Lines[0].CertificateFromRequest, order.Lines[0].Price,
            order.CertificateWasRevised(line)));
        // A corrected receipt is still the old goods.
        order.AdjustReceipt(order.Version, Guid.NewGuid(), order.Acceptances[0].AcceptanceId, Kg(40_000m), false, false, "SENTETIK-maker", "SENTETIK", T0, Guid.NewGuid(), Kg(39_000m));
        Assert.Equal("Type31", order.Acceptances[^1].CertificateRequest);
    }

    [Fact]
    public void A_certificate_revision_needs_a_difference_an_open_order_and_goods()
    {
        var order = Foreign(); var line = order.Lines[0].Id;
        Assert.Equal(PurchaseOrder.RevisionNothingChanged, CodeOf(() => order.PlanRevision([], null, None, [(line, MaterialCertificateRequestsV1.Type31)])));
        Assert.Throws<ArgumentException>(() => order.PlanRevision([], null, None, [(line, "3.2")]));
        // A matched invoice holds the price, not the certificate of what is still to come.
        var plan = order.PlanRevision([], null, new HashSet<Guid> { line }, [(line, MaterialCertificateRequestsV1.Type32)]);
        Apply(order, order.PlanRevision([], null, None, [(line, MaterialCertificateRequestsV1.NotRequired)]));
        Assert.False(order.StillRevises(plan, None));
        // Everything came: there is nothing left to ask the other certificate for, and a proposal that waited lapses.
        var waiting = order.PlanRevision([], null, None, [(line, MaterialCertificateRequestsV1.Type32)]);
        var full = Foreign(); full.RecordAcceptance(full.Version, Guid.NewGuid(), full.Lines[0].Id, Kg(60_000m), T0);
        Assert.Equal(PurchaseOrder.RevisionLineNotOpen, CodeOf(() => full.PlanRevision([], null, None, [(full.Lines[0].Id, MaterialCertificateRequestsV1.Type32)])));
        order.Cancel(order.Version, "SENTETIK-maker", "SENTETIK", T0);
        Assert.False(order.StillRevises(waiting, None));
        Assert.Equal(PurchaseOrder.RevisionLineNotOpen, CodeOf(() => order.PlanRevision([], null, None, [(line, MaterialCertificateRequestsV1.Type32)])));
        var service = PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Lira, T0, "SENTETIK-maker");
        service.AddLine(service.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Kg(1m), null, At(1m), true, T0); service.Approve(service.Version, Checker, T0);
        Assert.Equal(PurchaseOrder.RevisionLineNotOpen, CodeOf(() => service.PlanRevision([], null, None, [(service.Lines[0].Id, MaterialCertificateRequestsV1.Type32)])));
    }

    [Fact]
    public void The_rate_is_revised_until_an_invoice_is_matched_and_not_by_the_person_who_entered_the_old_one()
    {
        var order = Foreign(); var plan = order.PlanRevision([], null, None, rate: Rate(42m, 5));
        Assert.Equal(Rate(40m), plan.Rate!.Previous);
        Assert.Equal(PurchaseOrder.RevisionSamePerson, CodeOf(() => Apply(order, plan, "SENTETIK-kurcu")));
        Assert.Equal(PurchaseOrder.RevisionRateInvoiced, CodeOf(() => order.PlanRevision([], null, new HashSet<Guid> { Guid.NewGuid() }, rate: Rate(42m))));
        Assert.Equal(PurchaseOrder.RevisionNothingChanged, CodeOf(() => order.PlanRevision([], null, None, rate: Rate(40m))));
        Assert.Equal(PurchasingRuleCodes.OrderExchangeRateNotApplicable, CodeOf(() => Approved().PlanRevision([], null, None, rate:
            new(42m, Lira.CurrencyId, PurchaseOrderExchangeRateKind.TcmbForexSelling, new(2026, 12, 1), PurchaseOrderExchangeRateSource.Manual, null))));

        Apply(order, plan);
        Assert.Equal((2, Rate(42m, 5), Rate(40m), Asker), (order.RevisionNo, order.ExchangeRate, order.LastExchangeRateChange!.Previous, order.LastExchangeRateChange.ChangedBy));
        Assert.False(order.StillRevises(plan, None));
        // The next one is not approved by whoever proposed this one either.
        Assert.Equal(PurchaseOrder.RevisionSamePerson, CodeOf(() => Apply(order, order.PlanRevision([], null, None, rate: Rate(43m)), Asker, "SENTETIK-other")));
    }

    [Fact]
    public void Nobody_who_ever_asked_for_a_rate_of_the_order_approves_the_next_one()
    {
        var order = Foreign();
        Apply(order, order.PlanRevision([], null, None, rate: Rate(41m)), Checker, "SENTETIK-r1");
        Apply(order, order.PlanRevision([], null, None, rate: Rate(42m)), Checker, "SENTETIK-r2");
        var third = order.PlanRevision([], null, None, rate: Rate(43m));
        foreach (var asker in new[] { "SENTETIK-r1", "SENTETIK-r2", "SENTETIK-r3" })
            Assert.Equal(PurchaseOrder.RevisionSamePerson, CodeOf(() => Apply(order, third, asker, "SENTETIK-r3")));
        // A price alone is not the rate's work.
        Assert.DoesNotContain("SENTETIK-r1", order.RevisionWorkers(order.PlanRevision([(order.Lines[0].Id, At(2m))], null, None), "SENTETIK-r3"));
        Apply(order, third, Checker, "SENTETIK-r3");
        Assert.Equal(Rate(43m), order.ExchangeRate);
    }

    [Fact]
    public void A_stored_plan_reads_back_as_the_same_changes()
    {
        var order = Foreign(); var line = order.Lines[0].Id;
        Apply(order, order.PlanRevision([(line, At(2m))], null, None, [(line, MaterialCertificateRequestsV1.Type32)], Rate(42m)));
        var row = new PurchaseOrderRow { Version = order.Version, RevisionHistoryJson = PurchaseOrderRevisionHistory.Write(order) };
        var plan = Assert.Single(PurchaseOrderRevisionHistory.Read(row)).Plan;
        Assert.Equal((At(2m), new("Type31", false), new PurchaseOrderRevisionRate(Rate(40m), Rate(42m))),
            (plan.Prices[0].Price, PurchaseOrderRevisionHistory.OriginalCertificate(order.OrderRevisions, new() { LineId = line, CertificateRequest = "Type32" }), plan.Rate));
        row.RevisionHistoryJson = PurchaseOrderRevisionHistory.Write(order).Replace("\"Prices\":[{", "\"Prices\":[],\"Eski\":[{", StringComparison.Ordinal);
        Assert.Empty(PurchaseOrderRevisionHistory.Read(row)[0].Plan.Prices);
    }

    [Fact]
    public void An_order_whose_rest_was_cancelled_is_priced_for_the_goods_that_came()
    {
        var order = Approved(); order.Cancel(order.Version, "SENTETIK-maker", "SENTETIK", T0);
        Assert.Equal(PurchaseOrder.RevisionLineNotOpen, CodeOf(() => order.PlanRevision([(order.Lines[1].Id, At(30m))], null, None)));
        Apply(order, Plan(order, 30m));
        Assert.Equal((At(30m), PurchaseOrderStatus.Cancelled), (order.Lines[0].Price, order.Status));
    }

    [Fact]
    public void An_order_without_a_currency_gets_it_with_its_first_price_and_never_another()
    {
        var order = Approved(currency: false);
        Assert.Equal(PurchaseOrder.RevisionCurrencyRequired, CodeOf(() => Plan(order, 30m)));
        var plan = Plan(order, 30m, Lira);
        Assert.Null(order.Money);
        Apply(order, JsonSerializer.Deserialize<PurchaseOrderRevisionPlan>(JsonSerializer.Serialize(plan))!);
        Assert.Equal(Lira, order.Money);
        Assert.Throws<ArgumentException>(() => Plan(order, 31m, Lira));
        Assert.Null(Plan(order, 31m).Money);
    }

    [Theory]
    [InlineData("""{"expectedVersion":"5","prices":[],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[{"lineId":"10000000-0000-4000-8000-000000000011","price":{"unitPrice":"30"}}],"reason":" "}""")]
    [InlineData("""{"expectedVersion":"05","prices":[{"lineId":"10000000-0000-4000-8000-000000000011","price":{"unitPrice":"30"}}],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[{"lineId":"10000000-0000-4000-8000-000000000011","price":{"unitPrice":"-30"}}],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[{"lineId":"10000000-0000-4000-8000-000000000011","price":{"unitPrice":"30,5"}}],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[{"lineId":"10000000-0000-4000-8000-000000000011","price":null}],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[{"lineId":"00000000-0000-0000-0000-000000000000","price":{"unitPrice":"30"}}],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[],"certificates":[],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[],"certificates":[{"lineId":"10000000-0000-4000-8000-000000000011","certificateRequest":"3.2"}],"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[],"exchangeRate":{"rate":"42,5","rateDate":"2026-12-05"},"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[],"exchangeRate":{"rate":"42.5"},"reason":"SENTETIK"}""")]
    [InlineData("""{"expectedVersion":"5","prices":[],"exchangeRate":{"rate":"42.5","rateDate":"2026-12-05"},"reason":"SENTETIK","currencyId":"10000000-0000-4000-8000-000000000011"}""")]
    public void A_proposal_needs_a_version_a_reason_and_plain_numbers(string json) =>
        Assert.Throws<JsonException>(() => PurchaseOrderRevisionWireV1.ReadRequest(json));

    [Fact]
    public void A_refusal_needs_a_reason_and_an_approval_does_not()
    {
        Assert.True(PurchaseOrderRevisionWireV1.ReadDecision("""{"approved":true,"reason":null}""").Approved);
        Assert.Throws<JsonException>(() => PurchaseOrderRevisionWireV1.ReadDecision("""{"approved":false,"reason":null}"""));
    }

    [Fact]
    public void The_steps_table_refuses_the_proposer_as_approver_and_its_Down_refuses_first()
    {
        using var db = new PurchasingDbContext(new DbContextOptionsBuilder<PurchasingDbContext>().UseSqlServer("Server=SENTETIK").Options,
            new GoymenERP.BuildingBlocks.Multitenancy.CompanyContext());
        var model = db.GetService<IDesignTimeModel>().Model; var steps = model.FindEntityType(typeof(PurchaseOrderRevisionStepRow))!;
        Assert.Equal("OrderRevisionSteps", steps.GetTableName());
        Assert.Equal(PurchasingDbContext.OrderRevisionStepCheck, Assert.Single(steps.GetCheckConstraints(), check => check.Name == "CK_OrderRevisionSteps_Step").Sql);
        Assert.Contains("[ActorId] COLLATE Latin1_General_100_BIN2 <> [RequestedBy] COLLATE Latin1_General_100_BIN2", PurchasingDbContext.OrderRevisionStepCheck,
            StringComparison.Ordinal);
        Assert.Equal(PurchasingDbContext.OrderRevisionHistoryCheck, Assert.Single(model.FindEntityType(typeof(PurchaseOrderRow))!.GetCheckConstraints(),
            check => check.Name == "CK_PurchaseOrders_RevisionHistory").Sql);
        var migration = new AddOrderRevisions();
        Assert.Contains("THROW 52778", Assert.IsType<SqlOperation>(migration.DownOperations[0]).Sql, StringComparison.Ordinal);
        Assert.Single(migration.DownOperations.OfType<SqlOperation>()); Assert.Empty(migration.UpOperations.OfType<SqlOperation>());
    }
}
