using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AT-018 / AT-021 on the order line (user decision 2026-09-30): the list price is the line's reference and default; the
/// person may overwrite it, give a discount (percent or amount) and a maturity surcharge (percent or amount); reference and
/// adjustments are read back with the calculator's net; a net below the floor is refused; the owner is asked under the
/// price fence in the draft's currency on its business date. Synthetic ports, NOT_ENV.
/// </summary>
public sealed partial class SalesDraftServiceTests
{
    private static readonly Guid PriceList = Guid.Parse("abababab-abab-4bab-8bab-abababababab");

    [Fact]
    public async Task A_line_priced_from_the_list_keeps_the_reference_and_the_adjustments_and_reads_back_the_calculators_net()
    {
        var references = new FakePriceReferences { Price = 12.50m, Floor = 10m };
        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(RequestWithQuantity("5", null), Metadata("k-1"))).Detail;
        var lineId = created.Lines[0].LineId;

        var offered = await world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId);
        var candidate = Assert.Single(offered.Items);
        Assert.Equal((PriceList, 1, "12.5", "10", "0", "10", "TRY", Day), (candidate.PriceListId, candidate.VersionNo,
            candidate.UnitPrice, candidate.FloorUnitPrice, candidate.LowerQuantity, candidate.UpperQuantity, offered.CurrencyCode, offered.On));

        var revised = await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, "10", new SalesDraftPriceReferenceRequestV1(PriceList, 1),
                SurchargePercent: "2")), Metadata("k-r1"));
        Assert.Equal("12.50", revised.Detail.Lines[0].UnitPrice);
        // MOD-02: the owner's tier chain was asked for the line's product, price unit and quantity, in the draft's currency, on
        // the draft's business date, for the draft's customer (party AND company account).
        Assert.Equal(new ProductPriceResolutionRequestV2(Product, KgUnit, 5m, "TRY", Day, new ProductPriceCustomerV2(Party, Account)),
            references.LastRequest);

        var pricing = Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines);
        Assert.Equal(("Reference", "12.5", "10", "2", "11.475"), (pricing.PriceSource, pricing.PriceReference!.UnitPrice, pricing.DiscountPercent,
            pricing.SurchargePercent, pricing.NetUnitPrice));
        Assert.Equal(("SENTETIK liste", "10", "ExcludingVat", "0", "10", "Company"), (pricing.PriceReference.PriceListName,
            pricing.PriceReference.FloorUnitPrice, pricing.PriceReference.VatBasis, pricing.PriceReference.LowerQuantity,
            pricing.PriceReference.UpperQuantity, pricing.PriceReference.Tier));
    }

    [Fact]
    public async Task Quantity_at_a_touching_upper_bound_selects_the_second_tier_and_a_gap_has_no_automatic_price()
    {
        var references = new FakePriceReferences
        {
            Price = 12.50m,
            UpperQuantity = 10m,
            SecondPrice = 11m,
            SecondLowerQuantity = 10m,
            SecondUpperQuantity = 20m
        };
        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(RequestWithQuantity("10", null), Metadata("k-tier"))).Detail;
        var lineId = created.Lines[0].LineId;

        var candidate = Assert.Single((await world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId)).Items);
        Assert.Equal(("11", "10", "20"), (candidate.UnitPrice, candidate.LowerQuantity, candidate.UpperQuantity));

        await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            new SalesDraftLineCommercialV1(lineId, "11", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1))),
            Metadata("k-tier-price"));
        var saved = Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines).PriceReference!;
        Assert.Equal(("10", "20"), (saved.LowerQuantity, saved.UpperQuantity));

        var gapReferences = new FakePriceReferences
        {
            Price = 12.50m,
            UpperQuantity = 10m,
            SecondPrice = 11m,
            SecondLowerQuantity = 11m,
            SecondUpperQuantity = 20m
        };
        var gapWorld = new World { PriceReferences = gapReferences };
        var gapDraft = (await gapWorld.Service().CreateDraftAsync(RequestWithQuantity("10", null), Metadata("k-gap"))).Detail;
        var gapLineId = gapDraft.Lines[0].LineId;
        Assert.Empty((await gapWorld.Service().GetLinePriceReferencesAsync(gapDraft.Draft.Id, gapLineId)).Items);
        var unavailable = await Assert.ThrowsAsync<SalesDraftServiceException>(() => gapWorld.Service().ReviseCommercialAsync(gapDraft.Draft.Id,
            Revision(gapDraft.Draft.Version,
                new SalesDraftLineCommercialV1(gapLineId, "11", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1))),
            Metadata("k-gap-price")));
        Assert.Equal(SalesDraftProblemCodesV1.PriceReferenceUnavailable, Assert.Single(unavailable.Errors).Code);
    }

    [Fact]
    public async Task An_overwritten_price_with_amount_adjustments_is_manual_and_keeps_the_reference_visible()
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m } };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-1"))).Detail;
        var lineId = created.Lines[0].LineId;

        await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            new SalesDraftLineCommercialV1(lineId, "13.00", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1),
                DiscountAmount: "0.50", SurchargeAmount: "0.25")), Metadata("k-r1"));

        var pricing = Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines);
        Assert.Equal(("Manual", "13.00", "12.5", "0.50", "0.25", "12.75"), (pricing.PriceSource, pricing.UnitPrice, pricing.PriceReference!.UnitPrice,
            pricing.DiscountAmount, pricing.SurchargeAmount, pricing.NetUnitPrice));
    }

    [Fact]
    public async Task A_net_below_the_list_floor_is_pending_until_a_different_actor_approves_every_line_with_a_reason()
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, Floor = 12m } }.AllowDiscountsUpTo(10m);
        world.Bindings = world.Bindings with { PriceFloorExceptionApprovePermission = SchedulePermission };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-1"))).Detail;
        var lineId = created.Lines[0].LineId;

        var revised = await world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, "10",
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata("k-r1"));
        var pending = Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines).FloorException!;
        Assert.Equal((Actor, null, null), (pending.RequestedBy, pending.ApprovedBy, pending.Reason));

        var blocked = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().SubmitDraftAsync(created.Draft.Id,
            new SalesDraftStateCommandRequest(revised.Detail.Draft.Version), Metadata("k-submit-blocked")));
        Assert.Equal(SalesRuleCodes.PriceFloorExceptionPending, Assert.Single(blocked.Errors).Code);

        world.User.Id = "synthetic-approver";
        var stale = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest("1",
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK müşteri sözleşmesi")]), Metadata("k-floor-stale")));
        Assert.Equal(409, stale.Status);
        var approved = await world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK müşteri sözleşmesi")]), Metadata("k-floor-approve"));
        Assert.Equal("synthetic-approver", Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines)
            .FloorException!.ApprovedBy);
        await world.Service().SubmitDraftAsync(created.Draft.Id,
            new SalesDraftStateCommandRequest(approved.Detail.Draft.Version), Metadata("k-submit"));

        var replay = await world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK müşteri sözleşmesi")]), Metadata("k-floor-approve"));
        Assert.True(replay.IsReplay);
        Assert.Equal(
            System.Text.Json.JsonSerializer.Serialize(approved.Detail, SalesDraftJson.Options),
            System.Text.Json.JsonSerializer.Serialize(replay.Detail, SalesDraftJson.Options));
        Assert.Single(world.Store.Transitions, item => item.Command == SalesDraftCommands.ApprovePriceFloorExceptionsV1);

        world.Store.Race = "floor-result-at-refusal";
        var raced = await world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK müşteri sözleşmesi")]), Metadata("k-floor-race"));
        Assert.Equal((true, "winner-floor-correlation",
                System.Text.Json.JsonSerializer.Serialize(approved.Detail, SalesDraftJson.Options)),
            (raced.IsReplay, raced.OriginalCorrelationId,
                System.Text.Json.JsonSerializer.Serialize(raced.Detail, SalesDraftJson.Options)));
        Assert.Single(world.Store.Transitions, item => item.Command == SalesDraftCommands.ApprovePriceFloorExceptionsV1);

        var changedBody = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK başka gerekçe")]), Metadata("k-floor-approve")));
        Assert.Equal(409, changedBody.Status);
    }

    [Theory]
    [InlineData("actor")]
    [InlineData("company")]
    public async Task A_floor_result_replay_denies_identity_or_company_drift_during_the_final_price_read(string drift)
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, Floor = 12m } };
        world.Bindings = world.Bindings with { PriceFloorExceptionApprovePermission = SchedulePermission };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-drift-create"))).Detail;
        var lineId = created.Lines[0].LineId;
        var revised = await world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, "10",
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata("k-drift-revise"));
        world.User.Id = "synthetic-drift-approver";
        await world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK drift sözleşmesi")]), Metadata("k-drift-floor"));

        world.Authority.OnRead = (permission, _) =>
        {
            if (permission != PriceReadPermission) return;
            if (drift == "actor") world.User.Id = "synthetic-swapped-during-price-read";
            else world.User.Company = Guid.NewGuid();
        };

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() =>
            world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
                new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                    [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK drift sözleşmesi")]), Metadata("k-drift-floor")));
        Assert.Equal((403, "forbidden"), (refused.Status, refused.Code));
        Assert.Single(world.Store.Transitions, item => item.Command == SalesDraftCommands.ApprovePriceFloorExceptionsV1);
    }

    [Fact]
    public async Task A_floor_result_replay_refreshes_own_support_restriction_while_price_denial_stays_withheld()
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, Floor = 12m } };
        world.Bindings = world.Bindings with { PriceFloorExceptionApprovePermission = SchedulePermission };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-own-create"))).Detail;
        var lineId = created.Lines[0].LineId;
        world.User.Id = "synthetic-pricer";
        var revised = await world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, "10",
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata("k-own-revise"));
        // SAT-D553 / ASSUMPTION-SATD553-1: neither the preparer nor the pricer decides; another person approves and replays the key.
        world.User.Id = IndependentApprover;
        var approved = await world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK own sözleşmesi")]), Metadata("k-own-floor"));
        Assert.False(approved.Detail.IsOwnDraft);

        world.ActiveRoleCodes.Codes.Add(GoymenERP.BuildingBlocks.Security.ErpPersonaRoleCodes.SalesSupport);
        world.Authority.Denied.Add(PriceReadPermission);
        var replay = await world.Service().ApprovePriceFloorExceptionsAsync(created.Draft.Id,
            new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
                [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK own sözleşmesi")]), Metadata("k-own-floor"));

        Assert.Equal((true, false), (replay.IsReplay, replay.Detail.IsOwnDraft));
        Assert.All(replay.Detail.Lines, line =>
        {
            Assert.Equal(SalesPriceDisclosure.Withheld, line.PriceDisclosure);
            Assert.Null(line.UnitPrice);
            Assert.Null(line.PriceUnitId);
            Assert.Null(line.DiscountPercent);
        });
        Assert.Single(world.Store.Transitions, item => item.Command == SalesDraftCommands.ApprovePriceFloorExceptionsV1);
    }

    [Fact]
    public async Task A_floor_exception_refuses_the_requester_and_a_revoked_approver_without_a_second_effect()
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, Floor = 12m } };
        world.Bindings = world.Bindings with { PriceFloorExceptionApprovePermission = SchedulePermission };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-floor-create"))).Detail;
        var lineId = created.Lines[0].LineId;
        var revised = await world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, "10",
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata("k-floor-revise"));
        var request = new SalesDraftPriceFloorExceptionApprovalRequest(revised.Detail.Draft.Version,
            [new SalesDraftPriceFloorExceptionApprovalLineV1(lineId, "SENTETIK gerekçe")]);

        var same = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApprovePriceFloorExceptionsAsync(
            created.Draft.Id, request, Metadata("k-floor-same")));
        Assert.Equal(SalesRuleCodes.PriceFloorExceptionSameActor, Assert.Single(same.Errors).Code);

        world.User.Id = "synthetic-approver";
        world.Store.OnStore = () => world.Authority.Denied.Add(SchedulePermission);
        var revoked = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApprovePriceFloorExceptionsAsync(
            created.Draft.Id, request, Metadata("k-floor-revoked")));
        Assert.Equal(403, revoked.Status);
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.ApprovePriceFloorExceptionsV1);
    }

    [Fact]
    public async Task A_null_floor_exception_line_is_a_controlled_400_before_projection_or_store_access()
    {
        var world = new World();
        world.Bindings = world.Bindings with { PriceFloorExceptionApprovePermission = SchedulePermission };
        var request = new SalesDraftPriceFloorExceptionApprovalRequest("1", [null!]);

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ApprovePriceFloorExceptionsAsync(
            Guid.NewGuid(), request, Metadata("k-floor-null")));

        Assert.Equal((400, "lines", "validation_failed"),
            (refused.Status, Assert.Single(refused.Errors).Field, Assert.Single(refused.Errors).Code));
        Assert.Empty(world.Store.Transitions);
    }

    [Fact]
    public async Task A_version_that_no_longer_prices_the_line_another_currency_or_two_discount_kinds_are_refused_before_the_save()
    {
        var references = new FakePriceReferences { Price = 12.50m, Missing = true };
        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-1"))).Detail;
        var lineId = created.Lines[0].LineId;
        var named = new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1));

        var gone = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, named), Metadata("k-r1")));
        Assert.Equal((422, "lines[0].priceReference", SalesDraftProblemCodesV1.PriceReferenceUnavailable),
            (gone.Status, Assert.Single(gone.Errors).Field, Assert.Single(gone.Errors).Code));

        references.Missing = false;
        references.Currency = "USD";
        var currency = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, named), Metadata("k-r2")));
        Assert.Equal(SalesDraftProblemCodesV1.PriceReferenceCurrencyMismatch, Assert.Single(currency.Errors).Code);

        references.Currency = "TRY";
        var both = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, named with { DiscountPercent = "5", DiscountAmount = "1" }), Metadata("k-r3")));
        Assert.Equal(("lines", SalesRuleCodes.AdjustmentKindConflict), (Assert.Single(both.Errors).Field, Assert.Single(both.Errors).Code));
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.ReviseCommercialV1);
    }

    [Theory]
    [InlineData("list")]
    [InlineData("version")]
    [InlineData("channel")]
    [InlineData("valid-from")]
    [InlineData("valid-through")]
    [InlineData("lower-tier")]
    [InlineData("upper-tier")]
    public async Task A_wrong_owner_reference_identity_or_selection_binding_is_refused_before_mutation(string fault)
    {
        var references = new FakePriceReferences { Price = 12.50m };
        switch (fault)
        {
            case "list": references.ReturnedPriceListId = Guid.NewGuid(); break;
            case "version": references.ReturnedVersionNo = 2; break;
            case "channel": references.ReturnedChannel = "Purchase"; break;
            case "valid-from": references.ReturnedValidFrom = Day.AddDays(1); break;
            case "valid-through": references.ReturnedValidThrough = Day.AddDays(-1); break;
            case "lower-tier": references.ReturnedLowerQuantity = 6m; break;
            case "upper-tier": references.ReturnedUpperQuantity = 5m; break;
        }
        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(RequestWithQuantity("5", null), Metadata($"k-{fault}-create"))).Detail;
        var lineId = created.Lines[0].LineId;

        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null,
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata($"k-{fault}-revise")));

        Assert.Equal((422, "lines[0].priceReference", SalesDraftProblemCodesV1.PriceReferenceUnavailable),
            (refused.Status, Assert.Single(refused.Errors).Field, Assert.Single(refused.Errors).Code));
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.ReviseCommercialV1);
    }

    [Fact]
    public async Task Only_vat_exclusive_net_list_prices_are_offered_or_accepted()
    {
        var references = new FakePriceReferences { Price = 12.50m, VatBasis = "IncludingVat" };
        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-vat"))).Detail;
        var lineId = created.Lines[0].LineId;

        // MOD-02: a VAT-inclusive candidate is off the owner's contract; the read offered to the person refuses it whole (503)
        // rather than showing a resolved tier without its price.
        var offered = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId));
        Assert.Equal((503, SalesDraftProblemCodesV1.ReferenceProviderInvalid), (offered.Status, offered.Code));
        var refused = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null,
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata("k-vat-revision")));

        Assert.Equal((422, "lines[0].priceReference", SalesDraftProblemCodesV1.PriceReferenceUnavailable),
            (refused.Status, Assert.Single(refused.Errors).Field, Assert.Single(refused.Errors).Code));
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.ReviseCommercialV1);
    }

    [Fact]
    public async Task Without_the_owner_the_reference_is_503_and_each_read_needs_its_own_price_name()
    {
        var world = new World();
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-1"))).Detail;
        var lineId = created.Lines[0].LineId;

        var unavailable = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId));
        Assert.Equal((503, SalesDraftProblemCodesV1.PriceListProviderUnavailable), (unavailable.Status, unavailable.Code));
        var revision = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "1", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1))),
            Metadata("k-r1")));
        Assert.Equal(503, revision.Status);

        world.PriceReferences = new FakePriceReferences { Price = 1m };
        world.Authority.Denied.Add(PricePermission);
        Assert.Equal(403, (await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId))).Status);
        world.Authority.Denied.Clear();
        world.Authority.Denied.Add(PriceReadPermission);
        Assert.Equal(403, (await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetDraftLinePricingAsync(created.Draft.Id))).Status);
        world.Authority.Denied.Clear();
        Assert.Equal(404, (await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetLinePriceReferencesAsync(created.Draft.Id, Guid.NewGuid()))).Status);
    }

    [Fact]
    public async Task Unrepresentable_percentage_and_representable_overflow_are_field_refusals_with_no_effect()
    {
        var world = new World();
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-number-create"))).Detail;
        var lineId = created.Lines[0].LineId;

        var tiny = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "1", KgUnit,
                "0.00000000000000000000000000001")), Metadata("k-number-tiny")));
        Assert.Equal((422, "lines[0].discountPercent", SalesRuleCodes.DiscountPercentUnrepresentable),
            (tiny.Status, Assert.Single(tiny.Errors).Field, Assert.Single(tiny.Errors).Code));

        var overflow = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "79228162514264337593543950335", KgUnit,
                SurchargePercent: "100")), Metadata("k-number-overflow")));
        Assert.Equal((422, "lines[0].unitPrice", SalesRuleCodes.PriceCalculationOverflow),
            (overflow.Status, Assert.Single(overflow.Errors).Field, Assert.Single(overflow.Errors).Code));
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.ReviseCommercialV1);

        var referencedWorld = new World { PriceReferences = new FakePriceReferences { Price = decimal.MaxValue, Floor = 1m } };
        var referenced = (await referencedWorld.Service().CreateDraftAsync(Request(), Metadata("k-reference-create"))).Detail;
        var referencedLineId = referenced.Lines[0].LineId;
        var referencedOverflow = await Assert.ThrowsAsync<SalesDraftServiceException>(() => referencedWorld.Service().ReviseCommercialAsync(
            referenced.Draft.Id, Revision(referenced.Draft.Version,
                new SalesDraftLineCommercialV1(referencedLineId, "79228162514264337593543950335", KgUnit, null,
                    new SalesDraftPriceReferenceRequestV1(PriceList, 1), SurchargePercent: "100")), Metadata("k-reference-overflow")));
        Assert.Equal((422, "lines[0].unitPrice", SalesRuleCodes.PriceCalculationOverflow),
            (referencedOverflow.Status, Assert.Single(referencedOverflow.Errors).Field, Assert.Single(referencedOverflow.Errors).Code));
        Assert.DoesNotContain(referencedWorld.Store.Transitions, item => item.Command == SalesDraftCommands.ReviseCommercialV1);
    }

    [Fact]
    public async Task The_customer_tier_answer_is_offered_with_its_resolution_and_the_line_records_the_tier()
    {
        var references = new FakePriceReferences { Price = 12.50m, Tier = ProductPriceTierV2.Customer };
        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(RequestWithQuantity("5", null), Metadata("k-tier-customer"))).Detail;
        var lineId = created.Lines[0].LineId;

        var offered = await world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId);
        var item = Assert.Single(offered.Items);
        Assert.Equal(("Customer", PriceList, 1), (item.Tier, item.PriceListId, item.VersionNo));
        var resolution = offered.Resolution;
        Assert.Equal(("Resolved", "Customer", (Guid?)PriceList, (int?)1, Day, "Europe/Istanbul"), (resolution.Outcome, resolution.MatchedTier,
            resolution.PriceListId, resolution.VersionNo, resolution.EffectiveOn, resolution.BusinessTimeZone));
        Assert.Equal(["Agreement:Unavailable:agreement_sales_contract_missing", "Customer:Matched:", "CustomerGroup:NotReached:", "Company:NotReached:"],
            resolution.Tiers.Select(tier => $"{tier.Tier}:{tier.Status}:{tier.Reason}"));
        Assert.Equal(("Unavailable", "package_standard_owner_missing"), (resolution.PackageStandard.Status, resolution.PackageStandard.Reason));

        await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null, new SalesDraftPriceReferenceRequestV1(PriceList, 1))),
            Metadata("k-tier-customer-revise"));
        var saved = Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines).PriceReference!;
        Assert.Equal(("Customer", "12.5"), (saved.Tier, saved.UnitPrice));
    }

    [Fact]
    public async Task No_tier_pricing_the_line_is_said_explicitly_with_no_item_and_no_price()
    {
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, Missing = true } };
        var created = (await world.Service().CreateDraftAsync(Request(), Metadata("k-no-price"))).Detail;

        var offered = await world.Service().GetLinePriceReferencesAsync(created.Draft.Id, created.Lines[0].LineId);
        Assert.Empty(offered.Items);
        Assert.Equal(("NoPrice", (string?)null, (Guid?)null, (int?)null), (offered.Resolution.Outcome, offered.Resolution.MatchedTier,
            offered.Resolution.PriceListId, offered.Resolution.VersionNo));
        Assert.Equal(["Agreement", "Customer", "CustomerGroup", "Company"], offered.Resolution.Tiers.Select(tier => tier.Tier));
        Assert.DoesNotContain(offered.Resolution.Tiers, tier => tier.Status is "Matched" or "Ambiguous");
        // Nothing was priced: the line keeps no price at all (never a zero).
        var pricing = Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines);
        Assert.Equal(((string?)null, (string?)null, (SalesDraftPriceReferenceV1?)null), (pricing.UnitPrice, pricing.NetUnitPrice, pricing.PriceReference));
    }

    [Fact]
    public async Task An_ambiguous_tier_offers_every_candidate_and_accepts_only_one_of_them()
    {
        var second = Guid.Parse("cdcdcdcd-cdcd-4dcd-8dcd-cdcdcdcdcdcd");
        var world = new World { PriceReferences = new FakePriceReferences { Price = 12.50m, ExtraCandidate = second } };
        var created = (await world.Service().CreateDraftAsync(RequestWithQuantity("5", null), Metadata("k-ambiguous"))).Detail;
        var lineId = created.Lines[0].LineId;

        var offered = await world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId);
        Assert.Equal([PriceList, second], offered.Items.Select(item => item.PriceListId));
        Assert.Equal(("Ambiguous", "Company", (Guid?)null), (offered.Resolution.Outcome, offered.Resolution.MatchedTier, offered.Resolution.PriceListId));

        var outside = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null,
                new SalesDraftPriceReferenceRequestV1(Guid.NewGuid(), 1))), Metadata("k-ambiguous-outside")));
        Assert.Equal((422, "lines[0].priceReference", SalesDraftProblemCodesV1.PriceReferenceUnavailable),
            (outside.Status, Assert.Single(outside.Errors).Field, Assert.Single(outside.Errors).Code));

        await world.Service().ReviseCommercialAsync(created.Draft.Id, Revision(created.Draft.Version,
            new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null, new SalesDraftPriceReferenceRequestV1(second, 1))),
            Metadata("k-ambiguous-chosen"));
        Assert.Equal(second, Assert.Single((await world.Service().GetDraftLinePricingAsync(created.Draft.Id)).Lines).PriceReference!.PriceListId);
    }

    [Theory]
    [InlineData("date")]
    [InlineData("tier")]
    public async Task An_owner_answer_for_another_date_or_tier_is_never_shown_or_recorded(string fault)
    {
        var references = new FakePriceReferences { Price = 12.50m };
        if (fault == "date")
        {
            references.ReturnedEffectiveOn = Day.AddDays(1);
        }
        else
        {
            references.ReturnedCandidateTier = ProductPriceTierV2.Customer;
        }

        var world = new World { PriceReferences = references };
        var created = (await world.Service().CreateDraftAsync(RequestWithQuantity("5", null), Metadata($"k-{fault}-owner"))).Detail;
        var lineId = created.Lines[0].LineId;

        var offered = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().GetLinePriceReferencesAsync(created.Draft.Id, lineId));
        Assert.Equal((503, SalesDraftProblemCodesV1.ReferenceProviderInvalid), (offered.Status, offered.Code));
        var revised = await Assert.ThrowsAsync<SalesDraftServiceException>(() => world.Service().ReviseCommercialAsync(created.Draft.Id,
            Revision(created.Draft.Version, new SalesDraftLineCommercialV1(lineId, "12.50", KgUnit, null,
                new SalesDraftPriceReferenceRequestV1(PriceList, 1))), Metadata($"k-{fault}-owner-revise")));
        Assert.Equal((503, SalesDraftProblemCodesV1.ReferenceProviderInvalid), (revised.Status, revised.Code));
        Assert.DoesNotContain(world.Store.Transitions, item => item.Command == SalesDraftCommands.ReviseCommercialV1);
    }

    /// <summary>
    /// MOD-02: the owner's tier chain as a synthetic port. It answers the configured list at <see cref="Tier"/> (Resolved),
    /// adds <see cref="ExtraCandidate"/> as a second list of the same tier (Ambiguous), or nothing (NoPrice). Like a faulty owner
    /// it answers in its own <see cref="Currency"/> whatever the request asked.
    /// </summary>
    private sealed class FakePriceReferences : IProductQuantityPriceReferenceReaderV2
    {
        public decimal Price { get; set; }
        public decimal? Floor { get; set; }
        public string Currency { get; set; } = "TRY";
        public bool Missing { get; set; }
        public decimal LowerQuantity { get; set; }
        public decimal? UpperQuantity { get; set; } = 10m;
        public decimal? SecondPrice { get; set; }
        public decimal SecondLowerQuantity { get; set; } = 10m;
        public decimal? SecondUpperQuantity { get; set; } = 20m;
        public string VatBasis { get; set; } = "ExcludingVat";
        public Guid ReturnedPriceListId { get; set; } = PriceList;
        public int ReturnedVersionNo { get; set; } = 1;
        public string ReturnedChannel { get; set; } = "Sales";
        public DateOnly ReturnedValidFrom { get; set; } = Day;
        public DateOnly? ReturnedValidThrough { get; set; }
        public decimal? ReturnedLowerQuantity { get; set; }
        public decimal? ReturnedUpperQuantity { get; set; }
        public ProductPriceTierV2 Tier { get; set; } = ProductPriceTierV2.Company;
        public Guid? ExtraCandidate { get; set; }
        public DateOnly? ReturnedEffectiveOn { get; set; }
        public ProductPriceTierV2? ReturnedCandidateTier { get; set; }
        public ProductPriceResolutionRequestV2? LastRequest { get; private set; }

        public Task<ProductPriceResolutionV2> ResolveAsync(ProductPriceResolutionRequestV2 request, CancellationToken cancellationToken = default)
        {
            LastRequest = request;
            List<ProductPriceReferenceV2> candidates = [];
            if (Select(request.ProductId, request.PriceUnitId, request.Quantity, ReturnedPriceListId, "SENTETIK liste") is { } selected)
            {
                candidates.Add(selected);
                if (ExtraCandidate is { } extra
                    && Select(request.ProductId, request.PriceUnitId, request.Quantity, extra, "SENTETIK ikinci liste") is { } second)
                {
                    candidates.Add(second);
                }
            }

            var outcome = candidates.Count switch
            {
                0 => ProductPriceResolutionOutcomeV2.NoPrice,
                1 => ProductPriceResolutionOutcomeV2.Resolved,
                _ => ProductPriceResolutionOutcomeV2.Ambiguous,
            };
            ProductPriceTierEvaluationV2[] tiers =
            [
                new(ProductPriceTierV2.Agreement, ProductPriceTierStatusV2.Unavailable, ProductPriceResolutionReasonsV2.AgreementSalesContractMissing),
                new(ProductPriceTierV2.Customer, Tier == ProductPriceTierV2.Customer && candidates.Count > 0
                    ? (candidates.Count == 1 ? ProductPriceTierStatusV2.Matched : ProductPriceTierStatusV2.Ambiguous)
                    : ProductPriceTierStatusV2.NoMatch, null),
                new(ProductPriceTierV2.CustomerGroup, Tier == ProductPriceTierV2.Customer && candidates.Count > 0
                    ? ProductPriceTierStatusV2.NotReached : ProductPriceTierStatusV2.Unavailable,
                    Tier == ProductPriceTierV2.Customer && candidates.Count > 0 ? null : ProductPriceResolutionReasonsV2.CustomerGroupCariFieldMissing),
                new(ProductPriceTierV2.Company, Tier == ProductPriceTierV2.Company && candidates.Count > 0
                    ? (candidates.Count == 1 ? ProductPriceTierStatusV2.Matched : ProductPriceTierStatusV2.Ambiguous)
                    : Tier == ProductPriceTierV2.Customer && candidates.Count > 0 ? ProductPriceTierStatusV2.NotReached : ProductPriceTierStatusV2.NoMatch,
                    null),
            ];
            return Task.FromResult(new ProductPriceResolutionV2(outcome, ReturnedEffectiveOn ?? request.On, ProductPriceBusinessDayV2.TimeZoneId,
                candidates.Count > 0 ? Tier : null, outcome == ProductPriceResolutionOutcomeV2.Resolved ? candidates[0] : null, candidates, tiers,
                new ProductPackageStandardSnapshotV2(ProductPackageStandardStatusV2.Unavailable,
                    ProductPriceResolutionReasonsV2.PackageStandardOwnerMissing)));
        }

        private ProductPriceReferenceV2? Select(Guid productId, Guid unitId, decimal quantity, Guid listId, string name)
        {
            if (Missing || unitId != KgUnit)
            {
                return null;
            }

            if (quantity >= LowerQuantity && (UpperQuantity is null || quantity < UpperQuantity))
            {
                return Reference(listId, name, productId, unitId, Price, LowerQuantity, UpperQuantity);
            }

            return SecondPrice is { } second && quantity >= SecondLowerQuantity
                && (SecondUpperQuantity is null || quantity < SecondUpperQuantity)
                ? Reference(listId, name, productId, unitId, second, SecondLowerQuantity, SecondUpperQuantity)
                : null;
        }

        private ProductPriceReferenceV2 Reference(Guid listId, string name, Guid productId, Guid unitId, decimal price, decimal lower,
            decimal? upper) =>
            new(ReturnedCandidateTier ?? Tier, listId, name, Guid.NewGuid(), ReturnedVersionNo, ReturnedValidFrom, ReturnedValidThrough,
                productId, unitId, Currency, ReturnedChannel, VatBasis, price, Floor,
                ReturnedLowerQuantity ?? lower, ReturnedUpperQuantity ?? upper);
    }
}
