using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// E-35 (FNS-D206, FNS-D207, FNS-D209, FNS-D211, FNS-D212; FNS-D11) through the real receipt service, in memory: a cash receipt
/// is recorded at once into the cash book with its own number series and waits for approval; another person approves it, or
/// rejects it, the rejection writing its own reversal in the cash book (checked on the CASH kind) and its rejection record.
/// The recorder can never decide; a distributed receipt or an uncovered cash book refuses the rejection and writes nothing.
/// SENTETIK / NOT_ENV; the real-SQL proof is <c>FinanceRecordSqlServerRelationalAcceptanceTests.CashReceipt</c>.
/// </summary>
public sealed partial class CashReceiptServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid Currency = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Bank = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Party = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Account = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Profile = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid OtherCompany = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly DateOnly OccurredOn = new(2026, 12, 10);
    // FNS-D214: the decision's business day (Europe/Istanbul of the clock below: 2026-12-11 12:00 local).
    private static readonly DateOnly Today = new(2026, 12, 11);
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 9, 0, 0, TimeSpan.Zero);
    private const string Cashier = "SENTETIK-kasiyer";
    private const string Checker = "SENTETIK-onaylayan";

    [Fact]
    public async Task A_cash_receipt_is_recorded_into_the_cash_book_with_its_own_series_and_waits_for_approval()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = await run.RecordCashAsync(cash, "500.00", "recorded");

        Assert.Equal(CommandOutcome.Succeeded, recorded.Outcome);
        var detail = recorded.Resource!;
        Assert.Equal((FinanceTreasuryAccountKindV1?)FinanceTreasuryAccountKindV1.Cash, detail.Source.TreasuryKind);
        Assert.Equal(CashReceiptApprovalStatusV1.Pending, detail.CashApproval!.Status);
        Assert.Equal(SettingsFinanceDocumentPurposeV1.CashReceiptRecord, Assert.Single(run.Numbers.Purposes));
        await using var db = run.Context();
        var moneyEvent = await db.MoneyEvents.SingleAsync();
        Assert.Equal((TreasuryKinds.Cash, cash), (moneyEvent.TreasuryKind, moneyEvent.TreasuryAccountId));
        Assert.Equal(ReceiptApprovalStatuses.Pending, (await db.ReceiptDrafts.SingleAsync()).ApprovalStatus);
        // A bank receipt's JSON has neither member, so its hash and answers are unchanged.
        var bankJson = JsonSerializer.Serialize(Save(Bank, null, null), FinanceJson.CreateOptions());
        Assert.DoesNotContain("treasuryKind", bankJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_cash_draft_refuses_a_bank_reference_POS_facts_and_an_ineligible_cash_account()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var passive = await run.SeedCashAccountAsync(status: 4);
        await using var receipts = run.Receipts(Cashier);
        async Task<string?> RefusalAsync(DraftSaveRequest request, string key) =>
            Assert.Single((await receipts.Service.DraftSaveAsync(receipts.Context, Key(key), request, CancellationToken.None))
                .Issues).Code;

        Assert.Equal(ReceiptDraftService.CashBankReferenceNotAllowedCode,
            await RefusalAsync(Save(cash, FinanceTreasuryAccountKindV1.Cash, "SENTETIK-REF"), "reference"));
        Assert.Equal(ReceiptDraftService.CashPosNotAllowedCode, await RefusalAsync(
            Save(cash, FinanceTreasuryAccountKindV1.Cash, null) with
            {
                Preparation = Save(cash, FinanceTreasuryAccountKindV1.Cash, null).Preparation with
                { Pos = new PosCollectionInput("10.00", PosCommissionBearer.Company) },
            }, "pos"));
        Assert.Equal(ManualBankPaymentService.CashAccountIneligibleCode,
            await RefusalAsync(Save(passive, FinanceTreasuryAccountKindV1.Cash, null), "passive"));
        await using var db = run.Context();
        Assert.Empty(await db.ReceiptDrafts.ToListAsync());
    }

    [Fact]
    public async Task Another_person_approves_once_the_recorder_never_and_a_replay_answers_the_same()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "approve")).Resource!;

        await using (var self = run.Approvals(Cashier))
        {
            var refused = await self.Service.ApproveAsync(self.Context, Key("self"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, ReceiptDraftService.DeciderIsRecorderCode),
                (refused.Outcome, Assert.Single(refused.Issues).Code));
        }

        CommandResult approved;
        await using (var checker = run.Approvals(Checker))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("approve"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
            var replay = await checker.Service.ApproveAsync(checker.Context, Key("approve"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
            Assert.True(replay.IsReplay);
            var again = await checker.Service.ApproveAsync(checker.Context, Key("approve-again"),
                new ApproveCashReceiptRequest(recorded.Source.Id, approved.Resource!.Source.Version), CancellationToken.None);
            Assert.Equal(ReceiptDraftService.CashNotPendingCode, Assert.Single(again.Issues).Code);
        }

        Assert.Equal(CommandOutcome.Succeeded, approved.Outcome);
        Assert.Equal((CashReceiptApprovalStatusV1.Approved, Checker),
            (approved.Resource!.CashApproval!.Status, approved.Resource.CashApproval.DecidedBy));
        await using var db = run.Context();
        Assert.Single(await db.MoneyEvents.ToListAsync());
        Assert.Empty(await db.ReceiptRejections.ToListAsync());
    }

    [Fact]
    public async Task A_rejection_writes_its_own_cash_reversal_and_record_and_the_receipt_reads_as_reversed()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "reject")).Resource!;

        CommandResult rejected;
        await using (var checker = run.Approvals(Checker))
        {
            rejected = await checker.Service.RejectAsync(checker.Context, Key("reject"),
                new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK sayım farkı"),
                CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        Assert.Equal(ExpensePaymentSourceKind.Cash, Assert.Single(run.Balance.Kinds));
        Assert.Equal((CashReceiptApprovalStatusV1.Rejected, Checker, "SENTETIK sayım farkı"),
            (rejected.Resource!.CashApproval!.Status, rejected.Resource.CashApproval.DecidedBy,
                rejected.Resource.CashApproval.RejectionReason));
        await using (var db = run.Context())
        {
            var rejection = await db.ReceiptRejections.SingleAsync();
            Assert.Equal((recorded.Source.Id, Cashier, Checker),
                (rejection.OriginalSourceId, rejection.RecordedBy, rejection.RejectedBy));
            var reversal = await db.MoneyEvents.SingleAsync(row => row.SourceId == rejection.ReversalSourceId);
            Assert.Equal((MoneyEventKinds.ManualBankReceiptReversed, TreasuryKinds.Cash),
                (reversal.Kind, reversal.TreasuryKind));
            Assert.Equal(rejection.ReversalSourceId, rejected.Resource.ReversalSourceId);
        }

        await using var receipts = run.Receipts(Checker);
        var detail = await receipts.Service.DetailAuthorizedAsync(receipts.Context,
            new SourceDetailRequest(recorded.Source.Id), CancellationToken.None);
        Assert.Equal(SourceStage.Reversed, detail.Resource!.Source.Stage);
        Assert.Equal(CashReceiptApprovalStatusV1.Rejected, detail.Resource.CashApproval!.Status);
    }

    [Fact]
    public async Task An_Onaylarim_rejection_books_its_reversal_on_the_Istanbul_business_day_of_the_decision()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "reject-today")).Resource!;
        // 22:30 UTC on 14 December is already 15 December in Istanbul (UTC+3): FNS-D214 books the rejection day there.
        run.Clock.Now = new DateTimeOffset(2026, 12, 14, 22, 30, 0, TimeSpan.Zero);

        CommandResult rejected;
        await using (var checker = run.Approvals(Checker))
        {
            rejected = await checker.Service.RejectOnDecisionDayAsync(checker.Context, Key("reject-today"),
                new RejectCashReceiptOnDecisionDayRequest(recorded.Source.Id, recorded.Source.Version, "SENTETIK sayım farkı"),
                CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        Assert.Equal(CashReceiptApprovalStatusV1.Rejected, rejected.Resource!.CashApproval!.Status);
        await using var db = run.Context();
        var rejection = await db.ReceiptRejections.SingleAsync();
        Assert.Equal(new DateOnly(2026, 12, 15), rejection.OccurredOn);
        var reversal = await db.ReceiptDrafts.SingleAsync(row => row.Id == rejection.ReversalSourceId);
        Assert.Equal(new DateOnly(2026, 12, 15), reversal.OccurredOn);
    }

    [Fact]
    public async Task A_distributed_receipt_or_an_uncovered_cash_book_refuses_the_rejection_and_writes_nothing()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "refused")).Resource!;
        var request = new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK");

        run.Gate.Answer = new ReversalAllocationAnswer(ReversalAllocationOutcome.HasAllocation, "finance_reversal_has_allocations");
        await using (var checker = run.Approvals(Checker))
        {
            var distributed = await checker.Service.RejectAsync(checker.Context, Key("distributed"), request, CancellationToken.None);
            Assert.Equal("finance_reversal_has_allocations", Assert.Single(distributed.Issues).Code);
        }

        run.Gate.Answer = new ReversalAllocationAnswer(ReversalAllocationOutcome.NoAllocation);
        run.Balance.Answer = TreasuryBalanceOutcome.Insufficient;
        await using (var checker = run.Approvals(Checker))
        {
            var uncovered = await checker.Service.RejectAsync(checker.Context, Key("uncovered"), request, CancellationToken.None);
            Assert.Equal(TreasuryBalanceAnswer.InsufficientCode, Assert.Single(uncovered.Issues).Code);
        }

        await using var db = run.Context();
        Assert.Empty(await db.ReceiptRejections.ToListAsync());
        Assert.Single(await db.MoneyEvents.ToListAsync());
        Assert.Equal(ReceiptApprovalStatuses.Pending, (await db.ReceiptDrafts.SingleAsync()).ApprovalStatus);
    }

    [Fact]
    public async Task A_reversal_proposal_is_refused_while_the_cash_receipt_waits_and_after_it_is_rejected()
    {
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "proposal")).Resource!;

        await using (var proposer = run.Proposals(Checker))
        {
            var pending = await proposer.Service.ProposeAsync(proposer.Context, Key("propose-pending"),
                new ProposeReversalRequest(recorded.Source.Id, recorded.Source.Version, OccurredOn, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal(ReceiptDraftService.CashApprovalPendingCode, Assert.Single(pending.Issues).Code);
        }

        CommandResult rejected;
        await using (var checker = run.Approvals(Checker))
        {
            rejected = await checker.Service.RejectAsync(checker.Context, Key("reject-then-propose"),
                new RejectCashReceiptRequest(recorded.Source.Id, recorded.Source.Version, Today, "SENTETIK"),
                CancellationToken.None);
        }

        await using (var proposer = run.Proposals(Checker))
        {
            var afterRejection = await proposer.Service.ProposeAsync(proposer.Context, Key("propose-rejected"),
                new ProposeReversalRequest(recorded.Source.Id, rejected.Resource!.Source.Version, OccurredOn, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal("finance_source_already_reversed", Assert.Single(afterRejection.Issues).Code);
        }

        await using var db = run.Context();
        Assert.Empty(await db.ReversalProposals.ToListAsync());
    }

    [Fact]
    public async Task The_reversal_of_an_approved_cash_receipt_is_checked_on_and_written_to_the_cash_book()
    {
        // #1413 review (a) and P3: a reversal proposal of an approved cash receipt copies the cash kind onto its reversal
        // and asks the balance guard of the cash book (FNS-D11), never the bank book.
        await using var run = new Run();
        var cash = await run.SeedCashAccountAsync();
        var recorded = (await run.RecordCashAsync(cash, "500.00", "reverse-approved")).Resource!;
        CommandResult approved;
        await using (var checker = run.Approvals(Checker))
        {
            approved = await checker.Service.ApproveAsync(checker.Context, Key("approve-before-reversal"),
                new ApproveCashReceiptRequest(recorded.Source.Id, recorded.Source.Version), CancellationToken.None);
        }

        ReversalProposalCommandResult proposed;
        await using (var proposer = run.Proposals(Checker))
        {
            proposed = await proposer.Service.ProposeAsync(proposer.Context, Key("propose-approved"),
                new ProposeReversalRequest(recorded.Source.Id, approved.Resource!.Source.Version, OccurredOn, "SENTETIK"),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
        }
        await using (var third = run.Proposals("SENTETIK-ucuncu"))
        {
            var reversal = await third.Service.ApproveAsync(third.Context, Key("approve-reversal"),
                new ApproveReversalRequest(proposed.Resource!.Id, proposed.Resource.Version), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, reversal.Outcome);
        }

        Assert.Equal(ExpensePaymentSourceKind.Cash, Assert.Single(run.Balance.Kinds));
        await using var db = run.Context();
        var reversed = await db.MoneyEvents.SingleAsync(row => row.Kind == MoneyEventKinds.ManualBankReceiptReversed);
        Assert.Equal((TreasuryKinds.Cash, cash), (reversed.TreasuryKind, reversed.TreasuryAccountId));
        Assert.Equal(TreasuryKinds.Cash, (await db.ReceiptDrafts.SingleAsync(row => row.Id == reversed.SourceId)).TreasuryKind);
    }

    private static CommandMetadata Key(string key) => new($"SENTETIK-cash-receipt-{key}");

    private static DraftSaveRequest Save(Guid treasury, FinanceTreasuryAccountKindV1? kind, string? reference,
        string amount = "500.00") =>
        new(null, null, new ReceiptPreparation(Party, Account, treasury, new MoneyText(amount, Currency),
            new ProfileReference(Profile.ToString("D"), "1"), OccurredOn, null, reference, "SENTETIK kasa tahsilatı",
            TreasuryKind: kind));

    private sealed partial class Run : IAsyncDisposable
    {
        private readonly string databaseName = $"finance-cash-receipt-{Guid.NewGuid():N}";
        public SyntheticFinanceRecordNumbers Numbers { get; } = new();
        public CapturingBalance Balance { get; } = new();
        public SettableGate Gate { get; } = new();
        public SettableClock Clock { get; } = new(Now);
        public SwitchablePermissions Permissions { get; } = new();

        public FinanceDbContext Context()
        {
            var companyContext = new CompanyContext();
            companyContext.Set(Company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, companyContext);
        }

        public async Task<Guid> SeedCashAccountAsync(int status = 2)
        {
            var id = Guid.NewGuid();
            await using var db = Context();
            db.CashAccounts.Add(new CashAccountRow
            {
                Id = id, CompanyId = Company, CurrencyId = Currency, DisplayName = "SENTETIK kasa", Status = status, Version = 2,
                ProposedBy = "SENTETIK-kasa-oneren", ProposedAtUtc = DateTimeOffset.UtcNow,
                DecidedBy = "SENTETIK-kasa-onaylayan", DecidedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync();
            return id;
        }

        public async Task<CommandResult> RecordCashAsync(Guid cash, string amount, string key)
        {
            await using var receipts = Receipts(Cashier);
            var saved = await receipts.Service.DraftSaveAsync(receipts.Context, Key(key + "-draft"),
                Save(cash, FinanceTreasuryAccountKindV1.Cash, null, amount), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            return await receipts.Service.RecordAsync(receipts.Context, Key(key + "-record"),
                new RecordRequest(saved.Resource!.Source.Id, saved.Resource.Source.Version), CancellationToken.None);
        }

        public Scope<IManualReceiptService> Receipts(string actor, Guid? company = null)
        {
            var service = Service(actor, company ?? Company, new AllowAll(), out var db, out var context);
            return new Scope<IManualReceiptService>(db, service, context);
        }

        public Scope<ICashReceiptApprovalService> Approvals(string actor, Guid? company = null)
        {
            var service = Service(actor, company ?? Company, Permissions, out var db, out var context);
            return new Scope<ICashReceiptApprovalService>(db, service, context);
        }

        public Scope<IReversalProposalService> Proposals(string actor)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(Company);
            var collector = new AuditEventCollector();
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            var user = new User(actor);
            var service = new ReversalProposalService(db, companyContext, user, new AllowAll(), new OpenPeriod(), Gate,
                collector, new FinanceReversalEnvelopes(Envelope(FinancePermissionNames.ReversePropose),
                    Envelope(FinancePermissionNames.ReverseApprove)), TimeProvider.System, Balance);
            return new Scope<IReversalProposalService>(db, service,
                new FinanceContext(Company, actor, $"cash-{Guid.NewGuid():N}", null));
        }

        private ReceiptDraftService Service(string actor, Guid company, IFinancePermissionPort permissions,
            out FinanceDbContext db, out FinanceContext context)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var collector = new AuditEventCollector();
            db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            context = new FinanceContext(company, actor, $"cash-{Guid.NewGuid():N}", null);
            return new ReceiptDraftService(db, companyContext, new User(actor), permissions, new BankReader(), new PartyPort(),
                new SettingsPort(), collector, new FinanceReceiptDraftBinding(FinanceMoneyOperations.ManualBankReceiptV1),
                Envelope(FinancePermissionNames.DraftSave), Clock, Envelope(FinancePermissionNames.Record),
                new OpenPeriod(), documentNumbers: Numbers, bankEvidence: new SyntheticFinanceBankEvidence(),
                approvalEnvelope: Envelope(FinancePermissionNames.ReceiptApprove), balanceGuard: Balance, allocationGate: Gate);
        }

        public async ValueTask DisposeAsync()
        {
            await using var context = Context();
            await context.Database.EnsureDeletedAsync();
        }

        private static FinanceAuditEnvelope Envelope(string permission) =>
            new(permission, ["SENTETIK-FINANCE"], SourceChannels.Web);
    }

    private sealed class Scope<T>(FinanceDbContext db, T service, FinanceContext context) : IAsyncDisposable
    {
        public T Service => service;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed class CapturingBalance : IFinanceTreasuryBalanceGuard
    {
        public List<ExpensePaymentSourceKind> Kinds { get; } = [];
        /// <summary>The day each dated check was asked for (FNS-D214); an undated check adds nothing here.</summary>
        public List<DateOnly> Days { get; } = [];
        public TreasuryBalanceOutcome Answer { get; set; } = TreasuryBalanceOutcome.Sufficient;

        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken)
        {
            Kinds.Add(sourceKind);
            return Task.FromResult(new TreasuryBalanceAnswer(Answer,
                Answer == TreasuryBalanceOutcome.Sufficient ? null : TreasuryBalanceAnswer.InsufficientCode));
        }

        public Task<TreasuryBalanceAnswer> CheckOutgoingOnAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, DateOnly day, CancellationToken cancellationToken)
        {
            Days.Add(day);
            return CheckOutgoingAsync(context, sourceKind, treasuryAccountId, money, cancellationToken);
        }
    }

    private sealed class SettableGate : IFinanceReversalAllocationGate
    {
        public ReversalAllocationAnswer Answer { get; set; } = new(ReversalAllocationOutcome.NoAllocation);

        public Task<ReversalAllocationAnswer> CheckAsync(FinanceContext context, Guid originalSourceId,
            CancellationToken cancellationToken) => Task.FromResult(Answer);
    }

    private sealed class AllowAll : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class BankReader : IFinanceBankAccountReader
    {
        private static BankAccountView View(Guid company) => new(Bank, company, Currency, "SENTETIK banka", true, true, "2");

        public Task<ReadResult<BankAccountPage>> ListAuthorizedAsync(FinanceContext context,
            CancellationToken cancellationToken) => Task.FromResult(new ReadResult<BankAccountPage>(ReadOutcome.Found,
            new BankAccountPage(context.CompanyId, [View(context.CompanyId)])));

        public Task<ReadResult<BankAccountView>> GetAuthorizedAsync(FinanceContext context, Guid accountId,
            CancellationToken cancellationToken) => Task.FromResult(accountId == Bank
            ? new ReadResult<BankAccountView>(ReadOutcome.Found, View(context.CompanyId))
            : new ReadResult<BankAccountView>(ReadOutcome.NotFound, null));
    }

    private sealed class PartyPort : IFinancePartyAccountPort
    {
        public Task<ReadResult<PartyAccountEligibility>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken) => Task.FromResult(
            partyId == Party && companyAccountId == Account
                ? new ReadResult<PartyAccountEligibility>(ReadOutcome.Found,
                    new PartyAccountEligibility(Party, Account, context.CompanyId, true, IsPartyActive: true))
                : new ReadResult<PartyAccountEligibility>(ReadOutcome.NotFound, null));
    }

    /// <summary>SENTETIK scale-2 profile — a test input, not a production scale.</summary>
    private sealed class SettingsPort : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(new MoneyProfileV1(
            Company, Currency, "TRY", operation, new ProfileVersionV1(Profile, 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn,
            DateOnly? valueOn, CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }

    /// <summary>A TEST INPUT that answers "open" for any date; not a period policy.</summary>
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
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company, OtherCompany };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
