using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Quantities;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>AG-031 (ALS-D140, ALS-D141, ALS-D136, KLN-D130): line decisions of a mixed order. Every amount and limit is SENTETIK.</summary>
public sealed class PurchaseOrderLineApprovalTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 23, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly Guid Unit = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Functional = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Dollar = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Profile = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid Department = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly PurchaseOrderLineApprovalLimits Limits = new(1000m, 5000m);
    private static readonly Dictionary<Guid, PurchaseOrderLineTheoreticalKilograms> NoKilograms = [];
    private const string Preparer = "SENTETIK-hazirlayan";
    private const string Purchasing = "SENTETIK-satinalma";
    private const string Responsible = "SENTETIK-bolum";
    private const string Manager = "SENTETIK-gm";
    private const string Second = "SENTETIK-ikinci";
    private const string Reason = "SENTETIK gerek yok";
    private const PurchaseOrderLineApprovalStep Owner = PurchaseOrderLineApprovalStep.Owner;
    private const PurchaseOrderLineApprovalStep General = PurchaseOrderLineApprovalStep.GeneralManager;

    private static string CodeOf(Action action) => Assert.Throws<PurchasingRuleException>(action).Code;

    private static PurchaseOrder Order(Guid? currency = null) => PurchaseOrder.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(),
        PurchaseOrderMoney.Of(currency ?? Functional, "SNT", Profile, 1, 2), T0, Preparer);

    private static Guid Goods(PurchaseOrder order) =>
        order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Quantity.Of(100m, QuantityUnit.Kilogram), T0).Id;

    private static Guid Service(PurchaseOrder order, decimal? unitPrice, PurchaseOrderLineApprovalKind? kind)
    {
        var line = order.AddLine(order.Version, Guid.NewGuid(), Guid.NewGuid(), Unit, Quantity.Of(10m, QuantityUnit.Kilogram), null,
            unitPrice is { } price ? new PurchaseOrderLinePrice(price, Unit) : null, isService: true, T0).Id;
        if (kind is { } chosen)
            order.ClassifyLine(order.Version, line, chosen, chosen == PurchaseOrderLineApprovalKind.Department ? Department : null, Preparer, T0);
        return line;
    }

    private static PurchaseOrderLineDecisionOutcome Decide(PurchaseOrder order, Guid line, PurchaseOrderLineApprovalStep step, string actor,
        bool approved = true, PurchaseOrderLineApprovalLimits? limits = null, bool noLimits = false) =>
        order.DecideLine(order.Version, line, step, approved, actor, approved ? null : Reason, T0.AddHours(1),
            noLimits ? null : limits ?? Limits, Functional, NoKilograms);

    [Fact]
    public void The_order_waits_until_every_line_is_decided_and_then_drops_the_rejected_line()
    {
        var order = Order();
        var goods = Goods(order);
        var expense = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);
        var version = order.Version;

        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, goods, Owner, Purchasing));
        Assert.Equal((PurchaseOrderStatus.Draft, version + 1), (order.Status, order.Version));
        Assert.Null(order.Approval);
        // ALS-D140, not the older card criterion: an approved line of a waiting order takes no receipt.
        Assert.Equal(PurchasingRuleCodes.OrderNotApproved, CodeOf(() => order.RecordAcceptance(order.Version, Guid.NewGuid(), goods,
            Quantity.Of(1m, QuantityUnit.Kilogram), T0)));

        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, expense, Owner, Responsible, approved: false));

        Assert.Equal((PurchaseOrderStatus.Approved, version + 2), (order.Status, order.Version));
        Assert.Equal(Purchasing, order.Approval!.ApprovedBy);
        var dropped = order.Lines.Single(line => line.Id == expense);
        Assert.Equal((10m, 0m), (dropped.CancelledQuantity.Value, dropped.RemainingQuantity.Value));
        Assert.Equal(100m, order.Lines.Single(line => line.Id == goods).RemainingQuantity.Value);
        Assert.Equal(PurchasingRuleCodes.LineNotClosed, CodeOf(() => order.ReopenLine(order.Version, expense, Purchasing, Reason, T0)));
        Assert.Equal([version + 1, version + 2], order.LineDecisionHistory.Select(item => item.OrderVersionAfter));
        Assert.Equal((Department, Reason), (order.LineDecisionHistory[1].DepartmentId, order.LineDecisionHistory[1].Reason));
    }

    [Fact]
    public void An_order_whose_lines_are_all_rejected_returns_to_its_preparer()
    {
        var order = Order();
        var goods = Goods(order);
        var expense = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);

        Decide(order, goods, Owner, Purchasing, approved: false);
        Assert.Null(order.Rejection);
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderRejected, Decide(order, expense, Owner, Responsible, approved: false));

        Assert.Equal((PurchaseOrderStatus.Draft, Responsible, Reason), (order.Status, order.Rejection!.RejectedBy, order.Rejection.Reason));
        Assert.All(order.Lines, line => Assert.True(line.CancelledQuantity.IsZero));
        Assert.Equal(PurchasingRuleCodes.OrderRejected, CodeOf(() => Decide(order, goods, Owner, Purchasing)));

        order.Resubmit(order.Version, Preparer, T0.AddHours(2));
        Assert.Empty(order.LineDecisions);
        Assert.Equal(Owner, order.NextLineApprovalStep(goods, Limits, Functional));
    }

    [Theory]
    [InlineData(100, 1)] // 10 x 100 = 1000: equal to the limit is not above it
    [InlineData(100.01, 2)]
    public void A_department_line_above_the_limit_also_needs_the_general_manager(decimal unitPrice, int approvals)
    {
        var order = Order();
        var line = Service(order, unitPrice, PurchaseOrderLineApprovalKind.Department);

        var outcome = Decide(order, line, Owner, Responsible);

        Assert.Equal(approvals == 1 ? PurchaseOrderLineDecisionOutcome.OrderApproved : PurchaseOrderLineDecisionOutcome.Waiting, outcome);
        if (approvals == 1) return;
        Assert.Equal(General, order.NextLineApprovalStep(line, Limits, Functional));
        Assert.Equal(PurchasingRuleCodes.LineApprovalSameActor, CodeOf(() => Decide(order, line, General, Responsible)));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, line, General, Manager));
        Assert.Equal(Manager, order.Approval!.ApprovedBy);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(500, 1)]
    [InlineData(500.01, 2)]
    public void An_investment_line_always_needs_the_general_manager_and_above_the_upper_limit_a_second_manager(decimal unitPrice, int approvals)
    {
        var order = Order();
        var line = Service(order, unitPrice, PurchaseOrderLineApprovalKind.Investment);

        Assert.Equal(PurchasingRuleCodes.LineApprovalStepMismatch, CodeOf(() => Decide(order, line, Owner, Responsible)));
        var outcome = Decide(order, line, General, Manager);

        Assert.Equal(approvals == 1 ? PurchaseOrderLineDecisionOutcome.OrderApproved : PurchaseOrderLineDecisionOutcome.Waiting, outcome);
        if (approvals == 2)
            Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, line, PurchaseOrderLineApprovalStep.SecondManager, Second));
    }

    [Fact]
    public void The_limit_is_compared_in_the_functional_currency_and_an_unknown_amount_or_limit_stops_the_approval()
    {
        var order = Order(Dollar);
        var line = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);
        Assert.Equal(PurchasingRuleCodes.LineApprovalAmountUnknown, CodeOf(() => Decide(order, line, Owner, Responsible)));

        order.SetExchangeRate(order.Version, new(3m, Functional, PurchaseOrderExchangeRateKind.TcmbForexSelling, new(2026, 12, 23),
            PurchaseOrderExchangeRateSource.Manual, null), Preparer, null, T0);
        Assert.Equal(PurchasingRuleCodes.LineApprovalLimitMissing, CodeOf(() => Decide(order, line, Owner, Responsible, noLimits: true)));
        // 10 x 50 x 3 = 1500 > 1000
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, line, Owner, Responsible));

        var unpriced = Order();
        var waiting = Service(unpriced, null, PurchaseOrderLineApprovalKind.Department);
        var version = unpriced.Version;
        Assert.Equal(PurchasingRuleCodes.LineApprovalAmountUnknown, CodeOf(() => Decide(unpriced, waiting, Owner, Responsible)));
        Assert.Equal(version, unpriced.Version);
        // A rejection needs neither: it decides the line whatever it costs.
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderRejected, Decide(unpriced, waiting, Owner, Responsible, approved: false, noLimits: true));
    }

    [Fact]
    public void The_limit_is_compared_with_the_total_of_the_lines_of_the_same_kind()
    {
        var order = Order();
        var first = Service(order, 60m, PurchaseOrderLineApprovalKind.Department);
        var second = Service(order, 40.01m, PurchaseOrderLineApprovalKind.Department);
        var investment = Service(order, 400m, PurchaseOrderLineApprovalKind.Investment);
        var goods = Goods(order);
        Assert.Equal(1000.1m, order.LineApprovalAmount(PurchaseOrderLineApprovalKind.Department, Functional));
        Assert.Equal(4000m, order.LineApprovalAmount(PurchaseOrderLineApprovalKind.Investment, Functional));

        // Neither line is above 1000 alone; together they are, so each also needs the general manager.
        foreach (var line in (Guid[])[first, second])
        {
            Decide(order, line, Owner, Responsible);
            Assert.Equal(General, order.NextLineApprovalStep(line, Limits, Functional));
            Decide(order, line, General, Manager);
        }

        Decide(order, investment, General, Manager);
        Assert.Null(order.NextLineApprovalStep(investment, Limits, Functional));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, goods, Owner, Purchasing));
    }

    [Fact]
    public void Two_department_lines_whose_total_equals_the_limit_need_one_approval_each()
    {
        var order = Order();
        var first = Service(order, 60m, PurchaseOrderLineApprovalKind.Department);
        var second = Service(order, 40m, PurchaseOrderLineApprovalKind.Department);

        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, first, Owner, Responsible));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, second, Owner, Responsible));
    }

    [Fact]
    public void A_rejected_line_leaves_the_total_and_its_rejection_can_complete_the_other_line_and_the_order()
    {
        var order = Order();
        var kept = Service(order, 60m, PurchaseOrderLineApprovalKind.Department);
        var rejected = Service(order, 60m, PurchaseOrderLineApprovalKind.Department);
        Decide(order, kept, Owner, Responsible);
        Assert.Equal(General, order.NextLineApprovalStep(kept, Limits, Functional));

        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, rejected, Owner, Responsible, approved: false));

        Assert.Equal((PurchaseOrderStatus.Approved, Responsible), (order.Status, order.Approval!.ApprovedBy));
        Assert.Equal(600m, order.LineApprovalAmount(PurchaseOrderLineApprovalKind.Department, Functional));
    }

    [Fact]
    public void An_unpriced_line_makes_the_total_of_its_kind_unknown_until_it_is_rejected()
    {
        var order = Order();
        var priced = Service(order, 1m, PurchaseOrderLineApprovalKind.Department);
        var unpriced = Service(order, null, PurchaseOrderLineApprovalKind.Department);
        var investment = Service(order, 1m, PurchaseOrderLineApprovalKind.Investment);

        Assert.Equal(PurchasingRuleCodes.LineApprovalAmountUnknown, CodeOf(() => Decide(order, priced, Owner, Responsible)));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, investment, General, Manager));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, unpriced, Owner, Responsible, approved: false));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, priced, Owner, Responsible));
    }

    [Fact]
    public void A_delivery_date_change_keeps_the_line_decisions_as_it_keeps_the_one_approval_of_an_order()
    {
        // The rule it follows: an order with its one approval stays approved when its dates change.
        var approved = Order();
        var line = Goods(approved);
        approved.Approve(approved.Version, Purchasing, T0);
        Schedule(approved, line, 100m);
        Assert.Equal((PurchaseOrderStatus.Approved, Purchasing), (approved.Status, approved.Approval!.ApprovedBy));

        var order = Order();
        var goods = Goods(order);
        var expense = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);
        Decide(order, goods, Owner, Purchasing);
        var version = order.Version;

        Schedule(order, goods, 100m);

        Assert.Equal(version + 1, order.Version);
        Assert.Equal(goods, Assert.Single(order.LineDecisions).LineId);
        // The next approver still names the version seen now.
        Assert.Throws<PurchasingVersionConflictException>(() => order.DecideLine(version, expense, Owner, true, Responsible, null, T0, Limits,
            Functional, NoKilograms));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, expense, Owner, Responsible));

        static void Schedule(PurchaseOrder target, Guid lineId, decimal kilograms) => target.SetLineDeliverySchedule(target.Version, lineId,
            [new(Guid.NewGuid(), Quantity.Of(kilograms, QuantityUnit.Kilogram), new(2027, 1, 15))], Preparer, T0.AddHours(2));
    }

    [Fact]
    public void A_dropped_line_stays_dropped_when_a_supplier_revision_reopens_the_order()
    {
        var order = Order();
        var goods = Goods(order);
        var expense = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);
        Decide(order, expense, Owner, Responsible, approved: false);
        Decide(order, goods, Owner, Purchasing);

        order.ReviseSupplier(order.Version, Guid.NewGuid(), PurchaseOrderInvoiceHistory.None, Preparer, "SENTETIK", T0.AddHours(2));
        order.SetSupplierRevisionPrice(order.Version, goods, new PurchaseOrderLinePrice(1m, Unit), Preparer, T0.AddHours(2));

        Assert.Null(order.NextLineApprovalStep(expense, Limits, Functional));
        Assert.Equal(PurchasingRuleCodes.LineAlreadyDecided, CodeOf(() => Decide(order, expense, Owner, Responsible)));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, goods, Owner, Purchasing));
        Assert.True(order.Lines.Single(line => line.Id == expense).RemainingQuantity.IsZero);
    }

    /// <summary>ALS-D165: whoever ever entered a line's price does not decide that line, and does decide the others.</summary>
    [Fact]
    public void Who_entered_a_lines_price_never_decides_that_line_even_after_somebody_else_changed_it()
    {
        const string firstPricer = "SENTETIK-fiyat-1", lastPricer = "SENTETIK-fiyat-2";
        var order = Order();
        var (priced, other) = (Goods(order), Goods(order));
        Decide(order, priced, Owner, Purchasing);
        Decide(order, other, Owner, Purchasing);
        order.ReviseSupplier(order.Version, Guid.NewGuid(), PurchaseOrderInvoiceHistory.None, Preparer, "SENTETIK", T0.AddHours(2));
        Reprice(order, priced, 1m, firstPricer);
        Reprice(order, priced, 2m, lastPricer);
        Reprice(order, other, 1m, Preparer);

        foreach (var pricer in new[] { firstPricer, lastPricer })
            Assert.Equal(PurchasingRuleCodes.OrderSameActor, CodeOf(() => Decide(order, priced, Owner, pricer)));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, other, Owner, firstPricer));
        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, priced, Owner, Purchasing));
    }

    /// <summary>ALS-D165: a new price voids its own line's approval alone; the total the limit is compared with is measured again.</summary>
    [Fact]
    public void A_new_price_renews_only_its_own_lines_approval_and_can_ask_a_second_one_for_the_others()
    {
        var order = Order();
        var (kept, changed) = (Service(order, 50m, PurchaseOrderLineApprovalKind.Department), Service(order, 40m, PurchaseOrderLineApprovalKind.Department));
        Decide(order, kept, Owner, Responsible);
        Decide(order, changed, Owner, Responsible);
        order.ReviseSupplier(order.Version, Guid.NewGuid(), PurchaseOrderInvoiceHistory.None, Preparer, "SENTETIK", T0.AddHours(2));
        Assert.Empty(order.LineDecisions);
        Reprice(order, kept, 50m, Preparer);
        Reprice(order, changed, 40m, Preparer);
        Decide(order, kept, Owner, Responsible);

        Reprice(order, kept, 49m, Preparer);
        Assert.Equal((Owner, 0), (order.NextLineApprovalStep(kept, Limits, Functional), order.LineDecisions.Count)); // its own price: asked again
        Reprice(order, kept, 50m, Preparer);
        Decide(order, kept, Owner, Responsible);

        Reprice(order, changed, 50m, Preparer); // 500 + 500 = the limit
        Assert.Equal((null, Owner), (order.NextLineApprovalStep(kept, Limits, Functional), order.NextLineApprovalStep(changed, Limits, Functional)));
        Decide(order, kept: changed);
        Assert.Equal(PurchaseOrderStatus.Approved, order.Status);

        order.ReviseSupplier(order.Version, Guid.NewGuid(), PurchaseOrderInvoiceHistory.None, Preparer, "SENTETIK", T0.AddHours(3));
        Reprice(order, kept, 50m, Preparer);
        Reprice(order, changed, 40m, Preparer);
        Decide(order, kept, Owner, Responsible);
        Reprice(order, changed, 50.01m, Preparer);
        Assert.Equal((General, Owner), (order.NextLineApprovalStep(kept, Limits, Functional), order.NextLineApprovalStep(changed, Limits, Functional)));

        static void Decide(PurchaseOrder order, Guid kept, PurchaseOrderLineApprovalStep step = Owner, string actor = Responsible) =>
            PurchaseOrderLineApprovalTests.Decide(order, kept, step, actor);
    }

    private static void Reprice(PurchaseOrder order, Guid line, decimal price, string actor) =>
        order.SetSupplierRevisionPrice(order.Version, line, new PurchaseOrderLinePrice(price, Unit), actor, T0.AddHours(2));

    [Fact]
    public void A_stock_only_order_needs_no_limits()
    {
        var order = Order();
        var line = Goods(order);

        Assert.Equal(PurchaseOrderLineDecisionOutcome.OrderApproved, Decide(order, line, Owner, Purchasing, noLimits: true));
    }

    [Fact]
    public void A_change_of_the_order_voids_the_decisions_but_keeps_their_history()
    {
        var order = Order();
        var goods = Goods(order);
        var expense = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);
        Decide(order, goods, Owner, Purchasing);
        Assert.Equal(PurchasingRuleCodes.LineAlreadyDecided, CodeOf(() => Decide(order, goods, Owner, Purchasing)));

        order.ClassifyLine(order.Version, expense, PurchaseOrderLineApprovalKind.Investment, null, Preparer, T0.AddHours(2));

        Assert.Empty(order.LineDecisions);
        Assert.Single(order.LineDecisionHistory);
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, goods, Owner, Purchasing));
    }

    [Fact]
    public void The_preparer_decides_no_line_and_a_rejection_needs_a_reason_and_a_refusal_changes_nothing()
    {
        var order = Order();
        var line = Goods(order);
        var version = order.Version;

        Assert.Equal(PurchasingRuleCodes.OrderSameActor, CodeOf(() => Decide(order, line, Owner, Preparer)));
        Assert.Equal(PurchasingRuleCodes.OrderRejectionReasonRequired, CodeOf(() => order.DecideLine(version, line, Owner, false, Purchasing, " ",
            T0, Limits, Functional, NoKilograms)));
        Assert.Equal(PurchasingRuleCodes.LineNotFound, CodeOf(() => Decide(order, Guid.NewGuid(), Owner, Purchasing)));
        Assert.Throws<PurchasingVersionConflictException>(() => order.DecideLine(version - 1, line, Owner, true, Purchasing, null, T0, Limits,
            Functional, NoKilograms));

        Assert.Equal((PurchaseOrderStatus.Draft, version), (order.Status, order.Version));
        Assert.Empty(order.LineDecisionHistory);
    }

    [Fact]
    public void The_preparer_is_refused_on_the_first_line_too_not_only_by_the_approval_of_the_order()
    {
        var order = Order();
        var first = Goods(order);
        Goods(order);

        Assert.Equal(PurchasingRuleCodes.OrderSameActor, CodeOf(() => Decide(order, first, Owner, Preparer)));
        Assert.Equal(PurchasingRuleCodes.OrderSameActor, CodeOf(() => Decide(order, first, Owner, Preparer, approved: false)));
        Assert.Empty(order.LineDecisionHistory);
    }

    [Fact]
    public void One_approval_of_the_whole_order_still_drops_a_line_rejected_before()
    {
        // The company turned line decisions off half way: the recorded rejection stands, a recorded approval replaces no order approval.
        var order = Order();
        var kept = Goods(order);
        var waiting = Goods(order);
        var rejected = Service(order, 50m, PurchaseOrderLineApprovalKind.Department);
        Decide(order, kept, Owner, Purchasing);
        Decide(order, rejected, Owner, Responsible, approved: false);
        Assert.Equal([rejected], order.RejectedLineIds);
        Assert.Equal(PurchaseOrderStatus.Draft, order.Status);

        order.Approve(order.Version, Manager, T0.AddHours(3), Functional, NoKilograms);

        Assert.Equal((PurchaseOrderStatus.Approved, Manager), (order.Status, order.Approval!.ApprovedBy));
        Assert.True(order.Lines.Single(line => line.Id == rejected).RemainingQuantity.IsZero);
        Assert.All((Guid[])[kept, waiting], id => Assert.Equal(100m, order.Lines.Single(line => line.Id == id).RemainingQuantity.Value));
        Assert.Empty(order.RejectedLineIds);
    }

    [Fact]
    public void The_kind_is_chosen_on_a_service_line_only_and_must_be_chosen_before_its_decision()
    {
        var order = Order();
        var goods = Goods(order);
        var expense = Service(order, 50m, null);

        Assert.Equal(PurchasingRuleCodes.LineApprovalKindRequired, CodeOf(() => Decide(order, expense, Owner, Responsible)));
        // The missing kind is that line's own refusal; another line is decided meanwhile.
        Assert.Equal(PurchaseOrderLineDecisionOutcome.Waiting, Decide(order, goods, Owner, Purchasing));
        Assert.Equal(PurchasingRuleCodes.OrderNotPreparer, CodeOf(() => order.ClassifyLine(order.Version, expense,
            PurchaseOrderLineApprovalKind.Investment, null, Manager, T0)));
        foreach (var (line, kind, department) in new (Guid, PurchaseOrderLineApprovalKind, Guid?)[]
                 {
                     (goods, PurchaseOrderLineApprovalKind.Department, Department), (expense, PurchaseOrderLineApprovalKind.Stock, null),
                     (expense, PurchaseOrderLineApprovalKind.Department, null), (expense, PurchaseOrderLineApprovalKind.Investment, Department),
                 })
        {
            Assert.Equal(PurchasingRuleCodes.LineApprovalKindInvalid, CodeOf(() => order.ClassifyLine(order.Version, line, kind, department, Preparer, T0)));
        }
    }

    [Fact]
    public void A_last_decision_the_approval_rules_refuse_is_not_recorded()
    {
        var order = Order(Dollar);
        var line = Goods(order);
        var version = order.Version;

        // The goods line needs no limit, but a foreign order is never approved without its rate.
        Assert.Equal(PurchasingRuleCodes.OrderExchangeRateRequired, CodeOf(() => Decide(order, line, Owner, Purchasing)));

        Assert.Equal((PurchaseOrderStatus.Draft, version), (order.Status, order.Version));
        Assert.Empty(order.LineDecisions);
    }
}
