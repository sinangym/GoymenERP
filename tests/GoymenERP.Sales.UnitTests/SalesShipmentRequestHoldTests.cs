using System.Globalization;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// AG-110 Option 3 — <see cref="SalesShipmentRequestLine.HoldOf"/>: an approved order takes requests on every
/// open line; during a pending quantity revision the line the revision did NOT change keeps taking requests at its approved
/// quantity and the changed line waits; a never-approved draft takes none; a revision that changed the due terms (a common term)
/// holds every line. The fixtures are the quantity revision tests' (synthetic identities).
/// </summary>
public sealed class SalesShipmentRequestHoldTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 9, 28);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid KgProfile = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid PieceUnit = Guid.Parse("68686868-6868-4868-8868-686868686868");
    private static readonly Guid PieceProfile = Guid.Parse("78787878-7878-4878-8878-787878787878");

    [Fact]
    public void Every_open_line_of_an_approved_order_takes_requests()
    {
        var draft = ApprovedDraft(out var line, out var second);

        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, second));
        Assert.True(SalesShipmentRequestLine.Of(draft, line.Id)!.IsOpen);
    }

    [Fact]
    public void A_never_approved_draft_takes_no_request()
    {
        var draft = Draft(out var line, out _);

        Assert.Equal(SalesShipmentRequestHold.NotOpen, SalesShipmentRequestLine.HoldOf(draft, line));
    }

    [Fact]
    public void During_a_pending_quantity_revision_only_the_changed_line_waits()
    {
        var draft = ApprovedDraft(out var line, out var second);
        draft.ReviseQuantities(draft.Version, [Input(line.Id, "2.5"), Input(second.Id, "4")], "synthetic-reviser",
            "SENTETIK müşteri miktarı artırdı", T0.AddHours(1));

        Assert.Equal(SalesShipmentRequestHold.LineRevisionPending, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, second));
        var unchanged = SalesShipmentRequestLine.Of(draft, second.Id)!;
        Assert.True(unchanged.IsOpen);
        Assert.Equal(4m, unchanged.LineQuantity);

        // After the approval the changed line takes requests again.
        draft.Submit(draft.Version, "synthetic-preparer", T0.AddHours(2));
        draft.Approve(draft.Version, "synthetic-approver", T0.AddHours(3));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, line));
    }

    [Fact]
    public void A7_after_a_rejection_the_old_approved_line_takes_requests_again_at_its_approved_quantity()
    {
        var draft = ApprovedDraft(out var line, out var second);
        var approvedQuantity = line.Quantity.Value;
        draft.ReviseQuantities(draft.Version, [Input(line.Id, "2.5"), Input(second.Id, "4")], "synthetic-reviser",
            "SENTETIK müşteri miktarı artırdı", T0.AddHours(1));
        draft.Submit(draft.Version, "synthetic-preparer", T0.AddHours(2));
        Assert.Equal(SalesShipmentRequestHold.LineRevisionPending, SalesShipmentRequestLine.HoldOf(draft, line));

        draft.Reject(draft.Version, "synthetic-approver", "SENTETIK ret", T0.AddHours(3));

        // AG-110 C8: "rette eski satır aynen geçerli" — the changed line is open again at the quantity it was approved with.
        var reopened = SalesShipmentRequestLine.Of(draft, line.Id)!;
        Assert.Equal((SalesShipmentRequestHold.None, true, approvedQuantity), (reopened.Hold, reopened.IsOpen, reopened.LineQuantity));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, second));
    }

    [Fact]
    public void A8_a_delivery_address_edit_opens_no_revision_and_holds_no_line()
    {
        // ReviseHeader's commercialChange excludes the address: the approved order stays in force, nothing is pending.
        var draft = ApprovedDraft(out var line, out var second);
        draft.ReviseHeader(draft.Version, new SalesHeaderRevisionInput(draft.Header.PartyId, draft.Header.CompanyAccountId,
            draft.Header.CurrencyId, null, new OwnerReference(Guid.Parse("99999999-9999-4999-8999-999999999999"), "1"), draft.Header.Contact,
            draft.Header.SalesOwnerUserId, draft.Header.DueTerms), "synthetic-reviser", "SENTETIK yeni teslim adresi", T0.AddHours(1));

        Assert.Equal((SalesShipmentRequestHold.None, SalesShipmentRequestHold.None),
            (SalesShipmentRequestLine.HoldOf(draft, line), SalesShipmentRequestLine.HoldOf(draft, second)));
    }

    [Fact]
    public void A_held_line_refuses_a_new_request_with_its_reason()
    {
        var draft = ApprovedDraft(out var line, out var second);
        draft.ReviseQuantities(draft.Version, [Input(line.Id, "2.5"), Input(second.Id, "4")], "synthetic-reviser",
            "SENTETIK", T0.AddHours(1));
        var held = SalesShipmentRequestLine.Of(draft, line.Id)!;
        var ledger = SalesShipmentRequestLedger.Empty(Company, draft.Id, line.Id, KgUnit, T0);

        var exception = Assert.Throws<GoymenERP.Modules.Sales.Domain.SalesRuleException>(() =>
            ledger.Request(0, Guid.NewGuid(), held, 1m, Day, null, 0m, "synthetic-seller", T0));
        Assert.Equal(GoymenERP.Modules.Sales.Domain.SalesRuleCodes.StateConflict, exception.Code);
        Assert.Contains("AG-110", exception.Message, StringComparison.Ordinal);
    }

    private static LineQuantityInput Input(Guid lineId, string text) =>
        new(lineId, text, decimal.Parse(text, CultureInfo.InvariantCulture));

    private static SalesDraftHeader Header() => new(Guid.Parse("33333333-3333-4333-8333-333333333333"),
        Guid.Parse("44444444-4444-4444-8444-444444444444"), Guid.Parse("55555555-5555-4555-8555-555555555555"), Day, Day.AddDays(10),
        DueTerms: TestDueTerms.PointDue30);

    private static MoneyProfileSnapshot Money() => new(Company, Guid.Parse("55555555-5555-4555-8555-555555555555"),
        SalesOrderDraft.MoneyOperation, Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "3", Day, true, new DateOnly(2026, 9, 1), null, 2);

    private static SalesDraftLineInput KgLine(Guid id, string quantity)
    {
        var unit = new UnitProfileSnapshot(Company, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, new DateOnly(2026, 9, 1), null);
        var binding = new UnitBindingSnapshot(Company, KgUnit, KgProfile, "4");
        var product = new ProductSnapshot(Guid.Parse("99999999-9999-4999-8999-999999999999"), "7", "GDC-001", "Sentetik bant", Day, binding,
            binding, binding);
        return new SalesDraftLineInput(id, product, unit, quantity, decimal.Parse(quantity, CultureInfo.InvariantCulture), Day.AddDays(3));
    }

    private static SalesDraftLineInput PieceLine(Guid id, string quantity)
    {
        var unit = new UnitProfileSnapshot(Company, PieceUnit, "adet", "count", PieceProfile, "1", false, 0, 0, true, new DateOnly(2026, 9, 1),
            null);
        var binding = new UnitBindingSnapshot(Company, PieceUnit, PieceProfile, "1");
        var product = new ProductSnapshot(Guid.Parse("98989898-9898-4898-8898-989898989898"), "2", "GDC-002", "Sentetik makara", Day, binding,
            binding, binding);
        return new SalesDraftLineInput(id, product, unit, quantity, decimal.Parse(quantity, CultureInfo.InvariantCulture));
    }

    private static SalesOrderDraft Draft(out SalesOrderDraftLine line, out SalesOrderDraftLine second)
    {
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000001", Header(), Money(), T0);
        line = draft.AddLine(draft.Version, KgLine(Guid.NewGuid(), "1.25"), T0);
        second = draft.AddLine(draft.Version, PieceLine(Guid.NewGuid(), "4"), T0);
        return draft;
    }

    private static SalesOrderDraft ApprovedDraft(out SalesOrderDraftLine line, out SalesOrderDraftLine second)
    {
        var draft = Draft(out line, out second);
        draft.Submit(draft.Version, "synthetic-preparer", T0);
        draft.Approve(draft.Version, "synthetic-approver", T0);
        return draft;
    }
}
