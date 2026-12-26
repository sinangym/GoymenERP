using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Pasif cari çekirdeği for given instruments over real SQL (SENTETIK data only): a passive supplier account is given cheques
/// only within what the company owes it, measured by the Cari ekstre's balance in the issue's own transaction.
/// </summary>
public sealed partial class FinanceGivenInstrumentSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_passive_supplier_is_given_cheques_only_within_what_the_company_owes_it()
    {
        await using var run = await Run.StartAsync();
        var owners = Owners.For(CompanyA) with { Passive = true };
        await run.SeedApprovedBankAccountAsync(owners);
        await run.FundBankAsync(owners, "5000.00");

        // Nothing owed: refused, nothing written.
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePassivePartyGate.NoOpenBalanceCode),
            await IssuePassiveAsync(run, owners, "SENTETIK-PASIF-V0", "100.00"));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstruments"));

        // 1,500.00 owed: 1,000.00 is given, 600.00 is not (500.00 left), 500.00 is; then nothing is left.
        await run.SeedPayableAsync(owners, "1500.00");
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await IssuePassiveAsync(run, owners, "SENTETIK-PASIF-V1", "1000.00"));
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePassivePartyGate.ExceedsCode),
            await IssuePassiveAsync(run, owners, "SENTETIK-PASIF-V2", "600.00"));
        Assert.Equal((CommandOutcome.Succeeded, (string?)null), await IssuePassiveAsync(run, owners, "SENTETIK-PASIF-V3", "500.00"));
        Assert.Equal((PartyLedgerBalanceSide.Zero, "0.00"), await run.SupplierBalanceAsync(owners));
        Assert.Equal((CommandOutcome.ValidationFailed, FinancePassivePartyGate.NoOpenBalanceCode),
            await IssuePassiveAsync(run, owners, "SENTETIK-PASIF-V4", "0.01"));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstruments"));
    }

    private static async Task<(CommandOutcome Outcome, string? Code)> IssuePassiveAsync(Run run, Owners owners, string serial,
        string amount)
    {
        await using var scope = run.Instruments(owners, correlation: $"passive-{serial}");
        var result = await scope.Service.IssueAsync(scope.Context, Key($"passive-{serial}"),
            Issue(owners) with { SerialNumber = serial, Money = new MoneyText(amount, Currency) }, CancellationToken.None);
        return (result.Outcome, result.Outcome == CommandOutcome.Succeeded ? null : Assert.Single(result.Issues).Code);
    }
}
