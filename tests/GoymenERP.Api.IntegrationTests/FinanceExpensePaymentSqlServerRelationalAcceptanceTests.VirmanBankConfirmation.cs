using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S02 virman decision (A) on a REAL SQL Server with the PRODUCTION bank evidence issuer: the virman id is chosen before the
/// commit; each bank leg's number is entered against it and confirmed by another person; the commit has no effect until BOTH
/// bank legs are confirmed; it then uses the chosen id once. A rejected leg releases the other leg's number too. SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_bank_to_bank_virman_waits_for_both_legs_numbers_and_a_rejected_leg_releases_both()
    {
        await using var run = await Run.StartAsync();
        var from = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK S02 virman A");
        var to = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK S02 virman B");
        await run.FundBankAsync(from, "1000");
        var transfer = Guid.NewGuid();
        CommitCashTransferRequest Commit(Guid id) => new(new(CashTransferKind.SameCurrency,
            CashTransferAccountKind.Bank, from, new("100.00", Currency), new(Profile.ToString("D"), "1"),
            CashTransferAccountKind.Bank, to, new("100.00", Currency), new(Profile.ToString("D"), "1"),
            null, OccurredOn, null, "SENTETIK S02 virman", null), true, id);

        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Unavailable,
                (await recorder.Transfers.CommitAsync(recorder.Context, Key("s02-v-c1"), Commit(transfer), CancellationToken.None)).Outcome);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE Id=@id", ("@id", transfer)));

        var outgoing = Guid.NewGuid();
        var incoming = Guid.NewGuid();
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            var a = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-v-na"), new(outgoing, FinanceBankSourceV1.TreasuryTransfer,
                transfer, from, "VRM-1", null, OccurredOn, Amount: "100.00", Direction: FinanceBankDirectionV1.Outgoing), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, a.Outcome);
            // proje kuralı virman decision (b): the virman does not exist yet, and the number says so.
            Assert.True(a.Resource!.SourcePending);
            var b = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-v-nb"), new(incoming, FinanceBankSourceV1.TreasuryTransfer,
                transfer, to, "VRM-2", null, OccurredOn, Amount: "100", Direction: FinanceBankDirectionV1.Incoming), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, b.Outcome);
            // Without an amount and a direction a not-yet-recorded virman has no bank leg to confirm.
            var bare = await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-v-bare"), new(Guid.NewGuid(),
                FinanceBankSourceV1.TreasuryTransfer, Guid.NewGuid(), from, "VRM-0", null, OccurredOn), CancellationToken.None);
            Assert.Equal(FinanceBankConfirmationCodesV1.SourceNotBank, bare.Code);
        }
        await using (var checker = run.OpenVirmanConfirmed(Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-v-ca"),
                new(outgoing, "1", true, null), CancellationToken.None)).Outcome);
        // One leg confirmed: the legs wait together; nothing moves.
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Unavailable,
                (await recorder.Transfers.CommitAsync(recorder.Context, Key("s02-v-c2"), Commit(transfer), CancellationToken.None)).Outcome);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", transfer)));
        // FNS-D240 (4): no event either before both legs are confirmed.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", transfer)));
        // The day's reconciliation lists the confirmed leg as "kaydı olmayan teyit", its virman not recorded yet.
        await using (var reader = run.OpenVirmanConfirmed(Approver))
        {
            var day = (await reader.Confirmations.ReconcileAsync(reader.Context, from, OccurredOn, OccurredOn, CancellationToken.None)).Value!;
            var orphan = Assert.Single(day.WithoutRecord);
            Assert.Equal((outgoing, true, Approver), (orphan.ConfirmationId, orphan.SourcePending, orphan.ConfirmedBy));
        }

        await using (var checker = run.OpenVirmanConfirmed(Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-v-cb"),
                new(incoming, "1", true, null), CancellationToken.None)).Outcome);
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            var committed = await recorder.Transfers.CommitAsync(recorder.Context, Key("s02-v-c3"), Commit(transfer), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, committed.Outcome);
            Assert.Equal(transfer, committed.Resource!.Id);
            var again = await recorder.Transfers.CommitAsync(recorder.Context, Key("s02-v-c4"), Commit(transfer), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, CashTransferService.TransferIdUsedCode), (again.Outcome, Assert.Single(again.Issues).Code));
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", transfer)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE Id=@id", ("@id", transfer)));
        // Both legs taken by the virman: nothing is left without a record, and the virman now exists.
        await using (var reader = run.OpenVirmanConfirmed(Approver))
        {
            Assert.Empty((await reader.Confirmations.ReconcileAsync(reader.Context, from, OccurredOn, OccurredOn, CancellationToken.None)).Value!.WithoutRecord);
            Assert.Empty((await reader.Confirmations.ReconcileAsync(reader.Context, to, OccurredOn, OccurredOn, CancellationToken.None)).Value!.WithoutRecord);
        }
        // One accounting event, written with the commit after the last leg's confirmation (FNS-D220 with FNS-D240 (4)).
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", transfer)));

        // A second virman: one leg confirmed, the other rejected — the rejection releases both numbers at once.
        var second = Guid.NewGuid();
        var kept = Guid.NewGuid();
        var refused = Guid.NewGuid();
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-v2-na"), new(kept,
                FinanceBankSourceV1.TreasuryTransfer, second, from, "VRM-3", null, OccurredOn, Amount: "50", Direction: FinanceBankDirectionV1.Outgoing),
                CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-v2-nb"), new(refused,
                FinanceBankSourceV1.TreasuryTransfer, second, to, "VRM-4", null, OccurredOn, Amount: "50", Direction: FinanceBankDirectionV1.Incoming),
                CancellationToken.None)).Outcome);
        }
        await using (var checker = run.OpenVirmanConfirmed(Approver))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-v2-ca"),
                new(kept, "1", true, null), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("s02-v2-rb"),
                new(refused, "1", false, "SENTETIK yanlış hesap"), CancellationToken.None)).Outcome);
        }
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankConfirmations WHERE SourceId=@id AND Status=3", ("@id", second)));
        // Rejected before any commit: no virman, no bank movement, no reversal and no event.
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE Id=@id", ("@id", second)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", second)));
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("s02-v3-na"), new(Guid.NewGuid(),
                FinanceBankSourceV1.TreasuryTransfer, Guid.NewGuid(), from, "VRM-3", null, OccurredOn, Amount: "50",
                Direction: FinanceBankDirectionV1.Outgoing), CancellationToken.None)).Outcome);
    }

    private sealed class VirmanConfirmedScope(FinanceDbContext db, CashTransferService transfers,
        FinanceBankConfirmationServiceV1 confirmations, FinanceContext context) : IAsyncDisposable
    {
        public CashTransferService Transfers => transfers;
        public FinanceBankConfirmationServiceV1 Confirmations => confirmations;
        public FinanceContext Context => context;
        public ValueTask DisposeAsync() => db.DisposeAsync();
    }

    private sealed partial class Run
    {
        /// <summary>The virman and bank confirmation services of one scope, sharing the production evidence issuer.</summary>
        public VirmanConfirmedScope OpenVirmanConfirmed(string actor)
        {
            var company = new CompanyContext(); company.Set(CompanyA);
            var audit = new AuditEventCollector();
            var database = TransferDatabase(company, audit);
            var user = new FixedCurrentUser(actor, CompanyA);
            var transfers = new CashTransferService(database, company, user,
                new SyntheticPermissions(), new InternalLedgerTreasuryBalanceGuard(database, company),
                new UnavailableCurrencyExchangeRateRule(), new SyntheticSettings(CompanyA), new SyntheticOpenPeriod(), audit,
                new(FinanceMoneyOperations.ManualBankPaymentV1),
                new(Envelope(FinancePermissionNames.CashTransferCommit)), TimeProvider.System,
                documentNumbers: new SyntheticFinanceRecordNumbers(), bankEvidence: new FinanceBankTransactionEvidenceIssuerV1(database));
            var correlation = new CorrelationContext();
            correlation.Set(Correlation, null, SourceChannels.Web, null, null);
            var confirmations = new FinanceBankConfirmationServiceV1(database, company, user, new SyntheticPermissions(), audit, correlation,
                TimeProvider.System);
            return new(database, transfers, confirmations, new FinanceContext(CompanyA, actor, Correlation, null));
        }
    }
}
