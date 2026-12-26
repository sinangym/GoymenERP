using System.Data.Common;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class ManufacturingCostDifferenceSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Cost_work_pending_list_uses_one_company_bound_scalar_query_and_matches_actual_full_owner_decision()
    {
        await using var run = await Run.StartAsync(); var period = await run.OpenPeriod();
        for (var i = 0; i < 2; i++)
        {
            var native = Source(); await using var seed = run.Scope(); await seed.Store.AcceptAsync(Envelope(native), native);
            Assert.Equal(AccountingApiStatus.Ok, (await seed.Service(Maker).PrepareAsync(Preparation(native.CostDifferenceEventId!.Value, period), "source-seed-" + i)).Status);
        }
        var before = await SafetyCounts(run); var probe = new CostWorkSqlProbe(); await using var scope = new CostApprovalScope(run, extra: probe);
        var source = new AccountingManufacturingCostDifferenceWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, voucherOwners: new SyntheticVoucherOwner());
        var page = await source.ListPendingAsync(CostWorkSqlContext(scope), 1, default);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, page.Outcome); Assert.True(page.HasMore); var listed = Assert.Single(page.Items!);
        // The dates are read first, so that a date whose voucher the ERP does not make leaves before the page is cut.
        Assert.Equal(2, probe.Reads.Count); Assert.Contains("[CompanyId]", probe.Reads[0]); Assert.Contains("DISTINCT", probe.Reads[0]);
        var sql = probe.Reads[1]; Assert.Contains("[CompanyId]", sql); Assert.Contains("[SignedTlDifference]", sql);
        Assert.DoesNotContain("[SourceJson]", sql); Assert.DoesNotContain("[AccountPlanProofJson]", sql); Assert.DoesNotContain("[Reason]", sql);
        var snapshot = (await source.ReadDecisionAsync(CostWorkSqlContext(scope), listed.ItemId, default))!;
        Assert.Equal(JsonSerializer.Serialize(listed, Json), JsonSerializer.Serialize(snapshot.Item, Json)); Assert.Equal("2", snapshot.SourceVersion);
        Assert.True(AccountingManufacturingCostDifferenceDecisionBindingV1.MatchesDecisionProof(snapshot.Item, snapshot.ManufacturingCostDifferenceProof));
        var full = await scope.Service.ReadDecisionAsync(listed.ItemId, _ => Task.CompletedTask);
        Assert.True(AccountingManufacturingCostDifferenceDecisionBindingV1.MatchesDecisionItem(snapshot.Item, full.Resource));
        Assert.Equal(AccountingWorkInboxFence.Link(AccountingManufacturingCostDifferenceWorkInboxSourceV1.WorkDecisionPath, snapshot.Item.ItemId), snapshot.Item.Link);
        Assert.Equal(0, scope.CurrentPlan.Reads); Assert.Equal(0, scope.Currencies.Reads); Assert.Equal(before, await SafetyCounts(run)); scope.AssertClean();
    }

    /// <summary>YOL-D258: Mikro makes the voucher of the production cost difference; the ERP keeps the difference and awaits nothing.</summary>
    [SqlServerFact]
    public async Task A_production_cost_difference_whose_voucher_is_made_in_Mikro_has_no_ERP_journal_and_no_work_item()
    {
        await using var run = await Run.StartAsync(); var id = await SafetyPrepare(run); var before = await SafetyCounts(run);
        await using (var seed = run.Scope()) { var waiting = Source(); await seed.Store.AcceptAsync(Envelope(waiting), waiting); }
        await using var scope = new CostApprovalScope(run);
        var source = new AccountingManufacturingCostDifferenceWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, voucherOwners: scope.Owners);
        Assert.Single((await source.ListPendingAsync(CostWorkSqlContext(scope), 10, default)).Items!);

        foreach (var (holder, mikro, unknown) in new (AccountingVoucherOwnerV1?, bool?, bool?)[]
            { (AccountingVoucherOwnerV1.Unknown, null, true), (null, null, null), (AccountingVoucherOwnerV1.Mikro, true, null) })
        {
            if (holder is { } value) scope.Owners.Kinds["manufacturing-cost"] = value; else scope.Owners.Kinds.Clear();
            Assert.Equal(holder is null ? 1 : 0, (await source.ListPendingAsync(CostWorkSqlContext(scope), 10, default)).Items!.Count);
            var items = (await scope.Service.ListAsync(default)).Resource!.Items;
            Assert.Equal(["AwaitingPreparation", "Prepared"], items.Select(item => item.Status).Order());
            Assert.All(items, item => Assert.Equal((mikro, unknown), (item.MikroOwned, item.OwnerUnknown)));
        }

        Assert.Equal(AccountingVoucherOwnerRulesV1.CostApprovalRefused, (await scope.Approve(id, "mikro")).Code);
        Assert.Equal((before.Journals, before.Deliveries), (await run.Count("accounting.Journals"), await run.Count("accounting.Deliveries")));
        Assert.Equal(0, await run.Count("accounting.PostingExceptions"));
    }

    [SqlServerFact]
    public async Task Cost_work_original_receipt_after_repreparation_uses_N_to_N_plus_one_and_survives_current_plan_change()
    {
        // FNS-D265: this fact proves what the approval does after the General Manager's decision (the later step 52697).
        using var fnsD265GeneralManager = GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
        await using var run = await Run.StartAsync(); var period = await run.OpenPeriod(); var native = Source(); var id = native.CostDifferenceEventId!.Value;
        await using (var seed = run.Scope())
        {
            await seed.Store.AcceptAsync(Envelope(native), native);
            Assert.Equal(AccountingApiStatus.Ok, (await seed.Service(Maker).PrepareAsync(Preparation(id, period), "initial-preparation")).Status);
            var newer = await seed.Service(Maker).PrepareAsync(Preparation(id, period) with { ExpectedVersion = 2 }, "repreparation");
            Assert.Equal(AccountingApiStatus.Ok, newer.Status); Assert.Equal(3L, newer.Resource?.Version);
        }
        await using var scope = new CostApprovalScope(run);
        var source = new AccountingManufacturingCostDifferenceWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, voucherOwners: new SyntheticVoucherOwner());
        var pending = (await source.ReadDecisionAsync(CostWorkSqlContext(scope), id, default))!; Assert.Equal("3", pending.SourceVersion); Assert.True(pending.Pending);
        var first = await scope.Service.ApproveAsync(id, 3, "frozen-native-three"); var receipt = Assert.IsType<ManufacturingCostDifferenceApprovalReceiptV1>(first.Resource?.ApprovalReceipt);
        Assert.Equal(3L, receipt.ExpectedVersion); Assert.Equal(4L, receipt.ResultVersion);
        Assert.Equal(pending.ManufacturingCostDifferenceProof?.SourceFactsDigest, receipt.SourceFactsDigest);
        var counts = await SafetyCounts(run); scope.CurrentPlan.Missing = true; var planReads = scope.CurrentPlan.Reads;
        var terminal = (await source.ReadDecisionAsync(CostWorkSqlContext(scope), id, default))!; Assert.False(terminal.Pending); Assert.Equal("4", terminal.SourceVersion);
        var replay = await scope.Service.ApproveAsync(id, 3, "frozen-native-three"); Assert.True(replay.IsReplay); Assert.Equal(receipt, replay.Resource?.ApprovalReceipt);
        Assert.True(AccountingManufacturingCostDifferenceDecisionBindingV1.MatchesDecisionItem(pending.Item, replay.Resource, replay.Resource?.ApprovalReceipt));
        var wrong = pending.Item with { Rules = [pending.Item.Rules[0] with { Actual = "601" }] };
        Assert.False(AccountingManufacturingCostDifferenceDecisionBindingV1.MatchesDecisionItem(wrong, replay.Resource, replay.Resource?.ApprovalReceipt));
        Assert.Equal(planReads, scope.CurrentPlan.Reads); Assert.Equal(counts, await SafetyCounts(run)); scope.AssertClean();
    }

    // WRK-03: the follow-up cycle reads the same item as the screen list and ends at the stored approval time.
    [SqlServerFact]
    public async Task Cost_work_follow_up_lists_the_screen_item_and_reads_the_stored_approval_time()
    {
        // FNS-D265: this fact proves what the approval does after the General Manager's decision (the later step 52697).
        using var fnsD265GeneralManager = GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
        await using var run = await Run.StartAsync(); var period = await run.OpenPeriod(); var native = Source(); var id = native.CostDifferenceEventId!.Value;
        await using (var seed = run.Scope())
        {
            await seed.Store.AcceptAsync(Envelope(native), native);
            Assert.Equal(AccountingApiStatus.Ok, (await seed.Service(Maker).PrepareAsync(Preparation(id, period), "follow-up-preparation")).Status);
        }
        await using var scope = new CostApprovalScope(run);
        var source = new AccountingManufacturingCostDifferenceWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, voucherOwners: scope.Owners);
        var screen = Assert.Single((await source.ListPendingAsync(CostWorkSqlContext(scope), 10, default)).Items!);
        var followUp = await source.ListPendingForFollowUpAsync(Company, 10, default);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Found, followUp.Outcome); var followed = Assert.Single(followUp.Items!);
        var safe = WorkInboxFollowUpKitV1.NotificationSafe(screen);
        Assert.Equal((safe.ItemId, safe.WaitingSinceUtc, safe.Link, safe.PreparedBy, safe.DocumentLabel, safe.Scope),
            (followed.ItemId, followed.WaitingSinceUtc, followed.Link, followed.PreparedBy, followed.DocumentLabel, followed.Scope));
        Assert.Equal(screen.ExcludedDeciders ?? [], followed.ExcludedDeciders ?? []); Assert.Equal(screen.References, followed.References);
        Assert.Null(Assert.Single(followed.Rules).Actual); Assert.NotNull(Assert.Single(screen.Rules).Actual);
        Assert.Equal(NativeApprovalQueueOutcomeV1.Denied, (await source.ListPendingForFollowUpAsync(Guid.NewGuid(), 10, default)).Outcome);
        Assert.Equal(WorkInboxDecisionAnswerV1.StillPending(), await source.ReadDecisionAsync(Company, id, followed.WaitingSinceUtc, default));
        Assert.Equal(AccountingApiStatus.Ok, (await scope.Service.ApproveAsync(id, 2, "follow-up-approval")).Status);
        var stored = await scope.Db.ManufacturingCostDifferences.AsNoTracking().Where(row => row.CompanyId == Company && row.Id == id)
            .Select(row => row.ApprovedAtUtc).SingleAsync();
        Assert.NotNull(stored);
        Assert.Empty((await source.ListPendingForFollowUpAsync(Company, 10, default)).Items!);
        Assert.Equal(WorkInboxDecisionAnswerV1.Decided(stored.Value.ToUniversalTime(), WorkInboxDecisionsV1.Approved),
            await source.ReadDecisionAsync(Company, id, followed.WaitingSinceUtc, default));
        Assert.Equal(WorkInboxDecisionAnswerV1.Unavailable(), await source.ReadDecisionAsync(Guid.NewGuid(), id, followed.WaitingSinceUtc, default));
    }

    private static WorkInboxSourceContextV1 CostWorkSqlContext(CostApprovalScope scope) => new(Company, Checker.ToString("D"), scope.CorrelationId, null);
    private sealed class CostWorkSqlProbe : DbCommandInterceptor
    {
        public List<string> Reads { get; } = [];
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            if (command.CommandText.Contains("ManufacturingCostDifferences", StringComparison.Ordinal)) Reads.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
