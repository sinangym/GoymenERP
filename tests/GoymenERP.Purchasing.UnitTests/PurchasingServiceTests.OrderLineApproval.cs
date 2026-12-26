using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Purchasing.UnitTests;

/// <summary>
/// AG-031 (ALS-D140, ALS-D141, ALS-D136) through the service: which permission and which person each step needs, the company setting that
/// opens and closes the two ways of approving, and which refusals stay under the key. SENTETIK people, limits and prices.
/// </summary>
public sealed partial class PurchasingServiceTests
{
    private const string DepartmentName = PurchaseOrderLineApprovalPermissionNamesV1.ApproveDepartment;
    private const string InvestmentName = PurchaseOrderLineApprovalPermissionNamesV1.ApproveInvestment;
    private const string DepartmentPerson = "SENTETIK-bolum-sorumlusu";
    private const string GeneralManager = "SENTETIK-genel-mudur";
    private const string SecondManager = "SENTETIK-ikinci-yonetici";
    private static readonly Guid ExpenseCard = Guid.Parse("a0310000-0000-4000-8000-000000000001");
    private static readonly Guid Workshop = Guid.Parse("a0310000-0000-4000-8000-000000000002");

    [Fact]
    public async Task Each_line_is_decided_under_its_own_name_and_the_last_decision_approves_the_order()
    {
        var (world, id, goods, expense) = await MixedLinesAsync();
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Workshop), Metadata("kind"));
        Assert.Equal((Actor, CreatePermission), (world.Store.Envelopes.Last().ActorId, world.Store.Envelopes.Last().PermissionCode));

        var first = await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "goods");
        Assert.Equal(("Draft", ApprovePermission), (first.Detail.Order.Status, world.Store.Envelopes.Last().PermissionCode));
        var waiting = await world.Service().GetOrderLineApprovalsAsync(id);
        Assert.Equal([("Approved", null), ("Waiting", "Owner")], waiting.Lines.Select(line => (line.Status, line.NextStep)));

        var last = await DecideAs(world, DepartmentPerson, id, expense, new("5", "Department", "Owner", true, null), "expense");

        Assert.Equal(("Approved", "6", DepartmentName), (last.Detail.Order.Status, last.Detail.Order.Version, world.Store.Envelopes.Last().PermissionCode));
        Assert.Equal(("purchasing.purchase-order.line-decided.v1", "ApproveLine"), (world.Store.Audits.Last().EventType, world.Store.Audits.Last().Operation));
        var replay = await DecideAs(world, DepartmentPerson, id, expense, new("5", "Department", "Owner", true, null), "expense");
        Assert.True(replay.IsReplay);
        var otherLine = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            DecideAs(world, DepartmentPerson, id, goods, new("5", "Department", "Owner", true, null), "expense"));
        Assert.Equal(PurchasingProblemCodesV1.SameKeyPayloadMismatch, otherLine.Code);
    }

    [Fact]
    public async Task An_investment_above_the_upper_limit_needs_the_general_manager_and_then_the_named_second_manager()
    {
        var (world, id, goods, expense) = await MixedLinesAsync(limits: new(0m, 10m));
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Investment", null), Metadata("kind"));
        await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "goods");
        var investment = new DecidePurchaseOrderLineRequest("5", "Investment", "GeneralManager", true, null);

        var secondAsFirst = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, SecondManager, id, expense, investment, "gm-0"));
        Assert.Equal(403, secondAsFirst.Status);
        var general = await DecideAs(world, GeneralManager, id, expense, investment, "gm-1");
        Assert.Equal(("Draft", InvestmentName), (general.Detail.Order.Status, world.Store.Envelopes.Last().PermissionCode));

        var second = investment with { ExpectedVersion = "6", Step = "SecondManager" };
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, GeneralManager, id, expense, second, "sm-0"))).Status);
        world.LineApprovals!.Policy = world.LineApprovals.Policy with { SecondManagerId = null };
        var undefined = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, SecondManager, id, expense, second, "sm-1"));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApproverUndefined), (undefined.Status, undefined.Code));
        var blocked = (await world.Service().GetOrderLineApprovalsAsync(id)).Lines.Single(line => line.LineId == expense);
        Assert.Equal(("Blocked", "SecondManager", PurchasingProblemCodesV1.OrderLineApproverUndefined), (blocked.Status, blocked.NextStep, blocked.BlockedBy));

        // The setting is corrected: the same key goes through, because its refusal was never recorded.
        world.LineApprovals.Policy = world.LineApprovals.Policy with { SecondManagerId = SecondManager };
        Assert.Equal("Approved", (await DecideAs(world, SecondManager, id, expense, second, "sm-1")).Detail.Order.Status);
    }

    [Fact]
    public async Task Only_the_person_named_for_the_department_decides_its_line_and_an_unnamed_department_cannot_be_chosen()
    {
        var (world, id, _, expense) = await MixedLinesAsync();
        var unnamed = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Guid.NewGuid()), Metadata("unnamed")));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApproverUndefined), (unnamed.Status, unnamed.Code));
        var unchosen = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            DecideAs(world, DepartmentPerson, id, expense, new("3", "Department", "Owner", true, null), "early"));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApprovalKindRequired), (unchosen.Status, unchosen.Code));

        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Workshop), Metadata("kind"));
        var other = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            DecideAs(world, Approver, id, expense, new("4", "Department", "Owner", true, null), "other"));
        Assert.Equal(403, other.Status);
        // The stock approver cannot reach the line by naming it a stock line either.
        var asStock = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            DecideAs(world, Approver, id, expense, new("4", "Stock", "Owner", true, null), "as-stock"));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApprovalStepMismatch), (asStock.Status, asStock.Code));
    }

    [Theory]
    [InlineData("Stock", "Owner", ApprovePermission)]
    [InlineData("Department", "Owner", DepartmentName)]
    [InlineData("Department", "GeneralManager", InvestmentName)]
    [InlineData("Investment", "GeneralManager", InvestmentName)]
    [InlineData("Investment", "SecondManager", InvestmentName)]
    public async Task A_step_is_refused_without_its_permission_before_anything_is_read(string kind, string step, string permission)
    {
        var (world, id, goods, _) = await MixedLinesAsync();
        var (replays, reads) = (world.Store.Replays, world.LineApprovals!.Reads);
        world.Authority.Denied.Add(permission);

        var denied = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Approver, id, goods, new("3", kind, step, true, null), "no"));

        Assert.Equal((403, permission), (denied.Status, world.Authority.LastPermission));
        Assert.Equal((replays, reads), (world.Store.Replays, world.LineApprovals.Reads));
    }

    [Theory]
    [InlineData("Stock", "GeneralManager")]
    [InlineData("Department", "SecondManager")]
    [InlineData("Investment", "Owner")]
    [InlineData("stock", "Owner")]
    [InlineData("1", "Owner")]
    public async Task A_kind_and_step_that_do_not_exist_together_are_a_malformed_request(string kind, string step)
    {
        var (world, id, goods, _) = await MixedLinesAsync();
        Assert.Equal(400, (await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            DecideAs(world, Approver, id, goods, new("3", kind, step, true, null), "bad"))).Status);
    }

    [Fact]
    public async Task While_the_setting_is_on_the_whole_order_is_not_approved_and_while_it_is_off_only_the_whole_order_is()
    {
        var (world, id, goods, expense) = await MixedLinesAsync();
        var whole = await Assert.ThrowsAsync<PurchasingServiceException>(() => world.AsApprover(() =>
            world.Service().ApproveOrderAsync(id, new("3"), Metadata("whole"))));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApprovalRequired), (whole.Status, whole.Code));

        world.LineApprovals!.Policy = PurchaseOrderLineApprovalPolicyV1.Disabled(Company);
        foreach (var refused in new[]
        {
            await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Approver, id, goods, new("3", "Stock", "Owner", true, null), "off")),
            await Assert.ThrowsAsync<PurchasingServiceException>(() => world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Investment", null), Metadata("off-kind"))),
        })
        {
            Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApprovalDisabled), (refused.Status, refused.Code));
        }

        Assert.Empty(world.Store.Refusals);
        var off = await world.Service().GetOrderLineApprovalsAsync(id);
        Assert.Equal((false, null), (off.Enabled, off.Departments));
        // The same key succeeds: the refusal belonged to the setting, not to the order.
        Assert.Equal("Approved", (await world.AsApprover(() => world.Service().ApproveOrderAsync(id, new("3"), Metadata("whole")))).Detail.Order.Status);
    }

    [Fact]
    public async Task An_unreadable_setting_stops_both_ways_and_never_reads_as_off()
    {
        var (world, id, goods, _) = await MixedLinesAsync();
        world.LineApprovals!.Fails = true;
        foreach (var failure in new[]
        {
            await Assert.ThrowsAsync<PurchasingServiceException>(() => world.AsApprover(() => world.Service().ApproveOrderAsync(id, new("3"), Metadata("w")))),
            await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Approver, id, goods, new("3", "Stock", "Owner", true, null), "l")),
        })
        {
            Assert.Equal((503, PurchasingProblemCodesV1.OrderLineApprovalPolicyUnavailable), (failure.Status, failure.Code));
        }
    }

    [Fact]
    public async Task A_setting_changed_during_the_write_or_a_missing_limit_records_nothing()
    {
        var (world, id, goods, expense) = await MixedLinesAsync();
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Workshop), Metadata("kind"));
        var transitions = world.Store.Transitions.Count;
        world.Store.BeforeMutation = () => world.LineApprovals!.Policy = world.LineApprovals.Policy with { Version = 9 };
        var changed = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "c"));
        Assert.Equal((409, PurchasingProblemCodesV1.ConcurrentChange), (changed.Status, changed.Code));

        world.Store.BeforeMutation = null;
        world.LineApprovals!.Policy = world.LineApprovals.Policy with { Limits = null };
        var missing = await Assert.ThrowsAsync<PurchasingServiceException>(() =>
            DecideAs(world, DepartmentPerson, id, expense, new("4", "Department", "Owner", true, null), "m"));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderLineApprovalLimitMissing), (missing.Status, missing.Code));
        Assert.Equal(PurchasingProblemCodesV1.OrderLineApprovalLimitMissing, (await world.Service().GetOrderLineApprovalsAsync(id)).Lines[1].BlockedBy);
        Assert.Equal(transitions, world.Store.Transitions.Count);
        Assert.Empty(world.Store.Refusals);
    }

    [Fact]
    public async Task A_rejection_needs_its_reason_and_when_every_line_is_rejected_the_order_returns_to_its_preparer()
    {
        var (world, id, goods, expense) = await MixedLinesAsync();
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Workshop), Metadata("kind"));
        var blank = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", false, " "), "blank"));
        Assert.Equal((422, PurchasingProblemCodesV1.OrderRejectionReasonRequired), (blank.Status, blank.Code));

        await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", false, "SENTETIK pahalı"), "no-1");
        Assert.Equal("RejectLine", world.Store.Audits.Last().Operation);
        var returned = await DecideAs(world, DepartmentPerson, id, expense, new("5", "Department", "Owner", false, "SENTETIK gerek yok"), "no-2");

        Assert.Equal(("Draft", DepartmentPerson), (returned.Detail.Order.Status, returned.Detail.Rejection!.RejectedBy));
        var again = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Approver, id, goods, new("6", "Stock", "Owner", true, null), "after"));
        Assert.Equal((409, PurchasingProblemCodesV1.OrderRejected), (again.Status, again.Code));
        Assert.Single(world.Store.Refusals);
    }

    [Fact]
    public void The_line_approval_names_and_wire_codes_are_pinned()
    {
        Assert.Equal((ErpPermissions.PurchasingOrderLinesApproveDepartment, ErpPermissions.PurchasingOrderLinesApproveInvestment), (DepartmentName, InvestmentName));
        Assert.Equal([PurchasingProblemCodesV1.OrderSameActor, PurchasingProblemCodesV1.OrderMakerUnknown, PurchasingProblemCodesV1.OrderNotPreparer,
                PurchasingProblemCodesV1.OrderRejectionReasonRequired, PurchasingProblemCodesV1.OrderRejectionReasonTooLong, "purchasing_line_service_started"],
            [PurchasingRuleCodes.OrderSameActor, PurchasingRuleCodes.OrderMakerUnknown, PurchasingRuleCodes.OrderNotPreparer,
                PurchasingRuleCodes.OrderRejectionReasonRequired, PurchasingRuleCodes.OrderRejectionReasonTooLong, PurchasingRuleCodes.LineServiceStarted]);
    }

    [Theory]
    // ALS-D155: who gives the department's approval and, above the limit, the second one.
    [InlineData("two different people", DepartmentPerson, "", DepartmentPerson, GeneralManager)]
    [InlineData("responsible is the general manager", GeneralManager, "", GeneralManager, SecondManager)]
    public async Task A_department_line_above_the_limit_gets_two_different_approvers_whoever_holds_two_duties(string duty, string responsible,
        string alsoManager, string first, string second)
    {
        Assert.NotEmpty(duty);
        var (world, id, goods, expense) = await MixedLinesAsync(limits: new(0m, 10m));
        world.LineApprovals!.Policy = world.LineApprovals.Policy with
        {
            DepartmentResponsibles = new Dictionary<Guid, string> { [Workshop] = responsible }, GeneralManagerIds = [alsoManager.Length > 0 ? alsoManager : GeneralManager],
        };
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Workshop), Metadata("kind"));
        await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "goods");
        var owner = new DecidePurchaseOrderLineRequest("5", "Department", "Owner", true, null);
        foreach (var other in new[] { SecondManager, Approver })
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, other, id, expense, owner, "o-" + other))).Status);
        Assert.NotNull(await Record.ExceptionAsync(() => DecideAs(world, Actor, id, expense, owner, "maker-1")));

        Assert.Equal("Draft", (await DecideAs(world, first, id, expense, owner, "first")).Detail.Order.Status);

        var further = owner with { ExpectedVersion = "6", Step = "GeneralManager" };
        var twice = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, first, id, expense, further, "twice"));
        Assert.Equal((403, "forbidden"), (twice.Status, twice.Code));
        Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, Actor, id, expense, further, "maker-2"))).Status);
        // ALS-D155: holding the investment permission does not make a general manager.
        foreach (var holder in new[] { Approver, second == SecondManager ? DepartmentPerson : SecondManager })
            Assert.Equal(403, (await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, holder, id, expense, further, "g-" + holder))).Status);
        Assert.Equal("Approved", (await DecideAs(world, second, id, expense, further, "second")).Detail.Order.Status);
    }

    [Theory]
    [InlineData("Investment", "GeneralManager", false, false)] // The general manager prepared an investment.
    [InlineData("Investment", "GeneralManager", false, true)]  // Another general manager is left: the line only waits.
    public async Task An_order_the_general_manager_prepared_says_when_nobody_else_can_approve_its_line(string kind, string step, bool responsible, bool third)
    {
        var (world, id, _, expense) = await MixedLinesAsync();
        world.LineApprovals!.Policy = world.LineApprovals.Policy with
        {
            DepartmentResponsibles = new Dictionary<Guid, string> { [Workshop] = responsible ? Actor : DepartmentPerson },
            GeneralManagerIds = third ? [Actor, GeneralManager] : [Actor], InvestmentApproverIds = third ? [Actor, SecondManager, GeneralManager] : [Actor, SecondManager],
        };
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", kind, responsible ? Workshop : null), Metadata("kind"));

        var view = (await world.Service().GetOrderLineApprovalsAsync(id)).Lines[1];
        Assert.Equal(("Waiting", third ? null : PurchasingProblemCodesV1.OrderLineNoOtherApprover), (view.Status, view.BlockedBy));
        foreach (var person in new[] { Actor, SecondManager })
        {
            var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, person, id, expense, new("4", kind, step, true, null), "x-" + person));
            if (!third) Assert.Equal((409, PurchasingProblemCodesV1.OrderLineNoOtherApprover), (refused.Status, refused.Code));
        }

        Assert.Equal(third ? 1 : 0, world.Store.Refusals.Count);
    }

    [Fact]
    public async Task The_read_names_the_departments_and_never_who_is_responsible()
    {
        var (world, id, _, _) = await MixedLinesAsync();
        var second = Guid.NewGuid();
        world.LineApprovals!.Policy = world.LineApprovals.Policy with { DepartmentNames = new Dictionary<Guid, string> { [Workshop] = "SENTETIK Üretim", [second] = "SENTETIK Bakım" } };
        var view = await world.Service().GetOrderLineApprovalsAsync(id);
        Assert.Equal([new(second, "SENTETIK Bakım"), new(Workshop, "SENTETIK Üretim")], view.Departments!);
        Assert.DoesNotContain(DepartmentPerson, System.Text.Json.JsonSerializer.Serialize(view, PurchasingJson.Options), StringComparison.Ordinal);
    }

    private const string OtherManager = "SENTETIK-genel-mudur-2";

    /// <summary>ALS-D160. The line is 50.00 net of VAT. Every person tries every step; only the named one gets through, "" means that the
    /// line waits there. The preparer is <c>Actor</c>.</summary>
    [Theory]
    [InlineData("responsible prepared, below the limit", "50.01", Actor, GeneralManager, SecondManager, GeneralManager)]
    [InlineData("responsible prepared, at the limit", "50", Actor, GeneralManager, SecondManager, GeneralManager)]
    [InlineData("responsible prepared, limit + 0.01", "49.99", Actor, GeneralManager, SecondManager, GeneralManager, SecondManager)]
    [InlineData("responsible prepared, two general managers", "49.99", Actor, OtherManager + "|" + GeneralManager, SecondManager, GeneralManager, SecondManager)]
    [InlineData("responsible prepared and is the second manager", "49.99", Actor, GeneralManager, Actor, GeneralManager, "")]
    [InlineData("general manager prepared, at the limit", "50", DepartmentPerson, Actor, SecondManager, DepartmentPerson)]
    [InlineData("general manager prepared, above the limit", "49.99", DepartmentPerson, Actor, SecondManager, DepartmentPerson, SecondManager)]
    [InlineData("general manager prepared, another general manager is free", "49.99", DepartmentPerson, Actor + "|" + OtherManager, SecondManager, DepartmentPerson, SecondManager)]
    [InlineData("general manager prepared, responsible is the second manager", "49.99", SecondManager, Actor, SecondManager, SecondManager, "")]
    [InlineData("general manager prepared and is the second manager", "49.99", DepartmentPerson, Actor, Actor, DepartmentPerson, "")]
    [InlineData("responsible is the general manager, at the limit", "50", GeneralManager, GeneralManager, SecondManager, GeneralManager)]
    [InlineData("responsible is the general manager, above the limit", "49.99", GeneralManager, GeneralManager, SecondManager, GeneralManager, SecondManager)]
    [InlineData("responsible is the general manager and prepared", "50", Actor, Actor, SecondManager, "")]
    [InlineData("responsible prepared, the second manager is also a general manager", "49.99", Actor, GeneralManager + "|" + SecondManager, SecondManager, GeneralManager, SecondManager)]
    [InlineData("responsible prepared, the second manager is also a general manager, at the limit", "50", Actor, GeneralManager + "|" + SecondManager, SecondManager, SecondManager)]
    [InlineData("responsible prepared, the second manager is the only general manager", "49.99", Actor, SecondManager, SecondManager, "")]
    [InlineData("second manager prepared", "49.99", DepartmentPerson, GeneralManager, Actor, DepartmentPerson, GeneralManager)]
    [InlineData("second manager prepared, responsible is the general manager", "49.99", GeneralManager, GeneralManager, Actor, GeneralManager, "")]
    public async Task A_department_line_gets_exactly_the_approvals_of_the_owners_table(string duty, string limit, string responsible, string managers,
        string second, params string[] approvals)
    {
        Assert.NotEmpty(duty);
        var generalManagers = managers.Split('|');
        var (world, id, goods, expense) = await MixedLinesAsync(new(decimal.Parse(limit, System.Globalization.CultureInfo.InvariantCulture), 5_000m));
        world.LineApprovals!.Policy = world.LineApprovals.Policy with
        {
            SecondManagerId = second, DepartmentResponsibles = new Dictionary<Guid, string> { [Workshop] = responsible },
            GeneralManagerIds = generalManagers, InvestmentApproverIds = [.. generalManagers.Append(second).Distinct()],
        };
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Department", Workshop), Metadata("kind"));
        await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "goods");
        string[] everybody = [Actor, DepartmentPerson, GeneralManager, OtherManager, SecondManager, Approver];

        for (var index = 0; index < approvals.Length; index++)
        {
            var step = new DecidePurchaseOrderLineRequest((5 + index).ToString(System.Globalization.CultureInfo.InvariantCulture), "Department",
                index == 0 ? "Owner" : "GeneralManager", true, null);
            var view = (await world.Service().GetOrderLineApprovalsAsync(id)).Lines[1];
            Assert.Equal(("Waiting", step.Step, approvals[index].Length == 0 ? PurchasingProblemCodesV1.OrderLineNoOtherApprover : null),
                (view.Status, view.NextStep, view.BlockedBy));
            foreach (var person in everybody.Where(item => item != approvals[index] && !(index == 0 && approvals[0].Length > 0 && generalManagers.Length > 1 && generalManagers.Contains(item)
                && !(item == second && approvals.Length > 1))))
            {
                var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, person, id, expense, step, $"no-{index}-{person}"));
                if (approvals[index].Length == 0) Assert.Equal((409, PurchasingProblemCodesV1.OrderLineNoOtherApprover), (refused.Status, refused.Code));
                else Assert.Contains(refused.Status, new[] { 403, 409 });
            }

            var order = (await world.Store.FindOrderAsync(id))!.Order;
            Assert.Equal((5 + index, PurchaseOrderStatus.Draft), (order.Version, order.Status));
            if (approvals[index].Length == 0) return;
            var decided = await DecideAs(world, approvals[index], id, expense, step, $"yes-{index}");
            Assert.Equal(index == approvals.Length - 1 ? "Approved" : "Draft", decided.Detail.Order.Status);
        }
    }

    /// <summary>Above the upper limit the second manager's own step is theirs, so they never take the general manager's.</summary>
    [Theory]
    [InlineData(GeneralManager + "|" + SecondManager, "49.99", false)]
    [InlineData(SecondManager, "49.99", true)]
    public async Task A_second_manager_who_is_also_a_general_manager_never_gives_the_first_of_an_investments_two_approvals(string managers, string upperLimit, bool waits)
    {
        var upper = decimal.Parse(upperLimit, System.Globalization.CultureInfo.InvariantCulture);
        var (world, id, goods, expense) = await MixedLinesAsync(new(1m, upper));
        world.LineApprovals!.Policy = world.LineApprovals.Policy with
        {
            GeneralManagerIds = managers.Split('|'), InvestmentApproverIds = [.. managers.Split('|').Append(SecondManager).Distinct()],
        };
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Investment", null), Metadata("kind"));
        await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "goods");
        var first = new DecidePurchaseOrderLineRequest("5", "Investment", "GeneralManager", true, null);
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, SecondManager, id, expense, first, "second-first"));
        Assert.Equal(waits ? (409, PurchasingProblemCodesV1.OrderLineNoOtherApprover) : (403, "forbidden"), (refused.Status, refused.Code));
        Assert.Equal(waits ? PurchasingProblemCodesV1.OrderLineNoOtherApprover : null, (await world.Service().GetOrderLineApprovalsAsync(id)).Lines[1].BlockedBy);
        if (waits) return;

        Assert.Equal("Draft", (await DecideAs(world, GeneralManager, id, expense, first, "first")).Detail.Order.Status);
        Assert.Equal("Approved", (await DecideAs(world, SecondManager, id, expense,
            first with { ExpectedVersion = "6", Step = "SecondManager" }, "second")).Detail.Order.Status);
    }

    /// <summary>The investment is 50.00: up to the limit, the limit included, one approval is enough and a general manager who is also the
    /// second manager may give it. Being the second manager alone, or having prepared the order, does not allow it.</summary>
    [Theory]
    [InlineData("50.01", GeneralManager + "|" + SecondManager, SecondManager, true)]
    [InlineData("50", SecondManager, SecondManager, true)]
    [InlineData("50", GeneralManager, SecondManager, false)]
    [InlineData("50", GeneralManager + "|" + Actor, Actor, false)]
    public async Task An_investment_up_to_the_limit_is_approved_by_a_general_manager_who_is_also_the_second_manager(string upperLimit, string managers,
        string second, bool allowed)
    {
        var (world, id, goods, expense) = await MixedLinesAsync(new(1m, decimal.Parse(upperLimit, System.Globalization.CultureInfo.InvariantCulture)));
        world.LineApprovals!.Policy = world.LineApprovals.Policy with
        {
            SecondManagerId = second, GeneralManagerIds = managers.Split('|'), InvestmentApproverIds = [.. managers.Split('|').Append(second).Distinct()],
        };
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Investment", null), Metadata("kind"));
        await DecideAs(world, Approver, id, goods, new("4", "Stock", "Owner", true, null), "goods");
        Assert.Null((await world.Service().GetOrderLineApprovalsAsync(id)).Lines[1].BlockedBy);
        var only = new DecidePurchaseOrderLineRequest("5", "Investment", "GeneralManager", true, null);
        if (allowed) Assert.Equal("Approved", (await DecideAs(world, second, id, expense, only, "only")).Detail.Order.Status);
        else Assert.Contains((await Assert.ThrowsAsync<PurchasingServiceException>(() => DecideAs(world, second, id, expense, only, "only"))).Status, new[] { 403, 409 });
    }

    [Fact]
    public async Task The_general_managers_step_waits_until_a_general_manager_is_defined_and_an_id_in_other_letters_is_the_same_person()
    {
        var (world, id, _, expense) = await MixedLinesAsync();
        await world.Service().ClassifyOrderLineAsync(id, expense, new("3", "Investment", null), Metadata("kind"));
        world.LineApprovals!.Policy = world.LineApprovals.Policy with { GeneralManagerIds = [] };
        Assert.Equal(PurchasingProblemCodesV1.OrderLineApproverUndefined, (await world.Service().GetOrderLineApprovalsAsync(id)).Lines[1].BlockedBy);

        var person = Guid.NewGuid();
        Assert.True(PurchaseActor.Same(person.ToString("D"), person.ToString("N").ToUpperInvariant()));
        Assert.False(PurchaseActor.Same(person.ToString("D"), Guid.NewGuid().ToString("D")));
        Assert.False(PurchaseActor.Same("SENTETIK-a", "SENTETIK-A"));
        Assert.False(PurchaseActor.Same(null, null));
    }

    private static async Task<(World World, Guid Order, Guid Goods, Guid Expense)> MixedLinesAsync(PurchaseOrderLineApprovalLimits? limits = null)
    {
        var world = new World
        {
            LineApprovals = new LineApprovalSetting
            {
                Policy = new(Company, 1, true, limits ?? new(1_000m, 5_000m), SecondManager, new Dictionary<Guid, string> { [Workshop] = DepartmentPerson },
                    GeneralManagerIds: [GeneralManager]),
            },
        };
        world.Products.ServiceProduct = ExpenseCard;
        var request = PricedOrderOf("10", new PurchaseOrderLinePriceRequest("5"));
        var created = await world.Service().CreateOrderAsync(request with
        {
            Lines = [request.Lines[0], request.Lines[0] with { LineId = Guid.NewGuid(), ProductId = ExpenseCard,
                UnitId = SettingsUnitIdentitiesV1.Piece }],
        }, Metadata("mixed-create"));
        Assert.Equal("3", created.Detail.Order.Version);
        return (world, created.Detail.Order.Id, created.Detail.Lines[0].LineId, created.Detail.Lines[1].LineId);
    }

    private static async Task<PurchaseOrderResponse> DecideAs(World world, string actor, Guid order, Guid line, DecidePurchaseOrderLineRequest request, string key)
    {
        world.User.CurrentActor = actor;
        try { return await world.Service().DecideOrderLineAsync(order, line, request, Metadata(key)); }
        finally { world.User.CurrentActor = Actor; }
    }

    private sealed class LineApprovalSetting : IPurchaseOrderLineApprovalPolicyPortV1
    {
        public required PurchaseOrderLineApprovalPolicyV1 Policy { get; set; }
        public bool Fails { get; set; }
        public int Reads { get; private set; }

        public Task<PurchaseOrderLineApprovalPolicyV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
        {
            Reads++;
            return Fails ? Task.FromException<PurchaseOrderLineApprovalPolicyV1>(new InvalidOperationException("synthetic outage")) : Task.FromResult(Policy);
        }
    }
}
