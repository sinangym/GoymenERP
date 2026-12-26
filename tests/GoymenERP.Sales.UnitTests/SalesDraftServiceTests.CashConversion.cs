using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D538 (Soru 12) over SYNTHETIC owners: an approved credit order converted to cash under its own name
/// (whoever may edit the order: <c>sales.orders.header.write</c>) with a required reason and no way back. "Araç yoldayken çevrilmez": an issued, not
/// yet shipped loading instruction of the order (the Logistics plan owner the risk remainder reads) is the key's terminal 409;
/// an unreadable plan owner is 503 and never "no vehicle". A converted order's not yet shipped part leaves the risk remainder
/// (it does not fill the credit limit).
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    // SAT-D538: "siparişi düzenleyebilen kişi çevirir" — the order header (payment terms) edit name, no name of its own.
    private const string CashConversionPermission = SalesPermissionManifestV1.OrdersHeaderWrite;

    [Fact]
    public async Task SAT_D538_an_approved_order_without_a_vehicle_on_its_way_is_converted_once_and_replays_on_the_same_key()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        var version = approved.Draft.Version;
        world.Authority.Measured.Clear();

        var converted = await world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, " Müşteri ödemesi gecikti "), Metadata("k-cash"));

        Assert.False(converted.IsReplay);
        Assert.Equal(("Draft", "Approved", (long.Parse(version) + 1).ToString(System.Globalization.CultureInfo.InvariantCulture)),
            (converted.Detail.Draft.State, converted.Detail.Draft.ApprovalState, converted.Detail.Draft.Version));
        var facts = Assert.Single(world.Store.CashConversions);
        Assert.Equal(("Müşteri ödemesi gecikti", 0), (facts.Reason, facts.Revision));
        Assert.True(world.Authority.Measured.Count(permission => permission == CashConversionPermission) >= 3);
        var transition = world.Store.Transitions[^1];
        Assert.Equal((SalesDraftCommands.ConvertToCashV1, CashConversionPermission, "sales.order-draft.converted-to-cash.v1", "ConvertToCash"),
            (transition.Command, transition.Envelope.PermissionCode, transition.Audit.EventType, transition.Audit.Operation));
        var read = (await world.Service().GetDraftCashConversionAsync(order)).CashConversion;
        Assert.Equal(("Müşteri ödemesi gecikti", SalesDraftApiV1.Rev0), (read!.Reason, read.Revision));

        // The same key and content replays the stored result; nothing is converted twice.
        var replayed = await world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, " Müşteri ödemesi gecikti "), Metadata("k-cash"));
        Assert.True(replayed.IsReplay);
        Assert.Single(world.Store.CashConversions);

        // No way back: a new key on the converted order is the key's terminal 409.
        var again = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(converted.Detail.Draft.Version, "yine"), Metadata("k-cash-2")));
        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), Status(again));
        Assert.Equal(("state", SalesRuleCodes.CashConversionAlreadyRecorded), (again.Errors![0].Field, again.Errors[0].Code));
        Assert.Single(world.Store.CashConversions);
    }

    [Fact]
    public async Task SAT_D538_a_vehicle_on_its_way_refuses_the_conversion_as_the_keys_recorded_409_and_an_unreadable_owner_is_503()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        var line = approved.Lines[0].LineId;
        var version = approved.Draft.Version;
        var plan = new FakePlannedQuantities(asked => Planned(asked, new SalesOrderPlannedQuantityLineV1(order, line, KgUnit, 0.5m)));
        world.PlannedQuantities = plan;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, "neden"), Metadata("k-cash")));
        Assert.Equal((409, SalesDraftProblemCodesV1.CashConversionVehicleInTransit), Status(refused));
        Assert.Empty(world.Store.CashConversions);
        var refusal = Assert.Single(world.Store.Refusals);
        Assert.Equal((409, SalesDraftProblemCodesV1.CashConversionVehicleInTransit), (refusal.Refusal.Status, refusal.Refusal.Code));
        var replayed = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, "neden"), Metadata("k-cash")));
        Assert.Equal((409, SalesDraftProblemCodesV1.CashConversionVehicleInTransit, true), (replayed.Status, replayed.Code, replayed.IsReplay));

        // The owner cannot be read: 503, not recorded, never "no vehicle".
        world.NoPlannedQuantities = true;
        var unavailable = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, "neden"), Metadata("k-cash-503")));
        Assert.Equal((503, SalesDraftProblemCodesV1.CashConversionVehicleStateUnavailable), Status(unavailable));
        Assert.Single(world.Store.Refusals);
        Assert.Empty(world.Store.CashConversions);

        // Once the vehicle has gone, a new key converts.
        world.NoPlannedQuantities = false;
        plan.Answer = asked => Planned(asked);
        await world.Service().ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(version, "neden"), Metadata("k-cash-3"));
        Assert.Single(world.Store.CashConversions);
    }

    [Fact]
    public async Task SAT_D538_whoever_may_edit_the_order_converts_a_read_only_actor_is_403_and_a_reason_is_required()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        var version = approved.Draft.Version;

        world.Authority.Denied.Add(CashConversionPermission);
        var denied = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, "neden"), Metadata("k-denied")));
        Assert.Equal(403, denied.Status);
        // The read-only actor still sees the order; nothing is converted.
        Assert.Equal(order, (await world.Service().GetDraftDetailAsync(order)).Draft.Id);
        Assert.Empty(world.Store.CashConversions);
        world.Authority.Denied.Remove(CashConversionPermission);

        var blank = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(version, "  "), Metadata("k-blank")));
        Assert.Equal((422, "validation_failed"), Status(blank));
        Assert.Equal(("reason", SalesRuleCodes.CashConversionReasonRequired), (blank.Errors![0].Field, blank.Errors[0].Code));
        Assert.Empty(world.Store.CashConversions);
        Assert.Null((await world.Service().GetDraftCashConversionAsync(order)).CashConversion);
    }

    [Fact]
    public async Task SAT_D538_a_converted_orders_not_yet_shipped_part_does_not_fill_the_credit_limit()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        var line = approved.Lines[0].LineId;
        var whole = (await world.Service().GetDraftTotalsAsync(order)).Totals.PayableAmount;
        var plan = new FakePlannedQuantities(asked => Planned(asked, new SalesOrderPlannedQuantityLineV1(order, line, KgUnit, 1.25m)));
        world.PlannedQuantities = plan;
        var before = await world.Service().GetDraftRiskCheckAsync(order);
        Assert.Equal(("Available", whole), (before.Components[RemainderIndex].State, AmountsOf(before.Components[RemainderIndex])));

        // Converted while no vehicle was on its way; a later issued instruction of the converted order is cash, not credit.
        plan.Answer = asked => Planned(asked);
        await world.Service().ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(approved.Draft.Version, "neden"),
            Metadata("k-cash"));
        plan.Answer = asked => Planned(asked, new SalesOrderPlannedQuantityLineV1(order, line, KgUnit, 1.25m));

        var after = await world.Service().GetDraftRiskCheckAsync(order);
        Assert.Equal(("Available", ""), (after.Components[RemainderIndex].State, AmountsOf(after.Components[RemainderIndex])));
        Assert.Equal(("Available", ""), (after.ThisOrder.State, AmountsOf(after.ThisOrder)));
    }

    [Fact]
    public async Task SAT_D538_T6_a_pending_remainder_decision_refuses_the_conversion_as_the_keys_recorded_409()
    {
        var (world, order, line) = await RemainderReductionWorldAsync();
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        await world.Service().RequestRemainderChangeAsync(order, new SalesDraftRemainderChangeRequest("5", line, "Cancel", null, "SENTETIK kalan"),
            Metadata("t6-request"));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest("6", "neden"), Metadata("t6-cash")));

        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), Status(refused));
        Assert.Equal(("state", SalesRuleCodes.StateConflict), (refused.Errors![0].Field, refused.Errors[0].Code));
        Assert.Empty(world.Store.CashConversions);
    }

    [Fact]
    public async Task SAT_D538_T3_a_converted_orders_revision_awaiting_approval_adds_nothing_to_this_order()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        var line = approved.Lines[0].LineId;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        Owners(world);
        await world.Service().ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(approved.Draft.Version, "neden"),
            Metadata("t3-cash"));
        var converted = (await world.Service().GetDraftDetailAsync(order)).Draft.Version;

        // A larger revision awaiting approval: unconverted, its increase would be "this order"; converted, nothing.
        await world.Service().ReviseQuantityAsync(order,
            new SalesDraftQuantityRevisionRequest(converted, "SENTETIK artış", [new SalesDraftLineQuantityV1(line, "5")]), Metadata("t3-up"));
        var check = await world.Service().GetDraftRiskCheckAsync(order);

        Assert.Equal(("Available", ""), (check.ThisOrder.State, AmountsOf(check.ThisOrder)));
        Assert.NotNull((await world.Service().GetDraftCashConversionAsync(order)).CashConversion);
    }

    [Fact]
    public async Task SAT_D538_review_C_P1_without_the_Logistics_caller_of_the_cash_gate_a_converted_orders_vehicle_holds_at_risk()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        // inceleme N2: a customer with room under the limit — the order is "within" before the conversion.
        world.PartyRisk = new FakePartyRisk((party, account) => new SalesPartyRiskReadAnswerV1(Company, party, account,
            new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, "finance.open-items", [], true, null),
            new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, "finance.party-credit-limit", [new(Lira, 1000000m)], null, null),
            new SalesPartyRiskFigureV1(SalesPartyRiskFigureStateV1.Available, "finance.party-collateral", [], null, null)));
        var before = await world.Service().EvaluateShipmentRiskGateAsync(order);
        Assert.Equal(SalesShipmentRiskGateDecisions.Within, before);

        await world.Service().ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(approved.Draft.Version, "neden"),
            Metadata("p1-cash"));

        // Nobody asks the cash gate here: the vehicle holds — even with room under the limit — and no risk exception applies.
        Assert.Equal(SalesShipmentRiskGateDecisions.CashGateRequired, await world.Service().EvaluateShipmentRiskGateAsync(order));
        // Where the Logistics shipment calls the cash gate, the risk gate keeps its result: "within" stays within (the cash gate
        // decides payment)…
        Assert.Equal(SalesShipmentRiskGateDecisions.Within, await world.Service().WithCashShipmentGateCalled(true).EvaluateShipmentRiskGateAsync(order));
        // …and a credit hold on a converted order is never one a risk exception may lift (SAT-D527 (1)): CashGateRequired, result kept.
        world.PartyRisk = new FakePartyRisk(FinanceLike([]));
        Assert.Equal(new SalesShipmentRiskGateDecisionV1(SalesShipmentRiskResultV1.Unavailable, SalesShipmentRiskHoldReasonV1.CashGateRequired),
            await world.Service().WithCashShipmentGateCalled(true).EvaluateShipmentRiskGateAsync(order));
        // The store is offered the line locks for the conversion's transaction.
        Assert.True(world.Store.ConversionLockOffered);
    }

    [Fact]
    public async Task SAT_D538_review_C_P3_7_an_order_already_cash_is_not_converted_and_unreadable_terms_stop_the_conversion()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        var version = approved.Draft.Version;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));

        // The customer's working terms are cash: a recorded 409 with its own code; nothing is converted.
        var cash = new FakeCashTerms(SalesPaymentTermsV1.Cash);
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithCashTermsNotice(cash)
            .ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(version, "neden"), Metadata("p37-cash")));
        Assert.Equal((409, SalesDraftProblemCodesV1.CashConversionAlreadyCash), Status(refused));
        Assert.Empty(world.Store.CashConversions);
        Assert.Equal(SalesDraftProblemCodesV1.CashConversionAlreadyCash, Assert.Single(world.Store.Refusals).Refusal.Code);

        // Unreadable terms are never assumed: 503, not recorded.
        var unreadable = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().WithCashTermsNotice(new FakeCashTerms(null))
            .ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(version, "neden"), Metadata("p37-unread")));
        Assert.Equal((503, SalesDraftProblemCodesV1.CashConversionTermsUnavailable), Status(unreadable));
        Assert.Empty(world.Store.CashConversions);

        // Credit terms: converted.
        var converted = await world.Service().WithCashTermsNotice(new FakeCashTerms(SalesPaymentTermsV1.Credit))
            .ConvertDraftToCashAsync(order, new SalesDraftCashConversionRequest(version, "neden"), Metadata("p37-credit"));
        Assert.False(converted.IsReplay);
        Assert.Single(world.Store.CashConversions);
    }

    [Fact]
    public async Task SAT_D550_a_revision_awaiting_approval_blocks_the_conversion_and_after_its_approval_the_new_version_converts()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        var line = approved.Lines[0].LineId;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        Owners(world);

        // A quantity revision of the approved order: while it is prepared and while it awaits approval, nothing converts.
        var revised = await world.Service().ReviseQuantityAsync(order,
            new SalesDraftQuantityRevisionRequest(approved.Draft.Version, "SENTETIK artış", [new SalesDraftLineQuantityV1(line, "5")]),
            Metadata("d550-revise"));
        revised = await ReapproveDiscountAfterIncreaseAsync(world, order, revised, "d550-discount");
        var preparing = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(revised.Detail.Draft.Version, "neden"), Metadata("d550-cash-1")));
        Assert.Equal(409, preparing.Status);
        var submitted = await world.Service().SubmitDraftAsync(order, new SalesDraftStateCommandRequest(revised.Detail.Draft.Version),
            Metadata("d550-submit"));
        var pending = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(submitted.Detail.Draft.Version, "neden"), Metadata("d550-cash-2")));
        Assert.Equal(409, pending.Status);
        Assert.Empty(world.Store.CashConversions);

        // Approved: the NEW version converts (the request is never applied by itself — a new command on the new version).
        var decided = await WithIndependentApproverAsync(world, () => world.Service().ApproveDraftAsync(order,
            new SalesDraftStateCommandRequest(submitted.Detail.Draft.Version), Metadata("d550-approve")));
        var converted = await world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(decided.Detail.Draft.Version, "neden"), Metadata("d550-cash-3"));
        Assert.Equal(("Approved", 1), (converted.Detail.Draft.ApprovalState, world.Store.CashConversions.Count));
    }

    [Fact]
    public async Task SAT_D550_a_rejected_change_is_converted_on_the_last_approved_revision_and_a_later_approval_keeps_the_conversion()
    {
        var (world, approved, _, _, _) = await UnbilledWorldAsync();
        var order = approved.Draft.Id;
        var line = approved.Lines[0].LineId;
        world.PlannedQuantities = new FakePlannedQuantities(asked => Planned(asked));
        Owners(world);
        var revised = await world.Service().ReviseQuantityAsync(order,
            new SalesDraftQuantityRevisionRequest(approved.Draft.Version, "SENTETIK artış", [new SalesDraftLineQuantityV1(line, "5")]),
            Metadata("r550-revise"));
        revised = await ReapproveDiscountAfterIncreaseAsync(world, order, revised, "r550-discount");
        var submitted = await world.Service().SubmitDraftAsync(order, new SalesDraftStateCommandRequest(revised.Detail.Draft.Version),
            Metadata("r550-submit"));
        var rejected = await WithIndependentApproverAsync(world, () => world.Service().RejectDraftAsync(order,
            new SalesDraftStateCommandRequest(submitted.Detail.Draft.Version, "SENTETIK ret"), Metadata("r550-reject")));
        Assert.Equal(("Rejected", "Rev.1"), (rejected.Detail.Draft.ApprovalState, rejected.Detail.Draft.Revision));

        // The rejected change does not stop the conversion: it is recorded on the last approved revision (Rev.0); the order's
        // own state is untouched (still the rejected change, to be corrected or not).
        var converted = await world.Service().ConvertDraftToCashAsync(order,
            new SalesDraftCashConversionRequest(rejected.Detail.Draft.Version, "neden"), Metadata("r550-cash"));
        Assert.Equal(("Rejected", 0), (converted.Detail.Draft.ApprovalState, Assert.Single(world.Store.CashConversions).Revision));
        Assert.Equal(SalesDraftApiV1.Rev0, (await world.Service().GetDraftCashConversionAsync(order)).CashConversion!.Revision);

        // The change corrected and approved later: the conversion stays (no way back).
        var resubmitted = await world.Service().SubmitDraftAsync(order, new SalesDraftStateCommandRequest(converted.Detail.Draft.Version),
            Metadata("r550-resubmit"));
        var reapproved = await WithIndependentApproverAsync(world, () => world.Service().ApproveDraftAsync(order,
            new SalesDraftStateCommandRequest(resubmitted.Detail.Draft.Version), Metadata("r550-reapprove")));
        Assert.Equal("Approved", reapproved.Detail.Draft.ApprovalState);
        Assert.NotNull((await world.Service().GetDraftCashConversionAsync(order)).CashConversion);
    }

    [Fact]
    public async Task SAT_D550_a_rejected_order_never_approved_is_not_converted()
    {
        var world = new World { Deliveries = new FakeDeliveries(order => new(Company, order, [])) };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("n550-create"))).Detail.Draft;
        var submitted = await world.Service().SubmitDraftAsync(created.Id, new SalesDraftStateCommandRequest(created.Version), Metadata("n550-submit"));
        var rejected = await WithIndependentApproverAsync(world, () => world.Service().RejectDraftAsync(created.Id,
            new SalesDraftStateCommandRequest(submitted.Detail.Draft.Version, "SENTETIK ret"), Metadata("n550-reject")));

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ConvertDraftToCashAsync(created.Id,
            new SalesDraftCashConversionRequest(rejected.Detail.Draft.Version, "neden"), Metadata("n550-cash")));
        Assert.Equal((409, SalesDraftProblemCodesV1.StateConflict), Status(refused));
        Assert.Empty(world.Store.CashConversions);
    }
}
