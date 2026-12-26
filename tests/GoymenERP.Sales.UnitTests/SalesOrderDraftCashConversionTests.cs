using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D538 (Soru 12), the domain half of the conversion of a credit order to cash: only an APPROVED, live order without a
/// pending remainder change is converted; the reason is required and bounded; it is recorded once with exactly one version step
/// and never undone ("geri dönüş yok"); nothing else moves (lifecycle, approval, lines). A stored conversion restores before the
/// approval axis (its version floor counts it) only when it fits. Every identity is synthetic.
/// </summary>
public sealed class SalesOrderDraftCashConversionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 10, 25, 9, 0, 0, TimeSpan.FromHours(3));
    private static readonly DateOnly Day = new(2026, 10, 25);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid KgProfile = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private const string Closer = "synthetic-converter";

    [Fact]
    public void An_approved_order_is_converted_to_cash_once_with_its_reason_and_nothing_else_moves()
    {
        var draft = ApprovedDraft(out _);
        var approval = draft.Approval;
        var lines = draft.Lines.Select(candidate => (candidate.Id, candidate.QuantityText, candidate.Commercial)).ToArray();

        var facts = draft.ConvertToCash(draft.Version, $" {Closer} ", "  Müşteri ödemede gecikti  ", T0.AddHours(1));

        Assert.Equal((SalesDraftState.Draft, InternalApprovalState.Approved, 0, 5L), (draft.State, draft.ApprovalState, draft.Revision, draft.Version));
        Assert.Equal(approval, draft.Approval);
        Assert.Equal(lines, draft.Lines.Select(candidate => (candidate.Id, candidate.QuantityText, candidate.Commercial)));
        Assert.Equal(new CashConversionFacts(0, Closer, T0.AddHours(1).ToUniversalTime(), "Müşteri ödemede gecikti"), facts);
        Assert.Same(facts, draft.CashConversion);

        // No way back and no second conversion; a stale version is a version conflict first.
        Assert.Equal(SalesRuleCodes.CashConversionAlreadyRecorded, CodeOf(() => draft.ConvertToCash(draft.Version, Closer, "yine", T0)));
        Assert.Throws<SalesVersionConflictException>(() => draft.ConvertToCash(draft.Version - 1, Closer, "yine", T0));
        // The order stays live: it can still be closed or cancelled later on its own rules.
        draft.RequireCancellable(draft.Version, "neden");
    }

    [Theory]
    [InlineData(null, SalesRuleCodes.CashConversionReasonRequired)]
    [InlineData("", SalesRuleCodes.CashConversionReasonRequired)]
    [InlineData("   ", SalesRuleCodes.CashConversionReasonRequired)]
    [InlineData("long", SalesRuleCodes.CashConversionReasonTooLong)]
    public void A_blank_or_too_long_reason_is_refused_and_nothing_is_recorded(string? reason, string code)
    {
        var draft = ApprovedDraft(out _);
        var text = reason == "long" ? new string('x', SalesOrderDraft.MaximumCashConversionReasonLength + 1) : reason;

        Assert.Equal(code, CodeOf(() => draft.ConvertToCash(draft.Version, Closer, text, T0)));
        Assert.Null(draft.CashConversion);
        Assert.Equal(4L, draft.Version);
    }

    [Theory]
    [InlineData("Preparing")]
    [InlineData("PendingApproval")]
    [InlineData("Rejected")]
    [InlineData("Cancelled")]
    [InlineData("Closed")]
    public void Only_an_approved_live_order_is_converted_every_other_state_is_a_state_conflict(string state)
    {
        var draft = Draft(out _);
        switch (state)
        {
            case "PendingApproval":
                draft.Submit(draft.Version, "synthetic-preparer", T0);
                break;
            case "Rejected":
                draft.Submit(draft.Version, "synthetic-preparer", T0);
                draft.Reject(draft.Version, "synthetic-approver", null, T0);
                break;
            case "Cancelled":
                draft.Submit(draft.Version, "synthetic-preparer", T0);
                draft.Approve(draft.Version, "synthetic-approver", T0);
                draft.Cancel(draft.Version, "synthetic-canceller", "neden",
                    new CancellationImpactSnapshot("t", [new("inventory.active-allocations", "None")]), T0);
                break;
            case "Closed":
                draft.Submit(draft.Version, "synthetic-preparer", T0);
                draft.Approve(draft.Version, "synthetic-approver", T0);
                draft.CloseByUser(draft.Version, "synthetic-closer", T0);
                break;
        }

        var version = draft.Version;
        Assert.Equal(SalesRuleCodes.StateConflict, CodeOf(() => draft.ConvertToCash(draft.Version, Closer, "neden", T0)));
        Assert.Equal(SalesRuleCodes.StateConflict, CodeOf(() => draft.RequireCashConvertible(draft.Version, "neden")));
        Assert.Null(draft.CashConversion);
        Assert.Equal(version, draft.Version);
    }

    [Fact]
    public void A_stored_conversion_restores_before_the_approval_axis_and_its_step_is_counted_in_the_version_floor()
    {
        var source = ApprovedDraft(out var line);
        var facts = source.ConvertToCash(source.Version, Closer, "neden", T0);

        var rebuilt = Draft(out _, line.Id);
        rebuilt.RestoreCashConversion(facts);
        rebuilt.RestoreApproval(InternalApprovalState.Approved, source.Approval, source.Version, T0);
        Assert.Equal((SalesDraftState.Draft, facts, 5L), (rebuilt.State, rebuilt.CashConversion, rebuilt.Version));

        var tooLow = Draft(out _, line.Id);
        tooLow.RestoreCashConversion(facts);
        Assert.Throws<InvalidOperationException>(() => tooLow.RestoreApproval(InternalApprovalState.Approved, source.Approval, 4, T0));

        Assert.Throws<InvalidOperationException>(() => Draft(out _, line.Id).RestoreCashConversion(facts with { Revision = 1 }));
        Assert.Throws<InvalidOperationException>(() => Draft(out _, line.Id).RestoreCashConversion(facts with { ConvertedBy = " " }));
        Assert.Throws<InvalidOperationException>(() => Draft(out _, line.Id).RestoreCashConversion(facts with { Reason = " " }));
        var twice = Draft(out _, line.Id);
        twice.RestoreCashConversion(facts);
        Assert.Throws<InvalidOperationException>(() => twice.RestoreCashConversion(facts));
        var late = Draft(out _, line.Id);
        late.RestoreApproval(InternalApprovalState.Preparing, ApprovalFacts.None, late.Version, T0);
        Assert.Throws<InvalidOperationException>(() => late.RestoreCashConversion(facts));
    }

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    private static SalesDraftHeader Header() => new(Guid.Parse("33333333-3333-4333-8333-333333333333"),
        Guid.Parse("44444444-4444-4444-8444-444444444444"), Guid.Parse("55555555-5555-4555-8555-555555555555"), Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30);

    private static MoneyProfileSnapshot Money() => new(Company, Guid.Parse("55555555-5555-4555-8555-555555555555"),
        SalesOrderDraft.MoneyOperation, Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "3", Day, true, new DateOnly(2026, 9, 1), null, 2);

    private static SalesDraftLineInput Line(Guid id, string quantity)
    {
        var unit = new UnitProfileSnapshot(Company, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, new DateOnly(2026, 9, 1), null);
        var binding = new UnitBindingSnapshot(Company, KgUnit, KgProfile, "4");
        var product = new ProductSnapshot(Guid.Parse("99999999-9999-4999-8999-999999999999"), "7", "GDC-001", "Sentetik bant", Day, binding, binding, binding);
        return new SalesDraftLineInput(id, product, unit, quantity, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture), Day.AddDays(3));
    }

    /// <summary>A one-line draft (1.25 kg) at version 2.</summary>
    private static SalesOrderDraft Draft(out SalesOrderDraftLine line, Guid? lineId = null)
    {
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000001", Header(), Money(), T0);
        line = draft.AddLine(draft.Version, Line(lineId ?? Guid.NewGuid(), "1.25"), T0);
        return draft;
    }

    /// <summary>The one-line draft submitted and approved: version 4.</summary>
    private static SalesOrderDraft ApprovedDraft(out SalesOrderDraftLine line)
    {
        var draft = Draft(out line);
        draft.Submit(draft.Version, "synthetic-preparer", T0);
        draft.Approve(draft.Version, "synthetic-approver", T0);
        return draft;
    }
}
