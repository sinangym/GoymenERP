using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// B-05 / M-03: the party-account read port (Cari Hesaplar list and one account's summary with its open items) over
/// stored open items, in memory. Only OPEN items count; receivable and payable are summed exactly per currency and never
/// across currencies (OPEN-012); another company's rows are never read; amounts and open items need the amount
/// authority; a revoked or unavailable authority withholds everything; a broken stored row withholds the answer.
/// SENTETIK / NOT_ENV; the SQL evidence is <c>FinancePartyAccountSqlServerRelationalAcceptanceTests</c>.
/// </summary>
public sealed class PartyLedgerReadServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid Try = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Usd = Guid.Parse("23232323-2323-4232-8232-232323232323");
    private static readonly Guid Party = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Account = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid OtherParty = Guid.Parse("46464646-4646-4464-8464-464646464646");
    private static readonly Guid OtherAccount = Guid.Parse("57575757-5757-4575-8575-575757575757");
    private const string Actor = "SENTETIK-muhasebe";

    [Fact]
    public async Task The_list_sums_only_open_items_per_account_and_currency_exactly_and_never_reads_another_company()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "1000.10", "600.05");
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "200", "200");
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Payable, "50.5", "50.5");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Receivable, "75.25", "75.25");
        // A closed and a cancelled item carry no open amount and do not count.
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "900", "0",
            FinanceOpenItemStatuses.Closed);
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "800", "800",
            FinanceOpenItemStatuses.Cancelled);
        await run.SeedAsync(Company, OtherParty, OtherAccount, Try, FinanceOpenItemDirectionCodes.Payable, "10", "10");
        await run.SeedAsync(OtherCompany, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "5000", "5000");

        await using var scope = run.Read(Company);
        var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);

        Assert.Equal(PartyAccountListOutcome.Found, result.Outcome);
        Assert.NotNull(result.List);
        Assert.Equal(Company, result.List.CompanyId);
        Assert.Equal(2, result.List.Accounts.Count);
        var account = Assert.Single(result.List.Accounts, row => row.PartyId == Party);
        Assert.Equal(Account, account.CompanyAccountId);
        Assert.Equal(2, account.Currencies.Count);
        var lira = Assert.Single(account.Currencies, currency => currency.CurrencyId == Try);
        Assert.Equal(2, lira.ReceivableCount);
        Assert.Equal(new MoneyText("800.05", Try), lira.OpenReceivable);
        Assert.Equal(1, lira.PayableCount);
        Assert.Equal(new MoneyText("50.5", Try), lira.OpenPayable);
        var dollar = Assert.Single(account.Currencies, currency => currency.CurrencyId == Usd);
        Assert.Equal(new MoneyText("75.25", Usd), dollar.OpenReceivable);
        Assert.Equal(0, dollar.PayableCount);
        Assert.Equal(new MoneyText("0", Usd), dollar.OpenPayable);
        var other = Assert.Single(result.List.Accounts, row => row.PartyId == OtherParty);
        Assert.Equal(new MoneyText("10", Try), Assert.Single(other.Currencies).OpenPayable);
        Assert.DoesNotContain("5000", JsonSerializer.Serialize(result.List, FinanceJson.CreateOptions()),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_is_refused_without_the_amount_authority_or_the_ledger_authority_and_withheld_when_revoked()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "10", "10");

        await using (var scope = run.Read(Company, new DenyAmount()))
        {
            var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);
            Assert.Equal(new PartyAccountListResultV1(PartyAccountListOutcome.Denied, null), result);
        }

        await using (var scope = run.Read(Company, new DenyAll()))
        {
            Assert.Equal(PartyAccountListOutcome.Denied,
                (await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None)).Outcome);
        }

        await using (var scope = run.Read(Company, new UnavailableAll()))
        {
            Assert.Equal(PartyAccountListOutcome.Unavailable,
                (await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None)).Outcome);
        }

        await using (var scope = run.Read(Company, new RevokedAfterFirstLedgerRead()))
        {
            var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);
            Assert.Equal(PartyAccountListOutcome.Denied, result.Outcome);
            Assert.Null(result.List);
        }
    }

    [Fact]
    public async Task The_list_answers_an_empty_list_for_a_company_without_open_items_and_refuses_a_foreign_context()
    {
        await using var run = new Run();
        await run.SeedAsync(OtherCompany, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "10", "10");

        await using (var scope = run.Read(Company))
        {
            var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);
            Assert.Equal(PartyAccountListOutcome.Found, result.Outcome);
            Assert.Empty(result.List!.Accounts);
        }

        // The context names a company the actor's resolved company is not: refused before anything is read.
        await using (var scope = run.Read(Company))
        {
            var foreign = scope.Context with { CompanyId = OtherCompany };
            Assert.Equal(PartyAccountListOutcome.Denied,
                (await scope.Service.ListAuthorizedAsync(foreign, CancellationToken.None)).Outcome);
        }
    }

    [Fact]
    public async Task The_list_withholds_a_broken_stored_amount_or_direction_as_unavailable()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "10", "1,5");

        await using var scope = run.Read(Company);
        Assert.Equal(new PartyAccountListResultV1(PartyAccountListOutcome.Unavailable, null),
            await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None));
    }

    [Fact]
    public async Task The_account_view_keeps_the_balance_summary_and_lists_only_its_open_items_by_due_date()
    {
        await using var run = new Run();
        var later = await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "300",
            "120.5", dueOn: new DateOnly(2026, 12, 1));
        var sooner = await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Payable, "40", "40",
            dueOn: new DateOnly(2026, 11, 1));
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "70", "0",
            FinanceOpenItemStatuses.Closed, new DateOnly(2026, 10, 1));
        await run.SeedAsync(Company, OtherParty, OtherAccount, Try, FinanceOpenItemDirectionCodes.Receivable, "9", "9");
        await run.SeedAsync(OtherCompany, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "8", "8");

        await using var scope = run.Read(Company);
        var result = await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
            CancellationToken.None);

        Assert.Equal(PartyAccountReadOutcome.Found, result.Outcome);
        var view = result.Account!;
        Assert.Equal((Company, Party, Account), (view.CompanyId, view.PartyId, view.CompanyAccountId));
        Assert.Equal(AmountDisclosure.Visible, view.OpenItemsDisclosure);
        Assert.Equal(new[] { sooner, later }, view.OpenItems.Select(item => item.OpenItemId));
        var payable = view.OpenItems[0];
        Assert.Equal(FinanceOpenItemDirectionV1.Payable, payable.Direction);
        Assert.Equal(new DateOnly(2026, 11, 1), payable.DueOn);
        Assert.Equal(new MoneyText("40", Try), payable.OutstandingAmount);
        var receivable = view.OpenItems[1];
        Assert.Equal(new MoneyText("300", Try), receivable.OriginalAmount);
        Assert.Equal(new MoneyText("120.5", Try), receivable.OutstandingAmount);
        // The API-04 summary is carried as it is: the open receivable and payable agree with the listed items.
        var currency = Assert.Single(view.Currencies);
        Assert.Equal(new AmountView(AmountDisclosure.Visible, new MoneyText("120.5", Try)), currency.OpenReceivable);
        Assert.Equal(new AmountView(AmountDisclosure.Visible, new MoneyText("40", Try)), currency.OpenPayable);
    }

    [Fact]
    public async Task The_account_view_redacts_its_open_items_without_the_amount_authority_and_refuses_without_the_ledger()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "300", "300");

        await using (var scope = run.Read(Company, new DenyAmount()))
        {
            var result = await scope.Service.GetAuthorizedAsync(scope.Context,
                new PartyAccountRequestV1(Party, Account), CancellationToken.None);
            Assert.Equal(PartyAccountReadOutcome.Found, result.Outcome);
            Assert.Equal(AmountDisclosure.Redacted, result.Account!.OpenItemsDisclosure);
            Assert.Empty(result.Account.OpenItems);
            Assert.DoesNotContain("300", JsonSerializer.Serialize(result.Account, FinanceJson.CreateOptions()),
                StringComparison.Ordinal);
        }

        await using (var scope = run.Read(Company, new DenyAll()))
        {
            Assert.Equal(new PartyAccountReadResultV1(PartyAccountReadOutcome.Denied, null),
                await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                    CancellationToken.None));
        }

        await using (var scope = run.Read(Company, new UnavailableAll()))
        {
            Assert.Equal(PartyAccountReadOutcome.Unavailable, (await scope.Service.GetAuthorizedAsync(scope.Context,
                new PartyAccountRequestV1(Party, Account), CancellationToken.None)).Outcome);
        }

        await using (var scope = run.Read(Company))
        {
            Assert.Equal(PartyAccountReadOutcome.Invalid, (await scope.Service.GetAuthorizedAsync(scope.Context,
                new PartyAccountRequestV1(Guid.Empty, Account), CancellationToken.None)).Outcome);
        }
    }

    [Fact]
    public async Task The_account_view_of_an_account_without_facts_is_an_empty_visible_view()
    {
        await using var run = new Run();
        await run.SeedAsync(OtherCompany, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "8", "8");

        await using var scope = run.Read(Company);
        var result = await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
            CancellationToken.None);

        Assert.Equal(PartyAccountReadOutcome.Found, result.Outcome);
        Assert.Empty(result.Account!.Currencies);
        Assert.Empty(result.Account.OpenItems);
        Assert.Equal(AmountDisclosure.Visible, result.Account.OpenItemsDisclosure);
    }

    [Fact]
    public async Task The_list_gives_each_currency_one_exact_net_and_the_account_a_try_total_at_the_days_selling_rate()
    {
        await using var run = new Run();
        // TRY: receivable 1000.10 − payable 50.5 = debit 949.60. USD: receivable 20 − payable 45.25 = credit 25.25.
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "1000.10", "1000.10");
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Payable, "50.5", "50.5");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Receivable, "20", "20");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Payable, "45.25", "45.25");
        // An account whose two sides are equal nets to zero.
        await run.SeedAsync(Company, OtherParty, OtherAccount, Try, FinanceOpenItemDirectionCodes.Receivable, "10", "10");
        await run.SeedAsync(Company, OtherParty, OtherAccount, Try, FinanceOpenItemDirectionCodes.Payable, "10.00", "10.00");

        var rates = new Rates((Usd, 34.5678m));
        await using var scope = run.Read(Company, rates: rates);
        var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);

        Assert.Equal(PartyAccountListOutcome.Found, result.Outcome);
        var account = Assert.Single(result.List!.Accounts, row => row.PartyId == Party);
        Assert.Equal(new PartyAccountNetV1(PartyLedgerBalanceSide.Debit, new MoneyText("949.60", Try)),
            Assert.Single(account.Currencies, currency => currency.CurrencyId == Try).Net);
        Assert.Equal(new PartyAccountNetV1(PartyLedgerBalanceSide.Credit, new MoneyText("25.25", Usd)),
            Assert.Single(account.Currencies, currency => currency.CurrencyId == Usd).Net);
        // 949.60 − round(25.25 × 34.5678 = 872.83695) = 949.60 − 872.84 = debit 76.76.
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, FixedClock.BusinessDay,
            PartyLedgerBalanceSide.Debit, new MoneyText("76.76", Try)), account.TryEquivalent);
        Assert.Equal([(FixedClock.BusinessDay, Usd)], rates.Asked);

        var zero = Assert.Single(result.List.Accounts, row => row.PartyId == OtherParty);
        Assert.Equal(PartyLedgerBalanceSide.Zero, Assert.Single(zero.Currencies).Net.Side);
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, FixedClock.BusinessDay,
            PartyLedgerBalanceSide.Zero, new MoneyText("0.00", Try)), zero.TryEquivalent);
    }

    [Fact]
    public async Task A_party_that_is_both_customer_and_supplier_nets_its_sales_and_purchase_items_into_one_figure_per_currency()
    {
        // FNS-D157: one company party account carries both the sales (120) and the purchase (320) codes (KIM-D92), so the
        // customer invoices (receivable) and the supplier invoices (payable) of the same firm meet in one net per currency.
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "5000", "5000");
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "1250.40", "1250.40");
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Payable, "7000", "7000");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Receivable, "300", "300");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Payable, "100", "100");

        await using var scope = run.Read(Company, rates: new Rates((Usd, 35m)));
        var account = Assert.Single((await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None))
            .List!.Accounts);

        // TRY: 6250.40 receivable − 7000 payable = one credit net 749.60 (we owe). USD: 300 − 100 = one debit net 200.
        var lira = Assert.Single(account.Currencies, currency => currency.CurrencyId == Try);
        Assert.Equal((2, 1), (lira.ReceivableCount, lira.PayableCount));
        Assert.Equal(new PartyAccountNetV1(PartyLedgerBalanceSide.Credit, new MoneyText("749.60", Try)), lira.Net);
        Assert.Equal(new PartyAccountNetV1(PartyLedgerBalanceSide.Debit, new MoneyText("200", Usd)),
            Assert.Single(account.Currencies, currency => currency.CurrencyId == Usd).Net);
        // TL total: −749.60 + 200 × 35 = debit 6250.40.
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, FixedClock.BusinessDay,
            PartyLedgerBalanceSide.Debit, new MoneyText("6250.40", Try)), account.TryEquivalent);
    }

    [Fact]
    public async Task The_list_try_total_is_unavailable_without_the_days_rate_and_the_balances_stay()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "100", "100");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Receivable, "5", "5");
        await run.SeedAsync(Company, OtherParty, OtherAccount, Try, FinanceOpenItemDirectionCodes.Receivable, "7", "7");

        await using (var scope = run.Read(Company, rates: new Rates()))
        {
            var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);
            var account = Assert.Single(result.List!.Accounts, row => row.PartyId == Party);
            Assert.Equal(PartyTryEquivalentV1.Unavailable(FixedClock.BusinessDay), account.TryEquivalent);
            Assert.Equal(new MoneyText("5", Usd),
                Assert.Single(account.Currencies, currency => currency.CurrencyId == Usd).Net.Amount);
            // A TRY-only account needs no rate.
            Assert.Equal(new MoneyText("7.00", Try),
                Assert.Single(result.List.Accounts, row => row.PartyId == OtherParty).TryEquivalent.Amount);
        }

        // A failing owner read is only a missing rate; no rate source composed answers unavailable too.
        await using (var scope = run.Read(Company, rates: new FailingRates()))
        {
            var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);
            Assert.Equal(PartyTryEquivalentState.Unavailable,
                Assert.Single(result.List!.Accounts, row => row.PartyId == Party).TryEquivalent.State);
        }

        await using (var scope = run.Read(Company))
        {
            var result = await scope.Service.ListAuthorizedAsync(scope.Context, CancellationToken.None);
            Assert.All(result.List!.Accounts, row => Assert.Equal(PartyTryEquivalentState.Unavailable, row.TryEquivalent.State));
        }
    }

    [Fact]
    public async Task The_account_view_gives_a_try_total_of_its_balances_and_withholds_it_without_the_amount_authority()
    {
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "300", "300");
        await run.SeedAsync(Company, Party, Account, Usd, FinanceOpenItemDirectionCodes.Payable, "10", "10");

        await using (var scope = run.Read(Company, rates: new Rates((Usd, 2.345m))))
        {
            var result = await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                CancellationToken.None);
            // 300.00 − round(10 × 2.345 = 23.45) = debit 276.55.
            Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, FixedClock.BusinessDay,
                PartyLedgerBalanceSide.Debit, new MoneyText("276.55", Try)), result.Account!.TryEquivalent);
        }

        var asked = new Rates((Usd, 2.345m));
        await using (var scope = run.Read(Company, new DenyAmount(), asked))
        {
            var result = await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                CancellationToken.None);
            Assert.Equal(PartyTryEquivalentV1.Withheld(FixedClock.BusinessDay), result.Account!.TryEquivalent);
            Assert.Empty(asked.Asked);
            Assert.DoesNotContain("276", JsonSerializer.Serialize(result.Account, FinanceJson.CreateOptions()),
                StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task The_account_view_lists_its_cash_receipts_waiting_for_approval_apart_and_only_while_amounts_are_visible()
    {
        // FNS-D241 (S02 condition 6): only this account's recorded cash receipts still waiting for the second person.
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "300", "300");
        var later = await run.SeedReceiptAsync(Company, Party, Account, "250.5", new DateOnly(2026, 12, 22), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Pending, "SNT-000002");
        var sooner = await run.SeedReceiptAsync(Company, Party, Account, "75", new DateOnly(2026, 12, 21), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Pending, null);
        await run.SeedReceiptAsync(Company, Party, Account, "10", new DateOnly(2026, 12, 20), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Approved, "SNT-000003");
        await run.SeedReceiptAsync(Company, Party, Account, "11", new DateOnly(2026, 12, 20), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Rejected, "SNT-000004");
        await run.SeedReceiptAsync(Company, Party, Account, "12", new DateOnly(2026, 12, 20), TreasuryKinds.Bank, null, "SNT-000005");
        await run.SeedReceiptAsync(Company, Party, Account, "13", new DateOnly(2026, 12, 20), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Pending, null, ReceiptStages.Draft);
        await run.SeedReceiptAsync(Company, OtherParty, OtherAccount, "14", new DateOnly(2026, 12, 20), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Pending, null);
        await run.SeedReceiptAsync(OtherCompany, Party, Account, "15", new DateOnly(2026, 12, 20), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Pending, null);

        await using (var scope = run.Read(Company))
        {
            var view = (await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                CancellationToken.None)).Account!;
            Assert.Equal(new[] { sooner, later }, view.PendingApprovalReceipts.Select(receipt => receipt.SourceId));
            Assert.Equal(new PartyAccountPendingReceiptV1(later, "SNT-000002", new DateOnly(2026, 12, 22), new MoneyText("250.5", Try)),
                view.PendingApprovalReceipts[1]);
            Assert.Null(view.PendingApprovalReceipts[0].DocumentNumber);
        }

        await using (var scope = run.Read(Company, new DenyAmount()))
        {
            var view = (await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                CancellationToken.None)).Account!;
            Assert.Equal(AmountDisclosure.Redacted, view.OpenItemsDisclosure);
            Assert.Empty(view.PendingApprovalReceipts);
        }
    }

    [Fact]
    public async Task More_waiting_receipts_than_one_list_shows_are_cut_and_say_so()
    {
        // inceleme-d: the waiting list stops at the account limit and says it is cut; at the limit it is whole.
        await using var run = new Run();
        await run.SeedAsync(Company, Party, Account, Try, FinanceOpenItemDirectionCodes.Receivable, "300", "300");
        for (var i = 0; i < PartyAccountReadRules.MaximumAccountOpenItems; i++)
            await run.SeedReceiptAsync(Company, Party, Account, "1", new DateOnly(2026, 12, 21), TreasuryKinds.Cash,
                ReceiptApprovalStatuses.Pending, null);
        await using (var scope = run.Read(Company))
        {
            var view = (await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                CancellationToken.None)).Account!;
            Assert.Equal(PartyAccountReadRules.MaximumAccountOpenItems, view.PendingApprovalReceipts.Count);
            Assert.False(view.PendingApprovalReceiptsTruncated);
        }
        var last = await run.SeedReceiptAsync(Company, Party, Account, "1", new DateOnly(2026, 12, 22), TreasuryKinds.Cash,
            ReceiptApprovalStatuses.Pending, null);
        await using (var scope = run.Read(Company))
        {
            var view = (await scope.Service.GetAuthorizedAsync(scope.Context, new PartyAccountRequestV1(Party, Account),
                CancellationToken.None)).Account!;
            Assert.Equal(PartyAccountReadRules.MaximumAccountOpenItems, view.PendingApprovalReceipts.Count);
            Assert.True(view.PendingApprovalReceiptsTruncated);
            Assert.DoesNotContain(last, view.PendingApprovalReceipts.Select(receipt => receipt.SourceId));
        }
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string databaseName = $"finance-party-accounts-{Guid.NewGuid():N}";

        private FinanceDbContext Context(Guid company, out CompanyContext companyContext)
        {
            companyContext = new CompanyContext();
            companyContext.Set(company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, companyContext);
        }

        public Scope Read(Guid company, IFinancePermissionPort? permissions = null, IFinanceTryRateSourceV1? rates = null)
        {
            var context = Context(company, out var companyContext);
            var user = new User(Actor, company);
            var port = permissions ?? new AllowAll();
            var ledger = new PartyLedgerService(context, companyContext, user, port);
            var service = new PartyLedgerReadService(context, companyContext, user, port, ledger, rates, new FixedClock());
            return new Scope(context, service, new FinanceContext(company, Actor, $"accounts-{Guid.NewGuid():N}", null));
        }

        public async Task<Guid> SeedReceiptAsync(Guid company, Guid party, Guid account, string amount, DateOnly occurredOn,
            int treasuryKind, int? approval, string? number, int stage = ReceiptStages.Recorded)
        {
            await using var context = Context(company, out _);
            var id = Guid.NewGuid();
            context.ReceiptDrafts.Add(new ReceiptDraftRow
            {
                Id = id, CompanyId = company, Version = 2, PartyId = party, CompanyAccountId = account, TreasuryAccountId = Guid.NewGuid(),
                CurrencyId = Try, AmountText = amount, ProfileId = "SENTETIK-profile", ProfileVersion = "1", OccurredOn = occurredOn,
                CreatedAtUtc = DateTimeOffset.UnixEpoch, CreatedBy = "SENTETIK-maker", UpdatedAtUtc = DateTimeOffset.UnixEpoch,
                UpdatedBy = "SENTETIK-maker", Stage = stage, RecordedAtUtc = stage == ReceiptStages.Recorded ? DateTimeOffset.UnixEpoch : null,
                RecordedBy = stage == ReceiptStages.Recorded ? "SENTETIK-maker" : null, TreasuryKind = treasuryKind, ApprovalStatus = approval,
                DocumentNumber = number, DocumentNumberFormatVersion = number is null ? null : "1",
            });
            await context.SaveChangesAsync();
            return id;
        }

        public async Task<Guid> SeedAsync(Guid company, Guid party, Guid account, Guid currency, int direction,
            string original, string outstanding, int status = FinanceOpenItemStatuses.Open, DateOnly? dueOn = null)
        {
            await using var context = Context(company, out _);
            var admitted = new DateTimeOffset(2026, 9, 10, 10, 0, 0, TimeSpan.Zero);
            var row = new FinanceOpenItemRow
            {
                Direction = direction,
                Id = Guid.NewGuid(), CompanyId = company,
                SourceKind = direction == FinanceOpenItemDirectionCodes.Payable
                    ? FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment
                    : FinanceOpenItemSourceKinds.ApprovedOfficialInvoiceInstallment,
                SourceId = Guid.NewGuid(), SourceLineId = Guid.NewGuid(), SourceVersion = "1",
                SourceBatchId = Guid.NewGuid(), SourceBatchVersion = "synthetic-v1", SourceBatchChecksum = new string('f', 64),
                PartyId = party, CompanyAccountId = account, CurrencyId = currency,
                OriginalAmountText = original, OutstandingAmountText = outstanding, DueOn = dueOn ?? new DateOnly(2026, 10, 10),
                Status = status, Version = 1,
                CreatedBy = "synthetic", CreatedAtUtc = admitted, UpdatedBy = "synthetic", UpdatedAtUtc = admitted,
            };
            context.OpenItems.Add(row);
            await context.SaveChangesAsync();
            return row.Id;
        }

        public async ValueTask DisposeAsync()
        {
            await using var context = Context(Company, out _);
            await context.Database.EnsureDeletedAsync();
        }
    }

    private sealed class Scope(FinanceDbContext db, IPartyLedgerReadServiceV1 service, FinanceContext context)
        : IAsyncDisposable
    {
        public IPartyLedgerReadServiceV1 Service => service;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class DenyAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Denied);
    }

    private sealed class UnavailableAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Unavailable);
    }

    private sealed class DenyAmount : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action == FinanceAction.ReadPartyLedgerAmount
            ? PermissionDecision.Denied
            : PermissionDecision.Allowed);
    }

    /// <summary>Allows the first ledger measurement and denies every later one (a grant revoked mid-request).</summary>
    private sealed class RevokedAfterFirstLedgerRead : IFinancePermissionPort
    {
        private int reads;

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action switch
        {
            FinanceAction.ReadPartyLedger => Interlocked.Increment(ref reads) == 1
                ? PermissionDecision.Allowed
                : PermissionDecision.Denied,
            FinanceAction.ReadPartyLedgerAmount => PermissionDecision.Allowed,
            _ => PermissionDecision.Denied,
        });
    }

    /// <summary>09:00 UTC on 9 December 2026 is noon of the same Europe/Istanbul business day.</summary>
    private sealed class FixedClock : TimeProvider
    {
        public static readonly DateOnly BusinessDay = new(2026, 12, 9);

        public override DateTimeOffset GetUtcNow() => new(2026, 12, 9, 9, 0, 0, TimeSpan.Zero);
    }

    private sealed class Rates(params (Guid Currency, decimal Rate)[] rates) : IFinanceTryRateSourceV1
    {
        public List<(DateOnly Day, Guid Currency)> Asked { get; } = [];

        public Guid TryCurrencyId => Try;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId,
            CancellationToken cancellationToken)
        {
            Asked.Add((rateDay, currencyId));
            var found = rates.Where(rate => rate.Currency == currencyId).Select(rate => (decimal?)rate.Rate).FirstOrDefault();
            return Task.FromResult(found is { } value
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, value)
                : FinanceTryRateAnswerV1.None);
        }
    }

    private sealed class FailingRates : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => Try;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK rate store down");
    }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
