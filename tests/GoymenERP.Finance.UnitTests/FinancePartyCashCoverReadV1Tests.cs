using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// The cash-cover read port over SYNTHETIC rows: input rules, Pending cash receipts out of the collected money, undated
/// receivables counted overdue, a per-invoice exclusion that never exceeds the used amount or the invoice's overdue rest, and
/// the v2 answers: an account without records (another company's included) is zeros with no activity, null only for a party
/// ↔ account mismatch or an empty / other company.
/// </summary>
public sealed class FinancePartyCashCoverReadV1Tests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Party = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Account = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Try = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly DateOnly AsOf = new(2026, 12, 22);

    [Theory]
    [InlineData("-1")]
    [InlineData("1,5")]
    [InlineData(" 10")]
    [InlineData("1e3")]
    [InlineData(".5")]
    [InlineData("5.")]
    [InlineData("on")]
    [InlineData("")]
    [InlineData(null)]
    public async Task An_invalid_negative_or_non_invariant_used_amount_is_an_argument_error(string? used)
    {
        await using var run = await Run.CreateAsync();
        var request = Request([new FinanceCashUseInvoiceV1(Guid.NewGuid(), used!)]);

        await Assert.ThrowsAnyAsync<ArgumentException>(() => run.Port(Company).ReadAsync(request, CancellationToken.None));
    }

    [Fact]
    public async Task The_same_invoice_twice_or_an_empty_identity_is_an_argument_error()
    {
        await using var run = await Run.CreateAsync();
        var invoice = Guid.NewGuid();

        await Assert.ThrowsAnyAsync<ArgumentException>(() => run.Port(Company).ReadAsync(
            Request([new(invoice, "1"), new(invoice, "2")]), CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => run.Port(Company).ReadAsync(
            Request([new(Guid.Empty, "1")]), CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => run.Port(Company).ReadAsync(
            Request([]) with { CurrencyId = Guid.Empty }, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => run.Port(Company).ReadAsync(
            Request([]) with { CashUseInvoices = null! }, CancellationToken.None));
        await Assert.ThrowsAnyAsync<ArgumentException>(() => run.Port(Company).ReadAsync(null!, CancellationToken.None));
    }

    [Fact]
    public async Task A_pending_cash_receipt_is_left_out_of_the_collected_money_and_answered_apart()
    {
        var bank = Guid.NewGuid();
        var pendingCash = Guid.NewGuid();
        var approvedCash = Guid.NewGuid();
        await using var run = await Run.CreateAsync(
            payments: [Payment(bank, "1000.00"), Payment(pendingCash, "500"), Payment(approvedCash, "250.50")],
            drafts: [Draft(bank, "1000.00", null), Draft(pendingCash, "500", ReceiptApprovalStatuses.Pending),
                Draft(approvedCash, "250.50", ReceiptApprovalStatuses.Approved)]);

        var answer = await run.Port(Company).ReadAsync(Request([]), CancellationToken.None);

        Assert.NotNull(answer);
        Assert.Equal("1250.5", answer.CollectedAvailableText);
        Assert.Equal("500", answer.PendingCashAmountText);
        Assert.Equal("0", answer.OverdueDebtText);
        Assert.True(answer.HasFinanceActivity);
        Assert.StartsWith("sha256:", answer.SourceVersion, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(ReceiptApprovalStatuses.Pending, "500")]
    [InlineData(ReceiptApprovalStatuses.Rejected, "0")]
    public async Task A_pending_or_rejected_cash_receipt_is_no_payment_through_the_one_approval_filter(int approval, string pendingText)
    {
        // 2A v3.1: Pending and Rejected leave the collected money and the invoice payment
        // alike (FinanceCashReceiptApproval.AwaitingReceipts); only a Pending one is answered as pending money (300 unallocated
        // + 200 allocated).
        var cash = Guid.NewGuid();
        var allocatedCash = Guid.NewGuid();
        var invoice = Guid.NewGuid();
        var item = Item("0", AsOf.AddDays(-5), invoice: invoice, original: "200");
        await using var run = await Run.CreateAsync(items: [item],
            payments: [Payment(cash, "300"), Payment(allocatedCash, "200")],
            drafts: [Draft(cash, "300", approval), Draft(allocatedCash, "200", approval)],
            allocations: [new FinanceAllocationRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = allocatedCash, OpenItemId = item.Id, CurrencyId = Try,
                AmountText = "200", Reason = "SENTETIK", Status = FinanceAllocationStatuses.Active, Version = 1,
                CreatedBy = "SENTETIK-seed", CreatedAtUtc = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero),
                EconomicDate = new DateOnly(2026, 12, 2),
            }],
            states: [new FinanceSourceAllocationStateRow
            {
                CompanyId = Company, SourceId = allocatedCash, CurrencyId = Try, OriginalAmountText = "200",
                UnallocatedAmountText = "0", Version = 2, UpdatedBy = "SENTETIK-seed",
                UpdatedAtUtc = new DateTimeOffset(2026, 12, 2, 9, 0, 0, TimeSpan.Zero),
            }]);

        var answer = await run.Port(Company).ReadAsync(Request([new(invoice, "0")]), CancellationToken.None);

        Assert.NotNull(answer);
        Assert.Equal(("0", pendingText), (answer.CollectedAvailableText, answer.PendingCashAmountText));
        // The allocation paid nothing: the invoice's 200 is open in the overdue debt and not in its allocated amount.
        Assert.Equal("200", answer.OverdueDebtText);
        Assert.Equal((invoice, "0", "0", true), Cover(Assert.Single(answer.CashUseInvoices)));
    }

    [Fact]
    public async Task An_undated_receivable_counts_as_overdue_and_a_receivable_due_on_or_after_the_day_does_not()
    {
        await using var run = await Run.CreateAsync(items:
        [
            Item("800.00", AsOf.AddDays(-1)),
            Item("200", null),
            Item("300", AsOf),
            Item("400", AsOf.AddDays(5)),
            Item("0", AsOf.AddDays(-30)),
        ]);

        var answer = await run.Port(Company).ReadAsync(Request([]), CancellationToken.None);

        Assert.NotNull(answer);
        Assert.Equal("1000", answer.OverdueDebtText);
        Assert.Equal("200", answer.NoDueDateDebtText);
    }

    [Fact]
    public async Task An_exclusion_never_exceeds_the_used_amount_or_the_invoices_overdue_rest_and_an_unknown_invoice_excludes_nothing()
    {
        var partly = Guid.NewGuid();
        var large = Guid.NewGuid();
        var unknown = Guid.NewGuid();
        await using var run = await Run.CreateAsync(items:
        [
            Item("500", AsOf.AddDays(-10), invoice: partly, original: "800"),
            Item("1000", AsOf.AddDays(-3), invoice: large),
            Item("700", AsOf.AddDays(10), invoice: large),
            Item("50", null),
        ]);

        var answer = await run.Port(Company).ReadAsync(Request([new(partly, "800"), new(large, "300.5"), new(unknown, "99")]),
            CancellationToken.None);

        Assert.NotNull(answer);
        Assert.Equal(
            [(partly, "500", true), (large, "300.5", true), (unknown, "0", false)],
            answer.CashUseInvoices.Select(cover => (cover.SalesInvoiceId, cover.ExcludedFromOverdueText, cover.InvoiceKnown)));
        Assert.Equal("749.5", answer.OverdueDebtText);
        Assert.Equal("50", answer.NoDueDateDebtText);
    }

    [Fact]
    public async Task An_exclusion_takes_the_dated_items_of_the_invoice_first_so_the_undated_debt_shrinks_last()
    {
        var invoice = Guid.NewGuid();
        await using var run = await Run.CreateAsync(items:
            [Item("300", AsOf.AddDays(-2), invoice: invoice), Item("200", null, invoice: invoice)]);

        var answer = await run.Port(Company).ReadAsync(Request([new(invoice, "400")]), CancellationToken.None);

        Assert.NotNull(answer);
        Assert.Equal("100", answer.OverdueDebtText);
        Assert.Equal("100", answer.NoDueDateDebtText);
    }

    [Fact]
    public async Task An_account_without_finance_records_answers_zeros_without_activity_and_is_not_null()
    {
        // Contract v2: "no Finance activity" is not "unreadable"; v1 answered null here.
        await using var run = await Run.CreateAsync(items: [Item("10", null)], payments: [Payment(Guid.NewGuid(), "5")]);
        var invoice = Guid.NewGuid();

        var answer = await run.Port(Company).ReadAsync(Request([new(invoice, "100")]) with { CompanyAccountId = Guid.NewGuid() },
            CancellationToken.None);

        Assert.NotNull(answer);
        Assert.False(answer.HasFinanceActivity);
        Assert.Equal(("0", "0", "0", "0"),
            (answer.CollectedAvailableText, answer.PendingCashAmountText, answer.OverdueDebtText, answer.NoDueDateDebtText));
        Assert.Equal((invoice, "0", "0", false), Cover(Assert.Single(answer.CashUseInvoices)));
        Assert.StartsWith("sha256:", answer.SourceVersion, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_account_with_finance_records_answers_with_activity()
    {
        await using var run = await Run.CreateAsync(items: [Item("10", null)]);
        await using var paymentOnly = await Run.CreateAsync(payments: [Payment(Guid.NewGuid(), "5")]);

        var withItem = await run.Port(Company).ReadAsync(Request([]), CancellationToken.None);
        var withPayment = await paymentOnly.Port(Company).ReadAsync(Request([]), CancellationToken.None);

        Assert.NotNull(withItem);
        Assert.True(withItem.HasFinanceActivity);
        Assert.Equal("10", withItem.OverdueDebtText);
        Assert.NotNull(withPayment);
        Assert.True(withPayment.HasFinanceActivity);
        Assert.Equal("5", withPayment.CollectedAvailableText);
    }

    [Fact]
    public async Task Another_companys_account_answers_zeros_without_activity_and_never_its_data()
    {
        var foreignAccount = Guid.Parse("99999999-9999-4999-8999-999999999999");
        await using var run = await Run.CreateAsync();
        await run.SeedAsync(OtherCompany, items: [Item("700", null, company: OtherCompany, account: foreignAccount)],
            payments: [Payment(Guid.NewGuid(), "300", account: foreignAccount, company: OtherCompany)]);

        // Under this company the other company's account has no visible row: it looks inactive (cover 0, the safe side).
        var answer = await run.Port(Company).ReadAsync(Request([]) with { CompanyAccountId = foreignAccount }, CancellationToken.None);

        Assert.NotNull(answer);
        Assert.False(answer.HasFinanceActivity);
        Assert.Equal(("0", "0", "0", "0"),
            (answer.CollectedAvailableText, answer.PendingCashAmountText, answer.OverdueDebtText, answer.NoDueDateDebtText));
        Assert.Equal(Company, answer.CompanyId);

        // The same rows read by their own company are there: the zeros above are the company fence, not missing seed data.
        var own = await run.Port(OtherCompany).ReadAsync(Request([]) with { CompanyId = OtherCompany, CompanyAccountId = foreignAccount },
            CancellationToken.None);
        Assert.NotNull(own);
        Assert.True(own.HasFinanceActivity);
        Assert.Equal(("300", "700"), (own.CollectedAvailableText, own.OverdueDebtText));
    }

    [Fact]
    public async Task A_party_account_mismatch_an_empty_company_and_another_companys_request_answer_null()
    {
        await using var run = await Run.CreateAsync(items: [Item("10", null)],
            payments: [Payment(Guid.NewGuid(), "5", party: Guid.NewGuid(), account: Guid.Parse("99999999-9999-4999-8999-999999999999"))]);

        Assert.NotNull(await run.Port(Company).ReadAsync(Request([]), CancellationToken.None));
        Assert.Null(await run.Port(Company).ReadAsync(Request([]) with { PartyId = Guid.NewGuid() }, CancellationToken.None));
        Assert.Null(await run.Port(Company).ReadAsync(Request([]) with
        {
            CompanyAccountId = Guid.Parse("99999999-9999-4999-8999-999999999999"),
        }, CancellationToken.None));
        Assert.Null(await run.Port(Company).ReadAsync(Request([]) with { CompanyId = Guid.Empty }, CancellationToken.None));
        Assert.Null(await run.Port(Company).ReadAsync(Request([]) with { CompanyId = OtherCompany }, CancellationToken.None));
    }

    [Fact]
    public void The_source_version_is_order_free_and_any_row_change_moves_it()
    {
        var digest = FinancePartyCashCoverReadV1.Digest(["OI|a|1", "ME|b"]);

        Assert.Equal(digest, FinancePartyCashCoverReadV1.Digest(["ME|b", "OI|a|1"]));
        Assert.NotEqual(digest, FinancePartyCashCoverReadV1.Digest(["OI|a|2", "ME|b"]));
        Assert.NotEqual(digest, FinancePartyCashCoverReadV1.Digest(["OI|a|1", "ME|b", "ME|c"]));
    }

    private static FinancePartyCashCoverRequestV1 Request(IReadOnlyList<FinanceCashUseInvoiceV1> uses) =>
        new(Company, Party, Account, Try, AsOf, uses);

    private static (Guid, string, string, bool) Cover(FinanceCashUseInvoiceCoverV1 cover) =>
        (cover.SalesInvoiceId, cover.ExcludedFromOverdueText, cover.AllocatedAmountText, cover.InvoiceKnown);

    private static FinanceOpenItemRow Item(string outstanding, DateOnly? dueOn, Guid? invoice = null, string? original = null,
        Guid? company = null, Guid? account = null) => new()
    {
        Direction = FinanceOpenItemDirectionCodes.Receivable,
        Id = Guid.NewGuid(),
        CompanyId = company ?? Company,
        SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
        SourceId = invoice ?? Guid.NewGuid(),
        SourceLineId = Guid.NewGuid(),
        SourceVersion = "invoice:v1",
        SourceBatchId = Guid.NewGuid(),
        SourceBatchVersion = "batch:v1",
        SourceBatchChecksum = new string('a', 64),
        PartyId = Party,
        CompanyAccountId = account ?? Account,
        CurrencyId = Try,
        OriginalAmountText = original ?? (outstanding == "0" ? "10" : outstanding),
        OutstandingAmountText = outstanding,
        DueOn = dueOn,
        Status = outstanding == "0" ? FinanceOpenItemStatuses.Closed : FinanceOpenItemStatuses.Open,
        Version = 1,
        CreatedBy = "SENTETIK-seed",
        CreatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        UpdatedBy = "SENTETIK-seed",
        UpdatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
    };

    private static MoneyEventRow Payment(Guid sourceId, string amount, Guid? party = null, Guid? account = null,
        Guid? company = null) => new()
    {
        Id = Guid.NewGuid(),
        CompanyId = company ?? Company,
        SourceId = sourceId,
        Kind = MoneyEventKinds.ManualBankReceiptRecorded,
        PartyId = party ?? Party,
        CompanyAccountId = account ?? Account,
        TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = Try,
        AmountText = amount,
        ProfileId = "SENTETIK-profile",
        ProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 12, 1),
        RecordedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        RecordedBy = "SENTETIK-seed",
        CorrelationId = "SENTETIK-correlation",
    };

    private static ReceiptDraftRow Draft(Guid id, string amount, int? approval) => new()
    {
        Id = id,
        CompanyId = Company,
        Version = 2,
        PartyId = Party,
        CompanyAccountId = Account,
        TreasuryAccountId = Guid.NewGuid(),
        CurrencyId = Try,
        AmountText = amount,
        ProfileId = "SENTETIK-profile",
        ProfileVersion = "1",
        OccurredOn = new DateOnly(2026, 12, 1),
        CreatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        CreatedBy = "SENTETIK-seed",
        UpdatedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        UpdatedBy = "SENTETIK-seed",
        Stage = ReceiptStages.Recorded,
        RecordedAtUtc = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.Zero),
        RecordedBy = "SENTETIK-seed",
        TreasuryKind = approval is null ? TreasuryKinds.Bank : TreasuryKinds.Cash,
        ApprovalStatus = approval,
    };

    private sealed class Run : IAsyncDisposable
    {
        private readonly string database = $"cash-cover-{Guid.NewGuid():N}";
        private readonly List<FinanceDbContext> contexts = [];

        public static async Task<Run> CreateAsync(FinanceOpenItemRow[]? items = null, MoneyEventRow[]? payments = null,
            ReceiptDraftRow[]? drafts = null, FinanceAllocationRow[]? allocations = null,
            FinanceSourceAllocationStateRow[]? states = null)
        {
            var run = new Run();
            await run.SeedAsync(Company, items, payments, drafts, allocations, states);
            return run;
        }

        public async Task SeedAsync(Guid company, FinanceOpenItemRow[]? items = null, MoneyEventRow[]? payments = null,
            ReceiptDraftRow[]? drafts = null, FinanceAllocationRow[]? allocations = null,
            FinanceSourceAllocationStateRow[]? states = null)
        {
            var seed = new CompanyContext();
            seed.Set(company);
            await using var db = Context(seed);
            db.OpenItems.AddRange(items ?? []);
            db.MoneyEvents.AddRange(payments ?? []);
            db.ReceiptDrafts.AddRange(drafts ?? []);
            db.Allocations.AddRange(allocations ?? []);
            db.SourceAllocationStates.AddRange(states ?? []);
            await db.SaveChangesAsync();
        }

        public FinancePartyCashCoverReadV1 Port(Guid company)
        {
            var context = new CompanyContext();
            context.Set(company);
            var db = Context(context);
            contexts.Add(db);
            return new FinancePartyCashCoverReadV1(db, context);
        }

        private FinanceDbContext Context(ICompanyContext company) => new(
            new DbContextOptionsBuilder<FinanceDbContext>().UseInMemoryDatabase(database).Options, company);

        public async ValueTask DisposeAsync()
        {
            foreach (var context in contexts)
            {
                await context.DisposeAsync();
            }
        }
    }
}
