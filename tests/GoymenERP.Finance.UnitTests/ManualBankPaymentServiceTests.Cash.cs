using System.Text.Json;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// E-35 (FNS-D204, FNS-D206, FNS-D207, FNS-D209; FNS-D11, FNS-D34, FNS-D65): the cash payment (kasa tediye) is the manual payment
/// with the Cash treasury kind. Same permissions and order: draft, a different person's approval, the final record. Only an
/// approved, active cash account whose passivation does not wait pays; the record asks the CASH book and takes the cash series.
/// </summary>
public sealed partial class ManualBankPaymentServiceTests
{
    private static readonly Guid Cash = Guid.Parse("88888888-8888-4888-8888-888888888888");

    [Fact]
    public async Task A_cash_payment_is_drafted_approved_by_another_person_and_recorded_against_the_cash_book_and_series()
    {
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: 2);
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-draft"), CashDraft(), CancellationToken.None);
        }
        Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);
        Assert.Equal(FinanceTreasuryAccountKindV1.Cash, draft.Resource!.Preparation.TreasuryKind);

        await using (var self = run.Scope("maker", new AllowAll()))
        {
            var selfApproval = await self.Service.ApproveAsync(self.Context, Key("cash-self-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, selfApproval.Outcome);
            Assert.Equal("payment_approval_invalid", Assert.Single(selfApproval.Issues).Code);
        }

        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("cash-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
        }
        Assert.Equal(ManualBankPaymentStatus.Approved, approved.Resource!.Status);

        var balance = new Balance(TreasuryBalanceOutcome.Sufficient);
        var numbers = new SyntheticFinanceRecordNumbers();
        ManualBankPaymentCommandResult recorded;
        await using (var recorder = run.Scope("checker", new AllowAll(), balanceGuard: balance, numbers: numbers))
        {
            recorded = await recorder.Service.RecordAsync(recorder.Context, Key("cash-record"),
                new RecordManualBankPaymentRequest(approved.Resource.Id, approved.Resource.Version, true), CancellationToken.None);
        }
        Assert.Equal((CommandOutcome.Succeeded, ManualBankPaymentStatus.Recorded), (recorded.Outcome, recorded.Resource!.Status));
        Assert.NotNull(recorded.Resource.DocumentNumber);
        var asked = Assert.Single(balance.Asked);
        Assert.Equal((ExpensePaymentSourceKind.Cash, Cash, Currency), (asked.Kind, asked.AccountId, asked.Money.CurrencyId));
        Assert.Equal(SettingsFinanceDocumentPurposeV1.CashPaymentRecord, Assert.Single(numbers.Purposes));

        await using var verify = run.Context();
        var money = await verify.OutgoingMoneyEvents.SingleAsync();
        Assert.Equal((TreasuryKinds.Cash, Cash), (money.TreasuryKind, money.TreasuryAccountId));
        Assert.Equal(TreasuryKinds.Cash, (await verify.ManualBankPayments.SingleAsync()).TreasuryKind);
    }

    [Theory]
    [InlineData(1, false, false, ManualBankPaymentService.CashAccountIneligibleCode)]
    [InlineData(4, false, false, ManualBankPaymentService.CashAccountIneligibleCode)]
    [InlineData(2, true, false, ManualBankPaymentService.CashAccountIneligibleCode)]
    [InlineData(2, false, true, ManualBankPaymentService.CashAccountPassivationPendingCode)]
    public async Task A_cash_payment_from_a_proposed_passive_other_currency_or_passivating_cash_account_is_refused_and_writes_nothing(
        int status, bool otherCurrency, bool passivationPending, string code)
    {
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status, otherCurrency, passivationPending);
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-draft"), CashDraft(), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            var issue = Assert.Single(refused.Issues);
            Assert.Equal(("treasuryAccountId", code), (issue.Field, issue.Code));
        }

        await using var verify = run.Context();
        Assert.Empty(await verify.ManualBankPayments.ToListAsync());
        Assert.Empty(await verify.Set<AuditEvent>().ToListAsync());
    }

    [Theory]
    [InlineData(false, ManualBankPaymentService.CashAccountPassivationPendingCode)]
    [InlineData(true, ManualBankPaymentService.CashAccountIneligibleCode)]
    public async Task A_cash_payment_is_not_approved_while_its_cash_account_is_passivating_or_passive(bool passive, string code)
    {
        // The cash account changed after the draft was prepared: a draft row of an account that is now passivating or passive.
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: passive ? 4 : 2, passivationPending: !passive);
        var paymentId = Guid.NewGuid();
        await using (var seed = run.Context())
        {
            seed.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = paymentId, CompanyId = Company, Version = 1, Status = ManualBankPaymentStatuses.Draft,
                PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Cash, CurrencyId = Currency,
                AmountText = "1250.50", ProfileId = Profile.ToString("D"), ProfileVersion = "1", OccurredOn = OccurredOn,
                Description = "SENTETIK kasa tediye", PreparedBy = "maker", PreparedAtUtc = DateTimeOffset.UtcNow,
                Purpose = (int)ManualBankPaymentPurpose.SupplierPayment, TreasuryKind = TreasuryKinds.Cash,
            });
            await seed.SaveChangesAsync();
        }
        var draft = new { Resource = new { Id = paymentId, Version = "1" } };

        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("cash-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            var issue = Assert.Single(refused.Issues);
            Assert.Equal(("treasuryAccountId", code), (issue.Field, issue.Code));
        }

        await using var verify = run.Context();
        Assert.Equal(ManualBankPaymentStatuses.Draft, (await verify.ManualBankPayments.SingleAsync()).Status);
    }

    [Theory]
    [InlineData(false, ManualBankPaymentService.CashAccountPassivationPendingCode)]
    [InlineData(true, ManualBankPaymentService.CashAccountIneligibleCode)]
    public async Task An_approved_cash_payment_is_not_recorded_once_its_cash_account_became_passivating_or_passive(
        bool passive, string code)
    {
        // #1413 review: the cash account changed after the approval: an approved payment row of an account that is now
        // passivating or passive. The record re-reads the account and refuses before any balance question or write.
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: passive ? 4 : 2, passivationPending: !passive);
        var paymentId = Guid.NewGuid();
        await using (var seed = run.Context())
        {
            seed.ManualBankPayments.Add(new ManualBankPaymentRow
            {
                Id = paymentId, CompanyId = Company, Version = 2, Status = ManualBankPaymentStatuses.Approved,
                PartyId = Party, CompanyAccountId = Account, TreasuryAccountId = Cash, CurrencyId = Currency,
                AmountText = "1250.50", ProfileId = Profile.ToString("D"), ProfileVersion = "1", OccurredOn = OccurredOn,
                Description = "SENTETIK kasa tediye", PreparedBy = "maker", PreparedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = "checker", ApprovedAtUtc = DateTimeOffset.UtcNow,
                Purpose = (int)ManualBankPaymentPurpose.SupplierPayment, TreasuryKind = TreasuryKinds.Cash,
            });
            await seed.SaveChangesAsync();
        }

        var balance = new Balance(TreasuryBalanceOutcome.Sufficient);
        await using (var recorder = run.Scope("checker", new AllowAll(), balanceGuard: balance))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("cash-record-passive"),
                new RecordManualBankPaymentRequest(paymentId, "2", true), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            var issue = Assert.Single(refused.Issues);
            Assert.Equal(("treasuryAccountId", code), (issue.Field, issue.Code));
        }
        Assert.Empty(balance.Asked);

        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
        Assert.Equal(ManualBankPaymentStatuses.Approved, (await verify.ManualBankPayments.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_cash_payment_that_would_take_the_cash_account_below_zero_is_refused_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: 2);
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-draft"), CashDraft(), CancellationToken.None);
        }
        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("cash-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }

        // FNS-D11: a movement that would push the cash balance below zero is not saved.
        var balance = new Balance(TreasuryBalanceOutcome.Insufficient);
        await using (var recorder = run.Scope("checker", new AllowAll(), balanceGuard: balance))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("cash-record"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal(TreasuryBalanceAnswer.InsufficientCode, Assert.Single(refused.Issues).Code);
        }
        Assert.Equal(ExpensePaymentSourceKind.Cash, Assert.Single(balance.Asked).Kind);

        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
        Assert.Equal(ManualBankPaymentStatuses.Approved, (await verify.ManualBankPayments.SingleAsync()).Status);
    }

    [Fact]
    public async Task A_cash_payment_with_a_bank_reference_is_refused_and_the_bank_payload_never_names_a_treasury_kind()
    {
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: 2);
        var cash = CashDraft();
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-reference"),
                cash with { Preparation = cash.Preparation with { BankReference = "SENTETIK-REF" } }, CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            var issue = Assert.Single(refused.Issues);
            Assert.Equal(("bankReference", ManualBankPaymentService.CashBankReferenceNotAllowedCode), (issue.Field, issue.Code));

            var bank = await maker.Service.DraftSaveAsync(maker.Context, Key("bank-draft"), Draft(), CancellationToken.None);
            Assert.Null(bank.Resource!.Preparation.TreasuryKind);
            Assert.DoesNotContain("treasuryKind", JsonSerializer.Serialize(bank.Resource,
                new JsonSerializerOptions(JsonSerializerDefaults.Web)), StringComparison.OrdinalIgnoreCase);
        }

        // The bank request hash is unchanged: a request without the kind serializes as before.
        Assert.Equal(ManualBankPaymentService.Hash(Draft()),
            ManualBankPaymentService.Hash(Draft() with { Preparation = Draft().Preparation with { TreasuryKind = null } }));
        Assert.NotEqual(ManualBankPaymentService.Hash(Draft()), ManualBankPaymentService.Hash(cash));
    }

    [Fact]
    public async Task A_cash_payment_dated_after_the_business_day_is_refused_at_draft_save_and_a_bank_one_is_not()
    {
        // FNS-D216 (Sinan, 15 December 2026 — "kasada ileri tarih yok"); the bank payment keeps its own date rule.
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: 2);
        var farFuture = new DateOnly(2999, 1, 1);
        ManualBankPaymentCommandResult cash;
        ManualBankPaymentCommandResult bank;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            cash = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-future"),
                CashDraft() with { Preparation = CashDraft().Preparation with { OccurredOn = farFuture } }, CancellationToken.None);
            bank = await maker.Service.DraftSaveAsync(maker.Context, Key("bank-future"),
                Draft() with { Preparation = Draft().Preparation with { OccurredOn = farFuture } }, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.ValidationFailed, "occurredOn", FinanceCashMovementDate.FutureDatedCode),
            (cash.Outcome, Assert.Single(cash.Issues).Field, cash.Issues[0].Code));
        Assert.DoesNotContain(bank.Issues, issue => issue.Code == FinanceCashMovementDate.FutureDatedCode);
        await using var verify = run.Context();
        Assert.DoesNotContain(await verify.ManualBankPayments.ToListAsync(), row => row.TreasuryKind == TreasuryKinds.Cash);
    }

    [Fact]
    public async Task A_stored_cash_payment_date_after_the_business_day_is_refused_at_record_and_writes_no_money()
    {
        // FNS-D216: the record re-checks the stored date (as when the clock moved back since the draft was saved).
        await using var run = await Run.StartAsync();
        await SeedCashAsync(run, status: 2);
        ManualBankPaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("cash-draft"), CashDraft(), CancellationToken.None);
        }
        ManualBankPaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll()))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("cash-approve"),
                new ApproveManualBankPaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);
        }
        var balance = new Balance(TreasuryBalanceOutcome.Sufficient);
        ManualBankPaymentCommandResult refused;
        await using (var recorder = run.Scope("checker", new AllowAll(), balanceGuard: balance,
            clock: FinanceCashDateTestClock.DayBefore(OccurredOn)))
        {
            refused = await recorder.Service.RecordAsync(recorder.Context, Key("cash-record-future"),
                new RecordManualBankPaymentRequest(approved.Resource!.Id, approved.Resource.Version, true), CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.ValidationFailed, FinanceCashMovementDate.FutureDatedCode),
            (refused.Outcome, Assert.Single(refused.Issues).Code));
        Assert.Empty(balance.Asked);
        await using var verify = run.Context();
        Assert.Empty(await verify.OutgoingMoneyEvents.ToListAsync());
        Assert.Equal(TreasuryKinds.Cash, (await verify.ManualBankPayments.SingleAsync()).TreasuryKind);
    }

    private static ManualBankPaymentDraftSaveRequest CashDraft() => new(null, null,
        new ManualBankPaymentPreparation(Party, Account, Cash, new MoneyText("1250.50", Currency),
            new ProfileReference(Profile.ToString("D"), "1"), OccurredOn, null, null, "SENTETIK kasa tediye",
            ManualBankPaymentPurpose.SupplierPayment, FinanceTreasuryAccountKindV1.Cash),
        null);

    private static async Task SeedCashAsync(Run run, int status, bool otherCurrency = false, bool passivationPending = false)
    {
        await using var context = run.Context();
        context.CashAccounts.Add(new CashAccountRow
        {
            Id = Cash,
            CompanyId = Company,
            CurrencyId = otherCurrency ? Guid.Parse("99999999-9999-4999-8999-999999999999") : Currency,
            DisplayName = "SENTETIK kasa",
            Status = status,
            Version = 2,
            ProposedBy = "SENTETIK-cash-maker",
            ProposedAtUtc = DateTimeOffset.UtcNow,
            DecidedBy = status == 1 ? null : "SENTETIK-cash-checker",
            DecidedAtUtc = status == 1 ? null : DateTimeOffset.UtcNow,
            ChangeKind = passivationPending ? 1 : null,
            ChangeStatus = passivationPending ? 1 : null,
            ChangeProposedBy = passivationPending ? "SENTETIK-cash-maker" : null,
            ChangeProposedAtUtc = passivationPending ? DateTimeOffset.UtcNow : null,
            UpdatedAtUtc = DateTimeOffset.UtcNow,
        });
        await context.SaveChangesAsync();
    }
}
