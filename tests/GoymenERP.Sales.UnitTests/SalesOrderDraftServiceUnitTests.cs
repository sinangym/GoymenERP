using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// B2c-1, SINAN-CEVAP 2026-12-09 on Issue #1189 (comment 7564357876; KIM-D125): the draft takes a service (HZM) line — the
/// Product owner named no stock unit — in kilograms (SINAN-CEVAP 7568477609 "Hizmette de kg olsun", replacing ton), in a time
/// unit (saat) as a service measure at the profile's scale, and in a count unit (sefer, adet) as whole pieces. A non-kilogram
/// weight (ton) is refused on every line. A stocked line keeps the kilogram and count rule only.
/// Every identity here is synthetic.
/// </summary>
public sealed class SalesOrderDraftServiceUnitTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 9, 14, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 12, 9);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Account = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Currency = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Product = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid TonUnit = Guid.Parse("ab3cea5c-850e-515f-8de5-16f192ad7771");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid HourUnit = Guid.Parse("addb2ea5-bf3f-519b-98d4-7e5e568f7aaf");
    private static readonly Guid TripUnit = Guid.Parse("ca0c4d26-9f34-5cfd-9b8d-9402e7949292");

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    private static SalesOrderDraft Draft() => SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000001",
        new SalesDraftHeader(Party, Account, Currency, Day, DueTerms: TestDueTerms.PointDue30),
        new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"),
            "3", Day, true, new DateOnly(2026, 9, 1), null, 2), T0);

    private static UnitProfileSnapshot Unit(Guid unit, string code, string dimension, int scale, bool kilogram = false) =>
        new(Company, unit, code, dimension, Guid.Parse("bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb"), "1", kilogram, scale, Math.Min(scale, 3),
            true, Day, null);

    private static SalesDraftLineInput Line(UnitProfileSnapshot orderUnit, decimal quantity, bool service = true)
    {
        var binding = new UnitBindingSnapshot(Company, orderUnit.UnitId, orderUnit.ProfileId, orderUnit.ProfileVersion);
        var product = new ProductSnapshot(Product, "7", "HZM-1", "Sentetik nakliye hizmeti", Day, service ? null : binding, binding, binding);
        return new SalesDraftLineInput(Guid.NewGuid(), product, orderUnit,
            quantity.ToString(System.Globalization.CultureInfo.InvariantCulture), quantity);
    }

    [Fact]
    public void A_service_line_is_taken_in_kilograms_in_saat_as_a_service_measure_and_in_sefer_as_whole_pieces()
    {
        var draft = Draft();

        var kg = draft.AddLine(1, Line(Unit(KgUnit, "kg", "weight", 3, kilogram: true), 2.125m), T0);
        var hour = draft.AddLine(2, Line(Unit(HourUnit, "saat", "time", 2), 7.25m), T0);
        var trip = draft.AddLine(3, Line(Unit(TripUnit, "sefer", "count", 0), 3m), T0);

        Assert.Equal((QuantityUnit.Kilogram, 2.125m), (kg.Quantity.Unit, kg.Quantity.Value));
        Assert.Equal((QuantityUnit.Measure, 7.25m), (hour.Quantity.Unit, hour.Quantity.Value));
        Assert.Equal((QuantityUnit.Piece, 3m), (trip.Quantity.Unit, trip.Quantity.Value));
        Assert.Equal((3, 2, 0), (SalesOrderDraft.AppliedScale(kg.OrderUnit), SalesOrderDraft.AppliedScale(hour.OrderUnit),
            SalesOrderDraft.AppliedScale(trip.OrderUnit)));
        // No theoretical kilogram figure is ever needed for a line that moves no stock.
        Assert.All(draft.Lines, line => Assert.False(draft.NeedsKilogramsPerUnit(line)));
    }

    [Fact]
    public void A_service_quantity_beyond_the_unit_profile_scale_is_refused_never_rounded()
    {
        var draft = Draft();

        Assert.Equal(SalesRuleCodes.QuantityScaleExceeded, CodeOf(() => draft.AddLine(1, Line(Unit(KgUnit, "kg", "weight", 3, kilogram: true), 2.1255m), T0)));
        Assert.Equal(SalesRuleCodes.QuantityScaleExceeded, CodeOf(() => draft.AddLine(1, Line(Unit(HourUnit, "saat", "time", 2), 7.255m), T0)));
        Assert.Equal(SalesRuleCodes.QuantityScaleExceeded, CodeOf(() => draft.AddLine(1, Line(Unit(TripUnit, "sefer", "count", 0), 3.5m), T0)));
        Assert.Empty(draft.Lines);
    }

    [Fact]
    public void A_service_line_is_never_taken_in_ton()
    {
        var draft = Draft();

        // SINAN-CEVAP 7568477609: ton is no service unit any more; a non-kilogram weight is the malformed kilogram flag on any line.
        Assert.Throws<ArgumentException>(() => draft.AddLine(1, Line(Unit(TonUnit, "t", "weight", 3), 1m), T0));
        Assert.Empty(draft.Lines);
    }

    [Fact]
    public void A_stocked_line_is_never_taken_in_ton_or_saat()
    {
        var draft = Draft();

        // A non-kilogram weight on a stocked line stays the malformed kilogram flag it was; a time unit stays unsupported.
        Assert.Throws<ArgumentException>(() => draft.AddLine(1, Line(Unit(TonUnit, "t", "weight", 3), 1m, service: false), T0));
        Assert.Equal(SalesRuleCodes.UnitUnsupported,
            CodeOf(() => draft.AddLine(1, Line(Unit(HourUnit, "saat", "time", 2), 1m, service: false), T0)));
        Assert.Empty(draft.Lines);
    }

    [Fact]
    public void A_service_line_in_another_dimension_is_still_refused()
    {
        var draft = Draft();
        var length = Unit(Guid.Parse("564b68b4-02a8-5e72-af2a-4f5cb9b91702"), "m", "length", 2);

        Assert.Equal(SalesRuleCodes.UnitUnsupported, CodeOf(() => draft.AddLine(1, Line(length, 1m), T0)));
        Assert.Empty(draft.Lines);
    }

    private static SalesDraftLineInput Priced(SalesDraftLineInput input, bool checkedDiscount) =>
        input with
        {
            Commercial = checkedDiscount
                ? SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("100.00", input.OrderUnit.UnitId, null),
                    SalesDiscountLimit.Undefined, "seller", T0)
                : new CommercialDraftFields("100.00", input.OrderUnit.UnitId, null),
        };

    [Fact]
    public void B2c_2b_a_mixed_draft_names_only_its_goods_line_for_the_discount_exception_and_the_service_line_needs_none()
    {
        // SINAN-CEVAP #1189 7567469098 (1): the service line is priced by hand with no check; the goods line keeps SAT-D2/SAT-D43.
        var draft = Draft();
        var goods = draft.AddLine(draft.Version, Priced(Line(Unit(KgUnit, "kg", "weight", 3, kilogram: true), 2m, service: false),
            checkedDiscount: true), T0);
        var service = draft.AddLine(draft.Version, Priced(Line(Unit(HourUnit, "saat", "time", 2), 7.25m), checkedDiscount: false), T0);

        Assert.True(SalesOrderDraft.NeedsDiscountExceptionApproval(goods));
        Assert.False(SalesOrderDraft.NeedsDiscountExceptionApproval(service));
        Assert.True(SalesOrderDraft.NeedsDiscountExceptionApproval(service.Commercial));
        Assert.False(SalesOrderDraft.IsBelowPriceFloor(service));
        Assert.Equal(SalesRuleCodes.DiscountExceptionPending, CodeOf(() => draft.Submit(draft.Version, "seller", T0)));

        draft.ApproveDiscountExceptions(draft.Version, [new LineDiscountExceptionApprovalInput(goods.Id, "Sentetik onay")], "approver", T0);
        draft.Submit(draft.Version, "seller", T0);

        Assert.Equal(InternalApprovalState.PendingApproval, draft.ApprovalState);
        Assert.Null(service.Commercial.DiscountCheck);
    }

    [Fact]
    public void B2c_2b_naming_the_service_line_in_a_discount_exception_is_refused()
    {
        var draft = Draft();
        var goods = draft.AddLine(draft.Version, Priced(Line(Unit(KgUnit, "kg", "weight", 3, kilogram: true), 2m, service: false),
            checkedDiscount: true), T0);
        var service = draft.AddLine(draft.Version, Priced(Line(Unit(HourUnit, "saat", "time", 2), 7.25m), checkedDiscount: false), T0);

        Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new LineDiscountExceptionApprovalInput(goods.Id, "a"), new LineDiscountExceptionApprovalInput(service.Id, "b")], "approver", T0)));
    }

    [Fact]
    public void B2c_2b_a_service_line_never_pins_a_margin_cost()
    {
        var draft = Draft();
        var service = draft.AddLine(draft.Version, Line(Unit(HourUnit, "saat", "time", 2), 7.25m), T0);
        draft.Submit(draft.Version, "seller", T0);
        draft.Approve(draft.Version, "approver", T0);
        var snapshot = new SalesMarginCostSnapshot(service.Id, draft.Revision, service.Product.ProductId, service.OrderUnit.UnitId,
            service.Quantity.Value, null, null, SalesLineMarginUnavailableReason.CostSourceMissing, "{\"synthetic\":true}",
            (DateTimeOffset)draft.Approval.DecidedAtUtc!);

        Assert.Throws<InvalidOperationException>(() => draft.PinMarginCosts([snapshot]));
        Assert.Empty(draft.MarginCosts);
    }

    [Fact]
    public void The_service_measure_carries_at_most_three_decimals()
    {
        Assert.Equal(3, Quantity.AllowedScale(QuantityUnit.Measure));
        Assert.Equal(2.125m, Quantity.Of(2.125m, QuantityUnit.Measure).Value);
        Assert.Throws<ArgumentException>(() => Quantity.Of(2.1255m, QuantityUnit.Measure));
        Assert.Throws<SalesRuleException>(() => Quantity.Of(1m, QuantityUnit.Measure).Add(Quantity.Of(1m, QuantityUnit.Kilogram)));
    }
}
