using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.WorkInbox;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    // YOL-D258: the cost stays visible while the ERP does not own its voucher; no journal is made and nobody is asked for an approval.
    [SqlServerFact]
    public async Task Inventory_cost_voucher_waits_until_the_ERP_owns_it_and_the_same_key_then_posts_once()
    {
        foreach (var purchase in new[] { false, true })
        {
            await using var run = await Run.Start(); var setup = await InventoryApprovalPrepare(run, purchase); var before = await InventoryApprovalCounts(run);
            await using var owner = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles);
            var fence = new AccountingWorkInboxFence(owner.Company, owner.User, owner.Authority);
            var context = new WorkInboxSourceContextV1(owner.Company.CompanyId, owner.User.UserId, owner.CorrelationId, null);
            IWorkInboxSourceV1 source = purchase ? new AccountingPurchaseCostDifferenceWorkInboxSourceV1(owner.Db, fence, owner.Service, owner.Owners)
                : new AccountingInvoicedShipmentCostWorkInboxSourceV1(owner.Db, fence, owner.Service, owner.Owners);
            foreach (var hold in new[] { "mikro", "unknown", "unreadable" })
            {
                owner.Owners.Unreadable = hold == "unreadable";
                owner.Owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = hold == "mikro" ? AccountingVoucherOwnerV1.Mikro : AccountingVoucherOwnerV1.Unknown;
                var refused = await owner.Approve(setup.Id, setup.Kind, "owner"); owner.AssertClean();
                Assert.Equal(AccountingApiStatus.Unprocessable, refused.Status); Assert.Equal(AccountingVoucherOwnerRulesV1.CostApprovalRefused, refused.Code);
                Assert.Equal(before, await InventoryApprovalCounts(run));
                var hidden = await source.ListPendingAsync(context, 10, default);
                Assert.Equal(NativeApprovalQueueOutcomeV1.Found, hidden.Outcome); Assert.Empty(hidden.Items!);
                Assert.False((await ((IWorkApprovalDecisionSourceV1)source).ReadDecisionAsync(context, setup.Id, default))!.Pending);
            }

            owner.Owners.Unreadable = false; owner.Owners.Kinds.Clear();
            Assert.Equal(setup.Id, Assert.Single((await source.ListPendingAsync(context, 10, default)).Items!).ItemId);
            Assert.True((await ((IWorkApprovalDecisionSourceV1)source).ReadDecisionAsync(context, setup.Id, default))!.Pending);
            var posted = await owner.Approve(setup.Id, setup.Kind, "owner"); Assert.Equal("Posted", posted.Resource?.Status);
            Assert.True((await owner.Approve(setup.Id, setup.Kind, "owner")).IsReplay);
            Assert.Equal(before.Journals + 1, (await InventoryApprovalCounts(run)).Journals);
        }
    }

    [SqlServerFact]
    public async Task Invoice_line_COGS_correction_asks_for_the_owner_before_the_General_Manager_even_when_no_cost_is_posted()
    {
        await using (var run = await Run.Start())
        {
            var id = await CogsSafetyPrepare(run); var before = await CogsCountsOf(run); await using var scope = new CogsApprovalScope(run);
            var source = new AccountingInvoiceLineCogsCorrectionWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, scope.Owners);
            var context = new WorkInboxSourceContextV1(Company, scope.User.UserId, scope.CorrelationId, null);
            foreach (var hold in new[] { AccountingVoucherOwnerV1.Mikro, AccountingVoucherOwnerV1.Unknown })
            {
                scope.Owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = hold;
                var refused = await scope.Approve(id, "owner"); scope.AssertClean();
                Assert.Equal(AccountingApiStatus.Unprocessable, refused.Status); Assert.Equal(AccountingVoucherOwnerRulesV1.CostApprovalRefused, refused.Code);
                Assert.Equal(before, await CogsCountsOf(run)); Assert.False((await source.ReadDecisionAsync(context, id, default))!.Pending);
                Assert.Empty((await source.ListPendingAsync(context, 10, default)).Items!);
            }

            scope.Owners.Kinds.Clear(); Assert.Equal(id, Assert.Single((await source.ListPendingAsync(context, 10, default)).Items!).ItemId);
            Assert.True((await source.ReadDecisionAsync(context, id, default))!.Pending);
            var held = await scope.Approve(id, "owner"); scope.AssertClean();
            Assert.Equal((AccountingApiStatus.Unprocessable, AccountingErrorCodes.CostCorrectionGeneralManagerPending), (held.Status, held.Code));
            Assert.Equal(before, await CogsCountsOf(run));
            using var generalManager = GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
            Assert.Equal(AccountingApiStatus.Ok, (await scope.Approve(id, "owner")).Status);
            Assert.Equal(before.Journals + 2, (await CogsCountsOf(run)).Journals);
        }

        await using (var run = await Run.Start())
        {
            // No cost of this line is posted. The owner is asked all the same, so the choice never waits for a General Manager in vain.
            var facts = run.Source.Facts; var period = await run.Period(); Guid id;
            await using (var setup = run.Open()) id = (await setup.Store.PrepareAsync(facts, Request(facts, period), Maker, Fence, Metadata(Maker))).ProposalId;
            await using var scope = new CogsApprovalScope(run);
            var source = new AccountingInvoiceLineCogsCorrectionWorkInboxSourceV1(scope.Db, new(scope.Company, scope.User, scope.Authority), scope.Service, scope.Owners);
            var context = new WorkInboxSourceContextV1(Company, scope.User.UserId, scope.CorrelationId, null);
            foreach (var hold in new[] { AccountingVoucherOwnerV1.Mikro, AccountingVoucherOwnerV1.Unknown })
            {
                scope.Owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = hold;
                var refused = await scope.Approve(id, "no-voucher"); scope.AssertClean();
                Assert.Equal((AccountingApiStatus.Unprocessable, AccountingVoucherOwnerRulesV1.CostApprovalRefused), (refused.Status, refused.Code));
                Assert.False((await source.ReadDecisionAsync(context, id, default))!.Pending);
                Assert.Empty((await source.ListPendingAsync(context, 10, default)).Items!);
            }

            // FNS-D265 holds it like every account a person chose, although it books nothing.
            scope.Owners.Kinds.Clear();
            var held = await scope.Approve(id, "no-voucher"); scope.AssertClean();
            Assert.Equal((AccountingApiStatus.Unprocessable, AccountingErrorCodes.CostCorrectionGeneralManagerPending), (held.Status, held.Code));
            using var generalManager = GoymenERP.Modules.Accounting.Infrastructure.Persistence.AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests();
            Assert.Equal(AccountingApiStatus.Ok, (await scope.Approve(id, "no-voucher")).Status);
            Assert.Equal(0, await run.Count("accounting.Journals"));
        }
    }

    // YOL-D258: in 2027 Mikro makes the 620/621 voucher. The ERP keeps the cost and compares it; it books nothing and asks nobody.
    [SqlServerFact]
    public async Task A_sale_whose_cost_voucher_is_made_in_Mikro_has_no_ERP_journal_and_no_work_item_but_its_cost_is_compared()
    {
        await using var run = await Run.Start(); var reader = new CostReader(run.Source.Facts); var period = await run.Period(); Guid id;
        await using (var scope = run.Open())
        {
            await Costs(scope, reader).AcceptAsync(reader.Envelope);
            id = Assert.Single(await Costs(scope, reader).ListAsync(AccountingInventoryCostKindV1.SalesInvoicedShipment)).ProposalId;
        }

        await using var owner = new InventoryApprovalSqlScope(run, reader, new MutableCostProfiles());
        owner.Owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = AccountingVoucherOwnerV1.Mikro;
        var fence = new AccountingWorkInboxFence(owner.Company, owner.User, owner.Authority);
        var context = new WorkInboxSourceContextV1(owner.Company.CompanyId, owner.User.UserId, owner.CorrelationId, null);
        var source = new AccountingInvoicedShipmentCostWorkInboxSourceV1(owner.Db, fence, owner.Service, owner.Owners);
        Assert.Empty((await source.ListPendingAsync(context, 10, default)).Items!);

        // The list says why nothing is awaited here, before and after a preparation, and forgets it when the ERP becomes the owner.
        await Listed("AwaitingPreparation");

        // Even a proposal somebody prepared asks no approver, and neither the owner gate nor the General Manager leaves anything behind.
        await using (var scope = run.Open())
            await Costs(scope, reader).PrepareAsync(id, AccountingInventoryCostKindV1.SalesInvoicedShipment, CostPreparation(period), Maker, Fence, Metadata(Maker));
        Assert.Empty((await source.ListPendingAsync(context, 10, default)).Items!);
        Assert.Equal(AccountingVoucherOwnerRulesV1.CostApprovalRefused, (await owner.Approve(id, AccountingInventoryCostKindV1.SalesInvoicedShipment, "mikro")).Code);
        Assert.Equal((0, 0), (await run.Count("accounting.Journals"), await run.Count("accounting.PostingExceptions")));

        await Listed("Prepared");
        await using var compared = run.Open();
        var rows = (await Comparison(compared, new ComparisonCards { Class = InvoiceLineCogsClassificationV1.TradeGoods }).ReadAsync(November, November)).Rows;
        Assert.Equal(("621", "100.01"), (rows[5].Role, rows[5].Erp));

        async Task Listed(string status)
        {
            foreach (var (holder, mikro, unknown) in new (AccountingVoucherOwnerV1?, bool?, bool?)[]
                { (AccountingVoucherOwnerV1.Unknown, null, true), (null, null, null), (AccountingVoucherOwnerV1.Mikro, true, null) })
            {
                if (holder is { } value) owner.Owners.Kinds[AccountingVoucherOwnerRulesV1.CostOfGoodsSold] = value; else owner.Owners.Kinds.Clear();
                var item = Assert.Single((await owner.Service.ListAsync(AccountingInventoryCostKindV1.SalesInvoicedShipment, default)).Resource!.Items);
                Assert.Equal((status, mikro, unknown), (item.Status, item.MikroOwned, item.OwnerUnknown));
            }
        }
    }

    /// <summary>YOL-D258: the price difference of goods already sold is held by the same record as the sale's own cost.</summary>
    [SqlServerFact]
    public async Task A_purchase_cost_difference_whose_voucher_is_made_in_Mikro_has_no_ERP_journal_and_no_work_item()
    {
        await using var run = await Run.Start(); var setup = await InventoryApprovalPrepare(run, purchase: true);
        await using var owner = new InventoryApprovalSqlScope(run, setup.Reader, setup.Profiles);
        var source = new AccountingPurchaseCostDifferenceWorkInboxSourceV1(owner.Db, new AccountingWorkInboxFence(owner.Company, owner.User, owner.Authority), owner.Service, owner.Owners);
        var context = new WorkInboxSourceContextV1(owner.Company.CompanyId, owner.User.UserId, owner.CorrelationId, null);
        Assert.Single((await source.ListPendingAsync(context, 10, default)).Items!);
        var before = await InventoryApprovalCounts(run);

        foreach (var (holder, mikro, unknown) in new (AccountingVoucherOwnerV1, bool?, bool?)[] { (AccountingVoucherOwnerV1.Unknown, null, true), (AccountingVoucherOwnerV1.Mikro, true, null) })
        {
            owner.Owners.Kinds["cost-of-goods-sold"] = holder;
            Assert.Empty((await source.ListPendingAsync(context, 10, default)).Items!);
            var item = Assert.Single((await owner.Service.ListAsync(setup.Kind, default)).Resource!.Items);
            Assert.Equal(("Prepared", mikro, unknown), (item.Status, item.MikroOwned, item.OwnerUnknown));
            Assert.Equal(AccountingVoucherOwnerRulesV1.CostApprovalRefused, (await owner.Approve(setup.Id, setup.Kind, "owner-" + holder)).Code);
        }

        Assert.Equal((before.Proposals, before.Journals), (await run.Count("accounting.InventoryCostProposals"), await run.Count("accounting.Journals")));
        Assert.Equal(0, await run.Count("accounting.PostingExceptions"));
    }
}
