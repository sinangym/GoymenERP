using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// H-3 (FNS-D204): the daily cash and bank report. SENTETIK InMemory rows; InMemory proves no SQL lock. The report reads the
/// H-2 internal treasury ledger fact by fact under <c>finance.treasury-balance.read</c>: opening = the ledger through the
/// previous day, closing = the ledger through the day, and the day's facts are its movements; currencies are never summed.
/// </summary>
public sealed class FinanceDailyTreasuryReportServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-1111111111c1");
    private static readonly Guid OtherCompany = Guid.Parse("11111111-1111-4111-8111-1111111111c2");
    private static readonly Guid Try = Guid.Parse("22222222-2222-4222-8222-2222222222c1");
    private static readonly Guid Usd = Guid.Parse("22222222-2222-4222-8222-2222222222c2");
    private static readonly Guid Bank = Guid.Parse("33333333-3333-4333-8333-3333333333c1");
    private static readonly Guid UsdBank = Guid.Parse("33333333-3333-4333-8333-3333333333c2");
    private static readonly Guid Cash = Guid.Parse("33333333-3333-4333-8333-3333333333c3");
    private static readonly Guid ProposedCash = Guid.Parse("33333333-3333-4333-8333-3333333333c4");
    private static readonly Guid Party = Guid.Parse("55555555-5555-4555-8555-5555555555c1");
    private const string Actor = "44444444-4444-4444-8444-4444444444c1";
    private static readonly DateOnly Day = new(2026, 12, 14);

    [Fact]
    public async Task Each_account_shows_opening_the_days_two_sides_and_closing_from_the_same_ledger_facts()
    {
        var (db, company) = await SeedAsync();
        db.OpeningBalanceMovements.Add(Opening(Bank, FinanceOpeningBalanceService.BankAccountKind, "1000.00", Day.AddDays(-30)));
        db.OpeningBalanceMovements.Add(Opening(Cash, FinanceOpeningBalanceService.CashAccountKind, "300", Day.AddDays(-30)));
        var receiptSource = Guid.NewGuid();
        db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = receiptSource, CompanyId = Company, PartyId = Party,
            TreasuryAccountId = Cash, CurrencyId = Try, AmountText = "125.50", DocumentNumber = "SENTETIK-KT-0001", DocumentNumberFormatVersion = "1",
            Stage = ReceiptStages.Recorded,
            Description = "SENTETIK tahsilat", OccurredOn = Day, TreasuryKind = TreasuryKinds.Cash });
        db.MoneyEvents.Add(new MoneyEventRow { Id = Guid.NewGuid(), CompanyId = Company, SourceId = receiptSource,
            Kind = MoneyEventKinds.ManualBankReceiptRecorded, PartyId = Party, TreasuryAccountId = Cash, CurrencyId = Try,
            AmountText = "125.50", OccurredOn = Day, TreasuryKind = TreasuryKinds.Cash, RecordedBy = "SENTETIK" });
        // A transfer from the bank to the cash account on the day: out of the bank, into the cash, both on the day.
        db.CashTransfers.Add(Transfer(Bank, Cash, "200.25", Day, "SENTETIK-VR-0001"));
        // Yesterday's expense lowers the bank's opening; tomorrow's lowers nothing of this day.
        db.ExpensePayments.Add(Expense(Bank, "50", Day.AddDays(-1), "SENTETIK-MO-0001"));
        db.ExpensePayments.Add(Expense(Bank, "999", Day.AddDays(1), "SENTETIK-MO-0002"));
        await db.SaveChangesAsync();
        var permissions = new Permissions(PermissionDecision.Allowed);

        var result = await Service(db, company, permissions).ReadAuthorizedAsync(Context(), Day, default);

        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Found, result.Outcome);
        var report = result.Report!;
        Assert.Equal((Company, Day), (report.CompanyId, report.BusinessDate));
        Assert.Equal([(FinanceTreasuryAccountKindV1.Bank, Bank), (FinanceTreasuryAccountKindV1.Bank, UsdBank),
            (FinanceTreasuryAccountKindV1.Cash, Cash)], report.Accounts.Select(account => (account.Kind, account.AccountId)));

        var bank = report.Accounts[0];
        Assert.Equal(("950.00", "0", "200.25", "749.75"),
            (bank.OpeningBalance, bank.IncomingTotal, bank.OutgoingTotal, bank.ClosingBalance));
        var transferOut = Assert.Single(bank.Movements);
        Assert.Equal((FinanceDailyTreasuryMovementSourceV1.TransferOut, FinanceDailyTreasuryMovementDirectionV1.Outgoing,
            "200.25", "SENTETIK-VR-0001", "SENTETIK virman"), (transferOut.Source, transferOut.Direction, transferOut.Amount,
            transferOut.DocumentNumber, transferOut.Description));

        var cash = report.Accounts[2];
        Assert.Equal(("300", "325.75", "0", "625.75"),
            (cash.OpeningBalance, cash.IncomingTotal, cash.OutgoingTotal, cash.ClosingBalance));
        Assert.Equal([FinanceDailyTreasuryMovementSourceV1.Receipt, FinanceDailyTreasuryMovementSourceV1.TransferIn],
            cash.Movements.Select(movement => movement.Source));
        var receipt = cash.Movements[0];
        Assert.Equal(("SENTETIK-KT-0001", (Guid?)Party, "SENTETIK tahsilat", FinanceDailyTreasuryMovementDirectionV1.Incoming),
            (receipt.DocumentNumber, receipt.PartyId, receipt.Description, receipt.Direction));
        Assert.Null(receipt.PartyDisplay);

        // The closing balance is the H-2 balance through the same day, for every account.
        var balances = new FinanceTreasuryBalanceReadService(db, company, new User(), permissions);
        foreach (var account in report.Accounts)
        {
            var balance = await balances.ReadAuthorizedAsync(Context(), account.Kind, account.AccountId, Day, default);
            Assert.Equal(balance.Resource!.Balance, account.ClosingBalance);
        }

        Assert.All(permissions.Checked, action => Assert.Equal(FinanceAction.ReadTreasuryBalances, action));
    }

    [Fact]
    public async Task Totals_are_per_kind_and_currency_and_per_currency_never_across_currencies()
    {
        var (db, company) = await SeedAsync();
        db.OpeningBalanceMovements.Add(Opening(Bank, FinanceOpeningBalanceService.BankAccountKind, "1000", Day.AddDays(-2)));
        db.OpeningBalanceMovements.Add(Opening(UsdBank, FinanceOpeningBalanceService.BankAccountKind, "10", Day.AddDays(-2), Usd));
        db.OpeningBalanceMovements.Add(Opening(Cash, FinanceOpeningBalanceService.CashAccountKind, "5", Day));
        await db.SaveChangesAsync();

        var report = (await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default)).Report!;

        Assert.Equal(
            [
                ((FinanceTreasuryAccountKindV1?)FinanceTreasuryAccountKindV1.Bank, Try, 1, "1000", "0", "0", "1000"),
                (FinanceTreasuryAccountKindV1.Bank, Usd, 1, "10", "0", "0", "10"),
                (FinanceTreasuryAccountKindV1.Cash, Try, 1, "0", "5", "0", "5"),
            ],
            report.KindTotals.Select(total => (total.Kind, total.CurrencyId, total.AccountCount, total.OpeningBalance,
                total.IncomingTotal, total.OutgoingTotal, total.ClosingBalance)));
        Assert.Equal(
            [
                ((FinanceTreasuryAccountKindV1?)null, Try, 2, "1000", "5", "0", "1005"),
                (null, Usd, 1, "10", "0", "0", "10"),
            ],
            report.CompanyTotals.Select(total => (total.Kind, total.CurrencyId, total.AccountCount, total.OpeningBalance,
                total.IncomingTotal, total.OutgoingTotal, total.ClosingBalance)));
    }

    [Fact]
    public async Task Without_a_date_the_server_business_day_in_Istanbul_is_reported()
    {
        var (db, company) = await SeedAsync();
        // 22:30 UTC on 14 December is already 15 December in Europe/Istanbul (UTC+3).
        var clock = new FixedClock(new DateTimeOffset(2026, 12, 14, 22, 30, 0, TimeSpan.Zero));

        var result = await new FinanceDailyTreasuryReportService(db, company, new User(),
            new Permissions(PermissionDecision.Allowed), clock).ReadAuthorizedAsync(Context(), null, default);

        Assert.Equal(new DateOnly(2026, 12, 15), result.Report!.BusinessDate);
    }

    [Fact]
    public async Task Without_the_balance_grant_the_report_is_denied_and_an_unregistered_name_is_unavailable()
    {
        var (db, company) = await SeedAsync();

        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Denied, (await Service(db, company,
            new Permissions(PermissionDecision.Denied)).ReadAuthorizedAsync(Context(), Day, default)).Outcome);
        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Unavailable, (await Service(db, company,
            new Permissions(PermissionDecision.Unavailable)).ReadAuthorizedAsync(Context(), Day, default)).Outcome);
        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Denied, (await Service(db, company,
            new Permissions(PermissionDecision.Allowed)).ReadAuthorizedAsync(
                new FinanceContext(OtherCompany, Actor, "corr-sentetik", null), Day, default)).Outcome);
    }

    [Fact]
    public async Task Another_companys_accounts_and_proposed_cash_accounts_are_not_in_the_report()
    {
        var database = Guid.NewGuid().ToString("N");
        var (db, company) = await SeedAsync(database);
        var other = new CompanyContext();
        other.Set(OtherCompany);
        await using (var foreign = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                         .UseInMemoryDatabase(database).Options, other))
        {
            foreign.BankAccounts.Add(new BankAccountRow { Id = Guid.NewGuid(), CompanyId = OtherCompany, CurrencyId = Try,
                DisplayName = "SENTETIK baska sirket", Status = FinanceBankAccountService.Approved, Version = 2 });
            await foreign.SaveChangesAsync();
        }

        var report = (await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default)).Report!;

        Assert.Equal([Bank, UsdBank, Cash], report.Accounts.Select(account => account.AccountId));
        Assert.DoesNotContain(report.Accounts, account => account.AccountId == ProposedCash);
    }

    [Fact]
    public async Task A_ledger_fact_in_another_currency_makes_the_whole_report_unavailable_not_zero()
    {
        var (db, company) = await SeedAsync();
        db.OpeningBalanceMovements.Add(Opening(Cash, FinanceOpeningBalanceService.CashAccountKind, "5", Day, Usd));
        await db.SaveChangesAsync();

        var result = await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default);

        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Unavailable, result.Outcome);
        Assert.Null(result.Report);
    }

    [Fact]
    public async Task The_first_calendar_day_is_invalid_and_a_day_over_the_movement_bound_is_refused_not_cut()
    {
        var (db, company) = await SeedAsync();
        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Invalid, (await Service(db, company,
            new Permissions(PermissionDecision.Allowed)).ReadAuthorizedAsync(Context(), DateOnly.MinValue, default)).Outcome);

        for (var index = 0; index <= FinanceDailyTreasuryReportRules.MaximumMovements; index++)
            db.OpeningBalanceMovements.Add(Opening(Cash, FinanceOpeningBalanceService.CashAccountKind, "1", Day));
        await db.SaveChangesAsync();

        var refused = await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default);
        Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.TooManyMovements, refused.Outcome);
        Assert.Null(refused.Report);
        Assert.Equal("finance_daily_treasury_report_too_many_movements", FinanceDailyTreasuryReportRules.TooManyMovementsCode);

        // The day after carries the same facts in its opening balance and has no movement of its own.
        var next = (await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day.AddDays(1), default)).Report!;
        var cash = Assert.Single(next.Accounts, account => account.AccountId == Cash);
        Assert.Equal(("2001", "0", "0", "2001"), (cash.OpeningBalance, cash.IncomingTotal, cash.OutgoingTotal, cash.ClosingBalance));
        Assert.Empty(cash.Movements);
    }

    [Fact]
    public async Task Blank_document_numbers_and_descriptions_are_answered_as_null_never_as_blank_text()
    {
        var (db, company) = await SeedAsync();
        var receiptSource = Guid.NewGuid();
        db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = receiptSource, CompanyId = Company, PartyId = Party,
            TreasuryAccountId = Cash, CurrencyId = Try, AmountText = "10", DocumentNumber = "   ", DocumentNumberFormatVersion = "1",
            Stage = ReceiptStages.Recorded, Description = "", OccurredOn = Day, TreasuryKind = TreasuryKinds.Cash });
        db.MoneyEvents.Add(new MoneyEventRow { Id = Guid.NewGuid(), CompanyId = Company, SourceId = receiptSource,
            Kind = MoneyEventKinds.ManualBankReceiptRecorded, PartyId = Party, TreasuryAccountId = Cash, CurrencyId = Try,
            AmountText = "10", OccurredOn = Day, TreasuryKind = TreasuryKinds.Cash, RecordedBy = "SENTETIK" });
        var transfer = Transfer(Bank, Cash, "3", Day, "SENTETIK-VR-0002");
        transfer.Description = " \t ";
        db.CashTransfers.Add(transfer);
        var expense = Expense(Bank, "2", Day, "SENTETIK-MO-0003");
        expense.Description = "  ";
        db.ExpensePayments.Add(expense);
        await db.SaveChangesAsync();

        var report = (await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default)).Report!;

        var movements = report.Accounts.SelectMany(account => account.Movements).ToList();
        Assert.Equal(4, movements.Count);
        Assert.All(movements, movement =>
        {
            Assert.Null(movement.Description);
            Assert.True(movement.DocumentNumber is null || movement.DocumentNumber.Trim().Length > 0);
        });
        var receipt = Assert.Single(movements, movement => movement.Source == FinanceDailyTreasuryMovementSourceV1.Receipt);
        Assert.Null(receipt.DocumentNumber);
        Assert.Equal(["SENTETIK-MO-0003", "SENTETIK-VR-0002", "SENTETIK-VR-0002"],
            movements.Where(movement => movement.DocumentNumber is not null).Select(movement => movement.DocumentNumber!).Order(StringComparer.Ordinal));
    }

    [Theory]
    [InlineData(1000, 1000, true)]
    [InlineData(1000, 1001, false)]
    public async Task FNS_D219_counts_the_days_movements_over_all_accounts_and_refuses_the_2001st(int bankRows, int cashRows,
        bool found)
    {
        Assert.Equal(2000, FinanceDailyTreasuryReportRules.MaximumMovements);
        var (db, company) = await SeedAsync();
        for (var index = 0; index < bankRows; index++)
            db.OpeningBalanceMovements.Add(Opening(Bank, FinanceOpeningBalanceService.BankAccountKind, "1", Day));
        for (var index = 0; index < cashRows; index++)
            db.OpeningBalanceMovements.Add(Opening(Cash, FinanceOpeningBalanceService.CashAccountKind, "1", Day));
        await db.SaveChangesAsync();

        var result = await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default);

        if (found)
        {
            Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.Found, result.Outcome);
            var report = result.Report!;
            Assert.Equal(2000, report.Accounts.Sum(account => account.Movements.Count));
            Assert.Equal([1000, 0, 1000], report.Accounts.Select(account => account.Movements.Count));
            Assert.Equal(("0", "2000", "0", "2000"), report.CompanyTotals.Where(total => total.CurrencyId == Try)
                .Select(total => (total.OpeningBalance, total.IncomingTotal, total.OutgoingTotal, total.ClosingBalance)).Single());
        }
        else
        {
            Assert.Equal(FinanceDailyTreasuryReportOutcomeV1.TooManyMovements, result.Outcome);
            Assert.Null(result.Report);
        }
    }

    [Fact]
    public async Task A_receipt_reversed_on_the_day_is_an_outgoing_movement_carrying_the_receipts_document()
    {
        var (db, company) = await SeedAsync();
        var receiptSource = Guid.NewGuid();
        db.ReceiptDrafts.Add(new ReceiptDraftRow { Id = receiptSource, CompanyId = Company, PartyId = Party,
            TreasuryAccountId = Cash, CurrencyId = Try, AmountText = "40", DocumentNumber = "SENTETIK-KT-0009", DocumentNumberFormatVersion = "1",
            Stage = ReceiptStages.Recorded, Description = "SENTETIK tahsilat", OccurredOn = Day.AddDays(-1), TreasuryKind = TreasuryKinds.Cash });
        db.MoneyEvents.Add(new MoneyEventRow { Id = Guid.NewGuid(), CompanyId = Company, SourceId = receiptSource,
            Kind = MoneyEventKinds.ManualBankReceiptRecorded, PartyId = Party, TreasuryAccountId = Cash, CurrencyId = Try,
            AmountText = "40", OccurredOn = Day.AddDays(-1), TreasuryKind = TreasuryKinds.Cash, RecordedBy = "SENTETIK" });
        db.MoneyEvents.Add(new MoneyEventRow { Id = Guid.NewGuid(), CompanyId = Company, SourceId = receiptSource,
            Kind = MoneyEventKinds.ManualBankReceiptReversed, PartyId = Party, TreasuryAccountId = Cash, CurrencyId = Try,
            AmountText = "40", OccurredOn = Day, TreasuryKind = TreasuryKinds.Cash, RecordedBy = "SENTETIK" });
        await db.SaveChangesAsync();

        var report = (await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default)).Report!;

        var cash = Assert.Single(report.Accounts, account => account.AccountId == Cash);
        Assert.Equal(("40", "0", "40", "0"), (cash.OpeningBalance, cash.IncomingTotal, cash.OutgoingTotal, cash.ClosingBalance));
        var reversal = Assert.Single(cash.Movements);
        Assert.Equal((FinanceDailyTreasuryMovementSourceV1.ReceiptReversal, receiptSource, FinanceDailyTreasuryMovementDirectionV1.Outgoing,
                "40", "SENTETIK-KT-0009", (Guid?)Party, "SENTETIK tahsilat"),
            (reversal.Source, reversal.SourceId, reversal.Direction, reversal.Amount, reversal.DocumentNumber, reversal.PartyId,
                reversal.Description));
    }

    [Fact]
    public async Task An_own_account_transfer_shows_both_legs_and_the_currency_total_carries_it_on_both_sides()
    {
        var (db, company) = await SeedAsync();
        db.OpeningBalanceMovements.Add(Opening(Bank, FinanceOpeningBalanceService.BankAccountKind, "500", Day.AddDays(-3)));
        var transfer = Transfer(Bank, Cash, "120", Day, "SENTETIK-VR-0005");
        db.CashTransfers.Add(transfer);
        await db.SaveChangesAsync();

        var report = (await Service(db, company, new Permissions(PermissionDecision.Allowed))
            .ReadAuthorizedAsync(Context(), Day, default)).Report!;

        var bank = Assert.Single(report.Accounts, account => account.AccountId == Bank);
        var cash = Assert.Single(report.Accounts, account => account.AccountId == Cash);
        var outgoing = Assert.Single(bank.Movements);
        var incoming = Assert.Single(cash.Movements);
        Assert.Equal((FinanceDailyTreasuryMovementSourceV1.TransferOut, FinanceDailyTreasuryMovementDirectionV1.Outgoing, "120"),
            (outgoing.Source, outgoing.Direction, outgoing.Amount));
        Assert.Equal((FinanceDailyTreasuryMovementSourceV1.TransferIn, FinanceDailyTreasuryMovementDirectionV1.Incoming, "120"),
            (incoming.Source, incoming.Direction, incoming.Amount));
        Assert.Equal((transfer.Id, transfer.Id), (outgoing.SourceId, incoming.SourceId));
        Assert.Equal(("SENTETIK-VR-0005", "SENTETIK-VR-0005"), (outgoing.DocumentNumber, incoming.DocumentNumber));
        Assert.Equal(("500", "0", "120", "380"), (bank.OpeningBalance, bank.IncomingTotal, bank.OutgoingTotal, bank.ClosingBalance));
        Assert.Equal(("0", "120", "0", "120"), (cash.OpeningBalance, cash.IncomingTotal, cash.OutgoingTotal, cash.ClosingBalance));
        // The company's TRY total carries the transfer on both sides and its closing is unchanged by it.
        var tryTotal = Assert.Single(report.CompanyTotals, total => total.CurrencyId == Try);
        Assert.Equal(("500", "120", "120", "500"),
            (tryTotal.OpeningBalance, tryTotal.IncomingTotal, tryTotal.OutgoingTotal, tryTotal.ClosingBalance));
    }

    private static FinanceDailyTreasuryReportService Service(FinanceDbContext db, CompanyContext company, Permissions permissions) =>
        new(db, company, new User(), permissions, new FixedClock(new DateTimeOffset(2026, 12, 14, 9, 0, 0, TimeSpan.Zero)));

    private static async Task<(FinanceDbContext Db, CompanyContext Company)> SeedAsync(string? database = null)
    {
        var company = new CompanyContext();
        company.Set(Company);
        var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
            .UseInMemoryDatabase(database ?? Guid.NewGuid().ToString("N")).Options, company);
        db.BankAccounts.Add(new BankAccountRow { Id = Bank, CompanyId = Company, CurrencyId = Try,
            DisplayName = "SENTETIK A banka", Status = FinanceBankAccountService.Approved, Version = 2 });
        db.BankAccounts.Add(new BankAccountRow { Id = UsdBank, CompanyId = Company, CurrencyId = Usd,
            DisplayName = "SENTETIK B doviz", Status = FinanceBankAccountService.Approved, Version = 2 });
        db.CashAccounts.Add(new CashAccountRow { Id = Cash, CompanyId = Company, CurrencyId = Try,
            DisplayName = "SENTETIK merkez kasa", Status = FinanceCashAccountService.Approved, Version = 2 });
        db.CashAccounts.Add(new CashAccountRow { Id = ProposedCash, CompanyId = Company, CurrencyId = Try,
            DisplayName = "SENTETIK onerilen kasa", Status = FinanceCashAccountService.Proposed, Version = 1 });
        await db.SaveChangesAsync();
        return (db, company);
    }

    private static FinanceContext Context() => new(Company, Actor, "corr-sentetik", null);

    private static OpeningBalanceMovementRow Opening(Guid account, int targetKind, string amount, DateOnly occurredOn,
        Guid? currency = null) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, OpeningBalanceId = Guid.NewGuid(), Kind = FinanceOpeningBalanceService.OpeningMovement,
        TargetKind = targetKind, TargetId = account, CurrencyId = currency ?? Try,
        AmountText = amount, RecordedBy = "SENTETIK", OccurredOn = occurredOn,
    };

    private static CashTransferRow Transfer(Guid bank, Guid cash, string amount, DateOnly occurredOn, string number) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, OccurredOn = occurredOn, DocumentNumber = number, DocumentNumberFormatVersion = "1",
        TransferConfirmed = true, Description = "SENTETIK virman",
        SourceKind = CashTransferAccountKinds.Bank, SourceAccountId = bank, SourceCurrencyId = Try, SourceAmountText = amount,
        TargetKind = CashTransferAccountKinds.Cash, TargetAccountId = cash, TargetCurrencyId = Try, TargetAmountText = amount,
    };

    private static ExpensePaymentRow Expense(Guid bank, string amount, DateOnly occurredOn, string number) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Status = ExpensePaymentStatuses.Recorded,
        SourceKind = ExpensePaymentSourceKinds.Bank, TreasuryAccountId = bank, CurrencyId = Try, AmountText = amount,
        OccurredOn = occurredOn, DocumentNumber = number, DocumentNumberFormatVersion = "1",
        Description = "SENTETIK masraf",
    };

    private sealed class Permissions(PermissionDecision decision) : IFinancePermissionPort
    {
        public List<FinanceAction> Checked { get; } = [];

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken)
        {
            Checked.Add(action);
            return Task.FromResult(decision);
        }
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private sealed class User : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => Actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company, OtherCompany };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
