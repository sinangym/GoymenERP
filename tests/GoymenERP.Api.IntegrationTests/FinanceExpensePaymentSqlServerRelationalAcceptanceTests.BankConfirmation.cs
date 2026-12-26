using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 for the bank expense payment on a REAL SQL Server with the PRODUCTION bank evidence issuer (no
/// synthetic evidence): the record moves no money until a person other than the number's recorder confirms the bank number;
/// then the record claims it once. The record-first rejection reverses the money but never frees the number: another payment
/// of the same account cannot take it. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_bank_expense_payment_waits_for_a_second_person_to_confirm_its_number_and_its_rejection_never_frees_the_number()
    {
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK S02 bank");
        await run.FundBankAsync(bank, "2000");
        ExpensePaymentView draft;
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
        {
            var saved = await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-e-d"), Draft(bank), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            draft = saved.Resource!;
        }
        var record = new RecordExpensePaymentRequest(draft.Id, draft.Version, PaymentConfirmed: true);

        // No confirmed number: the record is refused as unavailable and nothing moves.
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
        {
            var early = await recorder.Payments.RecordAsync(recorder.Context, Key("s02-e-r1"), record, CancellationToken.None);
            Assert.Equal(CommandOutcome.Unavailable, early.Outcome);
            Assert.Equal(FinanceBankTransactionClaimV1.UnavailableCode, Assert.Single(early.Issues).Code);
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", draft.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePayments WHERE Id=@id AND RecordedBy IS NULL",
            ("@id", draft.Id)));

        // The recorder enters the number; they cannot confirm it themselves; another person does.
        var confirmation = Guid.NewGuid();
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
        {
            var entered = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-e-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.ExpensePayment, draft.Id, bank, "HVL-77", null, OccurredOn),
                CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, entered.Outcome);
            Assert.Equal((FinanceBankDirectionV1.Outgoing, "HVL-77"), (entered.Resource!.Direction, entered.Resource.ReferenceNo));
            var own = await recorder.Confirmations.DecideAsync(recorder.Context, Key("s02-e-own"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (own.Outcome, own.Code));
        }
        // inceleme N5 (FNS-D250: two people are enough for an expense payment): the payment's approver, who is neither its preparer
        // nor the number's recorder, confirms the number; the same person decides the payment below.
        await using (var checker = run.OpenConfirmed(CompanyA, Approver))
        {
            var confirmed = await checker.Confirmations.DecideAsync(checker.Context, Key("s02-e-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, confirmed.Outcome);
        }
        ExpensePaymentView recorded;
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
        {
            var result = await recorder.Payments.RecordAsync(recorder.Context, Key("s02-e-r2"), record, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, result.Outcome);
            recorded = result.Resource!;
        }
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c AND BankAccountId=@b",
            ("@id", draft.Id), ("@c", confirmation), ("@b", bank)));

        // FNS-D249: the record-first rejection brings nothing back (the payee owes the amount); the claim and the confirmed
        // number stay.
        await using (var checker = run.OpenConfirmed(CompanyA, Approver))
        {
            var rejected = await checker.Payments.RejectRecordedAsync(checker.Context, Key("s02-e-x"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK yanlis kayit"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, rejected.Outcome);
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.ExpensePaymentRejections WHERE PaymentId=@id", ("@id", draft.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", draft.Id)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id=@c AND Status=2", ("@c", confirmation)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT Disposition FROM finance.ExpensePaymentRejections WHERE PaymentId=@id", ("@id", draft.Id)));

        // FNS-D249: the money really left the bank and stays out, so the payment rejected into a receivable keeps its number live —
        // another record of the same number cannot even ask for the bank's reuse.
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
        {
            var other = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-e-d249"), Draft(bank, "SENTETIK alacak sonrası"),
                CancellationToken.None)).Resource!;
            await using var recorder = run.OpenConfirmed(CompanyA, Recorder);
            var stillLive = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-e-d249-reuse"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.ExpensePayment, other.Id, bank, "HVL-77", null, OccurredOn,
                    RequestReuse: true), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberLive), (stillLive.Outcome, stillLive.Code));
        }

        // The rest stands for a payment rejected before FNS-D249, whose rejection reversed the money (as the migration left it).
        await run.ExecuteAsync(
            "UPDATE finance.ExpensePaymentRejections SET Disposition = 1, ReceivableAdvanceId = NULL WHERE PaymentId = @id", ("@id", draft.Id));

        // Another payment of the same account cannot take the number after the reversal.
        ExpensePaymentView second;
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
        {
            var saved = await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-e-d2"), Draft(bank, "SENTETIK ikinci"), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, saved.Outcome);
            second = saved.Resource!;
        }
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
        {
            var taken = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-e-n2"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.ExpensePayment, second.Id, bank, " hvl-77 ", null, OccurredOn),
                CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberUsed), (taken.Outcome, taken.Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo=N'HVL-77'"));

        // Item 3: the same real bank movement is recorded again with the right amount. Its number is taken only through the bank's
        // reuse exception: the recorder asks, a second person opens it with a reason and sees every earlier use; the first payment
        // is rejected (not live), so the number is never bound to two live records.
        var reuse = Guid.NewGuid();
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
        {
            var asked = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-e-reuse"),
                new RecordFinanceBankConfirmationV1(reuse, FinanceBankSourceV1.ExpensePayment, second.Id, bank, "HVL-77", null, OccurredOn,
                    RequestReuse: true), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, asked.Outcome);
            var ownOpening = await recorder.Confirmations.ReopenForReuseAsync(recorder.Context, Key("s02-e-reuse-own"),
                new ReopenFinanceBankConfirmationForReuseV1(reuse, "1", "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (ownOpening.Outcome, ownOpening.Code));
        }
        await using (var checker = run.OpenConfirmed(CompanyA, Approver))
        {
            var early = await checker.Confirmations.DecideAsync(checker.Context, Key("s02-e-reuse-early"),
                new DecideFinanceBankConfirmationV1(reuse, "1", true, null), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.StateInvalid), (early.Outcome, early.Code));
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.ReopenForReuseAsync(checker.Context, Key("s02-e-reuse-open"),
                new ReopenFinanceBankConfirmationForReuseV1(reuse, "1", "SENTETIK doğru tutarla yeniden kayıt"), CancellationToken.None)).Outcome);
            var confirmed = await checker.Confirmations.DecideAsync(checker.Context, Key("s02-e-reuse-ok"),
                new DecideFinanceBankConfirmationV1(reuse, "2", true, null), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, confirmed.Outcome);
            Assert.True(confirmed.Resource!.ReuseOpened);
            Assert.Contains(confirmed.Resource.EarlierUses, x => x.ConfirmationId == confirmation && x.SourceId == draft.Id);
        }
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Payments.RecordAsync(recorder.Context, Key("s02-e-r3"),
                new RecordExpensePaymentRequest(second.Id, second.Version, PaymentConfirmed: true), CancellationToken.None)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c", ("@id", second.Id), ("@c", reuse)));

        // The second payment is live now: a third record of the number cannot even ask for the reuse.
        ExpensePaymentView third;
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
            third = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-e-d3"), Draft(bank, "SENTETIK üçüncü"), CancellationToken.None)).Resource!;
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
        {
            var live = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-e-reuse-live"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.ExpensePayment, third.Id, bank, "HVL-77", null, OccurredOn,
                    RequestReuse: true), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberLive), (live.Outcome, live.Code));
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo=N'HVL-77'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType=N'finance.bank-confirmation.reuse-opened.v1'"));
    }

    [SqlServerFact]
    public async Task A_person_who_revised_the_payment_draft_does_not_confirm_or_reject_its_bank_number()
    {
        // inceleme-N1 (FNS-D118): a person whose save of the draft succeeded after the preparer counts as its preparer side:
        // they neither confirm nor reject the payment's bank number; a person outside the draft does.
        const string Reviser = "SENTETIK-s02-draft-reviser";
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK S02 N1 bank");
        await run.FundBankAsync(bank, "2000");
        ExpensePaymentView draft;
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
            draft = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-n1-d"), Draft(bank), CancellationToken.None)).Resource!;
        await using (var editor = run.OpenConfirmed(CompanyA, Reviser))
        {
            var revised = await editor.Payments.DraftSaveAsync(editor.Context, Key("s02-n1-e"),
                Draft(bank, "SENTETIK duzeltme") with { PaymentId = draft.Id, ExpectedVersion = draft.Version }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, revised.Outcome);
            draft = revised.Resource!;
        }
        // The preparer saves last: the reviser is no longer the draft's last editor, yet still on its side.
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
        {
            var last = await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-n1-p"),
                Draft(bank) with { PaymentId = draft.Id, ExpectedVersion = draft.Version }, CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, last.Outcome);
            draft = last.Resource!;
        }
        var confirmation = Guid.NewGuid();
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-n1-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.ExpensePayment, draft.Id, bank, "HVL-N1", null, OccurredOn),
                CancellationToken.None)).Outcome);
        await using (var editor = run.OpenConfirmed(CompanyA, Reviser))
        {
            var confirm = await editor.Confirmations.DecideAsync(editor.Context, Key("s02-n1-ok"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None);
            var reject = await editor.Confirmations.DecideAsync(editor.Context, Key("s02-n1-no"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", false, "SENTETIK"), CancellationToken.None);
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (confirm.Outcome, confirm.Code));
            Assert.Equal((CommandOutcome.Denied, FinanceBankConfirmationCodesV1.ActorExcluded), (reject.Outcome, reject.Code));
        }
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE Id=@c AND Status=1", ("@c", confirmation)));
        await using (var checker = run.OpenConfirmed(CompanyA, Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-n1-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Outcome);
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Payments.RecordAsync(recorder.Context, Key("s02-n1-r"),
                new RecordExpensePaymentRequest(draft.Id, draft.Version, PaymentConfirmed: true), CancellationToken.None)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@c",
            ("@id", draft.Id), ("@c", confirmation)));
    }

    [SqlServerFact]
    public async Task Two_reuses_of_one_number_asked_at_once_leave_one_standing_use()
    {
        // inceleme (d): after the first payment's rejection the bank's reuse may be asked; two people asking it at the same moment
        // for two payments leave exactly one standing use (use sequence 1), the other is refused and stores nothing.
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK S02 bank");
        await run.FundBankAsync(bank, "2000");
        ExpensePaymentView first, a, b;
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
        {
            first = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-rr-d"), Draft(bank), CancellationToken.None)).Resource!;
            a = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-rr-da"), Draft(bank, "SENTETIK a"), CancellationToken.None)).Resource!;
            b = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-rr-db"), Draft(bank, "SENTETIK b"), CancellationToken.None)).Resource!;
        }
        var confirmation = Guid.NewGuid();
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-rr-n"),
                new RecordFinanceBankConfirmationV1(confirmation, FinanceBankSourceV1.ExpensePayment, first.Id, bank, "HVL-88", null, OccurredOn),
                CancellationToken.None)).Outcome);
        await using (var checker = run.OpenConfirmed(CompanyA, Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-rr-c"),
                new DecideFinanceBankConfirmationV1(confirmation, "1", true, null), CancellationToken.None)).Outcome);
        ExpensePaymentView recorded;
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
            recorded = (await recorder.Payments.RecordAsync(recorder.Context, Key("s02-rr-r"),
                new RecordExpensePaymentRequest(first.Id, first.Version, PaymentConfirmed: true), CancellationToken.None)).Resource!;
        await using (var checker = run.OpenConfirmed(CompanyA, Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Payments.RejectRecordedAsync(checker.Context, Key("s02-rr-x"),
                new RejectRecordedExpensePaymentRequest(recorded.Id, recorded.Version, "SENTETIK yanlis kayit"), CancellationToken.None)).Outcome);
        // FNS-D249: a rejection into the payee's receivable keeps the number live (the money stayed out of the bank); the reuse
        // race stands for a payment rejected before FNS-D249, whose rejection reversed the money (as the migration left it).
        await run.ExecuteAsync(
            "UPDATE finance.ExpensePaymentRejections SET Disposition = 1, ReceivableAdvanceId = NULL WHERE PaymentId = @id", ("@id", first.Id));

        await using var one = run.OpenConfirmed(CompanyA, Recorder);
        await using var two = run.OpenConfirmed(CompanyA, SecondApprover);
        var both = await Task.WhenAll(
            Task.Run(() => one.Confirmations.RecordAsync(one.Context, Key("s02-rr-a"), new RecordFinanceBankConfirmationV1(Guid.NewGuid(),
                FinanceBankSourceV1.ExpensePayment, a.Id, bank, "HVL-88", null, OccurredOn, RequestReuse: true), CancellationToken.None)),
            Task.Run(() => two.Confirmations.RecordAsync(two.Context, Key("s02-rr-b"), new RecordFinanceBankConfirmationV1(Guid.NewGuid(),
                FinanceBankSourceV1.ExpensePayment, b.Id, bank, "hvl-88", null, OccurredOn, RequestReuse: true), CancellationToken.None)));
        Assert.Equal(1, both.Count(x => x.Outcome == CommandOutcome.Succeeded));
        Assert.Contains(both, x => x.Outcome is CommandOutcome.VersionConflict or CommandOutcome.Unavailable or CommandOutcome.ValidationFailed);
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo=N'HVL-88' AND UseSequence=1 AND Status IN (1,2)"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo=N'HVL-88'"));
    }

    [SqlServerFact]
    public async Task The_bank_confirmation_migration_down_refuses_with_52659_while_a_number_exists_and_keeps_it()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddBankConfirmations().DownOperations[0]).Sql;
        Assert.Contains("UPDLOCK, HOLDLOCK", guard);
        // No confirmation and no command answer yet: the guard lets the rollback through (it is not run here).
        await run.ExecuteAsync(guard);

        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK S02 down bank");
        ExpensePaymentView draft;
        await using (var maker = run.OpenConfirmed(CompanyA, Preparer))
            draft = (await maker.Payments.DraftSaveAsync(maker.Context, Key("s02-down-d"), Draft(bank), CancellationToken.None)).Resource!;
        await using (var recorder = run.OpenConfirmed(CompanyA, Recorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-down-n"),
                new RecordFinanceBankConfirmationV1(Guid.NewGuid(), FinanceBankSourceV1.ExpensePayment, draft.Id, bank, "GERI-1", null, OccurredOn),
                CancellationToken.None)).Outcome);

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52659, refused.Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE ReferenceNo=N'GERI-1'"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmationCommands"));
    }

    private sealed class ConfirmedScope(FinanceDbContext db, ExpensePaymentService payments, FinanceBankConfirmationServiceV1 confirmations,
        FinanceContext context) : IAsyncDisposable
    {
        public ExpensePaymentService Payments => payments;
        public FinanceBankConfirmationServiceV1 Confirmations => confirmations;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed partial class Run
    {
        /// <summary>One scope whose expense payment and bank confirmation services share the production evidence issuer.</summary>
        public ConfirmedScope OpenConfirmed(Guid company, string actor)
        {
            var companyContext = new CompanyContext(); companyContext.Set(company);
            var collector = new AuditEventCollector();
            var db = new FinanceDbContext(new DbContextOptionsBuilder<FinanceDbContext>()
                .UseSqlServer(Factory.DatabaseConnectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", FinanceDbContext.Schema))
                .AddInterceptors(new AuditSaveChangesInterceptor(collector, companyContext)).Options, companyContext);
            var user = new FixedCurrentUser(actor, company);
            var clock = new FixedRecordFirstClock(RecordFirstRecordedAt);
            var payments = new ExpensePaymentService(db, companyContext, user, new SyntheticPermissions(),
                new SingleExpenseItemCatalog(), new InternalLedgerTreasuryBalanceGuard(db, companyContext), new SyntheticSettings(company),
                new SyntheticOpenPeriod(), collector, new ExpensePaymentBinding(FinanceMoneyOperations.ExpensePaymentV1),
                new ExpensePaymentAuditEnvelopes(Envelope(FinancePermissionNames.ExpensePaymentDraftSave),
                    Envelope(FinancePermissionNames.ExpensePaymentApprove), Envelope(FinancePermissionNames.ExpensePaymentRecord)),
                clock, documentNumbers: new SyntheticFinanceRecordNumbers(),
                bankEvidence: new FinanceBankTransactionEvidenceIssuerV1(db), payeeParties: SyntheticExpensePayees.Instance, payeeEmployees: SyntheticExpensePayees.Instance);
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, SourceChannels.Web, null, null);
            var confirmations = new FinanceBankConfirmationServiceV1(db, companyContext, user, new SyntheticPermissions(), collector,
                correlation, clock);
            return new ConfirmedScope(db, payments, confirmations, new FinanceContext(company, actor, Correlation, null));
        }
    }
}
