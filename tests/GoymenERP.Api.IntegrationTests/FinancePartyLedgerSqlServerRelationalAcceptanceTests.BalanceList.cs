using GoymenERP.Api.ReportingRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Reporting.Domain;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D143 (#1189 7871425141): the report centre's party balance list read port against a REAL SQL Server, over the facts the
/// real receipt, reversal, portfolio and allocation services wrote. Each named account is the authorized all-time summary's own
/// rule run in SQL (equal totals per currency), an account without facts is answered with none, company B's port answers only
/// company B's own fact for the same ids (the company-filtered EF queries), and each currency's TL figure is the FX-A calculator at
/// the SENTETIK rate of the day. The port never measures an authority (the report centre fences). The REAL Counterparty account
/// directory port of the host (#1469 review P2-1: its explicit company predicate is the only fence of an unfiltered table) lists
/// under each company only that company's accounts, the same party's account in the other company never crossing, a passive
/// account included, in account id order; an unresolved company is refused.
/// </summary>
public sealed partial class FinancePartyLedgerSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task The_balance_list_port_sums_each_named_account_by_the_summarys_rule_per_currency_fenced_to_the_company_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        await run.SeedStoryAsync();
        // The ids differ from Account only in their last byte, so SQL Server's uniqueidentifier order is the written order.
        var movementFree = (Party: Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5b0c"),
            Account: Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5b09"));
        var sharedPartyAccountInB = Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5b0a");
        var onlyB = (Party: Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5b0d"), Account: Guid.Parse("7e1d2c3b-4a59-4687-9a0b-1c2d3e4f5b0b"));
        await SeedDirectoryAsync(run.Factory.DatabaseConnectionString, movementFree, sharedPartyAccountInB, onlyB);
        var day = new DateOnly(2026, 12, 19);

        var directoryA = await DirectoryAsync(run, CompanyA);
        var directoryB = await DirectoryAsync(run, CompanyB);
        Assert.Equal((CompanyA, false), (directoryA.CompanyId, directoryA.HasMore));
        Assert.Equal(
            [
                new CounterpartyCompanyAccountDirectoryEntryV1(Party, Account, "CAR-991431", "SENTETIK Bakiye Listesi Cari A.Ş.",
                    "SENTETIK Bakiye"),
                new CounterpartyCompanyAccountDirectoryEntryV1(movementFree.Party, movementFree.Account, "CAR-991432",
                    "SENTETIK Hareketsiz Pasif Cari", null),
            ],
            directoryA.Items);
        Assert.Equal((CompanyB, false), (directoryB.CompanyId, directoryB.HasMore));
        Assert.Equal([(Party, sharedPartyAccountInB), (onlyB.Party, onlyB.Account)],
            directoryB.Items.Select(item => (item.PartyId, item.CompanyAccountId)));
        Assert.Equal(("CAR-991431", "CAR-991433"), (directoryB.Items[0].PartyCode, directoryB.Items[1].PartyCode));
        var cut = await DirectoryAsync(run, CompanyA, limit: 1);
        Assert.True(cut.HasMore);
        Assert.Equal([Account], cut.Items.Select(item => item.CompanyAccountId));
        await using (var unresolved = run.Factory.Services.CreateAsyncScope())
        {
            await Assert.ThrowsAsync<InvalidOperationException>(() => unresolved.ServiceProvider
                .GetRequiredService<ICounterpartyCompanyAccountDirectoryReadPortV1>().ListAsync(10));
        }

        PartyBalanceView summary;
        await using (var reader = run.Ledger(CompanyA))
        {
            summary = (await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
                CancellationToken.None)).Balance!;
        }

        FinancePartyBalanceListAnswerV1 answer;
        await using (var scope = run.Ledger(CompanyA, new BalanceListNeverAsked()))
        {
            answer = await BalanceListPort(scope.Service, CompanyA, new BalanceListRates(Lira, day, Dollar, 32.5m))
                .SummarizeAsync([new(Party, Account), new(movementFree.Party, movementFree.Account)]);
        }

        Assert.Equal((FinancePartyBalanceListOutcomeV1.Found, CompanyA, (DateOnly?)day), (answer.Outcome, answer.CompanyId, answer.RateDay));
        Assert.Equal(new[] { Account, movementFree.Account }, answer.Accounts.Select(account => account.CompanyAccountId).ToArray());
        var story = answer.Accounts[0];
        Assert.Equal(FinancePartyBalanceListAccountStateV1.Calculated, story.State);
        Assert.Equal(
            summary.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal.Money!.Amount, currency.CreditTotal.Money!.Amount,
                currency.Balance.Side!.Value, currency.Balance.Amount.Money!.Amount)),
            story.Currencies.Select(currency => (currency.CurrencyId, currency.DebitTotal, currency.CreditTotal, currency.BalanceSide,
                currency.Balance)));
        var lira = story.Currencies.Single(currency => currency.CurrencyId == Lira);
        Assert.Equal(("1450.00", "1600.00", PartyLedgerBalanceSide.Credit, "150.00"), (lira.DebitTotal, lira.CreditTotal, lira.BalanceSide,
            lira.Balance));
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, day, PartyLedgerBalanceSide.Credit,
            new MoneyText("150.00", Lira)), lira.TryEquivalent);
        // 75.50 USD credit x 32.5 = 2453.75 TL credit; never added to the TL row.
        var dollar = story.Currencies.Single(currency => currency.CurrencyId == Dollar);
        Assert.Equal(new PartyTryEquivalentV1(PartyTryEquivalentState.Calculated, day, PartyLedgerBalanceSide.Credit,
            new MoneyText("2453.75", Lira)), dollar.TryEquivalent);
        Assert.Equal((FinancePartyBalanceListAccountStateV1.Calculated, 0), (answer.Accounts[1].State, answer.Accounts[1].Currencies.Count));

        // Company B, the same ids: only its own 999.00 receipt, never company A's facts.
        FinancePartyBalanceListAnswerV1 foreign;
        await using (var scope = run.Ledger(CompanyB, new BalanceListNeverAsked()))
        {
            foreign = await BalanceListPort(scope.Service, CompanyB, new BalanceListRates(Lira, day, Dollar, 32.5m))
                .SummarizeAsync([new(Party, Account)]);
        }

        PartyBalanceView foreignSummary;
        await using (var reader = run.Ledger(CompanyB))
        {
            foreignSummary = (await reader.Service.SummarizeAuthorizedAsync(reader.Context, new PartyBalanceRequest(Party, Account),
                CancellationToken.None)).Balance!;
        }

        Assert.Equal((FinancePartyBalanceListOutcomeV1.Found, CompanyB), (foreign.Outcome, foreign.CompanyId));
        var only = Assert.Single(Assert.Single(foreign.Accounts).Currencies);
        var expected = Assert.Single(foreignSummary.Currencies);
        Assert.Equal((Lira, expected.DebitTotal.Money!.Amount, expected.CreditTotal.Money!.Amount, PartyLedgerBalanceSide.Credit, "999.00"),
            (only.CurrencyId, only.DebitTotal, only.CreditTotal, only.BalanceSide, only.Balance));
        Assert.Equal("999.00", only.CreditTotal);

        // The real host composes the report centre's source over both owner ports (not the "not connected" default).
        using var host = run.Factory.Services.CreateScope();
        Assert.IsType<ReportingCounterpartyFinancePartyBalanceSourceV1>(host.ServiceProvider.GetRequiredService<IReportingPartyBalanceSourceV1>());
        Assert.IsType<FinancePartyBalanceListReadPortV1>(host.ServiceProvider.GetRequiredService<IFinancePartyBalanceListReadPortV1>());
        Assert.IsType<GoymenERP.Modules.Counterparty.Infrastructure.Persistence.CounterpartyCompanyAccountDirectoryReadPortV1>(
            host.ServiceProvider.GetRequiredService<ICounterpartyCompanyAccountDirectoryReadPortV1>());
    }

    /// <summary>The host's own directory port in a scope whose request company is <paramref name="company"/>.</summary>
    private static async Task<CounterpartyCompanyAccountDirectoryV1> DirectoryAsync(Run run, Guid company, int limit = 10)
    {
        await using var scope = run.Factory.Services.CreateAsyncScope();
        scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(company);
        return await scope.ServiceProvider.GetRequiredService<ICounterpartyCompanyAccountDirectoryReadPortV1>().ListAsync(limit);
    }

    /// <summary>
    /// SENTETIK Counterparty rows: company A holds the story's (Party, Account) and a passive, movement-free account; company B
    /// holds the same party under its own account and a party of its own. Parties are group-wide, accounts carry the company.
    /// </summary>
    private static async Task SeedDirectoryAsync(string connectionString, (Guid Party, Guid Account) movementFree, Guid sharedPartyAccountInB,
        (Guid Party, Guid Account) onlyB)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            """
            INSERT INTO [counterparty].[Parties]
                ([Id], [Code], [Kind], [LegalName], [TradeName], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
            VALUES
                (@Party, N'CAR-991431', N'LegalEntity', N'SENTETIK Bakiye Listesi Cari A.Ş.', N'SENTETIK Bakiye', 1, 1, @Now, @Now),
                (@MovementFreeParty, N'CAR-991432', N'LegalEntity', N'SENTETIK Hareketsiz Pasif Cari', NULL, 1, 1, @Now, @Now),
                (@OnlyBParty, N'CAR-991433', N'LegalEntity', N'SENTETIK Yalnız B Cari', NULL, 1, 1, @Now, @Now);

            INSERT INTO [counterparty].[CompanyPartyAccounts]
                ([Id], [CompanyId], [PartyId], [Roles], [ExternalIntegrationCode], [IsActive], [Version], [CreatedAtUtc], [UpdatedAtUtc])
            VALUES
                (@Account, @CompanyA, @Party, 0, NULL, 1, 1, @Now, @Now),
                (@MovementFreeAccount, @CompanyA, @MovementFreeParty, 0, NULL, 0, 2, @Now, @Now),
                (@SharedPartyAccountInB, @CompanyB, @Party, 0, NULL, 1, 1, @Now, @Now),
                (@OnlyBAccount, @CompanyB, @OnlyBParty, 0, NULL, 1, 1, @Now, @Now);
            """;
        command.Parameters.AddWithValue("@Party", Party);
        command.Parameters.AddWithValue("@Account", Account);
        command.Parameters.AddWithValue("@MovementFreeParty", movementFree.Party);
        command.Parameters.AddWithValue("@MovementFreeAccount", movementFree.Account);
        command.Parameters.AddWithValue("@SharedPartyAccountInB", sharedPartyAccountInB);
        command.Parameters.AddWithValue("@OnlyBParty", onlyB.Party);
        command.Parameters.AddWithValue("@OnlyBAccount", onlyB.Account);
        command.Parameters.AddWithValue("@CompanyA", CompanyA);
        command.Parameters.AddWithValue("@CompanyB", CompanyB);
        command.Parameters.AddWithValue("@Now", new DateTimeOffset(2026, 12, 19, 8, 0, 0, TimeSpan.Zero));
        Assert.Equal(7, await command.ExecuteNonQueryAsync());
    }

    private static FinancePartyBalanceListReadPortV1 BalanceListPort(IPartyLedgerService ledger, Guid company, IFinanceTryRateSourceV1 rates)
    {
        var context = new CompanyContext();
        context.Set(company);
        return new FinancePartyBalanceListReadPortV1((PartyLedgerService)ledger, context, rates, new BalanceListClock());
    }

    /// <summary>The report centre fences; the port itself never measures an authority.</summary>
    private sealed class BalanceListNeverAsked : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => throw new InvalidOperationException("SENTETIK: the balance list port asked an authority.");
    }

    /// <summary>2026-12-19 09:00 UTC: business day 2026-12-19 in Europe/Istanbul.</summary>
    private sealed class BalanceListClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 12, 19, 9, 0, 0, TimeSpan.Zero);
    }

    /// <summary>SENTETIK: one forex selling rate of exactly one day (a test input, not a rate).</summary>
    private sealed class BalanceListRates(Guid tryCurrency, DateOnly day, Guid currency, decimal rate) : IFinanceTryRateSourceV1
    {
        public Guid TryCurrencyId => tryCurrency;

        public Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId, CancellationToken cancellationToken) =>
            Task.FromResult(rateDay == day && currencyId == currency
                ? new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, rate)
                : FinanceTryRateAnswerV1.None);
    }
}
