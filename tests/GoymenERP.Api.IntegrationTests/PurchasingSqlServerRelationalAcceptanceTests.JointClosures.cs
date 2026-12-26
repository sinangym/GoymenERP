using System.Data;
using System.Data.Common;
using System.Globalization;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using GoymenERP.Modules.Purchasing.Domain.Services;
using GoymenERP.Modules.Purchasing.Infrastructure;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// ALS-D167 on real SQL: the undelivered goods of an order and the undone work bought for them close together, each by its own remainder.
/// Inventory's answer about goods at the subcontractor is a fake here; the host connects the real one.
/// </summary>
public sealed partial class PurchasingSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Six_of_ten_sheets_received_and_four_slit_closes_four_and_six_and_the_slit_part_is_still_invoiced()
    {
        await using var run = await Run.StartAsync();
        var (f, acceptance, accepted) = await SixReceivedFourSlitAsync(run, otherSheet: 5m);
        var (goods, other) = (f.Parent.Order.Lines[0].Id, f.Parent.Order.Lines[1].Id);
        var stock = await StockAsync(run); var materials = new UnreturnedMaterials();
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        Assert.Equal((true, true, false), (view.IsJoint, view.CanRequest, view.IsSuggested));
        Assert.Equal([("10", "6", "4"), ("5", "0", "5")], view.Goods.Select(line => (line.Ordered, line.Accepted, line.Remaining)));
        Assert.Equal(("10", "4", "6"), Assert.Single(view.Services.Select(line => (line.Ordered, line.Accepted, line.Remaining))));

        var asked = await RequestAsync(run, f, view, "joint-ask", goods, materials);
        var item = Assert.Single(asked.Order.Closures);
        Assert.Equal(("Requested", "4", "6", false, true), (item.State, item.Goods!.Closing, Assert.Single(item.Services).Closing, item.CanApprove, item.CanRefuse));
        Assert.Equal([10m, 5m], (await OrderAsync(run, f)).Lines.Select(line => line.RemainingQuantity.Value + line.AcceptedQuantity.Value));

        var done = await DecideAsync(run, f, asked.ClosureId, "joint-yes", OrderApprover, materials);

        Assert.Equal("Approved", Assert.Single(done.Order.Closures).State);
        Assert.Contains(true, materials.InTransaction);
        var order = await OrderAsync(run, f);
        var (closed, untouched) = (order.Lines.Single(line => line.Id == goods), order.Lines.Single(line => line.Id == other));
        Assert.Equal((true, 6m, false, 5m), (closed.IsClosed, closed.AcceptedQuantity.Value, untouched.IsClosed, untouched.RemainingQuantity.Value));
        var work = await ServiceAsync(run, f);
        Assert.Equal((4L, 4m, 6m, false), (work.Version, work.Lines[0].AcceptedQuantity, work.Lines[0].ClosedQuantity, work.IsOpen));
        Assert.Equal(PurchaseOrderStatus.Approved, order.Status);
        Assert.Equal(stock, await StockAsync(run));

        // The document stays approved: the four that were slit are invoiced after the closure.
        Assert.Equal(PurchaseOrderAdvanceStateV1.Open, await AdvanceStateAsync(run, f.Service.OrderId));
        await InvoiceSlitAsync(run, accepted, acceptance);
        Assert.Equal((PurchaseOrderAdvanceStateV1.FullyInvoiced, PurchaseOrderAdvanceStateV1.Open),
            (await AdvanceStateAsync(run, f.Service.OrderId), await AdvanceStateAsync(run, f.Parent.Order.Id)));

        // What was given up is not delivered any more, on either side; the independent sheet still is.
        await Assert.ThrowsAsync<PurchaseAcceptanceParticipantException>(() => ReceiveAsync(run, f, "joint-late-sheet", goods, "1", order.Version));
        await using (var child = ServiceScope(run, CompanyA))
            Assert.Equal((409, PurchaseServiceOrder.AcceptanceExceeded), (await child.Store.WriteAsync(f.Service.OrderId, PurchaseServiceOrderCommandsV1.Accept,
                run.Envelope("joint-late-slit"), Hash("joint-late-slit"), "SENTETIK dilme", (old, _) => Task.FromResult(PurchaseServiceOrder.Accept(old!, 4,
                    Guid.NewGuid(), f.Service.Lines[0].LineId, 1m, Day, run.Actor, "SENTETIK dilme", DateTimeOffset.UtcNow)),
                _ => Task.CompletedTask, default))!.Refusal is { } late ? (late.Status, late.Code) : default);
        Assert.Equal(4L, (await ServiceAsync(run, f)).Version);
        _ = await ReceiveAsync(run, f, "joint-other-sheet", other, "2", order.Version);
        Assert.Equal(3m, (await OrderAsync(run, f)).Lines.Single(line => line.Id == other).RemainingQuantity.Value);

        var replay = await DecideAsync(run, f, asked.ClosureId, "joint-yes", OrderApprover, materials);
        Assert.True(replay.IsReplay); Assert.Equal(2, await StepsAsync(run, f));
        await RefusedAsync(409, PurchaseJointClosure.NotPending, () => DecideAsync(run, f, asked.ClosureId, "joint-yes-2", OrderApprover, materials));
        Assert.Equal(404, (await Assert.ThrowsAsync<PurchasingServiceException>(() => JointAsync(run, run.Actor, materials,
            service => service.GetJointClosureAsync(f.Parent.Order.Id), CompanyB))).Status);
    }

    [SqlServerFact]
    public async Task One_side_of_a_joint_order_closes_only_with_the_statement_that_nothing_is_linked()
    {
        await using var run = await Run.StartAsync();
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var materials = new UnreturnedMaterials();
        var goods = f.Parent.Order.Lines[0].Id;
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        Assert.True(view.IsSuggested);
        await RefusedAsync(409, PurchaseJointClosure.OtherSideOpen, () => RequestAsync(run, f, view, "side-goods", goods, materials, services: false));
        await RefusedAsync(409, PurchaseJointClosure.OtherSideOpen, () => RequestAsync(run, f, view, "side-work", null, materials));
        await RefusedAsync(422, PurchaseJointClosure.NothingSelected, () => RequestAsync(run, f, view, "side-none", null, materials, services: false, noLink: true));
        await RefusedAsync(409, PurchaseJointClosure.LineNotOpen, () => RequestAsync(run, f, view, "side-foreign", Guid.NewGuid(), materials));
        Assert.Equal(0, await StepsAsync(run, f));

        // The plain command would close one side without a word.
        var plain = await Assert.ThrowsAsync<PurchasingServiceException>(() => JointAsync(run, run.Actor, materials, service =>
            ((PurchasingService)service).CloseOrderLineAsync(f.Parent.Order.Id, goods, new(view.OrderVersion, "SENTETIK"), Meta(run, "side-plain"))));
        Assert.Equal((409, PurchaseJointClosure.Required), (plain.Status, plain.Code));

        // Only the slitting is given up: the order's own version does not move and the sheets stay expected.
        var asked = await RequestAsync(run, f, view, "side-work-only", null, materials, noLink: true);
        Assert.True(Assert.Single(asked.Order.Closures).NoLinkedLine);
        await RefusedAsync(409, PurchaseJointClosure.AlreadyPending, () => RequestAsync(run, f, view, "side-second", goods, materials));
        _ = await DecideAsync(run, f, asked.ClosureId, "side-work-yes", OrderApprover, materials);
        var order = await OrderAsync(run, f);
        Assert.Equal((view.OrderVersion, false, 4m), (order.Version.ToString(CultureInfo.InvariantCulture), order.Lines[0].IsClosed, order.Lines[0].RemainingQuantity.Value));
        Assert.Equal(6m, (await ServiceAsync(run, f)).Lines[0].ClosedQuantity);

        // With nothing left to slit, the sheets have no other side to name; goods at a subcontractor do not matter to them.
        materials.Outcome = PurchaseUnreturnedMaterialOutcomeV1.Found;
        var second = await RequestAsync(run, f, asked.Order, "side-goods-only", goods, materials, services: false);
        _ = await DecideAsync(run, f, second.ClosureId, "side-goods-yes", OrderApprover, materials);
        Assert.True((await OrderAsync(run, f)).Lines[0].IsClosed);
        var reopen = await Assert.ThrowsAsync<PurchasingServiceException>(async () => await JointAsync(run, run.Actor, materials, async service =>
            await ((PurchasingService)service).ReopenOrderLineAsync(f.Parent.Order.Id, goods,
                new((await OrderAsync(run, f)).Version.ToString(CultureInfo.InvariantCulture), "SENTETIK"), Meta(run, "side-reopen"))));
        Assert.Equal((409, PurchaseJointClosure.NotReopened), (reopen.Status, reopen.Code));
    }

    [SqlServerFact]
    public async Task Goods_at_the_subcontractor_or_an_unknown_answer_keep_both_sides_open()
    {
        await using var run = await Run.StartAsync();
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var materials = new UnreturnedMaterials(); var goods = f.Parent.Order.Lines[0].Id;
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        materials.Outcome = PurchaseUnreturnedMaterialOutcomeV1.Found;
        await RefusedAsync(409, PurchaseJointClosure.MaterialUnreturned, () => RequestAsync(run, f, view, "material-1", goods, materials));
        materials.Outcome = PurchaseUnreturnedMaterialOutcomeV1.Unavailable;
        await RefusedAsync(503, PurchaseJointClosure.MaterialUnknown, () => RequestAsync(run, f, view, "material-1", goods, materials));
        await RefusedAsync(503, PurchaseJointClosure.MaterialUnknown, () => RequestAsync(run, f, view, "material-1", goods, null));
        materials.Fails = true;
        await RefusedAsync(503, PurchaseJointClosure.MaterialUnknown, () => RequestAsync(run, f, view, "material-1", goods, materials));
        Assert.Equal(0, await StepsAsync(run, f));

        // The refusal was not stored under the key: with the goods back the same request passes.
        materials.Fails = false; materials.Outcome = PurchaseUnreturnedMaterialOutcomeV1.None;
        var asked = await RequestAsync(run, f, view, "material-1", goods, materials);
        materials.Outcome = PurchaseUnreturnedMaterialOutcomeV1.Found;
        var shown = Assert.Single((await JointAsync(run, OrderApprover, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id))).ServiceOrders);
        Assert.Equal(("Found", "OnTheWayBack", "SENTETIK-BOBIN", "2000", true),
            (shown.MaterialState, shown.Materials[0].Place, shown.Materials[0].LabelCode, shown.Materials[0].QuantityKg, shown.Materials[0].SharedWithOtherSource));
        await RefusedAsync(409, PurchaseJointClosure.MaterialUnreturned, () => DecideAsync(run, f, asked.ClosureId, "material-yes", OrderApprover, materials));
        await NothingClosedAsync(run, f, steps: 1);
        materials.Outcome = PurchaseUnreturnedMaterialOutcomeV1.None;
        _ = await DecideAsync(run, f, asked.ClosureId, "material-yes", OrderApprover, materials);
        Assert.True((await OrderAsync(run, f)).Lines[0].IsClosed);
    }

    [SqlServerFact]
    public async Task A_changed_balance_or_the_same_person_or_a_failed_step_closes_neither_side()
    {
        await using var run = await Run.StartAsync();
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var materials = new UnreturnedMaterials(); var goods = f.Parent.Order.Lines[0].Id;
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        await RefusedAsync(409, PurchasingProblemCodesV1.VersionConflict, () => RequestAsync(run, f, view with { OrderVersion = "4" }, "change-stale", goods, materials));
        // The service document is held to the version the person saw, and it has to be named.
        var staleService = view with { ServiceOrders = [.. view.ServiceOrders.Select(item => item with { Version = "99" })] };
        await RefusedAsync(409, PurchasingProblemCodesV1.VersionConflict, () => RequestAsync(run, f, staleService, "change-stale-service", goods, materials));
        await RefusedAsync(409, PurchasingProblemCodesV1.VersionConflict,
            () => RequestAsync(run, f, view with { ServiceOrders = [] }, "change-unnamed-service", goods, materials));
        Assert.Equal(0, await StepsAsync(run, f));
        var asked = await RequestAsync(run, f, view, "change-ask", goods, materials);
        await RefusedAsync(409, PurchaseJointClosure.SamePerson, () => DecideAsync(run, f, asked.ClosureId, "change-self", run.Actor, materials));
        await NothingClosedAsync(run, f, steps: 1);

        // The database refuses the same person by itself.
        var direct = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync("""
            INSERT INTO purchasing.OrderJointClosureSteps (CompanyId, ClosureId, StepNo, OrderId, Kind, PlanJson, Reason, RequestedBy, ActorId, RecordedAtUtc, CorrelationId, IdempotencyKeyHash, RequestHash)
            SELECT CompanyId, ClosureId, 2, OrderId, 2, NULL, NULL, ActorId, ActorId, RecordedAtUtc, CorrelationId, REPLICATE('A', 64), RequestHash FROM purchasing.OrderJointClosureSteps
            """));
        Assert.Contains("CK_OrderJointClosureSteps_Step", direct.Message, StringComparison.Ordinal);

        // The last write of the closure fails after the order and the service document were staged.
        await run.ExecuteAsync("ALTER TABLE purchasing.OrderJointClosureSteps ADD CONSTRAINT CK_SENTETIK_NoApproval CHECK (Kind <> 2)");
        await Assert.ThrowsAnyAsync<Exception>(() => DecideAsync(run, f, asked.ClosureId, "change-half", OrderApprover, materials));
        await run.ExecuteAsync("ALTER TABLE purchasing.OrderJointClosureSteps DROP CONSTRAINT CK_SENTETIK_NoApproval");
        await NothingClosedAsync(run, f, steps: 1);

        _ = await SlitAsync(run, f, "change-slit", 1m, 3);
        var seen = Assert.Single((await JointAsync(run, OrderApprover, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id))).Closures);
        Assert.Equal((true, false, true), (seen.BalanceChanged, seen.CanApprove, seen.CanRefuse));
        await RefusedAsync(409, PurchaseJointClosure.BalanceChanged, () => DecideAsync(run, f, asked.ClosureId, "change-yes", OrderApprover, materials));
        Assert.False((await OrderAsync(run, f)).Lines[0].IsClosed);

        // The requester takes the old proposal back and asks again with what the lines say now.
        var refused = await JointAsync(run, run.Actor, materials, service => service.DecideJointClosureAsync(f.Parent.Order.Id, asked.ClosureId,
            new(false, "SENTETIK miktar değişti"), Meta(run, "change-withdraw")));
        Assert.Equal("Refused", Assert.Single(refused.Order.Closures).State);
        var again = await RequestAsync(run, f, refused.Order, "change-again", goods, materials);
        _ = await DecideAsync(run, f, again.ClosureId, "change-again-yes", OrderApprover, materials);
        Assert.Equal(5m, (await ServiceAsync(run, f)).Lines[0].ClosedQuantity);
    }

    [SqlServerFact]
    public async Task The_joint_closure_migrations_Down_passes_without_steps_and_refuses_while_a_step_exists()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddOrderJointClosures().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        var (f, _, _) = await SixReceivedFourSlitAsync(run); var materials = new UnreturnedMaterials();
        var view = await JointAsync(run, run.Actor, materials, service => service.GetJointClosureAsync(f.Parent.Order.Id));
        _ = await RequestAsync(run, f, view, "down-ask", f.Parent.Order.Lines[0].Id, materials);
        Assert.Equal(52763, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Equal(1, await StepsAsync(run, f));
    }

    [SqlServerFact]
    public async Task A_refused_service_line_does_not_keep_the_advance_open_after_the_kept_line_is_invoiced()
    {
        await using var run = await Run.StartAsync();
        var draft = ServiceDraft(run); var four = draft.Lines[0] with { Quantity = 4m };
        var f = await MixedLineSourcesAsync(run, draft with { Lines = [four, four with { LineId = Guid.NewGuid() }] });
        var (order, goods, kept, refused) = (f.Parent.Order.Id, f.Parent.Order.Lines[0].Id, f.Service.Lines[0].LineId, f.Service.Lines[1].LineId);
        await ClassifyAsync(run, "advance-kind-1", order, kept); await ClassifyAsync(run, "advance-kind-2", order, refused);
        await DecideAsync(run, "advance-goods", order, goods, OrderApprover, approved: true);
        await DecideAsync(run, "advance-kept", order, kept, LineDepartmentApprover, approved: true);
        await DecideAsync(run, "advance-refused", order, refused, LineDepartmentApprover, approved: false);
        await CompleteAsync(run, f, "advance-complete", 8);
        var (acceptance, accepted) = await SlitAsync(run, f, "advance-slit", 4m, 2);
        Assert.Equal(PurchaseOrderAdvanceStateV1.Open, await AdvanceStateAsync(run, f.Service.OrderId));
        await InvoiceSlitAsync(run, accepted, acceptance);
        Assert.Equal(PurchaseOrderAdvanceStateV1.FullyInvoiced, await AdvanceStateAsync(run, f.Service.OrderId));
    }

    /// <summary>The invoice of the four that were done, matched without a difference and finalised.</summary>
    private static async Task InvoiceSlitAsync(Run run, PurchaseServiceOrderState accepted, Guid acceptance)
    {
        var invoice = ServiceInvoice(run, accepted);
        await using var scope = run.Store(CompanyA);
        await ((IPurchasingIncomingInvoiceStoreV1)scope.Store).RecordIncomingInvoiceAsync(invoice, run.Envelope("joint-invoice"), Hash("joint-invoice"), _ => Task.CompletedTask);
        var workflow = InvoiceWorkflow(run, scope, new(_ => Task.CompletedTask), InvoiceMatchSource(scope, new()));
        var matched = await workflow.MatchAsync(invoice.Id, new("1", [new(invoice.Lines[0].Id, accepted.OrderId, acceptance, "4")]),
            new("SENTETIK-joint-match", run.Correlation, null, AcceptanceTime));
        Assert.Equal((PurchaseIncomingInvoiceStatus.Matched, 0), (matched.Invoice.Status, matched.Invoice.Restore().Variances.Count));
        var final = await workflow.FinalizeAsync(invoice.Id, new("2"), new("SENTETIK-joint-final", run.Correlation, null, AcceptanceTime));
        Assert.Equal(PurchaseIncomingInvoiceStatus.FinanceAccepted, final.Invoice.Status);
    }

    private static async Task<PurchaseOrderAdvanceStateV1> AdvanceStateAsync(Run run, Guid orderId)
    {
        await using var context = AdvanceContext(run, CompanyA, out var company);
        return (await new PurchaseOrderAdvanceReadPort(context, company).ReadAsync(CompanyA, orderId)).Order!.State;
    }

    /// <summary>10 of sheet and 10 of slitting on one approved order; 6 received, 4 of them slit.</summary>
    private static async Task<(MembershipSources Sources, Guid ServiceAcceptance, PurchaseServiceOrderState Accepted)> SixReceivedFourSlitAsync(Run run, decimal? otherSheet = null)
    {
        var f = await MembershipSourcesAsync(run, CompanyA, functionalCurrency: true, quantity: 10m, otherGoods: otherSheet);
        var version = f.Parent.Order.Version;
        await using (var bind = MixedApprovalScope(run))
            _ = await AdmitMembership(bind, f, AdmissionRequest(f) with { ExpectedVersion = version.ToString(CultureInfo.InvariantCulture) }, AdmissionEnvelope(run, "joint-bind"));
        await using (var approve = MixedApprovalScope(run))
            _ = await MixedApprove(approve, f, MixedRequest(f) with { ExpectedVersion = (version + 1).ToString(CultureInfo.InvariantCulture) },
                run.Envelope("joint-approve", actor: OrderApprover));
        _ = await ReceiveAsync(run, f, "joint-goods", f.Parent.Order.Lines[0].Id, "6", version + 2);
        var (id, accepted) = await SlitAsync(run, f, "joint-slit", 4m, 2);
        return (f, id, accepted);
    }

    private static Task<PurchaseAcceptanceStageResultV1> ReceiveAsync(Run run, MembershipSources f, string key, Guid line, string quantity, long version) =>
        StageAndCommitAsync(run, CompanyA, MixedGoodsRequest(f, Guid.NewGuid(), version.ToString(CultureInfo.InvariantCulture)) with
        { PurchaseOrderLineId = line, AcceptedQuantity = quantity }, Envelope(key, key));

    private static async Task<(Guid Id, PurchaseServiceOrderState Order)> SlitAsync(Run run, MembershipSources f, string key, decimal quantity, long version)
    {
        var id = Guid.NewGuid();
        await using var child = ServiceScope(run, CompanyA);
        return (id, (await child.Store.WriteAsync(f.Service.OrderId, PurchaseServiceOrderCommandsV1.Accept, run.Envelope(key), Hash(key), "SENTETIK dilme",
            (old, _) => Task.FromResult(PurchaseServiceOrder.Accept(old!, version, id, f.Service.Lines[0].LineId, quantity, Day, run.Actor, "SENTETIK dilme", DateTimeOffset.UtcNow)),
            _ => Task.CompletedTask, default))!.Order!);
    }

    private static PurchasingCommandMetadata Meta(Run run, string key) => new(key, run.Correlation, null, DateTimeOffset.UtcNow);

    private static Task<PurchaseJointClosureResponseV1> RequestAsync(Run run, MembershipSources f, PurchaseJointClosureViewV1 seen, string key, Guid? goods,
        UnreturnedMaterials? materials, bool services = true, bool noLink = false) => JointAsync(run, run.Actor, materials, service =>
        service.RequestJointClosureAsync(f.Parent.Order.Id, new(seen.OrderVersion, goods,
            services ? [.. seen.ServiceOrders.Select(item => new PurchaseJointClosureServiceVersionV1(item.ServiceOrderId, item.Version))] : [],
            services ? [.. seen.Services.Select(line => line.LineId)] : [], noLink, "SENTETIK kalan gelmeyecek"), Meta(run, key)));

    private static Task<PurchaseJointClosureResponseV1> DecideAsync(Run run, MembershipSources f, Guid closure, string key, string actor, UnreturnedMaterials materials) =>
        JointAsync(run, actor, materials, service => service.DecideJointClosureAsync(f.Parent.Order.Id, closure, new(true, null), Meta(run, key)));

    private static async Task RefusedAsync(int status, string code, Func<Task> act)
    {
        var refused = await Assert.ThrowsAsync<PurchasingServiceException>(act);
        Assert.Equal((status, code), (refused.Status, refused.Code));
    }

    private static async Task NothingClosedAsync(Run run, MembershipSources f, int steps)
    {
        Assert.All((await OrderAsync(run, f)).Lines, line => Assert.False(line.IsClosed));
        Assert.All((await ServiceAsync(run, f)).Lines, line => Assert.Equal(0m, line.ClosedQuantity));
        Assert.Equal(steps, await StepsAsync(run, f));
    }

    private static async Task<PurchaseOrder> OrderAsync(Run run, MembershipSources f)
    {
        await using var scope = MixedApprovalScope(run);
        return (await scope.Store.FindOrderAsync(f.Parent.Order.Id))!.Order;
    }

    private static async Task<PurchaseServiceOrderState> ServiceAsync(Run run, MembershipSources f)
    {
        await using var scope = ServiceScope(run, CompanyA);
        return (await scope.Store.ReadAsync(f.Service.OrderId, default))!;
    }

    private static Task<int> StepsAsync(Run run, MembershipSources f) =>
        run.ScalarAsync<int>("SELECT COUNT(*) FROM purchasing.OrderJointClosureSteps WHERE OrderId = @id", ("@id", f.Parent.Order.Id));

    private static Task<int> StockAsync(Run run) => run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements");

    private static async Task<T> JointAsync<T>(Run run, string actor, UnreturnedMaterials? materials, Func<IPurchaseJointClosureServiceV1, Task<T>> call, Guid? company = null)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope(); var services = scope.ServiceProvider;
        var context = services.GetRequiredService<ICompanyContext>(); context.Set(company ?? CompanyA);
        var correlation = services.GetRequiredService<ICorrelationContext>(); correlation.Set(run.Correlation, null, SourceChannels.Web, "127.0.0.1", "SENTETIK-agent");
        return await call(new PurchasingService(context, new NumberTestUser { UserId = actor }, new NumberTestAuthority(), correlation,
            services.GetRequiredService<IPurchasingPartyAccountPortV1>(), null, services.GetRequiredService<PurchaseUnitVerifier>(),
            services.GetRequiredService<IPurchasingStore>(), new PurchasingServiceBindings(), TimeProvider.System, unreturnedMaterials: materials));
    }

    private sealed class UnreturnedMaterials : IPurchaseUnreturnedMaterialReadPortV1
    {
        public PurchaseUnreturnedMaterialOutcomeV1 Outcome { get; set; } = PurchaseUnreturnedMaterialOutcomeV1.None;
        public bool Fails { get; set; }
        public List<bool> InTransaction { get; } = [];

        public Task<PurchaseUnreturnedMaterialAnswerV1> ReadAsync(Guid companyId, Guid serviceOrderId, IDbTransaction? transaction, CancellationToken cancellationToken = default)
        {
            Assert.Equal(CompanyA, companyId);
            InTransaction.Add(transaction is DbTransaction { Connection: not null });
            if (Fails) throw new InvalidOperationException("SENTETIK");
            return Task.FromResult(new PurchaseUnreturnedMaterialAnswerV1(Outcome, serviceOrderId, Outcome == PurchaseUnreturnedMaterialOutcomeV1.Found
                ? [new(Guid.NewGuid(), Guid.NewGuid(), PurchaseUnreturnedMaterialPlaceV1.OnTheWayBack, Guid.NewGuid(), "SENTETIK-BOBIN", Product, "2000", SharedWithOtherSource: true)] : null));
        }
    }
}
