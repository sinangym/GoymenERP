using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Keys = GoymenERP.Modules.Accounting.Infrastructure.FinanceNormalJournalMappingKeysV1;
using Reasons = GoymenERP.Modules.Accounting.Infrastructure.FinanceNormalJournalWaitingReasonsV1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078 (S1): a Finance source without its own package gets its accounts from the active mapping.</summary>
public sealed partial class FinanceNormalJournalRuleResolverV1Tests
{
    private static readonly Guid Company = Guid.Parse("a0780000-0000-4000-8000-000000000001");
    private static readonly Guid Source = Guid.Parse("a0780000-0000-4000-8000-000000000002");
    private static readonly Guid Actor = Guid.Parse("a0780000-0000-4000-8000-000000000003");
    private static readonly Guid BankAccount = Guid.Parse("a0780000-0000-4000-8000-000000000004");
    private static readonly Guid CashAccount = Guid.Parse("a0780000-0000-4000-8000-000000000005");
    private static readonly Guid Item = Guid.Parse("a0780000-0000-4000-8000-000000000006");
    private static readonly Guid Tl = SettingsCurrencyIdentitiesV1.TurkishLira;
    private static readonly Guid Usd = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;
    private static readonly DateOnly Day = new(2027, 1, 4);
    private static readonly DateTimeOffset At = new(2027, 1, 4, 9, 0, 0, TimeSpan.Zero);
    private static readonly ProfileReference Profile = new("SENTETIK-profile", "7");

    [Fact]
    public async Task A_bank_receipt_no_package_names_becomes_bank_debit_and_party_credit_with_the_exact_amount()
    {
        var fixture = new Fixture();
        var answer = await fixture.Provider.ResolveAsync(Company, Source);

        Assert.NotNull(answer);
        Assert.Equal("1000", answer.ExactSourceAmount);
        Assert.Null(answer.ExactSourceLines);
        Assert.Equal("finance.bank-receipt", answer.Rule.PostingPurpose);
        Assert.Equal("posting-account-mapping-v4", answer.Rule.Version);
        Assert.Equal([$"Debit {Keys.Treasury}/{Keys.Bank}/{BankAccount}", $"Credit {Keys.PartyBankReceipt}/{Keys.Party}/"], fixture.Sides(answer.Rule));
        Assert.NotNull(NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, answer));
    }

    [Theory]
    [InlineData("20", "980", 3)]
    [InlineData("0", "1000", 2)]
    public async Task A_card_collection_books_finances_own_split_and_a_zero_commission_asks_for_no_account(string commission, string net, int accounts)
    {
        var fixture = new Fixture();
        fixture.Receipt = Receipt() with { Pos = new(PosCommissionBearer.Company, Visible(commission), Visible(net)) };
        var answer = await fixture.Provider.ResolveAsync(Company, Source);

        Assert.NotNull(answer);
        Assert.Equal(accounts, answer.Rule.Mappings.Count);
        if (accounts == 3)
        {
            Assert.Equal(["980", "20", "1000"], answer.ExactSourceLines!.Select(line => line.Amount));
        }

        Assert.NotNull(NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, answer));
    }

    /// <summary>FNS-D149: a 250 TL payment names its item but no department and no VAT; a complete mapping changes nothing.</summary>
    [Theory]
    [InlineData(ExpensePaymentSourceKind.Bank)]
    [InlineData(ExpensePaymentSourceKind.Cash)]
    public async Task An_expense_payment_waits_for_its_department_and_VAT_and_is_never_booked_gross(ExpensePaymentSourceKind kind)
    {
        var fixture = new Fixture();
        await fixture.ReceiveAsync(NormalJournalSourceKindsV1.RecordedExpensePayment);
        var treasury = kind == ExpensePaymentSourceKind.Bank ? BankAccount : CashAccount;
        fixture.Expense = Expense() with { Preparation = Expense().Preparation with { SourceKind = kind, TreasuryAccountId = treasury } };

        Assert.Null(await fixture.Provider.ResolveAsync(Company, Source));
        Assert.Equal(Reasons.ExpenseDepartmentVatPending, FinanceNormalJournalRulePlanV1.From(fixture.Expense.Preparation!).WaitingReason);
    }

    [Fact]
    public async Task A_transfer_debits_the_receiving_and_credits_the_giving_account()
    {
        var fixture = new Fixture();
        await fixture.ReceiveAsync(NormalJournalSourceKindsV1.RecordedCashTransfer);
        var answer = await fixture.Provider.ResolveAsync(Company, Source);

        Assert.NotNull(answer);
        Assert.Equal("finance.cash-transfer", answer.Rule.PostingPurpose);
        Assert.Equal([$"Debit {Keys.Treasury}/{Keys.Cash}/{CashAccount}", $"Credit {Keys.Treasury}/{Keys.Bank}/{BankAccount}"],
            fixture.Sides(answer.Rule));
    }

    [Theory]
    [InlineData("3100", "3300", "Credit cash-exchange/realized-gain/")]
    [InlineData("3400", "3300", "Debit cash-exchange/realized-loss/")]
    [InlineData("3300", "3300", null)]
    public void An_exchange_asks_only_for_the_difference_account_it_needs(string carrying, string target, string? difference)
    {
        var plan = FinanceNormalJournalRulePlanV1.FromExchange(
            Transfer().Preparation with { Kind = CashTransferKind.CurrencyExchange, SourceMoney = new("100", Usd) }, carrying, target);
        var rule = plan.Build(Company, new Accounts().Answer(plan.Questions)).Rule!;

        Assert.Equal(CashExchangeJournalAmountsV1.PostingPurpose, rule.PostingPurpose);
        var sides = plan.Questions.Select(Accounts.Text).ToArray();
        Assert.Equal([$"Debit {Keys.Treasury}/{Keys.Cash}/{CashAccount}", $"Credit {Keys.Treasury}/{Keys.Bank}/{BankAccount}"], sides[..2]);
        Assert.Equal(difference is null ? [] : [difference], sides[2..]);
        // The amounts the exchange provider supplies fit this rule line by line.
        Assert.Equal(CashExchangeJournalAmountsV1.TryCreate(carrying, target)!.Select(line => (line.MappingKey, line.Side)),
            rule.Mappings.Select(mapping => (mapping.MappingKey, mapping.Side.ToString())));
    }

    [Fact]
    public void A_credit_drawdown_a_principal_repayment_and_an_accrual_balance_with_the_documented_components()
    {
        foreach (var (source, expected) in new[]
                 {
                     (Credit("Drawdown", "985", ("principal", "1000"), ("fee", "15"), ("interest", "0")),
                         new[] { "Credit credit/principal/", "Debit credit/fee/", $"Debit treasury/bank/{BankAccount}" }),
                     (Credit("Repayment", "505", ("principal", "500"), ("commission", "5")),
                         ["Debit credit/principal/", "Debit credit/commission/", $"Credit treasury/bank/{BankAccount}"]),
                     (Credit("InterestAccrual", null, ("interest", "100"), ("bsmv", "5")),
                         ["Debit credit/interest/", "Debit credit/bsmv/", "Credit credit/accrued-total/"]),
                 })
        {
            var plan = FinanceNormalJournalRulePlanV1.From(source);
            Assert.Null(plan.WaitingReason);
            Assert.Equal(expected, plan.Questions.Select(Accounts.Text));
            var rule = plan.Build(Company, new Accounts().Answer(plan.Questions)).Rule!;
            var lines = CreditMovementJournalComponentsV1.TryCreate(source, rule, 2);
            Assert.NotNull(lines);
            Assert.True(NormalJournalExactSourceAmountsV1.Valid(lines));
        }
    }

    [Theory]
    [InlineData("interest")]
    [InlineData("bsmv")]
    [InlineData("kkdf")]
    public void A_repayment_that_carries_interest_or_its_taxes_waits_so_an_accrued_expense_is_not_booked_twice(string kind) =>
        Assert.Equal(Reasons.CreditInterestPending,
            FinanceNormalJournalRulePlanV1.From(Credit("Repayment", "1500", ("principal", "500"), (kind, "1000"))).WaitingReason);

    [Fact]
    public async Task Openings_non_cash_credits_foreign_money_and_cash_receipts_never_get_a_rule_here()
    {
        Assert.Equal(Reasons.CreditOpeningNotPosted,
            FinanceNormalJournalRulePlanV1.From(Credit("OpeningBalance", null, ("principal", "1000"))).WaitingReason);
        Assert.Equal(Reasons.CreditNonCashPending,
            FinanceNormalJournalRulePlanV1.From(Credit("NonCashCompensation", "10", ("principal", "10"))).WaitingReason);
        Assert.Equal(Reasons.TlAmountPending,
            FinanceNormalJournalRulePlanV1.From(Credit("Drawdown", "10", ("principal", "10")) with { CurrencyId = Usd }).WaitingReason);
        var money = new MoneyText("250", Usd);
        Assert.Equal(Reasons.TlAmountPending, FinanceNormalJournalRulePlanV1.From(Expense().Preparation with { Money = money }).WaitingReason);
        Assert.Equal(Reasons.TlAmountPending,
            FinanceNormalJournalRulePlanV1.From(Transfer().Preparation with { SourceMoney = money, TargetMoney = money }).WaitingReason);
        var foreign = Receipt() with { Source = Receipt().Source with { CurrencyId = Usd } };
        Assert.Equal(Reasons.TlAmountPending, FinanceNormalJournalRulePlanV1.From(foreign).WaitingReason);

        var fixture = new Fixture { Receipt = Receipt() with { Source = Receipt().Source with { TreasuryKind = FinanceTreasuryAccountKindV1.Cash } } };
        Assert.Null(await fixture.Resolver.ResolveKindAsync(Company, Source));
        Assert.Equal(Reasons.SourceNotEligible, FinanceNormalJournalRulePlanV1.From(fixture.Receipt).WaitingReason);

        await fixture.ReceiveCreditAsync(Credit("OpeningBalance", null, ("principal", "1000")));
        Assert.Equal(Reasons.CreditOpeningNotPosted, (await fixture.AnswerAsync(NormalJournalSourceKindsV1.RecordedCreditMovement, "2")).WaitingReason);
    }

    [Fact]
    public async Task A_missing_mapping_or_row_or_two_keys_on_one_account_waits_with_its_reason_and_reads_no_default_account()
    {
        var fixture = new Fixture();
        fixture.Accounts.NoActiveMapping = true;
        Assert.Equal(Reasons.MappingUnavailable, (await fixture.AnswerAsync(NormalJournalSourceKindsV1.RecordedManualReceipt, "3")).WaitingReason);
        Assert.Null(await fixture.Provider.ResolveAsync(Company, Source));

        fixture.Accounts.NoActiveMapping = false;
        fixture.Accounts.Missing = Keys.Party;
        Assert.Equal(Reasons.MappingPending, (await fixture.AnswerAsync(NormalJournalSourceKindsV1.RecordedManualReceipt, "3")).WaitingReason);

        var plan = FinanceNormalJournalRulePlanV1.From(Credit("Drawdown", "970", ("principal", "1000"), ("fee", "15"), ("commission", "15")));
        var accounts = new Accounts().Answer(plan.Questions);
        var same = accounts with { Accounts = [.. accounts.Accounts.Select((account, index) => index == 2 ? accounts.Accounts[1] : account)] };
        Assert.Equal(Reasons.AccountsNotDistinct, plan.Build(Company, same).WaitingReason);
        Assert.Equal(Reasons.MappingUnavailable, plan.Build(Guid.NewGuid(), accounts).WaitingReason);
    }

    [Theory]
    [InlineData("-5", false)]
    [InlineData("0.00", false)]
    [InlineData("abc1", false)]
    [InlineData("0.01", true)]
    public void Only_a_component_above_zero_asks_for_an_account(string fee, bool asked)
    {
        var plan = FinanceNormalJournalRulePlanV1.From(Credit("Drawdown", "970", ("principal", "1000"), ("fee", fee)));

        Assert.Equal(asked ? 3 : 2, plan.Questions.Count);
    }

    [Fact]
    public async Task A_package_that_names_the_source_wins_and_is_not_bypassed_when_its_version_does_not_match()
    {
        var packaged = new Fixture(packageVersion: "3");
        var answer = await packaged.Provider.ResolveAsync(Company, Source);
        Assert.Equal("SENTETIK-package-purpose", answer!.Rule.PostingPurpose);
        Assert.Equal(0, packaged.Accounts.Reads);

        var stale = new Fixture(packageVersion: "2");
        Assert.Null(await stale.Provider.ResolveAsync(Company, Source));
        Assert.Equal(0, stale.Accounts.Reads);
    }

    [Theory]
    [InlineData(NormalJournalSourceKindsV1.RecordedManualReceipt)]
    [InlineData(NormalJournalSourceKindsV1.RecordedExpensePayment)]
    [InlineData(NormalJournalSourceKindsV1.RecordedCashTransfer)]
    public async Task Without_Finances_reads_no_rule_is_invented_and_a_package_still_answers(string kind)
    {
        var fixture = new Fixture(withFinance: false);

        var answer = await fixture.AnswerAsync(kind, "3");

        Assert.Equal((null, FinanceNormalJournalWaitingReasonsV1.FinanceUnavailable), (answer.Rule, answer.WaitingReason));
        Assert.Null(await fixture.Resolver.ResolveKindAsync(Company, Source));
        Assert.Empty(fixture.Accounts.Asked);
        Assert.NotNull((await new Fixture("3", withFinance: false).AnswerAsync(NormalJournalSourceKindsV1.RecordedManualReceipt, "3")).Rule);
    }

    [Theory]
    [InlineData(ReadOutcome.Unavailable, "finance_unavailable")]
    [InlineData(ReadOutcome.NotFound, "finance_source_not_eligible")]
    [InlineData(ReadOutcome.Denied, "finance_source_not_eligible")]
    public async Task Only_a_failed_Finance_read_is_called_unavailable(ReadOutcome outcome, string reason)
    {
        var answer = await new Fixture { Outcome = outcome }.AnswerAsync(NormalJournalSourceKindsV1.RecordedManualReceipt, "3");

        Assert.Equal((null, reason), (answer.Rule, answer.WaitingReason));
    }

    [Fact]
    public async Task FNS_D259_a_foreign_source_waits_for_its_TL_amount_also_when_an_approved_package_names_it()
    {
        var packaged = new Fixture(packageVersion: "3");
        var foreign = await packaged.Resolver.AnswerAsync(Company, Source, NormalJournalSourceKindsV1.RecordedManualReceipt, "3",
            Profile.ProfileId, Profile.Version, Usd);
        Assert.Equal((null, Reasons.TlAmountPending), (foreign.Rule, foreign.WaitingReason));
        Assert.Null(await packaged.Resolver.ResolveAsync(Company, Source, NormalJournalSourceKindsV1.RecordedManualReceipt, "3",
            Profile.ProfileId, Profile.Version, Usd));
        packaged.Receipt = Receipt() with { Source = Receipt().Source with { CurrencyId = Usd } };
        Assert.Null(await packaged.Provider.ResolveAsync(Company, Source));
        Assert.Equal(0, packaged.Accounts.Reads);

        var lira = await packaged.Resolver.AnswerAsync(Company, Source, NormalJournalSourceKindsV1.RecordedManualReceipt, "3",
            Profile.ProfileId, Profile.Version, Tl);
        Assert.Equal(("SENTETIK-package-purpose", null), (lira.Rule?.PostingPurpose, lira.WaitingReason));
    }

    [Fact]
    public async Task Another_company_version_or_a_changed_actor_gets_no_rule()
    {
        var fixture = new Fixture();
        Assert.Null((await fixture.AnswerAsync(NormalJournalSourceKindsV1.RecordedManualReceipt, "4")).Rule);
        Assert.Null(await fixture.Resolver.ResolveKindAsync(Guid.NewGuid(), Source));
        Assert.Equal(0, fixture.Accounts.Reads);
        fixture.Accounts.DuringRead = () => fixture.User.UserId = Guid.NewGuid().ToString("D");
        Assert.Null((await fixture.AnswerAsync(NormalJournalSourceKindsV1.RecordedManualReceipt, "3")).Rule);
    }

    private static AmountView Visible(string amount) => new(AmountDisclosure.Visible, new MoneyText(amount, Tl));

    private static SourceDetail Receipt() => new(
        new SourceSummary(Source, Company, "SENTETIK-1", "3", SourceStage.Recorded, Guid.NewGuid(), Guid.NewGuid(), BankAccount, Tl, Day, null, Visible("1000")),
        Profile, null, null, At, null, null, new UnallocatedView(AllocationKnowledge.Known, Visible("1000")));

    private static ExpensePaymentView Expense() => new(Source, Company, ExpensePaymentStatus.Recorded,
        new(ExpensePaymentSourceKind.Bank, BankAccount, Item, new("250", Tl), Profile, Day, null, null, "SENTETIK masraf"),
        "SENTETIK-maker", At, "SENTETIK-checker", At, Actor.ToString("D"), At, true, "3");

    private static CashTransferView Transfer() => new(Source, Company,
        new(CashTransferKind.SameCurrency, CashTransferAccountKind.Bank, BankAccount, new("400", Tl), Profile,
            CashTransferAccountKind.Cash, CashAccount, new("400", Tl), Profile, null, Day, null, null, null),
        Actor.ToString("D"), At, true, "3");

    private static CreditMovementSourceV1 Credit(string kind, string? bank, params (string Kind, string Amount)[] components) =>
        new(Source, Company, Guid.NewGuid(), Guid.NewGuid(), Tl, kind, new("SENTETIK dekont", Day, "1"), Day, Day,
            [.. components.Select(component => new CreditMovementSourceComponentV1(component.Kind, component.Amount, null))],
            bank is null ? null : new(BankAccount, bank, "SENTETIK banka"), null, "SENTETIK-checker", "SENTETIK neden");

    /// <summary>A synthetic active mapping: every question has its own account unless the test takes one away.</summary>
    private sealed class Accounts : IFinanceNormalJournalAccountReaderV1
    {
        public bool NoActiveMapping { get; set; }
        public string? Missing { get; set; }
        public Action? DuringRead { get; set; }
        public int Reads { get; private set; }
        public Dictionary<Guid, string> Asked { get; } = [];

        public static string Text(FinanceNormalJournalAccountQuestionV1 question) =>
            $"{question.Side} {question.Purpose}/{question.MappingKey}/{question.TreasuryAccountId ?? question.ExpenseItemId}";

        public FinanceNormalJournalAccountsV1 Answer(IReadOnlyList<FinanceNormalJournalAccountQuestionV1> questions)
        {
            var refs = questions.Select(question =>
            {
                var account = new AccountRef(Company, Guid.NewGuid());
                Asked[account.AccountId] = Text(question);
                return (Question: question, Account: account);
            }).ToArray();
            var mirror = new AccountPlanMirrorV1(Company, "SENTETIK plan", new string('a', 64), Actor, At,
                [.. refs.Select((item, index) => new AccountPlanMirrorRowV1(item.Account, $"SENTETIK-{index}", "SENTETIK hesap"))]);
            return new(mirror, 4, Actor, At, [.. refs.Select(item => item.Question.MappingKey == Missing ? (AccountRef?)null : item.Account)]);
        }

        public Task<FinanceNormalJournalAccountsV1?> ReadAsync(Guid companyId, DateOnly businessDate,
            IReadOnlyList<FinanceNormalJournalAccountQuestionV1> questions, CancellationToken cancellationToken)
        {
            Reads++;
            DuringRead?.Invoke();
            Assert.Equal((Company, Day), (companyId, businessDate));
            return Task.FromResult(NoActiveMapping ? null : Answer(questions));
        }
    }

    private sealed class Fixture : IManualReceiptService, IExpensePaymentService, ICashTransferService, IFinancePermissionPort
    {
        private readonly AccountingDbContext db;
        private readonly Package package;

        public Fixture(string? packageVersion = null, bool withFinance = true)
        {
            var company = new CompanyContext();
            company.Set(Company);
            var correlation = new CorrelationContext();
            correlation.Set("SENTETIK", null, "Test", null, null);
            db = new(new DbContextOptionsBuilder<AccountingDbContext>().UseInMemoryDatabase("SENTETIK-s1-" + Guid.NewGuid()).Options, company);
            package = new Package(packageVersion);
            Resolver = new(db, package, package, Accounts, withFinance ? this : null, withFinance ? this : null, withFinance ? this : null, company, User, correlation);
            Provider = new(Resolver, new(this, this, Resolver, company, User, correlation), this, this, Resolver, this, company, User, correlation);
        }

        /// <summary>The approval's check with Finance's answer given by the test.</summary>
        public NormalJournalDraftSourceHoldPortV1 Holds(IFinanceJournalSourceHoldPortV1? finance) => new(db, package, package, Resolver, finance);

        public Accounts Accounts { get; } = new();
        public TestUser User { get; } = new();
        public FinanceNormalJournalRuleResolverV1 Resolver { get; }
        public FinanceFinancialMovementNormalJournalSourceProviderV1 Provider { get; }
        public SourceDetail Receipt { get; set; } = FinanceNormalJournalRuleResolverV1Tests.Receipt();
        public ReadOutcome Outcome { get; set; } = ReadOutcome.Found;
        public ExpensePaymentView Expense { get; set; } = FinanceNormalJournalRuleResolverV1Tests.Expense();

        public IEnumerable<string> Sides(NormalJournalPostingRuleV1 rule) => rule.Mappings.Select(mapping => Accounts.Asked[mapping.Account.AccountId]);

        public Task<FinanceNormalJournalRuleAnswerV1> AnswerAsync(string kind, string version) =>
            Resolver.AnswerAsync(Company, Source, kind, version, Profile.ProfileId, Profile.Version, Tl);

        public async Task ReceiveAsync(string kind)
        {
            db.FinanceJournalSources.Add(new FinanceJournalSourceRow
            {
                Id = Guid.NewGuid(), CompanyId = Company, SourceId = Source, SourceKind = kind, SourceVersion = "3", CurrencyId = Tl,
                AmountText = "1", OwnerProfileId = Profile.ProfileId, OwnerProfileVersion = Profile.Version, OccurredOn = Day,
                RecordedAtUtc = At, ReceivedAtUtc = At, SourceHash = new string('A', 64), SourceJson = "{}",
            });
            await db.SaveChangesAsync();
        }

        public async Task ReceiveCreditAsync(CreditMovementSourceV1 source)
        {
            var json = JsonSerializer.Serialize(source, FinanceJson.CreateOptions());
            db.CreditMovementProposals.Add(new CreditMovementProposalRow
            {
                Id = Source, CompanyId = Company, MovementId = source.MovementId, SourceJson = json,
                SourceHash = AccountingInventoryCostSourceValidationV1.Sha256(json), MappingStatus = "MappingMissing",
                WaitingReasonsJson = "[]", ReceivedAtUtc = At,
            });
            await db.SaveChangesAsync();
        }

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId, CancellationToken cancellationToken) =>
            Task.FromResult(PermissionDecision.Allowed);
        public Task<ReadResult<SourceDetail>> DetailAuthorizedAsync(FinanceContext c, SourceDetailRequest r, CancellationToken t) =>
            Task.FromResult(new ReadResult<SourceDetail>(Outcome, Outcome == ReadOutcome.Found ? Receipt : null));
        Task<ReadResult<ExpensePaymentView>> IExpensePaymentService.DetailAuthorizedAsync(FinanceContext c, Guid id, CancellationToken t) =>
            Task.FromResult(new ReadResult<ExpensePaymentView>(ReadOutcome.Found, Expense));
        Task<ReadResult<CashTransferView>> ICashTransferService.DetailAuthorizedAsync(FinanceContext c, Guid id, CancellationToken t) =>
            Task.FromResult(new ReadResult<CashTransferView>(ReadOutcome.Found, Transfer()));

        public Task<CommandResult> DraftSaveAsync(FinanceContext c, CommandMetadata m, DraftSaveRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<CommandResult> RecordAsync(FinanceContext c, CommandMetadata m, RecordRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<CommandResult> ReverseAsync(FinanceContext c, CommandMetadata m, ReverseRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<SourcePage>> ListAuthorizedAsync(FinanceContext c, SourceListRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<ExpensePaymentCommandResult> DraftSaveAsync(FinanceContext c, CommandMetadata m, ExpensePaymentDraftSaveRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<ExpensePaymentCommandResult> ApproveAsync(FinanceContext c, CommandMetadata m, ApproveExpensePaymentRequest r, CancellationToken t) => throw new NotSupportedException();
        public Task<ExpensePaymentCommandResult> RecordAsync(FinanceContext c, CommandMetadata m, RecordExpensePaymentRequest r, CancellationToken t) => throw new NotSupportedException();
        Task<ReadResult<ExpensePaymentPage>> IExpensePaymentService.ListAuthorizedAsync(FinanceContext c, string? cursor, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<ExpenseItemCatalogView>> ExpenseItemsAuthorizedAsync(FinanceContext c, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<ExpensePaymentDraftContextView>> DraftContextAuthorizedAsync(FinanceContext c, ExpensePaymentSourceKind k, Guid id, DateOnly d, CancellationToken t) => throw new NotSupportedException();
        public Task<CashTransferPreviewResult> PreviewAsync(FinanceContext c, CashTransferPreparation p, CancellationToken t) => throw new NotSupportedException();
        public Task<CashTransferCommandResult> CommitAsync(FinanceContext c, CommandMetadata m, CommitCashTransferRequest r, CancellationToken t) => throw new NotSupportedException();
        Task<ReadResult<CashTransferPage>> ICashTransferService.ListAuthorizedAsync(FinanceContext c, string? cursor, CancellationToken t) => throw new NotSupportedException();
        public Task<ReadResult<CashTransferAccountContextView>> AccountContextAuthorizedAsync(FinanceContext c, CashTransferAccountKind k, Guid id, DateOnly d, CancellationToken t) => throw new NotSupportedException();
    }

    private sealed class Package(string? version) : IApprovedNormalJournalSourceBindingCatalogV1, IApprovedNormalJournalSourceKindCatalogV1
    {
        public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult(version is null ? null : NormalJournalSourceKindsV1.RecordedManualReceipt);

        public Task<NormalJournalPostingRuleV1?> ResolveAsync(Guid companyId, Guid sourceId, string sourceKind, string sourceVersion,
            string ownerProfileId, string ownerProfileVersion, Guid currencyId, CancellationToken cancellationToken = default)
        {
            if (version != sourceVersion) return Task.FromResult<NormalJournalPostingRuleV1?>(null);
            var debit = new AccountRef(Company, Guid.NewGuid());
            var credit = new AccountRef(Company, Guid.NewGuid());
            var mirror = new AccountPlanMirrorV1(Company, "SENTETIK plan", new string('b', 64), Actor, At,
                [new(debit, "SENTETIK-1", "SENTETIK borç"), new(credit, "SENTETIK-2", "SENTETIK alacak")]);
            return Task.FromResult<NormalJournalPostingRuleV1?>(new(mirror, "SENTETIK-package-purpose", "1", Actor, At,
                [new("d", PostingSide.Debit, debit), new("c", PostingSide.Credit, credit)]));
        }
    }

    private sealed class TestUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId { get; set; } = Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
