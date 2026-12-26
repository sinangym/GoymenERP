using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// inceleme-C (S02) on a REAL SQL Server with the PRODUCTION bank evidence issuer: a bank-to-cash virman has one bank leg and a
/// currency exchange between two banks has two; neither moves money, writes a claim or an event before its bank legs' numbers are
/// confirmed by another person, then it takes effect once and the same number is never taken again. SENTETIK.
/// </summary>
public sealed partial class FinanceExpensePaymentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_bank_to_cash_virman_has_one_bank_leg_and_takes_effect_once_only_after_its_number_is_confirmed()
    {
        await using var run = await Run.StartAsync();
        var bank = await run.ApprovedBankAccountAsync(CompanyA, "SENTETIK P2-C bank");
        await run.FundBankAsync(bank, "1000");
        var cash = Guid.NewGuid();
        await run.ExecuteAsync("INSERT INTO finance.CashAccounts (Id,CompanyId,CurrencyId,DisplayName,Status,Version,ProposedBy,ProposedAtUtc,"
            + "DecidedBy,DecidedAtUtc,UpdatedAtUtc) VALUES (@id,@company,@currency,N'SENTETIK P2-C kasa',2,2,N'SENTETIK-maker',"
            + "SYSDATETIMEOFFSET(),N'SENTETIK-checker',SYSDATETIMEOFFSET(),SYSDATETIMEOFFSET())",
            ("@id", cash), ("@company", CompanyA), ("@currency", Currency));
        var transfer = Guid.NewGuid();
        var commit = new CommitCashTransferRequest(new(CashTransferKind.SameCurrency,
            CashTransferAccountKind.Bank, bank, new("100.00", Currency), new(Profile.ToString("D"), "1"),
            CashTransferAccountKind.Cash, cash, new("100.00", Currency), new(Profile.ToString("D"), "1"),
            null, OccurredOn, null, "SENTETIK P2-C banka-kasa", null), true, transfer);

        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Unavailable,
                (await recorder.Transfers.CommitAsync(recorder.Context, Key("p2c-bc-c1"), commit, CancellationToken.None)).Outcome);
        await AssertNoEffectAsync(run, transfer);

        var leg = Guid.NewGuid();
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("p2c-bc-n"), new(leg,
                FinanceBankSourceV1.TreasuryTransfer, transfer, bank, "KSA-1", null, OccurredOn, Amount: "100",
                Direction: FinanceBankDirectionV1.Outgoing), CancellationToken.None)).Outcome);
            // Recorded, not yet confirmed: still nothing.
            Assert.Equal(CommandOutcome.Unavailable,
                (await recorder.Transfers.CommitAsync(recorder.Context, Key("p2c-bc-c2"), commit, CancellationToken.None)).Outcome);
        }
        await AssertNoEffectAsync(run, transfer);
        await using (var checker = run.OpenVirmanConfirmed(Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("p2c-bc-ok"),
                new(leg, "1", true, null), CancellationToken.None)).Outcome);
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Succeeded,
                (await recorder.Transfers.CommitAsync(recorder.Context, Key("p2c-bc-c3"), commit, CancellationToken.None)).Outcome);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id AND EvidenceId=@e",
            ("@id", transfer), ("@e", leg)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE Id=@id", ("@id", transfer)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", transfer)));

        // The same number on the same bank is never taken by another virman.
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            var again = await recorder.Confirmations.RecordAsync(recorder.Context, Key("p2c-bc-again"), new(Guid.NewGuid(),
                FinanceBankSourceV1.TreasuryTransfer, Guid.NewGuid(), bank, "KSA-1", null, OccurredOn, Amount: "100",
                Direction: FinanceBankDirectionV1.Outgoing), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberUsed), (again.Outcome, again.Code));
        }
    }

    [SqlServerFact]
    public async Task A_currency_exchange_between_banks_waits_for_both_legs_numbers_and_takes_effect_once()
    {
        await using var run = await Run.StartAsync();
        var dollars = await run.ApprovedExchangeBankAsync(ExchangeUsd);
        var lira = await run.ApprovedExchangeBankAsync(ExchangeTry);
        await run.FundExchangeBankAsync(dollars, "1000", "p2c-fx-opening");
        var transfer = Guid.NewGuid();
        var commit = new CommitCashTransferRequest(new(CashTransferKind.CurrencyExchange, CashTransferAccountKind.Bank, dollars,
            new("100", ExchangeUsd), new(Profile.ToString("D"), "1"), CashTransferAccountKind.Bank, lira, new("3300", ExchangeTry),
            new(Profile.ToString("D"), "1"), null, OccurredOn, null, "SENTETIK P2-C döviz", null), true, transfer);

        await using (var early = run.OpenExchangeConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Unavailable,
                (await early.Service.CommitAsync(early.Context, Key("p2c-fx-c1"), commit, CancellationToken.None)).Outcome);
        await AssertNoEffectAsync(run, transfer);

        var outgoing = Guid.NewGuid();
        var incoming = Guid.NewGuid();
        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("p2c-fx-na"), new(outgoing,
                FinanceBankSourceV1.TreasuryTransfer, transfer, dollars, "FX-1", null, OccurredOn, Amount: "100",
                Direction: FinanceBankDirectionV1.Outgoing), CancellationToken.None)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await recorder.Confirmations.RecordAsync(recorder.Context, Key("p2c-fx-nb"), new(incoming,
                FinanceBankSourceV1.TreasuryTransfer, transfer, lira, "FX-2", null, OccurredOn, Amount: "3300",
                Direction: FinanceBankDirectionV1.Incoming), CancellationToken.None)).Outcome);
        }
        // Only the dollar leg confirmed: the legs wait together.
        await using (var checker = run.OpenVirmanConfirmed(Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("p2c-fx-ca"),
                new(outgoing, "1", true, null), CancellationToken.None)).Outcome);
        await using (var half = run.OpenExchangeConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Unavailable,
                (await half.Service.CommitAsync(half.Context, Key("p2c-fx-c2"), commit, CancellationToken.None)).Outcome);
        await AssertNoEffectAsync(run, transfer);

        await using (var checker = run.OpenVirmanConfirmed(Approver))
            Assert.Equal(CommandOutcome.Succeeded, (await checker.Confirmations.DecideAsync(checker.Context, Key("p2c-fx-cb"),
                new(incoming, "1", true, null), CancellationToken.None)).Outcome);
        await using (var done = run.OpenExchangeConfirmed(Recorder))
            Assert.Equal(CommandOutcome.Succeeded,
                (await done.Service.CommitAsync(done.Context, Key("p2c-fx-c3"), commit, CancellationToken.None)).Outcome);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", transfer)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE Id=@id", ("@id", transfer)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", transfer)));

        await using (var recorder = run.OpenVirmanConfirmed(Recorder))
        {
            var again = await recorder.Confirmations.RecordAsync(recorder.Context, Key("p2c-fx-again"), new(Guid.NewGuid(),
                FinanceBankSourceV1.TreasuryTransfer, Guid.NewGuid(), lira, "FX-2", null, OccurredOn, Amount: "3300",
                Direction: FinanceBankDirectionV1.Incoming), CancellationToken.None);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankConfirmationCodesV1.NumberUsed), (again.Outcome, again.Code));
        }
    }

    private static async Task AssertNoEffectAsync(Run run, Guid transfer)
    {
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CashTransfers WHERE Id=@id", ("@id", transfer)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankTransactionClaims WHERE SourceId=@id", ("@id", transfer)));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OutboxMessages WHERE AggregateId=@id", ("@id", transfer)));
    }
}
