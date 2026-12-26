using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence.Migrations;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FNS-D267: the foreign amount of a voucher line, on a real SQL Server. All data is SENTETIK.</summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string ForeignEuro = "'a7800000-0000-4000-8000-0000000000e1'";

    /// <summary>1,000 at 35.00000001: all six fields or none, never TL, never a zero rate, one change per line and draft version.</summary>
    [SqlServerFact]
    public async Task The_foreign_line_migrations_Down_passes_with_TL_lines_and_refuses_while_a_foreign_line_or_a_rate_change_exists()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await ActivateMovementMappingAsync(run);
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "35000.00");
        var guard = Assert.IsType<SqlOperation>(new AddForeignJournalLines().DownOperations[0]).Sql;
        await run.ExecuteAsync(guard);

        foreach (var refused in new[]
        {
            Line("NULL"), Line(currency: "'9e60dcf0-f4bd-5bca-b464-f9a2db98e31a'"), Line(rate: "0"), Line(amount: "-1"), Line(source: "N'SENTETIK'"),
        })
        {
            Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(refused))).Number);
        }

        await run.ExecuteAsync(Line());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.SourceDocumentVoucherDraftLines WHERE ExchangeRate = 35.00000001 AND ForeignAmount = 1000"));
        Assert.Equal(52716, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        await run.ExecuteAsync("UPDATE accounting.SourceDocumentVoucherDraftLines SET ForeignCurrencyId = NULL, ForeignAmount = NULL, ExchangeRate = NULL, "
            + "RateDate = NULL, RateType = NULL, RateSource = NULL");
        await run.ExecuteAsync(guard);

        await run.ExecuteAsync(Change("36"));
        Assert.Equal(52716, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard))).Number);
        Assert.Contains((await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(Change("37")))).Number, new[] { 2601, 2627 });
        Assert.Equal(547, (await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(Change("36", version: 2, reason: "")))).Number);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalDraftLineRateChanges"));

        static string Line(string? date = "'2026-11-08'", string currency = ForeignEuro, string amount = "1000", string rate = "35.00000001", string source = "N'settings-rate'") =>
            $"UPDATE accounting.SourceDocumentVoucherDraftLines SET ForeignCurrencyId = {currency}, ForeignAmount = {amount}, ExchangeRate = {rate}, "
            + $"RateDate = {date}, RateType = N'forex-selling', RateSource = {source} WHERE MappingKey = N'party'";
        static string Change(string rate, int version = 1, string reason = "SENTETIK") => $"""
            INSERT INTO accounting.JournalDraftLineRateChanges (CompanyId, Id, DraftKind, DraftId, DraftVersion, LineNumber, OldRate, NewRate, OldRateDate,
                NewRateDate, OldRateType, NewRateType, OldRateSource, NewRateSource, Reason, ChangedBy, ChangedAtUtc)
            SELECT TOP (1) CompanyId, NEWID(), N'source-voucher', Id, {version}, 2, 35, {rate}, '2026-11-08', '2026-11-08', N'forex-selling', N'forex-selling',
                N'settings-rate', N'manual', N'{reason}', 'a7800000-0000-4000-8000-0000000000aa', SYSUTCDATETIME() FROM accounting.SourceDocumentVoucherDrafts
            """;
    }

    /// <summary>
    /// One EUR payment of 35,000 TL: 1,000 at 35 on the party and 875 at 40 on the bank. The journal keeps each line's own amount and rate
    /// beside its TL amount. A line without a rate, or one in USD, makes the voucher mixed: it posts nothing until every line is in EUR.
    /// </summary>
    [SqlServerFact]
    public async Task A_foreign_voucher_posts_each_line_with_its_own_rate_and_a_mixed_currency_or_a_missing_rate_posts_nothing()
    {
        await using var run = await Run.StartAsync(withMapping: true);
        run.Factory.Services.GetRequiredService<IOptionsMonitor<AccountingInvoiceJournalHostOptions>>().CurrentValue.InboxAdmissionEnabled = true;
        await OpenVoucherPeriod(run);
        await ActivateMovementMappingAsync(run);
        await DeliverMovementAsync(run, "payment", "Bank", MovementBank, "35000.00");
        var draft = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.SourceDocumentVoucherDrafts");
        await run.ExecuteAsync($"UPDATE accounting.SourceDocumentVoucherDrafts SET CurrencyId = {ForeignEuro}");
        await run.ExecuteAsync(Rated("= N'party'", ForeignEuro, "1000", "35"));
        await Refused();
        await run.ExecuteAsync(Rated("<> N'party'", $"'{SettingsCurrencyIdentitiesV1.UnitedStatesDollar:D}'", "875", "40"));
        await Refused();

        // 875 at 40.01 is not 35,000 TL.
        await run.ExecuteAsync(Rated("<> N'party'", ForeignEuro, "875", "40.01"));
        await Refused();
        await run.ExecuteAsync(Rated("<> N'party'", ForeignEuro, "875", "40"));
        Assert.Equal("Posted", (await ApproveVoucher(run, draft, _ => Task.CompletedTask)).Status);
        Assert.Equal((2, 1, 1, 0m), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.JournalLines WHERE ForeignCurrencyId = {ForeignEuro} AND ForeignAmount = 1000 AND ExchangeRate = 35 AND Debit = 35000"),
            await run.ScalarAsync<int>($"SELECT COUNT(*) FROM accounting.JournalLines WHERE ForeignCurrencyId = {ForeignEuro} AND ForeignAmount = 875 AND ExchangeRate = 40 AND Credit = 35000"),
            await run.ScalarAsync<decimal>("SELECT SUM(Debit) - SUM(Credit) FROM accounting.JournalLines")));

        // A correction states TL only: it would leave the euros on the old account, so it is refused and nothing is written.
        var journal = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Journals");
        var (period, day) = (await run.ScalarAsync<Guid>("SELECT PeriodId FROM accounting.Journals"),
            DateOnly.FromDateTime(await run.ScalarAsync<DateTime>("SELECT AccountingDate FROM accounting.Journals")));
        Assert.Equal(AccountingErrorCodes.JournalLineInvalid,
            (await Assert.ThrowsAsync<AccountingDomainException>(() => CorrectOnSql(run, journal, period, day, 100m))).Code);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));

        async Task Refused()
        {
            Assert.Equal("source_voucher_amount_unaccepted",
                (await Assert.ThrowsAsync<AccountingStoreException>(() => ApproveVoucher(run, draft, _ => Task.CompletedTask))).Code);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals"));
        }

        static string Rated(string key, string currency, string amount, string rate) =>
            $"UPDATE accounting.SourceDocumentVoucherDraftLines SET ForeignCurrencyId = {currency}, ForeignAmount = {amount}, ExchangeRate = {rate}, "
            + $"RateDate = '2026-11-08', RateType = N'forex-selling', RateSource = N'settings-rate' WHERE MappingKey {key}";
    }
}
