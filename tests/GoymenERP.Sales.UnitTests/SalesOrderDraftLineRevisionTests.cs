using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence.Migrations;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// SAT-D167 (EK24): the line revision in the aggregate — add a line, remove an unshipped line (passive, never deleted), change an
/// unshipped line's product (a removal replaced by an added line); an approved order is archived and re-enters approval with a new
/// customer acceptance; removed lines leave every order read but keep their numbers; the rebuild restores them. Synthetic, NOT_ENV.
/// </summary>
public sealed class SalesOrderDraftLineRevisionTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 3, 9, 0, 0, TimeSpan.Zero);
    private static readonly DateOnly Day = new(2026, 11, 3);
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Account = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Currency = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid KgUnit = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid KgProfile = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid ProductA = Guid.Parse("99999999-9999-4999-8999-999999999991");
    private static readonly Guid ProductB = Guid.Parse("99999999-9999-4999-8999-999999999992");

    private static string CodeOf(Action action) => Assert.Throws<SalesRuleException>(action).Code;

    private static SalesOrderDraft Draft(bool acceptance = false) => SalesOrderDraft.Create(Guid.NewGuid(), Company, "SO-2026-000001",
        new SalesDraftHeader(Party, Account, Currency, Day, DueTerms: TestDueTerms.PointDue30),
        new MoneyProfileSnapshot(Company, Currency, SalesOrderDraft.MoneyOperation, Guid.Parse("aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa"), "3",
            Day, true, new DateOnly(2026, 9, 1), null, 2), T0, customerAcceptanceRequired: acceptance);

    private static SalesDraftLineInput Line(Guid? product = null, string quantity = "10", Guid? lineId = null)
    {
        var unit = new UnitProfileSnapshot(Company, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, new DateOnly(2026, 9, 1), null);
        var binding = new UnitBindingSnapshot(Company, KgUnit, KgProfile, "4");
        var productId = product ?? ProductA;
        return new SalesDraftLineInput(lineId ?? Guid.NewGuid(), new ProductSnapshot(productId, "7", productId == ProductA ? "A-1" : "B-1",
            "Sentetik ürün", Day, binding, binding, binding), unit, quantity, decimal.Parse(quantity, System.Globalization.CultureInfo.InvariantCulture));
    }

    private static (SalesOrderDraft Draft, SalesOrderDraftLine First, SalesOrderDraftLine Second) Approved(bool acceptance = false)
    {
        var draft = Draft(acceptance);
        var first = draft.AddLine(draft.Version, Line(), T0);
        var second = draft.AddLine(draft.Version, Line(ProductB, "20"), T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);
        return (draft, first, second);
    }

    [Fact]
    public void An_approved_orders_line_revision_archives_it_adds_and_passivates_lines_and_re_enters_approval_and_customer_acceptance()
    {
        var (draft, first, second) = Approved(acceptance: true);
        draft.RecordCustomerAcceptance(draft.Version, "SENTETIK-sales", T0);
        var version = draft.Version;
        var added = Line(ProductB, "5");

        var archived = draft.ReviseLines(version, [added], [new LineRemovalInput(first.Id)], "SENTETIK-writer", "  SENTETIK müşteri değişikliği  ", T0, Day);

        Assert.NotNull(archived);
        Assert.Equal(("SENTETIK müşteri değişikliği", 2), (archived!.Reason, archived.Lines.Count));
        Assert.Equal((1, InternalApprovalState.Preparing, version + 1, false), (draft.Revision, draft.ApprovalState, draft.Version, draft.IsCustomerAccepted));
        Assert.Equal([second.Id, added.LineId], draft.Lines.Select(line => line.Id));
        Assert.Equal([1, 2, 3], draft.AllLines.Select(line => line.LineNo));
        var removed = Assert.Single(draft.RemovedLines);
        Assert.Equal((first.Id, 1, (Guid?)null, true), (removed.Id, removed.RemovedInRevision, removed.ReplacedByLineId, removed.IsRemoved));
        Assert.Equal((1, 3), (draft.Lines[1].AddedInRevision, draft.Lines[1].LineNo));
        // A removed line is out of the order's totals (its lines are the active ones only).
        Assert.DoesNotContain(draft.Lines, line => line.Id == first.Id);
    }

    [Fact]
    public void A_product_change_is_a_removal_replaced_by_an_added_line_for_another_product()
    {
        var (draft, first, _) = Approved();
        var replacement = Line(ProductB, "10");

        draft.ReviseLines(draft.Version, [replacement], [new LineRemovalInput(first.Id, replacement.LineId)], "SENTETIK-writer", "SENTETIK ürün", T0, Day);

        Assert.Equal(replacement.LineId, Assert.Single(draft.RemovedLines).ReplacedByLineId);
        Assert.Contains(draft.Lines, line => line.Id == replacement.LineId && line.Product.ProductId == ProductB);
    }

    [Fact]
    public void A_line_revision_refuses_what_SAT_D167_does_not_allow()
    {
        var (draft, first, second) = Approved();
        var version = draft.Version;
        Assert.Equal(SalesRuleCodes.RevisionNoChange, CodeOf(() => draft.ReviseLines(version, [], [], "SENTETIK", "r", T0, Day)));
        Assert.Equal(SalesRuleCodes.RevisionReasonRequired, CodeOf(() => draft.ReviseLines(version, [Line()], [], "SENTETIK", " ", T0, Day)));
        Assert.Equal(SalesRuleCodes.RevisionLinesMismatch,
            CodeOf(() => draft.ReviseLines(version, [], [new LineRemovalInput(Guid.NewGuid())], "SENTETIK", "r", T0, Day)));
        Assert.Equal(SalesRuleCodes.LineRevisionNoLinesLeft,
            CodeOf(() => draft.ReviseLines(version, [], [new LineRemovalInput(first.Id), new LineRemovalInput(second.Id)], "SENTETIK", "r", T0, Day)));
        var same = Line(ProductA);
        Assert.Equal(SalesRuleCodes.LineReplacementSameProduct,
            CodeOf(() => draft.ReviseLines(version, [same], [new LineRemovalInput(first.Id, same.LineId)], "SENTETIK", "r", T0, Day)));
        Assert.Equal(SalesRuleCodes.LineReplacementInvalid,
            CodeOf(() => draft.ReviseLines(version, [], [new LineRemovalInput(first.Id, Guid.NewGuid())], "SENTETIK", "r", T0, Day)));
        Assert.Equal(SalesRuleCodes.DuplicateLineId, CodeOf(() => draft.ReviseLines(version, [Line(lineId: first.Id)], [], "SENTETIK", "r", T0, Day)));
        Assert.Throws<SalesVersionConflictException>(() => draft.ReviseLines(version - 1, [Line()], [], "SENTETIK", "r", T0, Day));
        // Nothing moved.
        Assert.Equal((0, InternalApprovalState.Approved, version, 2), (draft.Revision, draft.ApprovalState, draft.Version, draft.Lines.Count));

        // A pending order is refused (the decision comes first); a preparing one simply changes (no archive).
        var pending = Draft();
        pending.AddLine(pending.Version, Line(), T0);
        pending.Submit(pending.Version, "SENTETIK-writer", T0);
        Assert.Equal(SalesRuleCodes.StateConflict, CodeOf(() => pending.ReviseLines(pending.Version, [Line()], [], "SENTETIK", "r", T0, Day)));
        var preparing = Draft();
        preparing.AddLine(preparing.Version, Line(), T0);
        Assert.Null(preparing.ReviseLines(preparing.Version, [Line(ProductB)], [], "SENTETIK", "r", T0, Day));
        Assert.Equal((0, 2, 0), (preparing.Revision, preparing.Lines.Count, preparing.Lines[1].AddedInRevision));
    }

    [Fact]
    public void The_rebuild_restores_added_and_removed_lines_without_version_steps_and_schedules_name_their_own_lines()
    {
        var (draft, first, second) = Approved();
        var added = Line(ProductB, "5");
        draft.ReviseLines(draft.Version, [added], [new LineRemovalInput(first.Id, added.LineId)], "SENTETIK-writer", "r", T0, Day);
        draft.RescheduleDelivery(draft.Version, Day.AddDays(5),
            [.. draft.Lines.Select(line => new LineScheduleInput(line.Id, Day.AddDays(7), []))], "SENTETIK-planner", T0);

        var rebuilt = Draft();
        rebuilt.AddLine(rebuilt.Version, Line(lineId: first.Id), T0);
        rebuilt.AddLine(rebuilt.Version, Line(ProductB, "20", second.Id), T0);
        rebuilt.RestoreAddedLine(Line(ProductB, "5", added.LineId), 1);
        rebuilt.RestoreLineRemoval(first.Id, 1, added.LineId);
        rebuilt.RestoreRevision(1);
        rebuilt.RestoreArchivedRevision(draft.ArchivedRevisions[0]);
        rebuilt.RestoreDeliverySchedule(Assert.Single(draft.DeliverySchedules));
        rebuilt.RestoreApproval(InternalApprovalState.Preparing, ApprovalFacts.None, draft.Version, T0);

        Assert.Equal(draft.Lines.Select(line => (line.Id, line.LineNo, line.RequestedDeliveryDate)),
            rebuilt.Lines.Select(line => (line.Id, line.LineNo, line.RequestedDeliveryDate)));
        Assert.Equal((first.Id, 1, added.LineId), (rebuilt.RemovedLines[0].Id, rebuilt.RemovedLines[0].RemovedInRevision, rebuilt.RemovedLines[0].ReplacedByLineId));
        // Schedule 0 is the create's lines (with the removed one, without the added one).
        Assert.Equal([first.Id, second.Id], rebuilt.DeliveryScheduleHistory[0].Lines.Select(line => line.LineId));
    }

    private static SalesDraftLineInput Priced(SalesDraftLineInput line, string price = "12.50") => line with
    {
        Commercial = SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields(price, KgUnit, null), SalesDiscountLimit.Undefined,
            "SENTETIK-writer", T0),
    };

    [Fact]
    public void A2_finding_4_the_exception_approval_names_only_the_over_limit_lines_not_yet_approved()
    {
        // Rev.0: A at a list-less price, its exception approved by another person, then approved.
        var draft = Draft();
        var a = draft.AddLine(draft.Version, Priced(Line()), T0);
        draft.ApproveDiscountExceptions(draft.Version, [new(a.Id, "SENTETIK liste dışı")], "SENTETIK-manager", T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);

        // Rev.1 adds X at a list-less price: only X waits; A (approved, unchanged) is not asked again.
        var x = Priced(Line(ProductB, "5"));
        draft.ReviseLines(draft.Version, [x], [], "SENTETIK-writer", "SENTETIK ek satır", T0, Day);
        Assert.Equal(SalesRuleCodes.DiscountExceptionPending, CodeOf(() => draft.Submit(draft.Version, "SENTETIK-writer", T0)));
        Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version, [], "SENTETIK-manager", T0)));
        Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new(a.Id, "SENTETIK")], "SENTETIK-manager", T0)));
        Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new(a.Id, "SENTETIK"), new(x.LineId, "SENTETIK")], "SENTETIK-manager", T0)));
        var approvedA = a.Commercial.DiscountCheck;
        draft.ApproveDiscountExceptions(draft.Version, [new(x.LineId, "SENTETIK ek satır fiyatı")], "SENTETIK-manager", T0.AddMinutes(1));
        Assert.Equal(approvedA, draft.Lines.Single(line => line.Id == a.Id).Commercial.DiscountCheck);
        Assert.True(draft.Lines.Single(line => line.Id == x.LineId).Commercial.DiscountCheck!.IsApproved);
        // Everything approved: naming an approved line again is "already approved", as before.
        Assert.Equal(SalesRuleCodes.RevisionNoChange, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new(x.LineId, "SENTETIK")], "SENTETIK-other-manager", T0)));
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
    }

    [Fact]
    public void A2_finding_4_a_changed_price_is_asked_again_and_SAT_D553_a_quantity_increase_drops_the_approval()
    {
        var draft = Draft();
        var a = draft.AddLine(draft.Version, Priced(Line()), T0);
        draft.ApproveDiscountExceptions(draft.Version, [new(a.Id, "SENTETIK liste dışı")], "SENTETIK-manager", T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);

        // Rev.1 adds X and gives A a new price: A's check is new and unapproved, so both are named.
        var x = Priced(Line(ProductB, "5"));
        draft.ReviseLines(draft.Version, [x], [], "SENTETIK-writer", "SENTETIK ek satır", T0, Day);
        draft.ReviseCommercial(draft.Version, [new(a.Id, Priced(Line(), "12.60").Commercial!), new(x.LineId, x.Commercial!)],
            "SENTETIK-writer", T0);
        Assert.False(a.Commercial.DiscountCheck!.IsApproved);
        Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new(x.LineId, "SENTETIK")], "SENTETIK-manager", T0)));
        draft.ApproveDiscountExceptions(draft.Version, [new(a.Id, "SENTETIK yeni fiyat"), new(x.LineId, "SENTETIK ek satır")],
            "SENTETIK-manager", T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);

        var approvedRevision = draft.Revision;
        Assert.Equal(("10", (int?)approvedRevision), (a.Commercial.DiscountCheck!.ApprovedQuantityText, a.Commercial.DiscountCheck.ApprovedRevision));

        // SAT-D553 (a): a quantity increase drops the approval of an over-limit line (the price stays, the check is asked again);
        // the line whose quantity did not grow keeps its approval (e: other approvals untouched).
        draft.ReviseQuantities(draft.Version, [new LineQuantityInput(a.Id, "15", 15m), new LineQuantityInput(x.LineId, "5", 5m)], "SENTETIK-writer",
            "SENTETIK artış", T0);
        Assert.False(a.Commercial.DiscountCheck!.IsApproved);
        Assert.Equal(("12.60", "SENTETIK-writer"), (a.Commercial.UnitPrice, a.Commercial.DiscountCheck.CheckedBy));
        Assert.Null(a.Commercial.DiscountCheck.ApprovedQuantityText);
        Assert.True(draft.Lines.Single(l => l.Id == x.LineId).Commercial.DiscountCheck!.IsApproved);
        Assert.Equal(SalesRuleCodes.DiscountExceptionLinesMismatch, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new(a.Id, "SENTETIK"), new(x.LineId, "SENTETIK")], "SENTETIK-manager", T0)));
        Assert.Equal(SalesRuleCodes.DiscountExceptionPending, CodeOf(() => draft.Submit(draft.Version, "SENTETIK-writer", T0)));
        // SAT-D555: the writer of the price never approves it again.
        Assert.Equal(SalesRuleCodes.DiscountExceptionSameActor, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
            [new(a.Id, "SENTETIK")], "SENTETIK-writer", T0)));
        draft.ApproveDiscountExceptions(draft.Version, [new(a.Id, "SENTETIK 15 adet")], "SENTETIK-manager", T0);
        Assert.Equal(("15", (int?)draft.Revision), (a.Commercial.DiscountCheck!.ApprovedQuantityText, a.Commercial.DiscountCheck.ApprovedRevision));
        // SAT-D3 / DEC-SAL-002: the quantity revision itself goes back to the internal approval (Rev.2 Preparing), and the order
        // runs on the new quantity only after the approver's decision.
        Assert.Equal((InternalApprovalState.Preparing, 2), (draft.ApprovalState, draft.Revision));
        Assert.Equal(SalesRuleCodes.StateConflict, CodeOf(() => draft.Approve(draft.Version, "SENTETIK-approver", T0)));
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        Assert.Equal(InternalApprovalState.PendingApproval, draft.ApprovalState);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);
        Assert.Equal((InternalApprovalState.Approved, "15"), (draft.ApprovalState, a.QuantityText));

        // SAT-D553 (a): a decrease keeps the approval; the approval granted for 15 covers 12.
        draft.ReviseQuantities(draft.Version, [new LineQuantityInput(a.Id, "12", 12m), new LineQuantityInput(x.LineId, "5", 5m)], "SENTETIK-writer",
            "SENTETIK azalış", T0);
        Assert.True(a.Commercial.DiscountCheck!.IsApproved);
        Assert.Equal("15", a.Commercial.DiscountCheck.ApprovedQuantityText);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
    }

    [Fact]
    public void SAT_D553_the_preparer_and_every_writer_of_the_line_in_any_revision_never_approve_its_discount()
    {
        var draft = Draft();
        draft.RestoreCreator("SENTETIK-preparer");
        var a = draft.AddLine(draft.Version, Priced(Line()), T0);
        var b = draft.AddLine(draft.Version, Priced(Line(ProductB, "5")), T0);
        Assert.Equal(["SENTETIK-preparer", "SENTETIK-writer"], draft.DiscountWorkers(a));
        Assert.False(draft.MayApproveDiscount(" ", a)); // an unknown person is never independent
        foreach (var person in new[] { "SENTETIK-preparer", " sentetik-preparer ", "SENTETIK-writer" })
        {
            Assert.False(draft.MayApproveDiscount(person, a));
            Assert.Equal(SalesRuleCodes.DiscountExceptionSameActor, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
                [new(a.Id, "SENTETIK"), new(b.Id, "SENTETIK")], person, T0)));
        }

        // A refused decision records nothing: neither line is approved (a valid approver is still needed; the order waits).
        Assert.False(a.Commercial.DiscountCheck!.IsApproved);
        Assert.False(b.Commercial.DiscountCheck!.IsApproved);
        Assert.Equal(SalesRuleCodes.DiscountExceptionPending, CodeOf(() => draft.Submit(draft.Version, "SENTETIK-writer", T0)));
        draft.ApproveDiscountExceptions(draft.Version, [new(a.Id, "SENTETIK"), new(b.Id, "SENTETIK")], "SENTETIK-manager", T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);

        // Rev.1: another person writes A's new price. The Rev.0 writer still never decides it (the archived revision names them),
        // nor does the new writer or the preparer; the manager who approved Rev.0 may, as nobody else wrote the line.
        var repriced = SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("12.60", KgUnit, null), SalesDiscountLimit.Undefined,
            "SENTETIK-second-writer", T0);
        draft.ReviseCommercial(draft.Version, [new(a.Id, repriced), new(b.Id, b.Commercial with { DiscountCheck = null })],
            "SENTETIK-second-writer", T0);
        Assert.Equal(["SENTETIK-preparer", "SENTETIK-second-writer", "SENTETIK-writer"], draft.DiscountWorkers(a).Order().ToArray());
        foreach (var person in new[] { "SENTETIK-preparer", "SENTETIK-writer", "SENTETIK-second-writer" })
        {
            Assert.Equal(SalesRuleCodes.DiscountExceptionSameActor, CodeOf(() => draft.ApproveDiscountExceptions(draft.Version,
                [new(a.Id, "SENTETIK"), new(b.Id, "SENTETIK")], person, T0)));
        }

        draft.ApproveDiscountExceptions(draft.Version, [new(a.Id, "SENTETIK"), new(b.Id, "SENTETIK")], "SENTETIK-manager", T0);
        Assert.Equal(("SENTETIK-manager", "10", (int?)1), (a.Commercial.DiscountCheck!.ApprovedBy, a.Commercial.DiscountCheck.ApprovedQuantityText,
            a.Commercial.DiscountCheck.ApprovedRevision));
        Assert.Equal(("5", (int?)1), (b.Commercial.DiscountCheck!.ApprovedQuantityText, b.Commercial.DiscountCheck.ApprovedRevision));
    }

    [Fact]
    public void SAT_D550_review_C_P2_the_cash_conversion_locks_every_line_of_the_order_and_of_its_last_approved_revision()
    {
        // Rev.0 approved with A and B; Rev.1 replaces A by C (another product) and is rejected. Shipments run on the last approved
        // revision; the conversion takes the F-017 lock of A, B and C — each once, in a fixed order — so it meets every writer.
        var (draft, first, second) = Approved();
        var replacement = Line(ProductB, "10");
        draft.ReviseLines(draft.Version, [replacement], [new LineRemovalInput(first.Id, replacement.LineId)], "SENTETIK-writer", "r", T0, Day);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Reject(draft.Version, "SENTETIK-approver", "SENTETIK ret", T0);

        var expected = new[] { first.Id, second.Id, replacement.LineId }.Order().ToArray();
        Assert.Equal(expected, draft.CashConversionLockLineIds);
        Assert.Subset(draft.CashConversionLockLineIds.ToHashSet(), draft.ArchivedRevisions[^1].Lines.Select(line => line.LineId).ToHashSet());
        Assert.Subset(draft.CashConversionLockLineIds.ToHashSet(), draft.AllLines.Select(line => line.Id).ToHashSet());
        // The active lines alone (the old lock set) miss the rejected revision's replacement.
        Assert.DoesNotContain(replacement.LineId, draft.Lines.Select(line => line.Id));

        // An approved change keeps the replaced line in the set too: a shipment begun on it still meets the conversion.
        var (approved, a, b) = Approved();
        var c = Line(ProductB, "10");
        approved.ReviseLines(approved.Version, [c], [new LineRemovalInput(a.Id, c.LineId)], "SENTETIK-writer", "r", T0, Day);
        approved.Submit(approved.Version, "SENTETIK-writer", T0);
        approved.Approve(approved.Version, "SENTETIK-approver", T0);
        Assert.Equal(new[] { a.Id, b.Id, c.LineId }.Order().ToArray(), approved.CashConversionLockLineIds);
        Assert.DoesNotContain(a.Id, approved.Lines.Select(line => line.Id));
    }

    [Fact]
    public void A_rejection_reverts_its_removals_in_the_order_and_the_rebuild_keeps_the_reinstatement()
    {
        // SAT-D211 (EK36): Rev.1 removes A (product change to C) and B; the rejection brings A and B back and takes C out.
        var (draft, first, second) = Approved();
        var replacement = Line(ProductB, "10");
        draft.ReviseLines(draft.Version, [replacement], [new LineRemovalInput(first.Id, replacement.LineId), new LineRemovalInput(second.Id)],
            "SENTETIK-writer", "r", T0, Day);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Reject(draft.Version, "SENTETIK-approver", "SENTETIK ret", T0);

        Assert.Equal([first.Id, second.Id], draft.Lines.Select(line => line.Id));
        Assert.All(draft.Lines, line => Assert.Equal((1, (int?)null, (Guid?)null), (line.ReinstatedInRevision!.Value, line.RemovedInRevision, line.ReplacedByLineId)));
        var passive = Assert.Single(draft.RemovedLines);
        Assert.Equal((replacement.LineId, 1, (Guid?)null), (passive.Id, passive.RemovedInRevision, passive.ReplacedByLineId));

        // A reinstated line leaves again only by a later revision's own removal.
        draft.ReviseLines(draft.Version, [], [new LineRemovalInput(second.Id)], "SENTETIK-writer", "r", T0, Day);
        Assert.Equal((1, 1), (second.RemovedInRevision, second.ReinstatedInRevision));

        // The rebuild: reinstatements first, then removals.
        var rebuilt = Draft();
        rebuilt.AddLine(rebuilt.Version, Line(lineId: first.Id), T0);
        rebuilt.AddLine(rebuilt.Version, Line(ProductB, "20", second.Id), T0);
        rebuilt.RestoreAddedLine(Line(ProductB, "10", replacement.LineId), 1);
        rebuilt.RestoreReinstatement(first.Id, 1);
        rebuilt.RestoreReinstatement(second.Id, 1);
        rebuilt.RestoreLineRemoval(replacement.LineId, 1, null);
        rebuilt.RestoreLineRemoval(second.Id, 1, null);
        Assert.Equal([first.Id], rebuilt.Lines.Select(line => line.Id));
        Assert.Equal((1, 1), (rebuilt.Lines[0].ReinstatedInRevision!.Value, rebuilt.RemovedLines.Single(line => line.Id == second.Id).ReinstatedInRevision!.Value));
    }

    /// <summary>Rev.1 removed <paramref name="removedId"/> (a product change to <paramref name="replacement"/> when given); the order was
    /// approved internally and the customer rejected it: Approved, customer-rejected, the revert still pending.</summary>
    private static (SalesOrderDraft Draft, SalesOrderDraftLine First, SalesOrderDraftLine Second) CustomerRejectedRemoval(SalesDraftLineInput? replacement = null)
    {
        var (draft, first, second) = Approved(acceptance: true);
        draft.RecordCustomerAcceptance(draft.Version, "SENTETIK-sales", T0);
        draft.ReviseLines(draft.Version, replacement is null ? [] : [replacement], [new LineRemovalInput(first.Id, replacement?.LineId)], "SENTETIK-writer", "r", T0, Day);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);
        draft.RecordCustomerRejection(draft.Version, "SENTETIK-sales", "SENTETIK musteri istemedi", T0);
        return (draft, first, second);
    }

    [Fact]
    public void A_quantity_price_or_header_revision_waits_while_a_customer_rejected_removal_waits_to_be_reinstated()
    {
        // K3 review A P1-1 / P2-1: their inputs were validated for the lines held NOW; the revert after the archive changes that set
        // (a reinstated line unnamed — the header tax lookup threw KeyNotFound —, a replacement written and then dropped).
        var replacement = Line(ProductB, "10");
        var (draft, first, second) = CustomerRejectedRemoval(replacement);
        Assert.True(draft.HasPendingReinstatement);
        var version = draft.Version;
        var archived = draft.ArchivedRevisions.Count;

        Assert.Equal(SalesRuleCodes.RevisionReinstatementPending, CodeOf(() => draft.ReviseQuantities(version,
            draft.Lines.Select(line => new LineQuantityInput(line.Id, "99", 99m)).ToArray(), "SENTETIK", "r", T0)));
        Assert.Equal(SalesRuleCodes.RevisionReinstatementPending, CodeOf(() => draft.ReviseCommercial(version,
            draft.Lines.Select(line => new LineCommercialInput(line.Id, new CommercialDraftFields("12.5", KgUnit, null))).ToArray(), "SENTETIK", T0)));
        var dueTerms = SalesDueTerms.Create([new SalesDueInstalment(1, SalesDueBasis.OrderDate, 45, "100")]);
        Assert.Equal(SalesRuleCodes.RevisionReinstatementPending, CodeOf(() => draft.ReviseHeader(version, new SalesHeaderRevisionInput(draft.Header.PartyId,
            draft.Header.CompanyAccountId, draft.Header.CurrencyId, null, draft.Header.DeliveryAddress, draft.Header.Contact, draft.Header.SalesOwnerUserId,
            dueTerms), "SENTETIK", "r", T0)));
        // Nothing moved: the passive replacement kept its quantity, the removed line stays passive, no archive, no version step.
        Assert.Equal((version, archived, 1), (draft.Version, draft.ArchivedRevisions.Count, draft.Revision));
        Assert.Equal("10", draft.Lines.Single(line => line.Id == replacement.LineId).QuantityText);
        Assert.Contains(draft.RemovedLines, line => line.Id == first.Id);

        // An empty line revision opens the next revision and reinstates; the three then go through on the new lines.
        var opened = draft.ReviseLines(version, [], [], "SENTETIK", "SENTETIK yeniden ac", T0, Day);
        Assert.NotNull(opened);
        Assert.False(draft.HasPendingReinstatement);
        Assert.Equal((2, InternalApprovalState.Preparing), (draft.Revision, draft.ApprovalState));
        Assert.Equal([first.Id, second.Id], draft.Lines.Select(line => line.Id));
        Assert.Equal(replacement.LineId, Assert.Single(draft.RemovedLines).Id);
        draft.ReviseQuantities(draft.Version, draft.Lines.Select(line => new LineQuantityInput(line.Id, "7", 7m)).ToArray(), "SENTETIK", "r", T0);
        Assert.All(draft.Lines, line => Assert.Equal("7", line.QuantityText));
    }

    [Fact]
    public void An_empty_line_revision_is_a_no_change_unless_a_reinstatement_waits_and_a_plain_customer_rejection_waits_for_nothing()
    {
        var (plain, _, _) = Approved(acceptance: true);
        plain.RecordCustomerAcceptance(plain.Version, "SENTETIK-sales", T0);
        Assert.False(plain.HasPendingReinstatement);
        Assert.Equal(SalesRuleCodes.RevisionNoChange, CodeOf(() => plain.ReviseLines(plain.Version, [], [], "SENTETIK", "r", T0, Day)));

        // A customer-rejected revision that removed nothing has nothing to reinstate: the quantity revision is free.
        var (draft, _, _) = Approved(acceptance: true);
        draft.RecordCustomerAcceptance(draft.Version, "SENTETIK-sales", T0);
        draft.ReviseQuantities(draft.Version, draft.Lines.Select(line => new LineQuantityInput(line.Id, "11", 11m)).ToArray(), "SENTETIK", "r", T0);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Approve(draft.Version, "SENTETIK-approver", T0);
        draft.RecordCustomerRejection(draft.Version, "SENTETIK-sales", "SENTETIK", T0);
        Assert.False(draft.HasPendingReinstatement);
        draft.ReviseQuantities(draft.Version, draft.Lines.Select(line => new LineQuantityInput(line.Id, "12", 12m)).ToArray(), "SENTETIK", "r", T0);
        Assert.Equal(2, draft.Revision);
    }

    [Fact]
    public void A_never_approved_order_and_a_line_added_and_removed_in_the_rejected_revision_are_not_reverted()
    {
        // No approved revision to ship under: a Rev.0 draft's own removal stays.
        var draft = Draft();
        var first = draft.AddLine(draft.Version, Line(), T0);
        draft.AddLine(draft.Version, Line(ProductB, "20"), T0);
        draft.ReviseLines(draft.Version, [], [new LineRemovalInput(first.Id)], "SENTETIK", "r", T0, Day);
        draft.Submit(draft.Version, "SENTETIK-writer", T0);
        draft.Reject(draft.Version, "SENTETIK-approver", null, T0);
        Assert.Equal(first.Id, Assert.Single(draft.RemovedLines).Id);

        // A line Rev.1 added and removed again was never approved: it stays passive after the rejection.
        var (approved, _, _) = Approved();
        var added = Line(ProductB, "3");
        approved.ReviseLines(approved.Version, [added], [], "SENTETIK", "r", T0, Day);
        approved.ReviseLines(approved.Version, [], [new LineRemovalInput(added.LineId)], "SENTETIK", "r", T0, Day);
        approved.Submit(approved.Version, "SENTETIK-writer", T0);
        approved.Reject(approved.Version, "SENTETIK-approver", null, T0);
        Assert.Equal(added.LineId, Assert.Single(approved.RemovedLines).Id);
    }

    [Fact]
    public void A_revision_never_writes_more_lines_than_the_rebuild_takes_and_never_passivates_a_line_with_remainder_history()
    {
        // K3 review A P1-1: 2 lines + 499 added would be 501 — refused before anything changes; 498 (500 in all) rebuild fine.
        var (draft, first, _) = Approved();
        var version = draft.Version;
        Assert.Equal(SalesRuleCodes.TooManyLines, CodeOf(() => draft.ReviseLines(version, [.. Enumerable.Range(0, 499).Select(_ => Line(ProductB, "1"))],
            [], "SENTETIK", "r", T0, Day)));
        Assert.Equal((version, 2, 0), (draft.Version, draft.Lines.Count, draft.Revision));
        draft.ReviseLines(version, [.. Enumerable.Range(0, 498).Select(_ => Line(ProductB, "1"))], [new LineRemovalInput(first.Id)], "SENTETIK", "r", T0, Day);
        Assert.Equal((500, 499), (draft.AllLines.Count, draft.Lines.Count));
        Assert.Equal(SalesRuleCodes.TooManyLines, CodeOf(() => draft.ReviseLines(draft.Version, [Line(ProductB, "1")], [], "SENTETIK", "r", T0, Day)));

        // K3 review A P3-1: a line with a remainder-change request (it shipped) is never removed, whatever the owners answered.
        var (other, line, _) = Approved();
        other.RequestRemainderChange(other.Version, line.Id, RemainderChangeKind.Cancel, null, null, "SENTETIK",
            new RemainderFloor(0.5m, 0.5m, 0.5m), "SENTETIK-requester", T0);
        Assert.Equal(SalesRuleCodes.LineRevisionLineShipped,
            CodeOf(() => other.ReviseLines(other.Version, [Line(ProductB)], [new LineRemovalInput(line.Id)], "SENTETIK", "r", T0, Day)));
    }

    [Fact]
    public void An_added_lines_snapshots_are_taken_for_the_revision_day_not_the_orders_business_date()
    {
        // SAT-D212 (EK36): the order's business date is Day; the line is added two days later.
        var (draft, _, _) = Approved();
        var revisionDay = Day.AddDays(2);
        Assert.Equal(SalesRuleCodes.SnapshotDateMismatch,
            CodeOf(() => draft.ReviseLines(draft.Version, [Line(ProductB)], [], "SENTETIK", "r", T0, revisionDay)));

        var later = Line(ProductB, "4");
        later = later with { Product = later.Product with { EffectiveOn = revisionDay } };
        draft.ReviseLines(draft.Version, [later], [], "SENTETIK", "r", T0, revisionDay);
        Assert.Equal(revisionDay, draft.Lines.Single(line => line.Id == later.LineId).Product.EffectiveOn);
        // The existing lines keep their own snapshots (taken for the business date).
        Assert.All(draft.Lines.Where(line => line.Id != later.LineId), line => Assert.Equal(Day, line.Product.EffectiveOn));
    }

    [Fact]
    public void The_line_revision_migration_down_refuses_with_51142_before_it_drops_anything()
    {
        var migration = new AddDraftLineRevisions();
        var guard = Assert.IsType<SqlOperation>(migration.DownOperations[0]);
        Assert.Contains("THROW 51142,", guard.Sql, StringComparison.Ordinal);
        Assert.Contains("[sales].[DraftLines] WHERE [AddedInRevision] IS NOT NULL OR [RemovedInRevision] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
        Assert.All(migration.DownOperations.Skip(1), operation => Assert.IsNotType<SqlOperation>(operation));
        Assert.Equal(4, migration.UpOperations.OfType<AddColumnOperation>().Count(column => column.IsNullable));
        Assert.Contains("OR [ReinstatedInRevision] IS NOT NULL", guard.Sql, StringComparison.Ordinal);
    }
}
