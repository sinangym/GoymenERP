using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence.Migrations;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D118 (SINAN-CEVAP #1189 7657376509, item 4) against a REAL SQL Server: the bank account's short code. It is given at
/// propose, stored normalised, unique per company over every account (the service refuses a taken code and the filtered unique
/// index refuses one that slips past it), and the migration's Down refuses while any account carries a code. SENTETIK data only.
/// </summary>
public sealed partial class FinanceBankAccountSqlServerRelationalAcceptanceTests
{
    private const int CodeDownGuardNumber = 52577;

    [SqlServerFact]
    public async Task A_bank_account_code_is_stored_normalised_and_unique_per_company_in_the_service_and_the_index()
    {
        await using var run = await Run.StartAsync();

        BankAccountView coded;
        await using (var a = run.Open(CompanyA, Proposer))
        {
            var proposed = await a.Accounts.ProposeAsync(a.Context, Key("p-code-1"),
                new BankAccountProposeRequest("SENTETIK hesap kodlu", Currency, "SENTETIK Banka", "SENTETIK tür", false,
                    Code: "  snt-bnk-01 "), CancellationToken.None);
            Assert.Equal(CommandOutcome.Succeeded, proposed.Outcome);
            coded = proposed.Resource!;

            // Another account of the same company cannot take the same code, in another letter case either.
            var taken = await a.Accounts.ProposeAsync(a.Context, Key("p-code-2"),
                new BankAccountProposeRequest("SENTETIK hesap ikinci", Currency, "SENTETIK Banka", "SENTETIK tür", false,
                    Code: "SNT-BNK-01"), CancellationToken.None);
            Assert.Equal(CommandOutcome.ValidationFailed, taken.Outcome);
            Assert.Equal(("code", "bank_account_code_taken"), (Assert.Single(taken.Issues).Field, taken.Issues[0].Code));

            // An account without a code is still definable, and any number of them may coexist.
            foreach (var key in new[] { "p-code-3", "p-code-4" })
                Assert.Equal(CommandOutcome.Succeeded, (await a.Accounts.ProposeAsync(a.Context, Key(key),
                    new BankAccountProposeRequest($"SENTETIK hesap {key}", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                    CancellationToken.None)).Outcome);

            // The master card shows the stored (normalised) code.
            var page = await a.Accounts.ListMasterAsync(a.Context, CancellationToken.None);
            Assert.Equal("SNT-BNK-01", Assert.Single(page.Resource!.Items, item => item.Account.Id == coded.Id).Card.Code);
            Assert.Equal(2, page.Resource.Items.Count(item => item.Card.Code is null));
        }

        // Another company may use the same code.
        await using (var b = run.Open(CompanyB, Proposer))
        {
            Assert.Equal(CommandOutcome.Succeeded, (await b.Accounts.ProposeAsync(b.Context, Key("p-code-b"),
                new BankAccountProposeRequest("SENTETIK B hesap", Currency, "SENTETIK Banka", "SENTETIK tür", false, Code: "SNT-BNK-01"),
                CancellationToken.None)).Outcome);
        }

        Assert.Equal("SNT-BNK-01", await run.ScalarAsync<string>("SELECT Code FROM finance.BankAccounts WHERE Id = @id", ("@id", coded.Id)));
        // The index itself refuses a duplicate that a racing writer would slip past the service's read.
        var duplicate = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
            "UPDATE finance.BankAccounts SET Code = 'SNT-BNK-01' WHERE CompanyId = @company AND Id <> @id AND Code IS NULL",
            ("@company", CompanyA), ("@id", coded.Id)));
        Assert.Contains(duplicate.Number, new[] { 2601, 2627 });
        // The check refuses an empty or untrimmed stored code.
        foreach (var bad in new[] { "", " SNT", "SNT " })
        {
            var check = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(
                "UPDATE finance.BankAccounts SET Code = @code WHERE Id = @id", ("@code", bad), ("@id", coded.Id)));
            Assert.Contains("CK_BankAccounts_Code", check.Message, StringComparison.Ordinal);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'finance.bank-account.proposed.v1' AND AfterJson LIKE N'%\"code\":\"SNT-BNK-01\"%' AND CompanyId = @company",
            ("@company", CompanyA)));
    }

    [SqlServerFact]
    public async Task The_bank_account_code_migrations_Down_passes_without_a_code_and_refuses_while_an_account_carries_one()
    {
        await using var run = await Run.StartAsync();
        var guard = Assert.IsType<SqlOperation>(new AddBankAccountCode().DownOperations[0]).Sql;

        BankAccountView coded;
        await using (var a = run.Open(CompanyA, Proposer))
        {
            // An account without a code is harmless: the guard passes.
            Assert.Equal(CommandOutcome.Succeeded, (await a.Accounts.ProposeAsync(a.Context, Key("p-down-1"),
                new BankAccountProposeRequest("SENTETIK kodsuz", Currency, "SENTETIK Banka", "SENTETIK tür", false),
                CancellationToken.None)).Outcome);
            await run.ExecuteAsync(guard);

            coded = (await a.Accounts.ProposeAsync(a.Context, Key("p-down-2"),
                new BankAccountProposeRequest("SENTETIK kodlu", Currency, "SENTETIK Banka", "SENTETIK tür", false, Code: "SNT-DOWN-1"),
                CancellationToken.None)).Resource!;
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(CodeDownGuardNumber, refused.Number);
        Assert.Equal("SNT-DOWN-1", await run.ScalarAsync<string>("SELECT Code FROM finance.BankAccounts WHERE Id = @id", ("@id", coded.Id)));
    }
}
