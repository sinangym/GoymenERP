using System.Data.Common;
using System.Net;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// The one TL opening with foreign open items in real SQL. Finance's foreign party balance and its open items per rate are SENTETIK stand-ins;
/// the draft, both approvals, the journal and the reconciliation after posting are the real ones.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid OpeningEuro = Guid.Parse("e0420000-0000-4000-8000-0000000019e1");

    [SqlServerFact]
    public async Task An_opening_with_two_invoices_at_their_own_rates_passes_the_General_Manager_and_posts_one_TL_journal_of_61000()
    {
        var finance = new OpeningForeignFinance();
        await using var run = await OpeningRunAsync(services: finance.Register);
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-foreign", more: ForeignLines());
        Assert.Equal(["40", "42"], draft.Lines.Where(line => line.Foreign is not null).Select(line => line.Foreign!.Rate));

        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal([("40", "1000", "40000"), ("42", "500", "21000")],
            check.ForeignItems!.Select(row => (row.ExchangeRate, row.DraftAmount, row.DraftLocalAmount)));

        using (var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-foreign-approve")))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c AND CurrencyId = @t",
            ("@c", CompanyA), ("@t", SettingsCurrencyIdentitiesV1.TurkishLira)));
        Assert.Equal(61000m, await run.ScalarAsync<decimal>(
            "SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId = @c AND JournalId = @j AND AccountId = @a",
            ("@c", CompanyA), ("@j", draft.DraftId), ("@a", Receivable120)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId = @c AND JournalId = @j AND ForeignCurrencyId = @e AND RateSource = N'source-document' "
            + "AND RateDate = @d AND ((ForeignAmount = 1000 AND ExchangeRate = 40 AND Debit = 40000) OR (ForeignAmount = 500 AND ExchangeRate = 42 AND Debit = 21000))",
            ("@c", CompanyA), ("@j", draft.DraftId), ("@e", OpeningEuro), ("@d", OpeningDate.ToDateTime(TimeOnly.MinValue))));

        // Read again on its own day the posted opening still equals Finance, in euro too.
        var posted = Assert.Single((await OpeningStatusAsync(run, Checker)).Currencies, row => row.Posted is not null);
        Assert.Empty(posted.AfterPosting!);
    }

    [SqlServerFact]
    public async Task An_opening_without_a_rate_or_with_the_foreign_balance_only_in_TL_is_refused_and_a_silent_Finance_answers_503()
    {
        var finance = new OpeningForeignFinance();
        await using var run = await OpeningRunAsync(services: finance.Register);

        // No rate: told when it is prepared, nothing is written.
        var lines = ForeignLines();
        lines[0] = lines[0] with { Foreign = lines[0].Foreign! with { ExchangeRate = string.Empty } };
        using (var refused = await SendOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-no-rate", true, "SENTETIK opening", lines))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE CompanyId = @c", ("@c", CompanyA)));

        // The same TL total without the euro amounts: 409 at the first approval.
        var tlOnly = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-tl-only", grant: false,
            more: [.. ForeignLines().Select(line => line with { Foreign = null })]);
        using (var refused = await ApproveOpeningAsManagerAsync(run, Checker, tlOnly.DraftId, Key("opening-tl-only-approve")))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.ForeignItemsDifference, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        // 1,500 euro receivable and 1,500 euro payable: the party balance is 0, and a draft without any euro line is still refused.
        (finance.Balance, finance.Payable) = (0m, 1500m);
        var none = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-net-zero", grant: false);
        using (var refused = await ApproveOpeningAsManagerAsync(run, Checker, none.DraftId, Key("opening-net-zero-approve")))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.ForeignItemsDifference, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        (finance.Balance, finance.Payable) = (1500m, 0m);

        // Finance goes silent between the two approvals: 503, no journal; the same decision passes once Finance answers.
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-silent", grant: false, more: ForeignLines());
        using (var silent = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-silent-approve"),
                   beforePosting: () => finance.Silent = true))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, silent.StatusCode);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        finance.Silent = false;
        using var decided = await DecideOpeningAsGeneralManagerAsync(run, draft.DraftId, Key("opening-silent-again"));
        Assert.True(decided.StatusCode == HttpStatusCode.OK, await decided.Content.ReadAsStringAsync());
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>
    /// The number of real open items reaches the opening gate: three invoices of 0.10 USD at 34.5555 are 3.46 TL each, 10.38 TL
    /// together, while one amount of 0.30 USD would be 10.37 TL. The invoices are loaded and approved through Finance's own opening
    /// batch and read through Finance's own port; no Finance answer is stood in for (the Cari answer is SENTETIK).
    /// </summary>
    [SqlServerFact]
    public async Task Three_dollar_invoices_loaded_through_Finance_open_at_the_sum_of_their_own_TL_values_and_not_a_kurus_less()
    {
        await using var run = await OpeningRunAsync();
        await LoadOpeningBatchAsync(run, CutoffDayAccounts(), FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "dolar-uc-fatura",
            "MIKRO,KD-1,CAR-000901,Fatura,SNT-KD-1,2026-11-20,,USD,0.1,0.1,34.5555,",
            "MIKRO,KD-2,CAR-000901,Fatura,SNT-KD-2,2026-11-20,,USD,0.1,0.1,34.5555,",
            "MIKRO,KD-3,CAR-000901,Fatura,SNT-KD-3,2026-11-20,,USD,0.1,0.1,34.5555,");
        var dollar = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;

        // Five kuruş more than the three invoices: refused, nothing is posted.
        var wrong = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-dollar-wrong", grant: false,
            new CreateNormalJournalDraftLineRequestV1(Receivable120, "Debit", "10.43", new NormalJournalDraftForeignRequestV1(dollar, "0.30", "34.5555")),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "10.43"));
        Assert.False((await CheckOpeningAsync(run, wrong.DraftId)).CanApprove);

        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-dollar", grant: true,
            new CreateNormalJournalDraftLineRequestV1(Receivable120, "Debit", "10.38", new NormalJournalDraftForeignRequestV1(dollar, "0.30", "34.5555")),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "10.38"));
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        using var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-dollar-approve"));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        Assert.Equal(10.38m, await run.ScalarAsync<decimal>("SELECT SUM(Debit) FROM accounting.JournalLines WHERE CompanyId = @c "
            + "AND JournalId = @j AND ForeignCurrencyId = @d AND ForeignAmount = 0.30 AND ExchangeRate = 34.5555",
            ("@c", CompanyA), ("@j", draft.DraftId), ("@d", dollar)));
    }

    /// <summary>
    /// Finance's own read contract behind the module's adapter: at the approval both reads run on the approval's serializable transaction
    /// with the opening release lock already held; the difference report uses a serializable read of its own and leaves nothing open.
    /// </summary>
    [SqlServerFact]
    public async Task The_opening_reads_Finance_on_the_approvals_own_transaction_after_the_release_lock_and_waits_for_an_unfinished_line()
    {
        var balance = new OpeningForeignFinance();
        var finance = new OpeningVoucherSource();
        await using var run = await OpeningRunAsync(services: services =>
        {
            balance.Register(services);
            services.RemoveAll<IAccountingOpeningForeignItemsReadPortV1>();
            services.RemoveAll<IAccountingOpeningPendingLinesReadPortV1>();
            services.AddScoped<IAccountingOpeningForeignItemsReadPortV1, FinanceAccountingOpeningReadPortV1>();
            services.AddScoped<IAccountingOpeningPendingLinesReadPortV1, FinanceAccountingOpeningReadPortV1>();
            services.AddSingleton<IFinanceOpeningVoucherSourceReadPortV1>(finance);
        });
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-adapter", more: ForeignLines());

        finance.Seen.Clear();
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal(new HashSet<(int, int)> { (4, 0) }, finance.Seen);

        finance.Unfinished = true;
        using (var refused = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, Key("opening-adapter-half")))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.BatchLinesPending, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        finance.Unfinished = false;
        finance.Seen.Clear();
        using var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-adapter-approve"));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        Assert.Equal(new HashSet<(int, int)> { (4, 1) }, finance.Seen);
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>SENTETIK: an open item of 1,000 × 40 and a customer cheque of 500 × 42; each read notes the isolation level and whether the opening release lock is held (not the stock fence of the second read).</summary>
    private sealed class OpeningVoucherSource : IFinanceOpeningVoucherSourceReadPortV1
    {
        public HashSet<(int Isolation, int ReleaseLocks)> Seen { get; } = [];
        public bool Unfinished { get; set; }

        public async Task<FinanceOpeningPendingLinesAnswerV1> ReadPendingLinesAsync(DbConnection connection, DbTransaction transaction, Guid companyId,
            CancellationToken cancellationToken = default)
        {
            await NoteAsync(connection, transaction, cancellationToken);
            return new(FinanceOpeningVoucherSourceStatusV1.Read, Unfinished
                ? [new("openItems", Guid.NewGuid(), 3, "SENTETIK-3", "20000", OpeningEuro, "EUR", "opening_line_not_applied")] : []);
        }

        public async Task<FinanceOpeningOpenItemAmountsAnswerV1> ReadOpenItemAmountsAsync(DbConnection connection, DbTransaction transaction,
            Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default)
        {
            await NoteAsync(connection, transaction, cancellationToken);
            return new(FinanceOpeningVoucherSourceStatusV1.Read, cutoff, [new("opening-receivable-invoice", FinanceOpenItemDirectionV1.Receivable,
                Guid.NewGuid(), Guid.NewGuid(), OpeningEuro, "40", 1, "1000", "40000.00")], []);
        }

        public async Task<FinanceOpeningInstrumentAmountsAnswerV1> ReadInstrumentAmountsAsync(DbConnection connection, DbTransaction transaction,
            Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default)
        {
            await NoteAsync(connection, transaction, cancellationToken);
            return new(FinanceOpeningVoucherSourceStatusV1.Read, cutoff, [new(Guid.NewGuid(), "Received", "InPortfolio", Guid.NewGuid(), Guid.NewGuid(),
                null, null, OpeningEuro, "500", "42", "21000.00")]);
        }

        private async Task NoteAsync(DbConnection connection, DbTransaction transaction, CancellationToken cancellationToken)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = "SELECT CAST(transaction_isolation_level AS int), (SELECT COUNT(*) FROM sys.dm_tran_locks WHERE request_session_id = @@SPID "
                + "AND resource_type = N'APPLICATION' AND request_mode = N'X' AND resource_description LIKE N'%goymen:accounting:opening-relea%') FROM sys.dm_exec_sessions WHERE session_id = @@SPID";
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            Assert.True(await reader.ReadAsync(cancellationToken));
            Seen.Add((reader.GetInt32(0), reader.GetInt32(1)));
        }
    }

    private static CreateNormalJournalDraftLineRequestV1[] ForeignLines() =>
    [
        new(Receivable120, "Debit", "40000.00", new NormalJournalDraftForeignRequestV1(OpeningEuro, "1000.00", "40")),
        new(Receivable120, "Debit", "21000.00", new NormalJournalDraftForeignRequestV1(OpeningEuro, "500.00", "42")),
        new(Capital500, "Credit", "61000.00"),
    ];

    /// <summary>SENTETIK: the real Finance answer plus 1.500 euro of customer balance, and the two open items behind it.</summary>
    private sealed class OpeningForeignFinance : IAccountingOpeningForeignItemsReadPortV1
    {
        public bool Silent { get; set; }
        public decimal Balance { get; set; } = 1500m;
        public decimal Payable { get; set; }

        public void Register(IServiceCollection services)
        {
            services.RemoveAll<IAccountingSubledgerBalanceReadPortV1>();
            services.AddScoped<FinanceAccountingSubledgerBalanceReadPortV1>();
            services.AddScoped<IAccountingSubledgerBalanceReadPortV1>(provider =>
                new WithEuro(this, provider.GetRequiredService<FinanceAccountingSubledgerBalanceReadPortV1>()));
            services.AddSingleton<IAccountingOpeningForeignItemsReadPortV1>(this);
        }

        public Task<AccountingOpeningForeignItemsAnswerV1> ReadAsync(Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default) =>
            Silent || cutoff != OpeningDate
                ? Task.FromResult(AccountingOpeningForeignItemsAnswerV1.Unavailable())
                : Task.FromResult(new AccountingOpeningForeignItemsAnswerV1(AccountingOpeningForeignItemsStatusV1.Read,
                [
                    new(PostingSide.Debit, OpeningEuro, 40m, 1000m, 40000m, 1),
                    new(PostingSide.Debit, OpeningEuro, 42m, 500m, 21000m, 1),
                    .. Payable == 0m ? Array.Empty<AccountingOpeningForeignItemsV1>() : [new(PostingSide.Credit, OpeningEuro, 41m, Payable, Payable * 41m, 1)],
                ], 0));

        private sealed class WithEuro(OpeningForeignFinance finance, IAccountingSubledgerBalanceReadPortV1 inner) : IAccountingSubledgerBalanceReadPortV1
        {
            public async Task<AccountingSubledgerReadAnswerV1> ReadAsync(Guid companyId, string subledgerKind, Guid? scopeId, DateOnly asOf,
                CancellationToken cancellationToken = default)
            {
                var answer = await inner.ReadAsync(companyId, subledgerKind, scopeId, asOf, cancellationToken);
                return subledgerKind == AccountingSubledgerKindsV1.Party && answer.Outcome == AccountingSubledgerReadOutcomeV1.Found
                    ? answer with { Balances = [.. answer.Balances, new AccountingSubledgerBalanceV1(OpeningEuro, finance.Balance)] }
                    : answer;
            }
        }
    }
}
