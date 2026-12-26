using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>KIM-D152: the stock side of a cost voucher is the product's approved account, never only what a person picked.</summary>
public sealed partial class AccountingInvoiceLineCogsSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_cost_voucher_takes_only_the_approved_stock_account_of_its_product_and_keeps_its_rule()
    {
        await using var run = await Run.Start(); await using var scope = run.Open(); var period = await run.Period();
        var accounts = new CounterProductAccounts(); var reader = new CostReader(run.Source.Facts);
        var store = Costs(scope, reader, productAccounts: accounts);
        await store.AcceptAsync(reader.Envelope);
        var received = Assert.Single(await store.ListAsync(AccountingInventoryCostKindV1.SalesInvoicedShipment));
        Task<AccountingInventoryCostProposalV1> Prepare(long version) => store.PrepareAsync(received.ProposalId, received.Kind,
            CostPreparation(period) with { ExpectedVersion = version }, Maker, Fence, Metadata(Maker));

        accounts.WaitingReason = AccountingProductAccountCodesV1.AccountClosed;
        Assert.Equal("inventory_cost_stock_account_missing", (await Assert.ThrowsAsync<AccountingStoreException>(() => Prepare(1))).Code);
        scope.Db.ChangeTracker.Clear();
        accounts.WaitingReason = null; accounts.Account = Guid.NewGuid();
        Assert.Equal("inventory_cost_stock_account_mismatch", (await Assert.ThrowsAsync<AccountingStoreException>(() => Prepare(1))).Code);
        scope.Db.ChangeTracker.Clear();
        Assert.Equal(1, await run.Count("accounting.InventoryCostProposals"));

        accounts.Account = Counter;
        var prepared = await Prepare(1);
        Assert.Equal(new AccountingInventoryCostStockAccountV1("153", AccountingProductAccountAnswerV1.ProductRule, accounts.RuleId, 1, false),
            prepared.Preparation!.StockAccount);
        var asked = accounts.Asked!;
        Assert.Equal((received.Component.ProductId, "153", new DateOnly(2026, 11, 17)), (asked.ProductId, asked.Role, asked.Day));

        // Verifying the same account changes nothing; the voucher is booked on the account and the row keeps the rule.
        accounts.Verified = true;
        var posted = await store.ApproveAsync(received.ProposalId, received.Kind, prepared.Version, Checker, Fence, Metadata(Checker));
        Assert.Equal("Posted", posted.Status);
        Assert.Equal(prepared.Preparation.StockAccount, posted.Preparation!.StockAccount);
    }

    [SqlServerFact]
    public async Task A_stock_account_rule_changed_after_the_preparation_asks_for_a_new_preparation()
    {
        await using var run = await Run.Start(); await using var scope = run.Open(); var period = await run.Period();
        var accounts = new CounterProductAccounts(); var reader = new CostReader(run.Source.Facts);
        var store = Costs(scope, reader, productAccounts: accounts);
        await store.AcceptAsync(reader.Envelope);
        var received = Assert.Single(await store.ListAsync(AccountingInventoryCostKindV1.SalesInvoicedShipment));
        var prepared = await store.PrepareAsync(received.ProposalId, received.Kind, CostPreparation(period), Maker, Fence, Metadata(Maker));
        var journals = await run.Count("accounting.Journals");

        accounts.RuleId = Guid.NewGuid();
        var stale = await store.ApproveAsync(received.ProposalId, received.Kind, prepared.Version, Checker, Fence, Metadata(Checker));

        Assert.Equal("Stale", stale.Status);
        Assert.Equal(journals, await run.Count("accounting.Journals"));
    }

    // URT-D128 / SAT-D551: every class is stored as its own cost; only one that names the product's own stock account can be prepared.
    [SqlServerFact]
    public async Task A_cost_of_goods_whose_class_does_not_match_the_product_account_is_stored_and_waits_without_a_journal()
    {
        await using var run = await Run.Start(); await using var scope = run.Open(); var period = await run.Period();
        var reader = new ClassedCostReader(AccountingPurchaseInvoiceCostSourceTests.ClassedEvent(Company, "Trade", null, "Production", "FinishedProduced", "Packaging"));
        var store = Costs(scope, reader);
        await store.AcceptAsync(reader.Envelope); await store.AcceptAsync(reader.Envelope);
        var received = await store.ListAsync(AccountingInventoryCostKindV1.PurchaseInvoiceDifference);
        Assert.Equal([null, "FinishedProduced", "Packaging", "Production", "Trade"], received.Select(row => row.Component.CostClass).Order(StringComparer.Ordinal));

        // The product card says trade goods (153): that class and the unclassed cost go on, the other three wait with their reason.
        foreach (var row in received)
        {
            Task<AccountingInventoryCostProposalV1> Prepare() => store.PrepareAsync(row.ProposalId, row.Kind, CostPreparation(period), Maker, Fence, Metadata(Maker));
            if (row.Component.CostClass is null or "Trade") Assert.Equal("Prepared", (await Prepare()).Status);
            else Assert.Equal("inventory_cost_class_undecided", (await Assert.ThrowsAsync<AccountingStoreException>(Prepare)).Code);
            scope.Db.ChangeTracker.Clear();
        }

        var after = await store.ListAsync(AccountingInventoryCostKindV1.PurchaseInvoiceDifference);
        Assert.Equal((2, 3), (after.Count(row => row.Status == "Prepared"), after.Count(row => row.Status == "AwaitingPreparation")));
        Assert.Equal(0, await run.Count("accounting.Journals"));
    }

    private sealed class ClassedCostReader(GoymenERP.BuildingBlocks.Messaging.WorkInboxEventV1 envelope) : IAccountingInventoryCostSourceReaderV1
    {
        public GoymenERP.BuildingBlocks.Messaging.WorkInboxEventV1 Envelope => envelope;
        public Task<AccountingInventoryCostSourceV1> ReadAsync(GoymenERP.BuildingBlocks.Messaging.WorkInboxEventV1 sent, CancellationToken cancellationToken = default) =>
            Task.FromResult(GoymenERP.Api.AccountingRuntime.AccountingPurchaseInvoiceCostSourceV1.Read(sent, Company));
    }

    private sealed class CounterProductAccounts : IAccountingProductAccountReaderV1
    {
        public Guid Account { get; set; } = Counter;
        public Guid RuleId { get; set; } = Guid.Parse("5a5a5a5a-0000-4000-8000-000000052741");
        public bool Verified { get; set; }
        public string? WaitingReason { get; set; }
        public AccountingProductAccountQuestionV1? Asked { get; private set; }

        public Task<IReadOnlyList<AccountingProductAccountAnswerV1>> ReadAsync(Guid companyId,
            IReadOnlyList<AccountingProductAccountQuestionV1> questions, CancellationToken cancellationToken = default)
        {
            Asked = questions[0];
            return Task.FromResult<IReadOnlyList<AccountingProductAccountAnswerV1>>([.. questions.Select(question => WaitingReason is { } reason
                ? AccountingProductAccountAnswerV1.Waiting(question.Role, reason)
                : new AccountingProductAccountAnswerV1(question.Role, Account, "SENTETIK", AccountingProductAccountAnswerV1.ProductRule, RuleId, 1, Verified, null))]);
        }
    }
}
