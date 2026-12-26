using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>FNS-D25 (and the FNS-D50 cash passivation gate) service behavior in memory. SENTETIK / NOT_ENV; not SQL or
/// browser evidence.</summary>
public sealed partial class ExpensePaymentServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Currency = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Bank = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Profile = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid Cash = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly DateOnly OccurredOn = new(2026, 11, 10);
    private const int PassivationChange = 1;
    private const int PendingChange = 1;
    private const int RejectedChange = 3;

    [Fact]
    public async Task Draft_approve_record_and_replay_keep_one_recorded_row_and_no_second_movement()
    {
        await using var run = await Run.StartAsync();
        var approved = await DraftAndApproveAsync(run);

        var request = new RecordExpensePaymentRequest(approved.Id, approved.Version, PaymentConfirmed: true);
        ExpensePaymentCommandResult recorded;
        await using (var recorder = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            recorded = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"), request,
                CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Recorded, true, "3"),
            (recorded.Outcome, recorded.Resource!.Status, recorded.Resource.PaymentConfirmed, recorded.Resource.Version));

        await using (var replayActor = run.Scope("checker", new AllowAll(),
                         new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            var replay = await replayActor.Service.RecordAsync(replayActor.Context, Key("record-1"), request,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, recorded.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
        }

        await using var verify = run.Context();
        var row = await verify.ExpensePayments.SingleAsync();
        Assert.Equal((ExpensePaymentStatuses.Recorded, SingleExpenseItemCatalog.GeneralExpenseId, "SENTETIK kirtasiye"),
            (row.Status, row.ExpenseItemId, row.Description));
        Assert.Equal(3, await verify.ExpensePaymentCommands.CountAsync());
        Assert.Equal(3, await verify.Set<AuditEvent>().CountAsync());
        Assert.Equal(0, await verify.OutgoingMoneyEvents.CountAsync());
    }

    [Fact]
    public async Task Expense_payment_reads_its_own_money_profile_and_never_the_manual_bank_payment_profile()
    {
        Assert.Equal("finance.expense-payment.v1", FinanceMoneyOperations.ExpensePaymentV1);
        Assert.Equal(FinanceMoneyOperations.ExpensePaymentV1, MoneyProfileAuthoringCatalogV1.ExpensePaymentOperation);
        Assert.Contains(MoneyProfileAuthoringCatalogV1.Targets(ApprovedUnitProfileCatalog.GdcCompanyId),
            target => target.Operation == FinanceMoneyOperations.ExpensePaymentV1);
        // The Settings money profile screen lists and accepts this row (the same write path as every authoring target).
        Assert.True(MoneyProfileAuthoringCatalogV1.Allows(ApprovedUnitProfileCatalog.GdcCompanyId,
            SettingsCurrencyIdentitiesV1.TurkishLira, FinanceMoneyOperations.ExpensePaymentV1));
        // FNS-D55: every seed company's approved TRY row lists the key with the manual bank payment's values, so the
        // payment works before any authored profile.
        Assert.All(ApprovedMoneyProfileCatalog.Approved.Entries,
            row => Assert.True(row.Operations.Contains(FinanceMoneyOperations.ExpensePaymentV1) && row.Scale == 2));
        var gdc = new CompanyContext();
        gdc.Set(ApprovedUnitProfileCatalog.GdcCompanyId);
        var approved = await new ApprovedSettingsPrerequisiteProvider(gdc, new GdcActor()).GetMoneyProfileAsync(
            SettingsCurrencyIdentitiesV1.TurkishLira, FinanceMoneyOperations.ExpensePaymentV1, OccurredOn);
        Assert.Equal((FinanceMoneyOperations.ExpensePaymentV1, ApprovedMoneyProfileCatalog.GdcTurkishLiraV1.ProfileId, 2),
            (approved.Operation, approved.Profile.ProfileId, approved.Scale));

        await using var run = await Run.StartAsync();
        await using (var legacy = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard(),
                         FinanceMoneyOperations.ManualBankPaymentV1))
        {
            var refused = await legacy.Service.DraftSaveAsync(legacy.Context, Key("draft-legacy"), Draft(),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, refused.Outcome);
            Assert.Equal("settings_provider_unavailable", Assert.Single(refused.Issues).Code);
        }

        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var saved = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-own"), Draft(),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
        }

        await using var verify = run.Context();
        Assert.Equal(1, await verify.ExpensePayments.CountAsync());
    }

    [Fact]
    public async Task Registered_unavailable_balance_refuses_the_record_and_keeps_the_payment_approved()
    {
        await using var run = await Run.StartAsync();
        var approved = await DraftAndApproveAsync(run);

        await using (var recorder = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"),
                new RecordExpensePaymentRequest(approved.Id, approved.Version, PaymentConfirmed: true),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, refused.Outcome);
            Assert.Null(refused.Resource);
            Assert.Equal(TreasuryBalanceAnswer.UnavailableCode, Assert.Single(refused.Issues).Code);
        }

        await using var verify = run.Context();
        Assert.Equal(ExpensePaymentStatuses.Approved, (await verify.ExpensePayments.SingleAsync()).Status);
        Assert.Equal(2, await verify.ExpensePaymentCommands.CountAsync());
    }

    [Fact]
    public async Task Insufficient_balance_is_refused_never_clipped()
    {
        await using var run = await Run.StartAsync();
        var approved = await DraftAndApproveAsync(run);

        await using (var recorder = run.Scope("checker", new AllowAll(),
                         new FixedBalance(TreasuryBalanceOutcome.Insufficient)))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"),
                new RecordExpensePaymentRequest(approved.Id, approved.Version, PaymentConfirmed: true),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal(TreasuryBalanceAnswer.InsufficientCode, Assert.Single(refused.Issues).Code);
        }

        await using var verify = run.Context();
        var row = await verify.ExpensePayments.SingleAsync();
        Assert.Equal((ExpensePaymentStatuses.Approved, "1250.50", false), (row.Status, row.AmountText,
            row.PaymentConfirmed));
    }

    [Fact]
    public async Task Unconfirmed_record_is_refused_and_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        var approved = await DraftAndApproveAsync(run);

        await using (var recorder = run.Scope("checker", new AllowAll(),
                         new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"),
                new RecordExpensePaymentRequest(approved.Id, approved.Version, PaymentConfirmed: false),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
        }

        await using var verify = run.Context();
        Assert.Equal(ExpensePaymentStatuses.Approved, (await verify.ExpensePayments.SingleAsync()).Status);
        Assert.Equal(2, await verify.ExpensePaymentCommands.CountAsync());
    }

    [Fact]
    public async Task Preparer_cannot_approve_their_own_draft()
    {
        await using var run = await Run.StartAsync();
        await using var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard());
        var draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        var sameActor = await maker.Service.ApproveAsync(maker.Context, Key("approve-maker"),
            new ApproveExpensePaymentRequest(draft.Resource!.Id, draft.Resource.Version), CancellationToken.None);

        Assert.Equal(CommandOutcome.ValidationFailed, sameActor.Outcome);
        Assert.Equal("payment_approval_invalid", Assert.Single(sameActor.Issues).Code);
        await using var verify = run.Context();
        Assert.Equal(ExpensePaymentStatuses.Draft, (await verify.ExpensePayments.SingleAsync()).Status);
    }

    /// <summary>FNS-D118: with no separate send step, every reviser of the draft is on the preparer's side and cannot
    /// approve it; an approver who never saved the draft can.</summary>
    [Fact]
    public async Task Fns_d118_reviser_of_the_draft_is_a_preparer_and_cannot_approve_it_and_a_third_actor_can()
    {
        await using var run = await Run.StartAsync();
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }

        ExpensePaymentCommandResult revised;
        ExpensePaymentCommandResult reviserApproval;
        await using (var reviser = run.Scope("reviser", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            revised = await reviser.Service.DraftSaveAsync(reviser.Context, Key("draft-2"),
                Draft("SENTETIK revize kirtasiye") with
                {
                    PaymentId = draft.Resource!.Id,
                    ExpectedVersion = draft.Resource.Version,
                },
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, revised.Outcome);
            reviserApproval = await reviser.Service.ApproveAsync(reviser.Context, Key("approve-reviser"),
                new ApproveExpensePaymentRequest(revised.Resource!.Id, revised.Resource.Version),
                CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.ValidationFailed, reviserApproval.Outcome);
        Assert.Equal("payment_approval_invalid", Assert.Single(reviserApproval.Issues).Code);
        await using (var verify = run.Context())
        {
            Assert.Equal(ExpensePaymentStatuses.Draft, (await verify.ExpensePayments.SingleAsync()).Status);
        }

        ExpensePaymentCommandResult checkerApproval;
        await using (var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            checkerApproval = await checker.Service.ApproveAsync(checker.Context, Key("approve-checker"),
                new ApproveExpensePaymentRequest(revised.Resource.Id, revised.Resource.Version),
                CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Approved),
            (checkerApproval.Outcome, checkerApproval.Resource!.Status));
    }

    /// <summary>FNS-D118: only a successful draft save puts the actor on the preparer's side; a refused one does not.</summary>
    [Fact]
    public async Task Fns_d118_actor_whose_draft_revision_was_refused_is_not_a_preparer()
    {
        await using var run = await Run.StartAsync();
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }

        await using var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard());
        var stale = await checker.Service.DraftSaveAsync(checker.Context, Key("draft-stale"),
            Draft("SENTETIK revize kirtasiye") with { PaymentId = draft.Resource!.Id, ExpectedVersion = "7" },
            CancellationToken.None);
        Assert.Equal(CommandOutcome.VersionConflict, stale.Outcome);
        var approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-checker"),
            new ApproveExpensePaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Approved),
            (approved.Outcome, approved.Resource!.Status));
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public async Task Draft_without_a_description_is_refused_and_writes_nothing(string description)
    {
        await using var run = await Run.StartAsync();
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"),
                Draft(description: description), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, refused.Outcome);
            Assert.Equal("expense_payment_description_required", Assert.Single(refused.Issues).Code);
        }

        await using var verify = run.Context();
        Assert.Equal(0, await verify.ExpensePayments.CountAsync());
        Assert.Equal(0, await verify.ExpensePaymentCommands.CountAsync());
    }

    [Fact]
    public async Task Draft_naming_an_unknown_expense_item_is_refused()
    {
        await using var run = await Run.StartAsync();
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"),
                Draft(expenseItemId: Guid.Parse("88888888-8888-4888-8888-888888888888")), CancellationToken.None);
            Assert.Equal("expense_item_unknown", Assert.Single(refused.Issues).Code);
        }

        await using var verify = run.Context();
        Assert.Equal(0, await verify.ExpensePayments.CountAsync());
    }

    [Fact]
    public async Task Same_key_with_another_payload_is_an_idempotency_conflict()
    {
        await using var run = await Run.StartAsync();
        await using var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard());
        var first = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        var second = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"),
            Draft(description: "SENTETIK baska aciklama"), CancellationToken.None);

        Assert.Equal((CommandOutcome.Succeeded, CommandOutcome.IdempotencyConflict), (first.Outcome, second.Outcome));
        await using var verify = run.Context();
        Assert.Equal(1, await verify.ExpensePayments.CountAsync());
    }

    [Fact]
    public async Task Stale_version_is_a_recorded_conflict_that_the_same_key_replays()
    {
        await using var run = await Run.StartAsync();
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(), CancellationToken.None);
        }

        var stale = new ApproveExpensePaymentRequest(draft.Resource!.Id, "7");
        await using (var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var conflict = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"), stale,
                CancellationToken.None);
            Assert.Equal(CommandOutcome.VersionConflict, conflict.Outcome);
        }

        await using (var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var replay = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"), stale,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, true), (replay.Outcome, replay.IsReplay));
        }

        await using var verify = run.Context();
        Assert.Equal(ExpensePaymentStatuses.Draft, (await verify.ExpensePayments.SingleAsync()).Status);
    }

    [Fact]
    public async Task Denied_permission_writes_nothing()
    {
        await using var run = await Run.StartAsync();
        await using (var maker = run.Scope("maker", new FixedPermission(PermissionDecision.Denied),
                         new UnavailableTreasuryBalanceGuard()))
        {
            var denied = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), Draft(),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, denied.Outcome);
        }

        await using var verify = run.Context();
        Assert.Equal(0, await verify.ExpensePayments.CountAsync());
        Assert.Equal(0, await verify.ExpensePaymentCommands.CountAsync());
    }

    [Fact]
    public async Task Catalog_offers_the_single_item_by_identity()
    {
        await using var run = await Run.StartAsync();
        await using var reader = run.Scope("reader", new AllowAll(), new UnavailableTreasuryBalanceGuard());
        var catalog = await reader.Service.ExpenseItemsAuthorizedAsync(reader.Context, CancellationToken.None);

        Assert.Equal(ReadOutcome.Found, catalog.Outcome);
        var item = Assert.Single(catalog.Resource!.Items);
        Assert.Equal((SingleExpenseItemCatalog.GeneralExpenseId, SingleExpenseItemCatalog.GeneralExpenseCode),
            (item.Id, item.Code));
    }

    [Fact]
    public async Task A_draft_prepared_before_the_passivation_proposal_is_not_approved_while_it_waits()
    {
        await using var run = await Run.StartAsync();
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), CashDraft(), CancellationToken.None);
        }
        Assert.Equal(CommandOutcome.Succeeded, draft.Outcome);

        // FNS-D65: the passivation is proposed after the draft; until it is decided the approval is refused.
        await run.SetCashChangeAsync(PassivationChange, PendingChange);
        var approve = new ApproveExpensePaymentRequest(draft.Resource!.Id, draft.Resource.Version);
        await using (var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var refused = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"), approve, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "expense_payment_treasury_account_passivation_pending"),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
            Assert.Null(refused.Resource);
        }

        await using (var verify = run.Context())
        {
            Assert.Equal(ExpensePaymentStatuses.Draft, (await verify.ExpensePayments.SingleAsync()).Status);
            Assert.Equal(1, await verify.ExpensePaymentCommands.CountAsync());
        }

        // The passivation is rejected: the same key now approves the draft.
        await run.SetCashChangeAsync(PassivationChange, RejectedChange);
        await using (var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"), approve, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Approved),
                (approved.Outcome, approved.Resource!.Status));
        }
    }

    [Fact]
    public async Task A_cash_account_whose_passivation_waits_pays_nothing_new_and_pays_again_after_a_rejection()
    {
        await using var run = await Run.StartAsync();
        await run.SetCashChangeAsync(PassivationChange, PendingChange);

        // FNS-D50: the draft save refuses the cash account and the draft context does not offer it.
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            var refused = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-pending"), CashDraft(),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "expense_payment_treasury_account_passivation_pending"),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
            Assert.Null(refused.Resource);
            var offered = await maker.Service.DraftContextAuthorizedAsync(maker.Context, ExpensePaymentSourceKind.Cash,
                Cash, OccurredOn, CancellationToken.None);
            Assert.Equal(ReadOutcome.NotFound, offered.Outcome);
        }

        await using (var verify = run.Context())
        {
            Assert.Equal(0, await verify.ExpensePayments.CountAsync());
            Assert.Equal(0, await verify.ExpensePaymentCommands.CountAsync());
        }

        // A draft approved before the passivation was proposed is not recorded while it waits.
        await run.SetCashChangeAsync(PassivationChange, RejectedChange);
        var approved = await DraftAndApproveAsync(run, CashDraft());
        await run.SetCashChangeAsync(PassivationChange, PendingChange);
        var request = new RecordExpensePaymentRequest(approved.Id, approved.Version, PaymentConfirmed: true);
        await using (var recorder = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            var refused = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"), request,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "expense_payment_treasury_account_passivation_pending"),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        await using (var verify = run.Context())
        {
            Assert.Equal(ExpensePaymentStatuses.Approved, (await verify.ExpensePayments.SingleAsync()).Status);
            Assert.Equal(2, await verify.ExpensePaymentCommands.CountAsync());
        }

        // The passivation is rejected: no longer pending, so the same key records the payment.
        await run.SetCashChangeAsync(PassivationChange, RejectedChange);
        await using (var recorder = run.Scope("checker", new AllowAll(), new FixedBalance(TreasuryBalanceOutcome.Sufficient)))
        {
            var recorded = await recorder.Service.RecordAsync(recorder.Context, Key("record-1"), request,
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, false, ExpensePaymentStatus.Recorded),
                (recorded.Outcome, recorded.IsReplay, recorded.Resource!.Status));
            var offered = await recorder.Service.DraftContextAuthorizedAsync(recorder.Context,
                ExpensePaymentSourceKind.Cash, Cash, OccurredOn, CancellationToken.None);
            Assert.Equal((ReadOutcome.Found, Currency), (offered.Outcome, offered.Resource!.CurrencyId));
        }
    }

    private static async Task<ExpensePaymentView> DraftAndApproveAsync(Run run,
        ExpensePaymentDraftSaveRequest? draftRequest = null)
    {
        ExpensePaymentCommandResult draft;
        await using (var maker = run.Scope("maker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            draft = await maker.Service.DraftSaveAsync(maker.Context, Key("draft-1"), draftRequest ?? Draft(),
                CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Draft), (draft.Outcome, draft.Resource!.Status));
        ExpensePaymentCommandResult approved;
        await using (var checker = run.Scope("checker", new AllowAll(), new UnavailableTreasuryBalanceGuard()))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-1"),
                new ApproveExpensePaymentRequest(draft.Resource.Id, draft.Resource.Version), CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, ExpensePaymentStatus.Approved),
            (approved.Outcome, approved.Resource!.Status));
        return approved.Resource;
    }

    private static CommandMetadata Key(string value) => new(value);

    private static ExpensePaymentDraftSaveRequest Draft(string description = "SENTETIK kirtasiye",
        Guid? expenseItemId = null) => new(null, null,
        new ExpensePaymentPreparation(ExpensePaymentSourceKind.Bank, Bank,
            expenseItemId ?? SingleExpenseItemCatalog.GeneralExpenseId, new MoneyText("1250.50", Currency),
            new ProfileReference(Profile.ToString("D"), "1"), OccurredOn, null, null, description, SyntheticPayees.Employee));

    /// <summary>A SENTETIK cash source of the same currency (the cash account seeded by <see cref="Run"/>).</summary>
    private static ExpensePaymentDraftSaveRequest CashDraft() => new(null, null,
        new ExpensePaymentPreparation(ExpensePaymentSourceKind.Cash, Cash, SingleExpenseItemCatalog.GeneralExpenseId,
            new MoneyText("1250.50", Currency), new ProfileReference(Profile.ToString("D"), "1"), OccurredOn, null, null,
            "SENTETIK kirtasiye", SyntheticPayees.Employee));

    /// <summary>
    /// The in-memory store. By default every draft it stores is a draft prepared before FNS-D208 (its record-first marker is
    /// absent, as for every row the migration found), so the approve-then-record goldens below keep proving that order;
    /// <paramref name="recordFirst"/> keeps the service's own marker (the order of every draft prepared from now on).
    /// </summary>
    private sealed class Run(string databaseName, bool recordFirst = false) : IAsyncDisposable
    {
        public static async Task<Run> StartAsync(bool recordFirst = false)
        {
            var run = new Run($"finance-fns-d25-{Guid.NewGuid():N}", recordFirst);
            await using var context = run.Context();
            context.BankAccounts.Add(new BankAccountRow
            {
                Id = Bank,
                CompanyId = Company,
                CurrencyId = Currency,
                DisplayName = "SENTETIK banka",
                BankName = "SENTETIK",
                AccountType = "Vadesiz",
                Iban = "TR330006100519786457841326",
                MoneyMovementEligible = true,
                Status = 2,
                Version = 2,
                ProposedBy = "bank-maker",
                ProposedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = "bank-checker",
                ApprovedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            context.CashAccounts.Add(new CashAccountRow
            {
                Id = Cash,
                CompanyId = Company,
                CurrencyId = Currency,
                DisplayName = "SENTETIK kasa",
                Status = 2,
                Version = 2,
                ProposedBy = "cash-maker",
                ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "cash-checker",
                DecidedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();
            return run;
        }

        /// <summary>Stages a synthetic proposal or its rejection, respecting the cash master's transition guard.</summary>
        public async Task SetCashChangeAsync(int kind, int status)
        {
            await using var context = Context();
            var cash = await context.CashAccounts.SingleAsync(candidate => candidate.Id == Cash);
            cash.ChangeKind = kind;
            cash.ChangeStatus = status;
            if (status == PendingChange)
            {
                cash.ChangeProposedBy = "cash-maker";
                cash.ChangeProposedAtUtc = DateTimeOffset.UtcNow;
            }
            cash.ChangeDecidedBy = status == PendingChange ? null : "cash-checker";
            cash.ChangeDecidedAtUtc = status == PendingChange ? null : DateTimeOffset.UtcNow;
            cash.ChangeRejectionReason = status == RejectedChange ? "SENTETIK gerekce" : null;
            cash.Version = checked(cash.Version + 1);
            cash.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await context.SaveChangesAsync();
        }

        public FinanceDbContext Context()
        {
            var company = new CompanyContext();
            company.Set(Company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, company);
        }

        public Scope Scope(string actor, IFinancePermissionPort permission, IFinanceTreasuryBalanceGuard balance,
            string? moneyOperation = FinanceMoneyOperations.ExpensePaymentV1, TimeProvider? time = null)
        {
            var company = new CompanyContext();
            company.Set(Company);
            var collector = new AuditEventCollector();
            var context = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(recordFirst
                    ? [new AuditSaveChangesInterceptor(collector, company)]
                    : [new LegacyExpensePaymentDrafts(), new AuditSaveChangesInterceptor(collector, company)]).Options, company);
            var service = new ExpensePaymentService(context, company, new User(actor), permission,
                new SingleExpenseItemCatalog(), balance, new SettingsPort(), new OpenPeriod(), collector,
                new ExpensePaymentBinding(moneyOperation),
                new ExpensePaymentAuditEnvelopes(
                    Envelope(FinancePermissionNames.ExpensePaymentDraftSave),
                    Envelope(FinancePermissionNames.ExpensePaymentApprove),
                    Envelope(FinancePermissionNames.ExpensePaymentRecord)),
                time ?? TimeProvider.System, documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new SyntheticFinanceBankEvidence(),
                payeeParties: new SyntheticPayees(), payeeEmployees: new SyntheticPayees());
            return new Scope(context, service,
                new FinanceContext(Company, actor, $"fns-d25-{Guid.NewGuid():N}", null));
        }

        public async ValueTask DisposeAsync()
        {
            await using var context = Context();
            await context.Database.EnsureDeletedAsync();
        }

        private static FinanceAuditEnvelope Envelope(string permission) =>
            new(permission, ["SENTETIK-FINANCE"], "Web");
    }

    private sealed class Scope(FinanceDbContext db, ExpensePaymentService service, FinanceContext context)
        : IAsyncDisposable
    {
        public IExpensePaymentService Service => service;
        public FinanceDbContext Db => db;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed class GdcActor : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => "SENTETIK-settings-reader";
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { ApprovedUnitProfileCatalog.GdcCompanyId };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class FixedPermission(PermissionDecision decision) : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(decision);
    }

    private sealed class FixedBalance(TreasuryBalanceOutcome outcome) : IFinanceTreasuryBalanceGuard
    {
        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context,
            ExpensePaymentSourceKind sourceKind, Guid treasuryAccountId, MoneyText money,
            CancellationToken cancellationToken) => Task.FromResult(new TreasuryBalanceAnswer(outcome,
            outcome switch
            {
                TreasuryBalanceOutcome.Insufficient => TreasuryBalanceAnswer.InsufficientCode,
                TreasuryBalanceOutcome.Unavailable => TreasuryBalanceAnswer.UnavailableCode,
                _ => null,
            }));
    }

    private sealed class SettingsPort : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) =>
            // FNS-D48/FNS-D55: only the expense payment's own row is published here; the manual bank payment's
            // profile key answers unavailable, as Settings does for an operation it has no row for.
            operation == FinanceMoneyOperations.ExpensePaymentV1
                ? Task.FromResult(new MoneyProfileV1(Company, Currency, "TRY", operation,
                    new ProfileVersionV1(Profile, 1), 2, true, new DateOnly(2026, 1, 1), null))
                : throw new SettingsPrerequisiteException("settings_provider_unavailable");

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn,
            DateOnly? valueOn, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    private sealed class OpenPeriod : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.Open, null));
    }

    private sealed class User(string actor) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
