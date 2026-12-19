using System.Globalization;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// C9 option A (Sinan R9, 20 Dec 2026) — <see cref="SalesOrderDraft.WithdrawPendingRevision"/>: the preparer withdraws their own
/// pending revision with a reason and the expected version; the last approved quantity comes back Approved under the old approval,
/// the revision counter stays; another person, a first submission, a missing reason, a floor above the approved quantity, a line
/// added by the revision and a stale version are refused and move nothing; a second withdrawal finds nothing pending. Fixtures are
/// the quantity revision tests' (synthetic identities).
/// </summary>
public sealed class SalesOrderDraftRevisionWithdrawalTests
{
    private static readonly DateTimeOffset T0 = new(2026, 9, 28, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 9, 28);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid KgProfile = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid PieceUnit = Guid.Parse("68686868-6868-4868-8868-686868686868");
    private static readonly Guid PieceProfile = Guid.Parse("78787878-7878-4878-8878-787878787878");
    private const string Reviser = "synthetic-reviser";
    private static readonly IReadOnlyDictionary<Guid, decimal> NoFloors = new Dictionary<Guid, decimal>();

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    private static SalesOrderDraft PendingRevision(out SalesOrderDraftLine line, out SalesOrderDraftLine second, out ApprovalFacts approval)
    {
        var draft = ApprovedDraft(out line, out second);
        approval = draft.Approval;
        draft.ReviseQuantities(draft.Version, [Input(line.Id, "2.5"), Input(second.Id, "4")], Reviser, "SENTETIK artış", T0.AddHours(1));
        return draft;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_preparer_withdraws_the_pending_revision_and_the_last_approved_content_is_approved_again(bool submitted)
    {
        var draft = PendingRevision(out var line, out var second, out var approval);
        if (submitted)
        {
            draft.Submit(draft.Version, "synthetic-preparer", T0.AddHours(2));
        }

        var version = draft.Version;
        var facts = draft.WithdrawPendingRevision(version, Reviser, "SENTETIK müşteri vazgeçti", NoFloors, T0.AddHours(3));

        Assert.Equal(InternalApprovalState.Approved, draft.ApprovalState);
        Assert.Equal(approval, draft.Approval);
        Assert.Equal(1, draft.Revision);
        Assert.Equal(version + 1, draft.Version);
        Assert.Equal(("1.25", 1.25m), (line.QuantityText, line.Quantity.Value));
        Assert.Equal("4", second.QuantityText);
        Assert.Equal((1, 0, Reviser), (facts.WithdrawnRevision, facts.RestoredFromRevision, facts.WithdrawnBy));
        Assert.Equal("2.5", facts.PendingLines.Single(item => item.LineId == line.Id).QuantityText);
        Assert.Single(draft.ArchivedRevisions);

        // A repeat has nothing pending: the order is approved.
        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => draft.WithdrawPendingRevision(draft.Version, Reviser, "SENTETIK", NoFloors, T0.AddHours(4))));
    }

    [Fact]
    public void Only_the_preparer_withdraws_and_a_reason_is_required()
    {
        var draft = PendingRevision(out var line, out _, out _);

        Assert.Equal(SalesRuleCodes.RevisionWithdrawalNotPreparer,
            CodeOf(() => draft.WithdrawPendingRevision(draft.Version, "synthetic-other", "SENTETIK", NoFloors, T0)));
        Assert.Equal(SalesRuleCodes.RevisionReasonRequired,
            CodeOf(() => draft.WithdrawPendingRevision(draft.Version, Reviser, " ", NoFloors, T0)));
        Assert.Equal("2.5", line.QuantityText);
        Assert.Equal(InternalApprovalState.Preparing, draft.ApprovalState);
    }

    [Fact]
    public void A_first_submission_is_not_a_pending_revision()
    {
        var draft = Draft(out _, out _);

        Assert.Equal(SalesRuleCodes.StateConflict,
            CodeOf(() => draft.WithdrawPendingRevision(draft.Version, Reviser, "SENTETIK", NoFloors, T0)));
    }

    [Fact]
    public void A_floor_above_the_approved_quantity_stops_with_a_reason_and_moves_nothing()
    {
        var draft = PendingRevision(out var line, out _, out _);
        var version = draft.Version;

        Assert.Equal(SalesRuleCodes.RevisionWithdrawalBelowFloor,
            CodeOf(() => draft.WithdrawPendingRevision(version, Reviser, "SENTETIK", new Dictionary<Guid, decimal> { [line.Id] = 1.5m }, T0)));
        Assert.Equal(("2.5", version, InternalApprovalState.Preparing), (line.QuantityText, draft.Version, draft.ApprovalState));
    }

    [Fact]
    public void A_stale_version_is_a_version_conflict()
    {
        var draft = PendingRevision(out _, out _, out _);

        Assert.Throws<SalesVersionConflictException>(() =>
            draft.WithdrawPendingRevision(draft.Version - 1, Reviser, "SENTETIK", NoFloors, T0));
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
