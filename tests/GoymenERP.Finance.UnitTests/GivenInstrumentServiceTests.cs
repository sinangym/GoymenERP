using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

/// <summary>
/// P2-f1b (FNS-D134; SINAN-CEVAP 7555933914 items 3 and 8) through the real register and party ledger services, in
/// memory: an own cheque given to a supplier closes the supplier's debt with ONE party fact and no bank movement; the
/// payment at maturity is ONE bank outflow and no party fact; a return or a cancellation reverses the issue once. Replay,
/// stale version, the authority fence, the supplier role, the live serial and the amount scale are refused as decided.
/// SENTETIK / NOT_ENV; not SQL evidence (that is <c>FinanceGivenInstrumentSqlServerRelationalAcceptanceTests</c>).
/// </summary>
public sealed partial class GivenInstrumentServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("99999999-9999-4999-8999-999999999999");
    private static readonly Guid Currency = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid Bank = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Party = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid Account = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid CustomerOnlyAccount = Guid.Parse("56565656-5656-4565-8565-565656565656");
    private static readonly Guid Profile = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private const string Operation = "SENTETIK-payment-operation";

    [Fact]
    public async Task A_given_cheque_closes_the_supplier_debt_once_and_its_payment_is_one_bank_outflow()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);

        GivenInstrumentCommandResult issued;
        await using (var clerk = run.Instruments("clerk", Company))
        {
            issued = await clerk.Service.IssueAsync(clerk.Context, Key("issue"), Issue(), CancellationToken.None);
        }

        Assert.Equal(CommandOutcome.Succeeded, issued.Outcome);
        var instrument = issued.Resource!;
        Assert.Equal((GivenInstrumentStatus.Issued, "1", "1500.00", Bank),
            (instrument.Status, instrument.Version, instrument.Amount.Money!.Amount, instrument.BankAccountId));

        // The issue is the supplier's debit (debt closes); no money event, no outgoing payment, no bank fact.
        await using (var db = run.Context(Company))
        {
            var movement = Assert.Single(await db.GivenInstrumentMovements.ToListAsync());
            Assert.Equal((1L, (int?)null, (int)GivenInstrumentStatus.Issued, "1500.00"),
                (movement.Version, movement.FromStatus, movement.ToStatus, movement.AmountText));
            Assert.Empty(await db.MoneyEvents.ToListAsync());
            Assert.Empty(await db.OutgoingMoneyEvents.ToListAsync());
            Assert.Empty(await db.BankTransactionClaims.ToListAsync());
        }

        var afterIssue = await run.BalanceAsync();
        Assert.Equal((PartyLedgerBalanceSide.Debit, "1500.00"),
            (afterIssue.Balance.Side, afterIssue.Balance.Amount.Money!.Amount));

        // Close and reopen: another scope reads exactly the stored instrument with the server's next steps.
        await using (var reader = run.Instruments("reader", Company))
        {
            var page = await reader.Service.ListAuthorizedAsync(reader.Context, null, CancellationToken.None);
            Assert.Equal(instrument, Assert.Single(page.Resource!.Items));
            var detail = (await reader.Service.DetailAuthorizedAsync(reader.Context, instrument.Id, CancellationToken.None)).Resource!;
            Assert.Equal(instrument, detail.Instrument);
            Assert.Equal([GivenInstrumentAction.Pay, GivenInstrumentAction.Return, GivenInstrumentAction.Cancel],
                detail.AvailableActions);
        }

        // Another company sees nothing and cannot pay it.
        await using (var foreign = run.Instruments("clerk", OtherCompany))
        {
            Assert.Equal(ReadOutcome.NotFound,
                (await foreign.Service.DetailAuthorizedAsync(foreign.Context, instrument.Id, CancellationToken.None)).Outcome);
            Assert.Empty((await foreign.Service.ListAuthorizedAsync(foreign.Context, null, CancellationToken.None)).Resource!.Items);
            var refused = await foreign.Service.PayAsync(foreign.Context, Key("foreign-pay"), Pay(instrument.Id, "1"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.NotFound),
                (refused.Outcome, refused.Issues.Single().Code));
        }

        var pay = Pay(instrument.Id, "1");
        GivenInstrumentCommandResult paid;
        await using (var treasurer = run.Instruments("treasurer", Company))
        {
            paid = await treasurer.Service.PayAsync(treasurer.Context, Key("pay"), pay, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, GivenInstrumentStatus.Paid, "2"),
            (paid.Outcome, paid.Resource!.Status, paid.Resource.Version));

        // Same key replays with the first correlation; a fresh key at the old version is stale; neither pays again.
        await using (var treasurer = run.Instruments("treasurer", Company))
        {
            var replay = await treasurer.Service.PayAsync(treasurer.Context, Key("pay"), pay, CancellationToken.None);
            Assert.Equal((CommandOutcome.Succeeded, true, paid.OriginalCorrelationId),
                (replay.Outcome, replay.IsReplay, replay.OriginalCorrelationId));
            var stale = await treasurer.Service.PayAsync(treasurer.Context, Key("pay-stale"), pay, CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, "version_conflict"), (stale.Outcome, stale.Issues.Single().Code));
            var staleReplay = await treasurer.Service.PayAsync(treasurer.Context, Key("pay-stale"), pay, CancellationToken.None);
            Assert.Equal((CommandOutcome.VersionConflict, true), (staleReplay.Outcome, staleReplay.IsReplay));
            var again = await treasurer.Service.PayAsync(treasurer.Context, Key("pay-again"), Pay(instrument.Id, "2"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.TransitionNotAllowed),
                (again.Outcome, again.Issues.Single().Code));
            var otherActor = await run.Instruments("clerk", Company).UseAsync(scope =>
                scope.Service.PayAsync(scope.Context, Key("pay"), pay, CancellationToken.None));
            Assert.Equal(CommandOutcome.IdempotencyConflict, otherActor.Outcome);
            Assert.Null(otherActor.Resource);
        }

        await using (var db = run.Context(Company))
        {
            var movements = await db.GivenInstrumentMovements.OrderBy(row => row.Version).ToListAsync();
            Assert.Equal([(int)GivenInstrumentStatus.Issued, (int)GivenInstrumentStatus.Paid],
                movements.Select(row => row.ToStatus));
            var claim = Assert.Single(await db.BankTransactionClaims.ToListAsync());
            Assert.Equal(((int)FinanceBankSourceV1.GivenInstrumentPayment, instrument.Id, Bank, "1500.00", 2),
                (claim.SourceKind, claim.SourceId, claim.BankAccountId, claim.AmountText, claim.Direction));
            Assert.Empty(await db.MoneyEvents.ToListAsync());
            Assert.Empty(await db.OutgoingMoneyEvents.ToListAsync());

            var audits = await db.Set<AuditEvent>().ToListAsync();
            Assert.Contains(audits, audit => audit.EventType == "finance.given-instrument.issued.v1"
                && audit.PermissionCode == FinancePermissionNames.GivenInstrumentIssue);
            Assert.Contains(audits, audit => audit.EventType == "finance.given-instrument.paid.v1"
                && audit.PermissionCode == FinancePermissionNames.GivenInstrumentPay);
            Assert.All(audits, audit => Assert.DoesNotContain("1500", audit.AfterJson + audit.BeforeJson,
                StringComparison.Ordinal));
        }

        // The payment is a bank outflow only: the supplier's balance did not move again.
        var afterPay = await run.BalanceAsync();
        Assert.Equal((PartyLedgerBalanceSide.Debit, "1500.00"),
            (afterPay.Balance.Side, afterPay.Balance.Amount.Money!.Amount));
    }

    [Theory]
    [InlineData(GivenInstrumentTransition.Return, GivenInstrumentStatus.Returned, "finance.given-instrument.returned.v1")]
    [InlineData(GivenInstrumentTransition.Cancel, GivenInstrumentStatus.Cancelled, "finance.given-instrument.cancelled.v1")]
    public async Task A_return_or_cancellation_reopens_the_supplier_debt_once_and_frees_the_serial(
        GivenInstrumentTransition transition, GivenInstrumentStatus expected, string eventType)
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        var instrument = await run.IssueAsync(Issue());

        var change = new GivenInstrumentStatusChangeRequest(instrument.Id, "1", transition, new DateOnly(2026, 10, 5),
            "SENTETIK tedarikçi iade etti");
        GivenInstrumentCommandResult changed;
        await using (var clerk = run.Instruments("clerk", Company))
        {
            changed = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("change"), change, CancellationToken.None);
        }

        Assert.Equal((CommandOutcome.Succeeded, expected, "2"),
            (changed.Outcome, changed.Resource!.Status, changed.Resource.Version));

        await using (var clerk = run.Instruments("clerk", Company))
        {
            var replay = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("change"), change, CancellationToken.None);
            Assert.True(replay.IsReplay);
            var payAfter = await clerk.Service.PayAsync(clerk.Context, Key("pay-after"), Pay(instrument.Id, "2"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.TransitionNotAllowed),
                (payAfter.Outcome, payAfter.Issues.Single().Code));
            var twice = await clerk.Service.ChangeStatusAsync(clerk.Context, Key("change-twice"),
                change with { ExpectedVersion = "2" }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.TransitionNotAllowed),
                (twice.Outcome, twice.Issues.Single().Code));
        }

        var ledger = await run.LedgerAsync();
        Assert.Equal([PartyLedgerEntryKind.GivenInstrumentIssue, PartyLedgerEntryKind.GivenInstrumentReversal],
            ledger.Entries.Select(entry => entry.Kind));
        Assert.Equal((PartyLedgerSide.Debit, PartyLedgerSide.Credit), (ledger.Entries[0].Side, ledger.Entries[1].Side));
        Assert.Equal((PartyLedgerBalanceSide.Zero, instrument.Id),
            (ledger.ClosingBalance.Side, ledger.Entries[1].ReversesSourceId!.Value));

        await using (var db = run.Context(Company))
        {
            Assert.Empty(await db.BankTransactionClaims.ToListAsync());
            Assert.Single(await db.Set<AuditEvent>().ToListAsync(), audit => audit.EventType == eventType);
        }

        // A returned / cancelled instrument no longer holds its serial: the same leaf may be given again.
        var reissued = await run.IssueAsync(Issue());
        Assert.NotEqual(instrument.Id, reissued.Id);
    }

    [Fact]
    public async Task A_payee_without_the_supplier_role_and_a_live_serial_clash_are_refused_and_store_nothing()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);

        await using (var clerk = run.Instruments("clerk", Company))
        {
            var customerOnly = await clerk.Service.IssueAsync(clerk.Context, Key("customer-only"),
                Issue() with { CompanyAccountId = CustomerOnlyAccount }, CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.PayeeNotSupplier),
                (customerOnly.Outcome, customerOnly.Issues.Single().Code));
        }

        await using (var db = run.Context(Company))
        {
            Assert.Empty(await db.GivenInstruments.ToListAsync());
            Assert.Empty(await db.GivenInstrumentCommands.ToListAsync());
        }

        var first = await run.IssueAsync(Issue());
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var clash = await clerk.Service.IssueAsync(clerk.Context, Key("clash"), Issue(), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, GivenInstrumentRules.SerialClash),
                (clash.Outcome, clash.Issues.Single().Code));
            // Another kind or another serial on the same bank account is a different leaf.
            var note = await clerk.Service.IssueAsync(clerk.Context, Key("note"),
                Issue() with { Kind = GivenInstrumentKind.PromissoryNote }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, note.Outcome);
        }

        // A paid instrument still holds its serial.
        await using (var treasurer = run.Instruments("treasurer", Company))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await treasurer.Service.PayAsync(treasurer.Context, Key("pay"),
                Pay(first.Id, "1"), CancellationToken.None)).Outcome);
            var paidClash = await treasurer.Service.IssueAsync(treasurer.Context, Key("paid-clash"), Issue(),
                CancellationToken.None);
            Assert.Equal(GivenInstrumentRules.SerialClash, paidClash.Issues.Single().Code);
        }
    }

    [Theory]
    [InlineData("1500.001", "money.amount")]
    [InlineData("-1", "money.amount")]
    [InlineData("0", "money.amount")]
    public async Task An_amount_outside_the_profile_scale_is_refused(string amount, string field)
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        await using var clerk = run.Instruments("clerk", Company);
        var result = await clerk.Service.IssueAsync(clerk.Context, Key("scale"),
            Issue() with { Money = new MoneyText(amount, Currency) }, CancellationToken.None);
        Assert.Equal(CommandOutcome.ValidationFailed, result.Outcome);
        Assert.Contains(result.Issues, issue => issue.Field == field);
    }

    [Fact]
    public async Task An_ineligible_bank_account_and_a_closed_period_refuse_before_any_write()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company, moneyMovementEligible: null);
        await using (var clerk = run.Instruments("clerk", Company))
        {
            var bank = await clerk.Service.IssueAsync(clerk.Context, Key("bank"), Issue(), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, "bank_account_ineligible"),
                (bank.Outcome, bank.Issues.Single().Code));
        }

        await using var other = new Run();
        await other.SeedBankAsync(Company);
        await using (var clerk = other.Instruments("clerk", Company, period: new ClosedPeriod()))
        {
            var closed = await clerk.Service.IssueAsync(clerk.Context, Key("closed"), Issue(), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, RecordPeriodAnswer.PeriodNotOpenCode),
                (closed.Outcome, closed.Issues.Single().Code));
        }

        await using var db = other.Context(Company);
        Assert.Empty(await db.GivenInstruments.ToListAsync());
    }

    [Fact]
    public async Task An_insufficient_bank_balance_refuses_the_payment_and_leaves_the_instrument_issued()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        var instrument = await run.IssueAsync(Issue());
        await using (var treasurer = run.Instruments("treasurer", Company, balance: new InsufficientBalance()))
        {
            var refused = await treasurer.Service.PayAsync(treasurer.Context, Key("pay"), Pay(instrument.Id, "1"),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, TreasuryBalanceAnswer.InsufficientCode),
                (refused.Outcome, refused.Issues.Single().Code));
        }

        await using var db = run.Context(Company);
        Assert.Equal((int)GivenInstrumentStatus.Issued, (await db.GivenInstruments.SingleAsync()).Status);
        Assert.Empty(await db.BankTransactionClaims.ToListAsync());
    }

    [Fact]
    public async Task Missing_or_unregistered_authority_refuses_before_anything_is_read()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        await using (var denied = run.Instruments("clerk", Company, new DenyAll()))
        {
            Assert.Equal(CommandOutcome.Denied,
                (await denied.Service.IssueAsync(denied.Context, Key("denied"), Issue(), CancellationToken.None)).Outcome);
            Assert.Equal(ReadOutcome.Denied,
                (await denied.Service.ListAuthorizedAsync(denied.Context, null, CancellationToken.None)).Outcome);
        }

        await using (var unavailable = run.Instruments("clerk", Company, new UnavailableAll()))
        {
            var result = await unavailable.Service.IssueAsync(unavailable.Context, Key("unavailable"), Issue(),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.Unavailable, "finance_permission_mapping_unavailable"),
                (result.Outcome, result.Issues.Single().Code));
        }

        await using var db = run.Context(Company);
        Assert.Empty(await db.GivenInstrumentCommands.ToListAsync());
    }

    [Fact]
    public async Task Authority_lost_between_the_owner_reads_and_the_save_writes_nothing()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        // Issue measures its action several times (start, after the party, bank and profile reads, after the serial and
        // period checks, before the save); losing it at the last measurement must leave no instrument behind.
        var fence = new LoseAfter(FinanceAction.IssueGivenInstrument, 6);
        await using (var clerk = run.Instruments("clerk", Company, fence))
        {
            var result = await clerk.Service.IssueAsync(clerk.Context, Key("lost"), Issue(), CancellationToken.None);
            Assert.Equal(CommandOutcome.Denied, result.Outcome);
        }

        await using var db = run.Context(Company);
        Assert.Empty(await db.GivenInstruments.ToListAsync());
        Assert.Empty(await db.GivenInstrumentMovements.ToListAsync());
        Assert.Empty(await db.GivenInstrumentCommands.ToListAsync());
    }

    [Fact]
    public async Task Amounts_are_disclosed_only_with_the_amount_grant()
    {
        await using var run = new Run();
        await run.SeedBankAsync(Company);
        var instrument = await run.IssueAsync(Issue());
        await using var reader = run.Instruments("reader", Company, new DenyAmount());
        var detail = (await reader.Service.DetailAuthorizedAsync(reader.Context, instrument.Id, CancellationToken.None)).Resource!;
        Assert.Equal((AmountDisclosure.Redacted, (MoneyText?)null),
            (detail.Instrument.Amount.Disclosure, detail.Instrument.Amount.Money));
        Assert.Empty(detail.AvailableActions);
    }

    [Fact]
    public void The_decided_state_machine_allows_one_final_step_out_of_issued()
    {
        Assert.True(GivenInstrumentRules.CanPay(GivenInstrumentStatus.Issued));
        foreach (var final in new[] { GivenInstrumentStatus.Paid, GivenInstrumentStatus.Returned, GivenInstrumentStatus.Cancelled })
        {
            Assert.False(GivenInstrumentRules.CanPay(final));
            Assert.Empty(GivenInstrumentRules.StateActions(final));
            Assert.All(Enum.GetValues<GivenInstrumentTransition>(),
                transition => Assert.Null(GivenInstrumentRules.Target(final, transition)));
            Assert.True(GivenInstrumentRules.IsAllowedStatusChange(GivenInstrumentStatus.Issued, final));
            Assert.All(Enum.GetValues<GivenInstrumentStatus>(),
                to => Assert.False(GivenInstrumentRules.IsAllowedStatusChange(final, to)));
        }

        Assert.Equal(GivenInstrumentStatus.Returned,
            GivenInstrumentRules.Target(GivenInstrumentStatus.Issued, GivenInstrumentTransition.Return));
        Assert.Equal(GivenInstrumentStatus.Cancelled,
            GivenInstrumentRules.Target(GivenInstrumentStatus.Issued, GivenInstrumentTransition.Cancel));
        Assert.True(GivenInstrumentRules.HoldsSerial(GivenInstrumentStatus.Paid));
        Assert.False(GivenInstrumentRules.HoldsSerial(GivenInstrumentStatus.Returned));
        Assert.False(GivenInstrumentRules.HoldsSerial(GivenInstrumentStatus.Cancelled));
    }

    private static CommandMetadata Key(string key) => new(key);

    private static GivenInstrumentIssueRequest Issue() => new(
        GivenInstrumentKind.Cheque, Party, Account, Bank, "SENTETIK-VCEK-0001", new DateOnly(2026, 11, 30),
        new DateOnly(2026, 10, 1), new MoneyText("1500.00", Currency), "SENTETIK tedarikçiye verilen çek", Purpose: FinanceOutgoingPurposeV1.SupplierPayment);

    private static GivenInstrumentPayRequest Pay(Guid id, string version) =>
        new(id, version, new DateOnly(2026, 11, 30), new DateOnly(2026, 11, 30));

    private sealed class Run : IAsyncDisposable
    {
        private readonly string databaseName = $"finance-given-instruments-{Guid.NewGuid():N}";

        public FinanceDbContext Context(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            return new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName).Options, companyContext);
        }

        public async Task SeedBankAsync(Guid company, bool? moneyMovementEligible = true)
        {
            await using var context = Context(company);
            context.BankAccounts.Add(new BankAccountRow
            {
                Id = Bank, CompanyId = company, CurrencyId = Currency, DisplayName = "SENTETIK ödeme bankası",
                BankName = "SENTETIK", AccountType = "Vadesiz", Iban = "TR330006100519786457841326",
                MoneyMovementEligible = moneyMovementEligible, Status = 2, Version = 2, ProposedBy = "bank-maker",
                ProposedAtUtc = DateTimeOffset.UtcNow, ApprovedBy = "bank-checker", ApprovedAtUtc = DateTimeOffset.UtcNow,
                UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await context.SaveChangesAsync();
        }

        public Scope Instruments(string actor, Guid company, IFinancePermissionPort? permissions = null,
            IFinanceRecordPeriodRule? period = null, IFinanceTreasuryBalanceGuard? balance = null)
        {
            var (context, companyContext, collector) = Tracked(company);
            var service = new GivenInstrumentService(context, companyContext, new User(actor, company),
                permissions ?? new AllowAll(), new SupplierPort(), new SettingsPort(), period ?? new OpenPeriod(),
                collector, new GivenInstrumentBinding(Operation),
                new GivenInstrumentAuditEnvelopes(Envelope(FinancePermissionNames.GivenInstrumentIssue),
                    Envelope(FinancePermissionNames.GivenInstrumentPay),
                    Envelope(FinancePermissionNames.GivenInstrumentStatusChange)),
                TimeProvider.System, balance ?? new SyntheticSufficientTreasuryBalanceGuard(),
                bankEvidence: new SyntheticFinanceBankEvidence());
            return new Scope(context, service, Finance(company, actor));
        }

        public async Task<GivenInstrumentView> IssueAsync(GivenInstrumentIssueRequest request)
        {
            await using var clerk = Instruments("clerk", Company);
            var result = await clerk.Service.IssueAsync(clerk.Context, Key($"issue-{Guid.NewGuid():N}"), request,
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            return result.Resource!;
        }

        public async Task<PartyLedgerCurrency> LedgerAsync()
        {
            await using var context = Context(Company);
            var companyContext = new CompanyContext();
            companyContext.Set(Company);
            var ledger = new PartyLedgerService(context, companyContext, new User("reader", Company), new AllowAll());
            var result = await ledger.ReadAuthorizedAsync(Finance(Company, "reader"),
                new PartyLedgerRequest(Party, Account, new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)),
                CancellationToken.None);
            Assert.Equal(PartyLedgerOutcome.Found, result.Outcome);
            return Assert.Single(result.Ledger!.Currencies);
        }

        public async Task<PartyBalanceCurrency> BalanceAsync()
        {
            await using var context = Context(Company);
            var companyContext = new CompanyContext();
            companyContext.Set(Company);
            var ledger = new PartyLedgerService(context, companyContext, new User("reader", Company), new AllowAll());
            var result = await ledger.SummarizeAuthorizedAsync(Finance(Company, "reader"),
                new PartyBalanceRequest(Party, Account), CancellationToken.None);
            Assert.Equal(PartyBalanceOutcome.Found, result.Outcome);
            return Assert.Single(result.Balance!.Currencies);
        }

        public async ValueTask DisposeAsync()
        {
            await using var context = Context(Company);
            await context.Database.EnsureDeletedAsync();
        }

        private (FinanceDbContext Context, CompanyContext Company, AuditEventCollector Collector) Tracked(Guid company)
        {
            var companyContext = new CompanyContext();
            companyContext.Set(company);
            var collector = new AuditEventCollector();
            var context = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(databaseName)
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            return (context, companyContext, collector);
        }

        private static FinanceContext Finance(Guid company, string actor) =>
            new(company, actor, $"given-{Guid.NewGuid():N}", null);

        private static FinanceAuditEnvelope Envelope(string permission) =>
            new(permission, ["SENTETIK-FINANCE"], SourceChannels.Web);
    }

    private sealed class Scope(FinanceDbContext db, IGivenInstrumentService service, FinanceContext context) : IAsyncDisposable
    {
        public IGivenInstrumentService Service => service;
        public FinanceContext Context => context;

        public async Task<TResult> UseAsync<TResult>(Func<Scope, Task<TResult>> use)
        {
            await using (this)
            {
                return await use(this);
            }
        }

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

    /// <summary>Only the read and the amount read are granted: the detail offers no next step.</summary>
    private sealed class DenyAmount : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(action == FinanceAction.ReadGivenInstruments
            ? PermissionDecision.Allowed
            : PermissionDecision.Denied);
    }

    /// <summary>Grants <paramref name="action"/> for its first <paramref name="allowed"/> measurements, then denies it.</summary>
    private sealed class LoseAfter(FinanceAction action, int allowed) : IFinancePermissionPort
    {
        private int measured;

        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction candidate, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(candidate != action || ++measured <= allowed
            ? PermissionDecision.Allowed
            : PermissionDecision.Denied);
    }

    /// <summary>SENTETIK V2 party port: <see cref="Account"/> is a supplier, <see cref="CustomerOnlyAccount"/> is not.</summary>
    private sealed class SupplierPort : IFinancePartyAccountPortV2
    {
        public Task<ReadResult<PartyAccountEligibilityV2>> GetAuthorizedAsync(FinanceContext context, Guid partyId,
            Guid companyAccountId, CancellationToken cancellationToken)
        {
            if (partyId != Party || (companyAccountId != Account && companyAccountId != CustomerOnlyAccount))
            {
                return Task.FromResult(new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.NotFound, null));
            }

            var roles = companyAccountId == Account ? FinancePartyAccountRoles.Supplier : FinancePartyAccountRoles.Customer;
            return Task.FromResult(new ReadResult<PartyAccountEligibilityV2>(ReadOutcome.Found, new PartyAccountEligibilityV2(
                partyId, companyAccountId, context.CompanyId, IsActive: true, IsPartyActive: true, roles,
                new DraftPartyLabel(partyId, companyAccountId, "SNT-320", "SENTETIK Tedarikçi A.Ş.", null, "1", "1"),
                FinanceSupplierIbanRules.Classify(roles, FinanceSupplierIbanSourceAnswer.Unavailable))));
        }
    }

    /// <summary>SENTETIK scale-2 profile for whatever company asks — a test input, not a production scale.</summary>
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

    /// <summary>A TEST INPUT that answers "closed" for any date.</summary>
    private sealed class ClosedPeriod : IFinanceRecordPeriodRule
    {
        public Task<RecordPeriodAnswer> CheckAsync(FinanceContext context, DateOnly occurredOn, DateOnly? valueOn,
            DateTimeOffset recordedAtUtc, CancellationToken cancellationToken) =>
            Task.FromResult(new RecordPeriodAnswer(RecordPeriodOutcome.NotOpen, RecordPeriodAnswer.PeriodNotOpenCode));
    }

    private sealed class InsufficientBalance : IFinanceTreasuryBalanceGuard
    {
        public Task<TreasuryBalanceAnswer> CheckOutgoingAsync(FinanceContext context, ExpensePaymentSourceKind sourceKind,
            Guid treasuryAccountId, MoneyText money, CancellationToken cancellationToken) =>
            Task.FromResult(new TreasuryBalanceAnswer(TreasuryBalanceOutcome.Insufficient, TreasuryBalanceAnswer.InsufficientCode));
    }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }
}
