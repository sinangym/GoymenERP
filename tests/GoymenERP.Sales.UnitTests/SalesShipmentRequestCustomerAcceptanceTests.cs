using System.Globalization;
using GoymenERP.Modules.Sales.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.SalesContracts;
using GoymenERP.Modules.Sales.Domain.ShipmentRequests;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// R11 (AG-110 C5, findings 1 and 2) — with a required customer acceptance the approved revision is in force only once the customer
/// accepted it: until then the line it changed is held and the last customer-accepted revision is the one the bağlantı cover reads;
/// an order the customer never accepted takes no request. The C5 re-check also runs at the customer acceptance that completes a
/// revision. The race fence carries the order version the hold was read at (synthetic identities; written, not run).
/// </summary>
public sealed class SalesShipmentRequestCustomerAcceptanceTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 9, 28);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid KgProfile = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid PieceUnit = Guid.Parse("68686868-6868-4868-8868-686868686868");
    private static readonly Guid PieceProfile = Guid.Parse("78787878-7878-4878-8878-787878787878");

    [Fact]
    public void An_approved_order_the_customer_never_accepted_takes_no_request()
    {
        var draft = ApprovedDraft(out var line, out _);

        Assert.Equal(SalesShipmentRequestHold.NotOpen, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Null(SalesShipmentRequestLine.RevisionInForce(draft).Revision);
        Assert.Null(SalesContractBindableLine.Of(draft, line.Id)!.ApprovedRevision);
    }

    [Fact]
    public void The_accepted_revision_is_in_force_and_every_open_line_takes_requests()
    {
        var draft = AcceptedDraft(out var line, out var second);

        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, second));
        var inForce = SalesShipmentRequestLine.RevisionInForce(draft);
        Assert.Equal(draft.Revision, inForce.Revision);
        Assert.Null(inForce.Archive);
    }

    [Fact]
    public void An_approved_but_not_yet_accepted_revision_holds_the_changed_line_until_the_customer_accepts()
    {
        var draft = AcceptedDraft(out var line, out var second);
        var acceptedRevision = draft.Revision;
        draft.ReviseQuantities(draft.Version, [Input(line.Id, "2.5"), Input(second.Id, "4")], "synthetic-reviser",
            "SENTETIK müşteri miktarı artırdı", T0.AddHours(1));
        draft.Submit(draft.Version, "synthetic-preparer", T0.AddHours(2));
        draft.Approve(draft.Version, "synthetic-approver-2", T0.AddHours(3));

        // Internally approved, not yet accepted: the accepted archive is in force, the changed line waits.
        Assert.False(draft.IsCustomerAccepted);
        Assert.Equal(SalesShipmentRequestHold.LineRevisionPending, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, second));
        var inForce = SalesShipmentRequestLine.RevisionInForce(draft);
        Assert.Equal(acceptedRevision, inForce.Revision);
        Assert.NotNull(inForce.Archive);
        Assert.Equal("synthetic-approver", inForce.Approval.DecidedBy);
        var held = SalesContractBindableLine.Of(draft, line.Id)!;
        Assert.False(held.IsOpen);
        Assert.Null(held.ApprovedBy);
        var open = SalesContractBindableLine.Of(draft, second.Id)!;
        Assert.Equal(acceptedRevision, open.ApprovedRevision);
        Assert.Equal("synthetic-approver", open.ApprovedBy);

        // The customer's acceptance brings the new revision into force.
        draft.RecordCustomerAcceptance(draft.Version, "synthetic-customer-desk", T0.AddHours(4));
        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Equal(draft.Revision, SalesContractBindableLine.Of(draft, line.Id)!.ApprovedRevision);
        Assert.Equal("synthetic-approver-2", SalesContractBindableLine.Of(draft, line.Id)!.ApprovedBy);
    }

    [Fact]
    public void Without_a_required_acceptance_the_approval_alone_brings_the_revision_into_force()
    {
        var draft = Draft(out var line, out _, acceptanceRequired: false);
        draft.Submit(draft.Version, "synthetic-preparer", T0);
        draft.Approve(draft.Version, "synthetic-approver", T0);

        Assert.Equal(SalesShipmentRequestHold.None, SalesShipmentRequestLine.HoldOf(draft, line));
        Assert.Equal(draft.Revision, SalesShipmentRequestLine.RevisionInForce(draft).Revision);
    }

    [Fact]
    public void The_C5_recheck_runs_at_the_command_that_brings_a_revision_into_force()
    {
        var draft = AcceptedDraft(out var line, out var second);
        draft.ReviseQuantities(draft.Version, [Input(line.Id, "2.5"), Input(second.Id, "4")], "synthetic-reviser", "SENTETIK",
            T0.AddHours(1));
        draft.Submit(draft.Version, "synthetic-preparer", T0.AddHours(2));

        // Pending: the approval is measured, the acceptance is not yet due.
        Assert.True(SalesDraftService.CompletesRevision(draft, SalesDraftCommands.ApproveV1));
        Assert.False(SalesDraftService.CompletesRevision(draft, SalesDraftCommands.RecordCustomerAcceptanceV1));

        draft.Approve(draft.Version, "synthetic-approver-2", T0.AddHours(3));
        // Approved, not accepted: the acceptance completes the revision and is measured again.
        Assert.False(SalesDraftService.CompletesRevision(draft, SalesDraftCommands.ApproveV1));
        Assert.True(SalesDraftService.CompletesRevision(draft, SalesDraftCommands.RecordCustomerAcceptanceV1));

        draft.RecordCustomerAcceptance(draft.Version, "synthetic-customer-desk", T0.AddHours(4));
        Assert.False(SalesDraftService.CompletesRevision(draft, SalesDraftCommands.RecordCustomerAcceptanceV1));
        Assert.False(SalesDraftService.CompletesRevision(draft, SalesDraftCommands.SubmitV1));
    }

    [Fact]
    public void A_bind_carries_the_version_its_target_order_was_read_at()
    {
        var draft = AcceptedDraft(out _, out _);
        var drafts = new Dictionary<Guid, SalesOrderDraft> { [draft.Id] = draft };

        var fence = SalesContractCommitmentService.TargetFence(draft.Id, drafts);
        Assert.Equal(new SalesOrderVersionFence(draft.Id, draft.Version), fence);
        Assert.Null(SalesContractCommitmentService.TargetFence(null, drafts));
        Assert.Null(SalesContractCommitmentService.TargetFence(Guid.NewGuid(), drafts));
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

    private static SalesOrderDraft Draft(out SalesOrderDraftLine line, out SalesOrderDraftLine second, bool acceptanceRequired = true)
    {
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000001", Header(), Money(), T0, acceptanceRequired);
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

    private static SalesOrderDraft AcceptedDraft(out SalesOrderDraftLine line, out SalesOrderDraftLine second)
    {
        var draft = ApprovedDraft(out line, out second);
        draft.RecordCustomerAcceptance(draft.Version, "synthetic-customer-desk", T0);
        return draft;
    }
}
