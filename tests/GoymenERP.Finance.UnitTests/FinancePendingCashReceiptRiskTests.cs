using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Sales.Application.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// 2A over SYNTHETIC rows: a cash receipt still
/// waiting for its second person (FNS-D207 Pending) opens no limit right — neither its unallocated part (not a balance
/// deduction) nor an item it closed by an allocation (put back on the item, Closed items included, on the position the
/// allocation spent). An approved one counts as before; a released allocation is not put back. The credit panel shows the
/// pending amount apart. The read writes nothing.
/// </summary>
public sealed class FinancePendingCashReceiptRiskTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Party = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Account = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly Guid Usd = Guid.Parse("99999999-9999-4999-8999-999999999999");

    [Fact]
    public async Task A_pending_cash_receipt_is_no_balance_deduction_and_an_approved_one_is()
    {
        var pending = Receipt("100000", ReceiptApprovalStatuses.Pending);
        var approved = Receipt("250", ReceiptApprovalStatuses.Approved);
        var bank = Receipt("30", null);
        await using var run = await Run.CreateAsync([Item("100000", "100000")], [pending, approved, bank]);

        var answer = await run.Port().ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 100000m));
        AssertAmounts(answer.BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 280m));
        AssertAmounts(await run.Port().PendingCashReceiptsAsync(Company, Party, Account, CancellationToken.None), new SalesPartyRiskAmountV1(Try, 100000m));
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task A_partly_allocated_pending_receipt_leaves_the_invoice_open_and_its_rest_uncounted_until_approved()
    {
        // 100,000 pending cash, 40,000 of it allocated to a 40,000 invoice (now Closed) — 60,000 unallocated.
        var invoice = Item("40000", "0", FinanceOpenItemStatuses.Closed);
        var other = Item("60000", "60000");
        var pending = Receipt("100000", ReceiptApprovalStatuses.Pending);
        await using var run = await Run.CreateAsync([invoice, other], [pending],
            states: [State(pending.Id, "100000", "60000")], allocations: [Allocation(pending.Id, invoice.Id, "40000")]);

        var before = await run.Port().ReadPartyRiskAsync(Party, Account);
        // The Closed invoice counts its 40,000 again; the 60,000 left is no deduction.
        AssertAmounts(before.OpenReceivables, new SalesPartyRiskAmountV1(Try, 100000m));
        Assert.Empty(before.BalanceDeductions!.Amounts);
        AssertAmounts(await run.Port().PendingCashReceiptsAsync(Company, Party, Account, CancellationToken.None), new SalesPartyRiskAmountV1(Try, 100000m));

        await run.SetApprovalAsync(pending.Id, ReceiptApprovalStatuses.Approved);
        var after = await run.Port().ReadPartyRiskAsync(Party, Account);
        // Approved: the invoice is closed and the 60,000 is a deduction — the same answer as a bank receipt.
        AssertAmounts(after.OpenReceivables, new SalesPartyRiskAmountV1(Try, 60000m));
        AssertAmounts(after.BalanceDeductions!, new SalesPartyRiskAmountV1(Try, 60000m));
        Assert.Empty((await run.Port().PendingCashReceiptsAsync(Company, Party, Account, CancellationToken.None)).Amounts);
    }

    [Fact]
    public async Task A_released_allocation_of_a_pending_receipt_is_not_put_back_and_an_open_item_counts_its_stored_amount()
    {
        var item = Item("500", "500");
        var pending = Receipt("200", ReceiptApprovalStatuses.Pending);
        var released = Allocation(pending.Id, item.Id, "200");
        released.Status = FinanceAllocationStatuses.Released;
        await using var run = await Run.CreateAsync([item], [pending], states: [State(pending.Id, "200", "200")],
            allocations: [released]);

        var answer = await run.Port().ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 500m));
        Assert.Empty(answer.BalanceDeductions!.Amounts);
    }

    [Fact]
    public async Task A_cross_currency_pending_allocation_puts_back_its_item_side_amount_in_the_items_currency()
    {
        // A USD pending receipt closed 3,400 TRY of a TRY invoice (FX-D: the item side is kept on the allocation).
        var item = Item("5000", "1600");
        var pending = Receipt("100", ReceiptApprovalStatuses.Pending, Usd);
        var allocation = Allocation(pending.Id, item.Id, "100", Usd);
        allocation.ItemCurrencyId = Try;
        allocation.ItemAmountText = "3400";
        allocation.ExchangeRateText = "34";
        allocation.RateDay = new DateOnly(2026, 12, 1);
        await using var run = await Run.CreateAsync([item], [pending], states: [State(pending.Id, "100", "0", Usd)],
            allocations: [allocation]);

        var answer = await run.Port().ReadPartyRiskAsync(Party, Account);

        AssertAmounts(answer.OpenReceivables, new SalesPartyRiskAmountV1(Try, 5000m));
        Assert.Empty(answer.BalanceDeductions!.Amounts);
        AssertAmounts(await run.Port().PendingCashReceiptsAsync(Company, Party, Account, CancellationToken.None), new SalesPartyRiskAmountV1(Try, 3400m));
    }

    [Fact]
    public async Task A_pending_allocation_made_on_a_successors_position_goes_back_to_that_successor_only()
    {
        var successorParty = Guid.Parse("66666666-6666-4666-8666-000000000002");
        var successorAccount = Guid.Parse("77777777-7777-4777-8777-000000000002");
        // An item of 100: 60 moved to the successor, who then allocated 50 of a pending receipt to it (its position is 10).
        var item = Item("100", "50");
        var pending = Receipt("50", ReceiptApprovalStatuses.Pending, party: successorParty, account: successorAccount);
        var allocation = Allocation(pending.Id, item.Id, "50");
        allocation.AllocationPartyId = successorParty;
        allocation.AllocationAccountId = successorAccount;
        await using var run = await Run.CreateAsync([item], [pending], states: [State(pending.Id, "50", "0")],
            allocations: [allocation], assignments:
            [
                new FinancePartyBalanceAssignmentRow
                {
                    CompanyId = Company, Kind = FinanceBalanceAssignmentKinds.OpenItem, SourceId = item.Id, OriginalPartyId = Party,
                    OriginalAccountId = Account, CurrentPartyId = successorParty, CurrentAccountId = successorAccount, CurrencyId = Try,
                    AvailableAmountText = "10", LastTransferId = Guid.NewGuid(), Version = 2,
                },
            ]);

        var predecessor = await run.Port().ReadPartyRiskAsync(Party, Account);
        var successor = await run.Port().ReadPartyRiskAsync(successorParty, successorAccount);

        // The predecessor keeps its 40; the successor's 60 is open again (10 stored + 50 put back).
        AssertAmounts(predecessor.OpenReceivables, new SalesPartyRiskAmountV1(Try, 40m));
        AssertAmounts(successor.OpenReceivables, new SalesPartyRiskAmountV1(Try, 60m));
        Assert.Empty((await run.Port().PendingCashReceiptsAsync(Company, Party, Account, CancellationToken.None)).Amounts);
        AssertAmounts(await run.Port().PendingCashReceiptsAsync(Company, successorParty, successorAccount, CancellationToken.None),
            new SalesPartyRiskAmountV1(Try, 50m));
    }

    [Fact]
    public async Task A_pending_allocation_Finance_cannot_place_makes_the_receivables_unavailable_never_a_guess()
    {
        var item = Item("100", "50");
        var pending = Receipt("50", ReceiptApprovalStatuses.Pending);
        var allocation = Allocation(pending.Id, item.Id, "50");
        // A beneficiary with no transfer position on the item.
        allocation.AllocationPartyId = Guid.NewGuid();
        allocation.AllocationAccountId = Guid.NewGuid();
        await using var run = await Run.CreateAsync([item], [pending], states: [State(pending.Id, "50", "0")],
            allocations: [allocation]);

        var answer = await run.Port().ReadPartyRiskAsync(Party, Account);

        Assert.Equal(SalesPartyRiskFigureStateV1.Unavailable, answer.OpenReceivables.State);
        Assert.Equal(SalesPartyRiskFigureStateV1.Unavailable,
            (await run.Port().PendingCashReceiptsAsync(Company, Party, Account, CancellationToken.None)).State);
    }

    [Fact]
    public async Task The_credit_panel_net_receivables_follow_the_same_rule()
    {
        var invoice = Item("40000", "0", FinanceOpenItemStatuses.Closed);
        var pending = Receipt("100000", ReceiptApprovalStatuses.Pending);
        await using var run = await Run.CreateAsync([invoice], [pending], states: [State(pending.Id, "100000", "60000")],
            allocations: [Allocation(pending.Id, invoice.Id, "40000")]);

        // netPayments: true (the panel's per-currency net view): nothing of the pending receipt is netted off.
        AssertAmounts(await run.Port().OpenReceivablesAsync(Company, Party, Account, CancellationToken.None), new SalesPartyRiskAmountV1(Try, 40000m));
    }

    private static FinanceOpenItemRow Item(string original, string outstanding, int status = FinanceOpenItemStatuses.Open) => new()
    {
        Direction = FinanceOpenItemDirectionCodes.Receivable,
        Id = Guid.NewGuid(),
        CompanyId = Company,
        SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
        SourceId = Guid.NewGuid(),
        SourceLineId = Guid.NewGuid(),
        SourceVersion = "invoice:v1",
        SourceBatchId = Guid.NewGuid(),
        SourceBatchVersion = "batch:v1",
        SourceBatchChecksum = new string('a', 64),
        PartyId = Party,
        CompanyAccountId = Account,
        CurrencyId = Try,
        OriginalAmountText = original,
        OutstandingAmountText = outstanding,
        DueOn = new DateOnly(2026, 12, 1),
        Status = status,
        Version = 1,
        CreatedBy = "SENTETIK-seed",
        CreatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        UpdatedBy = "SENTETIK-seed",
        UpdatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
    };

    /// <summary>A recorded receipt: a cash one carries its FNS-D207 approval state, a bank one none.</summary>
    private static ReceiptDraftRow Receipt(string amount, int? approval, Guid? currency = null, Guid? party = null,
        Guid? account = null) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = Company,
        Version = 2,
        PartyId = party ?? Party,
        CompanyAccountId = account ?? Account,
        TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = currency ?? Try,
        AmountText = amount,
        ProfileId = "SENTETIK-profile",
        ProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 12, 1),
        CreatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        CreatedBy = "SENTETIK-recorder",
        UpdatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        UpdatedBy = "SENTETIK-recorder",
        Stage = ReceiptStages.Recorded,
        RecordedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        RecordedBy = "SENTETIK-recorder",
        TreasuryKind = approval is null ? TreasuryKinds.Bank : TreasuryKinds.Cash,
        ApprovalStatus = approval,
        ApprovedBy = approval == ReceiptApprovalStatuses.Approved ? "SENTETIK-checker" : null,
        ApprovedAtUtc = approval == ReceiptApprovalStatuses.Approved ? new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero) : null,
    };

    private static MoneyEventRow Event(ReceiptDraftRow receipt) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = Company,
        SourceId = receipt.Id,
        Kind = MoneyEventKinds.ManualBankReceiptRecorded,
        PartyId = receipt.PartyId,
        CompanyAccountId = receipt.CompanyAccountId,
        TreasuryAccountId = receipt.TreasuryAccountId,
        CurrencyId = receipt.CurrencyId,
        AmountText = receipt.AmountText,
        ProfileId = "SENTETIK-profile",
        ProfileVersion = "1",
        OccurredOn = receipt.OccurredOn,
        RecordedAtUtc = receipt.RecordedAtUtc!.Value,
        RecordedBy = "SENTETIK-recorder",
        CorrelationId = "SENTETIK-correlation",
        TreasuryKind = receipt.TreasuryKind,
    };

    private static FinanceSourceAllocationStateRow State(Guid sourceId, string original, string unallocated, Guid? currency = null) => new()
    {
        CompanyId = Company,
        SourceId = sourceId,
        CurrencyId = currency ?? Try,
        OriginalAmountText = original,
        UnallocatedAmountText = unallocated,
        Version = 2,
        UpdatedBy = "SENTETIK-seed",
        UpdatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
    };

    private static FinanceAllocationRow Allocation(Guid sourceId, Guid itemId, string amount, Guid? currency = null) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = Company,
        SourceId = sourceId,
        OpenItemId = itemId,
        CurrencyId = currency ?? Try,
        AmountText = amount,
        Reason = "SENTETIK eşleme",
        Status = FinanceAllocationStatuses.Active,
        Version = 1,
        CreatedBy = "SENTETIK-seed",
        CreatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        EconomicDate = new DateOnly(2026, 12, 1),
    };

    private static void AssertAmounts(SalesPartyRiskFigureV1 figure, params SalesPartyRiskAmountV1[] expected)
    {
        Assert.Equal(SalesPartyRiskFigureStateV1.Available, figure.State);
        Assert.Equal(expected.OrderBy(amount => amount.CurrencyId), figure.Amounts.OrderBy(amount => amount.CurrencyId));
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string _database = $"pending-cash-risk-{Guid.NewGuid():N}";
        public FinanceDbContext Db { get; private set; } = null!;

        public static async Task<Run> CreateAsync(FinanceOpenItemRow[] items, ReceiptDraftRow[] receipts,
            FinanceSourceAllocationStateRow[]? states = null, FinanceAllocationRow[]? allocations = null,
            FinancePartyBalanceAssignmentRow[]? assignments = null)
        {
            var run = new Run();
            await using var db = run.Context();
            db.OpenItems.AddRange(items);
            db.ReceiptDrafts.AddRange(receipts);
            db.MoneyEvents.AddRange(receipts.Select(Event));
            db.SourceAllocationStates.AddRange(states ?? []);
            db.Allocations.AddRange(allocations ?? []);
            db.PartyBalanceAssignments.AddRange(assignments ?? []);
            await db.SaveChangesAsync();
            return run;
        }

        public async Task SetApprovalAsync(Guid receiptId, int status)
        {
            await using var db = Context();
            var receipt = await db.ReceiptDrafts.SingleAsync(row => row.Id == receiptId);
            receipt.ApprovalStatus = status;
            receipt.ApprovedBy = "SENTETIK-checker";
            receipt.ApprovedAtUtc = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero);
            receipt.Version += 1;
            await db.SaveChangesAsync();
        }

        public FinanceSalesPartyRiskReadPortV1 Port()
        {
            var context = new CompanyContext();
            context.Set(Company);
            Db = Context(context);
            return new FinanceSalesPartyRiskReadPortV1(Db, context);
        }

        private FinanceDbContext Context(ICompanyContext? company = null)
        {
            if (company is null)
            {
                var seed = new CompanyContext();
                seed.Set(Company);
                company = seed;
            }

            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(_database).Options, company);
        }

        public async ValueTask DisposeAsync()
        {
            if (Db is not null)
            {
                await Db.DisposeAsync();
            }
        }
    }
}
