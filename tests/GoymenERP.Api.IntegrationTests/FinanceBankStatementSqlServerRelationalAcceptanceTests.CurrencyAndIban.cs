using GoymenERP.BuildingBlocks.Banking;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class FinanceBankStatementSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Registered_foreign_statement_ibans_survive_reopen_and_replay_and_forward_fix_refuses_legacy_shrink()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddBankStatementRegisteredCounterpartyIbans().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        await run.SeedBankAccountAsync();
        var importId = Guid.NewGuid();
        const string file = "SENTETIK\nh\n17.11.2026;;EFT DE89370400440532013000;10,00;;DE1\n"
            + "17.11.2026;;EFT FR1420041010050500013M02606;20,00;;FR1\n"
            + "17.11.2026;;EFT RU0204452560040702810412345678901;30,00;;RU1\n";
        Assert.True(IbanRegistryV1.IsValid("RU0204452560040702810412345678901"));
        await using (var scope = run.Open())
        {
            Assert.Equal(CommandOutcome.Succeeded, (await scope.ReserveAsync("SENTETIK-foreign-r", importId)).Outcome);
            Assert.Equal(CommandOutcome.Succeeded, (await scope.ParseAsync("SENTETIK-foreign-p", importId, file)).Outcome);
        }
        await using (var reopened = run.Open())
        {
            var replay = await reopened.ParseAsync("SENTETIK-foreign-p", importId, file);
            Assert.True(replay.Replayed);
            var detail = (await reopened.Service.GetAuthorizedAsync(reopened.Context, importId, default)).Detail!;
            Assert.Equal(new[] { "DE89370400440532013000", "FR1420041010050500013M02606", "RU0204452560040702810412345678901" },
                detail.Lines.Select(x => x.CounterpartyIban).ToArray());
        }
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52421, refused.Number);
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementLines"));
        // Registry country/length checks remain enforced even for an out-of-band writer.
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.BankStatementLines SET CounterpartyIban='DE893704004405320130000' WHERE Reference='DE1'"))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.BankStatementLines SET CounterpartyIban='ZZ89370400440532013000' WHERE Reference='DE1'"))).Number);
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.BankStatementLines SET CounterpartyIban='RU02044525600407028104123456789010' WHERE Reference='RU1'"))).Number);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementCommands"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }

    [SqlServerFact]
    public async Task Registered_iban_forward_fix_guard_keeps_legacy_TR26_and_currency_less_lines_representable()
    {
        await using var run = await Run.StartAsync();
        await run.SeedBankAccountAsync();
        var importId = Guid.NewGuid();
        await using (var scope = run.Open())
        {
            await scope.ReserveAsync("SENTETIK-legacy-r", importId);
            Assert.Equal(CommandOutcome.Succeeded, (await scope.ParseAsync("SENTETIK-legacy-p", importId, File)).Outcome);
            var lines = await scope.Db.BankStatementLines.OrderBy(x => x.LineNumber).ToListAsync();
            Assert.Equal("TR130006200000000000000002", lines[0].CounterpartyIban);
            Assert.Null(lines[1].CounterpartyIban);
            Assert.All(lines, line => Assert.Null(line.CurrencyText));
        }
        var guard = Assert.IsType<SqlOperation>(new AddBankStatementRegisteredCounterpartyIbans().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementLines"));
    }

    [SqlServerFact]
    public async Task Historical_currency_mismatch_cannot_be_suggested_or_confirmed_after_SQL_reopen()
    {
        await using var run = await Run.StartAsync();
        await run.SeedBankAccountAsync();
        var importId = Guid.NewGuid();
        Guid lineId;
        await using (var scope = run.Open())
        {
            await scope.ReserveAsync("SENTETIK-currency-r", importId);
            await scope.ParseAsync("SENTETIK-currency-p", importId, File);
            lineId = (await scope.Db.BankStatementLines.OrderBy(x => x.LineNumber).FirstAsync()).Id;
        }
        var receipt = await run.SeedReceiptAsync("100", new DateOnly(2026, 11, 17));
        // Simulates an immutable historical file imported before the currency admission fix.
        await run.ExecuteAsync("UPDATE finance.BankStatementLines SET CurrencyText='USD'");
        await using (var reopened = run.Open())
        {
            var detail = await reopened.Service.GetAuthorizedAsync(reopened.Context, importId, default);
            Assert.Equal(ReadOutcome.Unavailable, detail.Outcome);
            Assert.Null(detail.Detail);
            var confirmed = await reopened.Service.ConfirmMatchAsync(reopened.Context, new("SENTETIK-currency-c"), importId,
                new(Guid.NewGuid(), lineId, FinanceBankStatementCandidateKindV1.Receipt, receipt), default);
            Assert.Equal((CommandOutcome.ValidationFailed, FinanceBankStatementCodesV1.RecordNotEligible),
                (confirmed.Outcome, confirmed.Code));
        }
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.BankStatementMatches"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.MoneyEvents"));
    }
}
