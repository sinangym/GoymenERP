using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.Security;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Persistence;
using GoymenERP.Modules.Audit.Infrastructure.Services;
using GoymenERP.Modules.Identity.Domain.Assignments;
using GoymenERP.Modules.Identity.Domain.Roles;
using GoymenERP.Modules.Identity.Domain.Users;
using GoymenERP.Modules.Identity.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// kural over the real host and SQL, on the four ways a journal is written (manual draft, automatic posting, General Manager's
/// approval, reversal): "no financial record is finalized without a valid rate and a reliable TL equivalent" and "the higher
/// approval never completes an uncertain rate". The rule is the existing FNS-D259/FNS-D267 one. A rated draft posts a TL journal
/// whose lines keep the draft's rate, and its reversal carries the same rate and foreign amount.
/// NOT A USER PATH: no command writes a rate on a manual draft line yet, so these facts put it there by SQL. All data is SYNTHETIC.
/// </summary>
public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    private static readonly Guid K10Usd = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;
    private static readonly DateTime K10RateDate = new(2026, 9, 21);

    [SqlServerFact]
    public async Task K10_a_USD_manual_draft_without_a_valid_rate_on_every_line_is_refused_at_the_general_manager_and_writes_nothing()
    {
        var limit = new S26cSwitchableLimit(1000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "k10-no-rate");
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        // No rate at all, a rate on one line only, a rate stated in another currency (EUR on a USD draft), and a TL amount that is not 100 × rate.
        foreach (var (name, currency, lines, rate) in new[] { ("none", K10Usd, 0, 34.5m), ("one-line", K10Usd, 1, 34.5m),
                     ("other-currency", SettingsCurrencyIdentitiesV1.Euro, 2, 34.5m), ("other-amount", K10Usd, 2, 34.5001m) })
        {
            var draftId = await S26cCreateDraftAsync(run, preparer, 3450m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer,
                currency: K10Usd);
            Assert.Equal(lines, await K10SeedRateAsync(run, draftId, currency, lines, rate));
            using (var manager = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, $"SENTETIK-k10-{name}-manager")))
                Assert.Equal("AwaitingGeneralManager", (await Json(manager)).GetProperty("status").GetString());
            for (var attempt = 0; attempt < 2; attempt++)
            {
                using var refused = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, true, 2, $"SENTETIK-k10-{name}-gm"));
                Assert.Equal((name, HttpStatusCode.UnprocessableEntity), (name, refused.StatusCode));
                Assert.Equal(AccountingStoreCodes.TlEquivalentMissing, Code(await Json(refused)));
            }

            // From Onaylarım the General Manager reads the same reason, not the four-eyes one.
            using (var refused = await generalManagerClient.SendAsync(S26cOnaylarimDecision(draftId, $"SENTETIK-k10-{name}-onaylarim", true, null)))
            {
                Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
                var problem = await Json(refused);
                Assert.Equal(("work_decision_rejected", AccountingStoreCodes.TlEquivalentMissing),
                    (Code(problem), problem.GetProperty("ownerCode").GetString()));
            }

            await K10AssertNothingWrittenAsync(run, journals: 0);
            Assert.Equal((4, 1), (await S26cDraftStatusAsync(run, draftId), await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.NormalJournalDraftGeneralManagerSteps WHERE DraftId = @d AND Status = 1", ("@d", draftId))));
            // The refusal completed no rate either.
            Assert.Equal(lines, await run.ScalarAsync<int>(
                "SELECT COUNT(*) FROM accounting.NormalJournalDraftLines WHERE DraftId = @d AND ExchangeRate IS NOT NULL", ("@d", draftId)));
        }

        // A TL draft is unaffected: the same people post it, with no foreign part on its lines.
        var lira = await S26cCreateDraftAsync(run, preparer, 1500m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
        // A zero rate cannot even be stored: the line's own constraint refuses it.
        await Assert.ThrowsAsync<SqlException>(() => K10SeedRateAsync(run, lira, K10Usd, 2, rate: 0m));
        using (var manager = await managerClient.SendAsync(S26cDraftApproval(lira, periodId, "SENTETIK-k10-lira-manager")))
            Assert.Equal("AwaitingGeneralManager", (await Json(manager)).GetProperty("status").GetString());
        using (var posted = await generalManagerClient.SendAsync(S26cDraftDecision(lira, true, 2, "SENTETIK-k10-lira-gm")))
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
        Assert.Equal((1, 2), (await S26cJournalCountAsync(run, lira), await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = @d AND ForeignCurrencyId IS NULL", ("@d", lira))));
    }

    [SqlServerFact]
    public async Task K10_a_USD_manual_draft_with_a_rate_on_every_line_posts_in_TL_and_its_reversal_keeps_the_same_rate_and_nets_to_zero()
    {
        var limit = new S26cSwitchableLimit(1000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, generalManager, periodId) = await S26cActorsAndPeriodAsync(run, "k10-rate");
        await run.GrantAsync(Preparer, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose);
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
        using var makerClient = run.Client(Preparer, CompanyA);
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        // 100 USD at 34.5 = 3450 TL on both lines.
        var draftId = await S26cCreateDraftAsync(run, preparer, 3450m, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer,
            currency: K10Usd);
        Assert.Equal(2, await K10SeedRateAsync(run, draftId, K10Usd, 2));
        using (var manager = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, "SENTETIK-k10-rate-manager")))
            Assert.Equal("AwaitingGeneralManager", (await Json(manager)).GetProperty("status").GetString());
        // The total the General Manager reads is the TL equivalent, so it is labelled TL and not dollars.
        using (var list = await generalManagerClient.GetAsync(AwaitingGeneralManagerPath))
        {
            var item = Assert.Single((await Json(list)).GetProperty("items").EnumerateArray());
            Assert.Equal(("3450", Lira, "TRY"), (item.GetProperty("totalDebit").GetString(), item.GetProperty("currencyId").GetGuid(),
                item.GetProperty("currencyCode").GetString()));
        }
        using (var posted = await generalManagerClient.SendAsync(S26cDraftDecision(draftId, true, 2, "SENTETIK-k10-rate-gm")))
        {
            Assert.Equal(HttpStatusCode.OK, posted.StatusCode);
            Assert.Equal(generalManager, (await Json(posted)).GetProperty("draft").GetProperty("approvedByUserId").GetGuid());
        }

        // 3450 is TL, so the journal says TL (the trial balance groups by it); the lines keep the draft's dollars and rate.
        const string currencyOf = "SELECT CurrencyId FROM accounting.Journals WHERE Id = @j";
        Assert.Equal((Lira, 2), (await run.ScalarAsync<Guid>(currencyOf, ("@j", draftId)), await K10RatedLinesAsync(run, draftId)));

        // The reversal goes through the public proposal route on a later day and keeps the original rate and its date.
        Assert.Equal(HttpStatusCode.OK, await K10ReverseAsync(makerClient, managerClient, generalManagerClient, draftId, periodId, "rate", null));
        var reversalId = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Journals WHERE LinkedJournalId = @j", ("@j", draftId));
        Assert.Equal((Lira, 2), (await run.ScalarAsync<Guid>(currencyOf, ("@j", reversalId)), await K10RatedLinesAsync(run, reversalId)));
        Assert.Equal(2, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM accounting.JournalLines AS r JOIN accounting.JournalLines AS o ON o.JournalId = @o "
            + "AND o.LineNumber = r.LineNumber AND o.AccountId = r.AccountId AND o.Debit = r.Credit AND o.Credit = r.Debit WHERE r.JournalId = @r",
            ("@o", draftId), ("@r", reversalId)));
        Assert.Equal(0, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM (SELECT AccountId FROM accounting.JournalLines WHERE JournalId IN (@o, @r) GROUP BY AccountId "
            + "HAVING SUM(Debit - Credit) <> 0 OR SUM(CASE WHEN Debit > 0 THEN ForeignAmount ELSE -ForeignAmount END) <> 0) AS unbalanced",
            ("@o", draftId), ("@r", reversalId)));
    }

    [SqlServerFact]
    public async Task K10_an_automatic_USD_posting_and_the_reversal_of_a_USD_journal_without_a_rate_are_refused_and_write_nothing()
    {
        var limit = new S26cSwitchableLimit(1000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (_, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "k10-auto");
        await run.GrantAsync(Preparer, CompanyA, AccountingJournalReversalPermissionNamesV1.Propose);
        await run.GrantAsync(Approver, CompanyA, AccountingJournalReversalPermissionNamesV1.Approve);
        using var makerClient = run.Client(Preparer, CompanyA);
        using var managerClient = run.Client(Approver, CompanyA);
        using var generalManagerClient = run.Client(GeneralManagerUser, CompanyA);

        // The write point itself, even on the day USD has an approved money profile (it has none today).
        var request = Request(Guid.NewGuid(), "SENTETIK-k10-auto", new AccountRef(CompanyA, Guid.NewGuid()),
            new AccountRef(CompanyA, Guid.NewGuid()), 100m);
        await using (var store = K10StoreWithUsdProfile(run))
        {
            var refused = await Assert.ThrowsAsync<AccountingStoreException>(() =>
                store.Postings.ReceiveAsync(request with { CurrencyId = K10Usd }, periodId, run.Metadata()));
            Assert.Equal(AccountingStoreCodes.TlEquivalentMissing, refused.Code);
            Assert.Contains("kuru ve TL karşılığını belirterek", refused.Message, StringComparison.Ordinal);
        }
        await K10AssertNothingWrittenAsync(run, journals: 0);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Deliveries WHERE MessageId = N'SENTETIK-k10-auto'"));

        // The same message in TL posts; relabelled USD without a rate (an old journal), it cannot be reversed.
        await using (var store = run.Store(CompanyA))
            Assert.Equal(PostingOutcomeKind.Posted, (await store.Postings.ReceiveAsync(request, periodId, run.Metadata())).Kind);
        Assert.Equal(1, await run.ScalarAsync<int>("UPDATE accounting.Journals SET CurrencyId = @u WHERE Id = @j; SELECT @@ROWCOUNT",
            ("@u", K10Usd), ("@j", request.JournalId)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity,
            await K10ReverseAsync(makerClient, managerClient, generalManagerClient, request.JournalId, periodId, "no-rate",
                AccountingStoreCodes.TlEquivalentMissing));
        await K10AssertNothingWrittenAsync(run, journals: 1);
    }

    /// <summary>
    /// What a line's TL can differ by is a line of its own, in TL only: a 100 USD receivable booked at 34 and collected at 34.5 leaves 50 TL, and
    /// three items of 0.10 USD at 34.5555 rounded one by one leave one kuruş. Hidden in a dollar line the same difference is refused.
    /// </summary>
    [SqlServerFact]
    public async Task K10_an_exchange_difference_and_a_leftover_kurus_post_as_a_TL_line_and_are_refused_inside_a_dollar_line()
    {
        var limit = new S26cSwitchableLimit(1_000_000m);
        await using var run = await Run.StartAsync(limit.Register);
        var (preparer, _, _, periodId) = await S26cActorsAndPeriodAsync(run, "k10-difference");
        using var managerClient = run.Client(Approver, CompanyA);
        foreach (var (name, total, dollars, rate, own) in new[] { ("exchange", 3450m, 100m, 34m, 3400m), ("kurus", 10.38m, 0.30m, 34.5555m, 10.37m) })
        {
            var draftId = await S26cCreateDraftAsync(run, preparer, total, S26cManualPurpose, NormalJournalDraftPublicServiceV1.Consumer);
            Assert.Equal(1, await run.ScalarAsync<int>(
                "UPDATE accounting.NormalJournalDraftLines SET ForeignCurrencyId = @u, ForeignAmount = @a, ExchangeRate = @x, RateDate = @r, "
                + "RateType = N'forex-buying', RateSource = N'settings-rate' WHERE DraftId = @d AND MappingKey = N'credit'; SELECT @@ROWCOUNT",
                ("@u", K10Usd), ("@a", dollars), ("@x", rate), ("@r", K10RateDate), ("@d", draftId)));
            using (var refused = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, $"SENTETIK-k10-{name}-hidden")))
            {
                Assert.Equal((name, HttpStatusCode.UnprocessableEntity), (name, refused.StatusCode));
                Assert.Equal(AccountingStoreCodes.TlEquivalentMissing, Code(await Json(refused)));
            }

            Assert.Equal(0, await S26cJournalCountAsync(run, draftId));
            Assert.Equal(1, await run.ScalarAsync<int>(
                "UPDATE accounting.NormalJournalDraftLines SET Amount = @o WHERE DraftId = @d AND MappingKey = N'credit'; "
                + "INSERT INTO accounting.NormalJournalDraftLines (CompanyId, DraftId, LineNumber, MappingKey, Side, AccountId, Amount) "
                + "SELECT CompanyId, DraftId, 3, MappingKey, Side, AccountId, @t - @o FROM accounting.NormalJournalDraftLines "
                + "WHERE DraftId = @d AND MappingKey = N'credit'; SELECT @@ROWCOUNT", ("@o", own), ("@t", total), ("@d", draftId)));
            using (var posted = await managerClient.SendAsync(S26cDraftApproval(draftId, periodId, $"SENTETIK-k10-{name}-own-line")))
                Assert.True(posted.StatusCode == HttpStatusCode.OK, await posted.Content.ReadAsStringAsync());
            Assert.Equal((3, 1, 1), (
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = @j", ("@j", draftId)),
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = @j AND Credit = @o AND ForeignAmount = @a "
                    + "AND ExchangeRate = @x", ("@j", draftId), ("@o", own), ("@a", dollars), ("@x", rate)),
                await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = @j AND Credit = @t - @o "
                    + "AND ForeignCurrencyId IS NULL", ("@j", draftId), ("@o", own), ("@t", total))));
        }
    }

    /// <summary>Puts 100 of <paramref name="currency"/> at <paramref name="rate"/> on the first lines of the draft; answers how many.</summary>
    private static Task<int> K10SeedRateAsync(Run run, Guid draftId, Guid currency, int lines, decimal rate = 34.5m) => run.ScalarAsync<int>(
        "UPDATE accounting.NormalJournalDraftLines SET ForeignCurrencyId = @u, ForeignAmount = 100, ExchangeRate = @x, "
        + "RateDate = @r, RateType = N'forex-buying', RateSource = N'settings-rate' WHERE DraftId = @d AND LineNumber <= @n; SELECT @@ROWCOUNT",
        ("@u", currency), ("@x", rate), ("@r", K10RateDate), ("@d", draftId), ("@n", lines));

    private static async Task K10AssertNothingWrittenAsync(Run run, int journals) => Assert.Equal((journals, journals * 2, journals), (
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.JournalLines WHERE CompanyId = @c", ("@c", CompanyA)),
        await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EventType = N'accounting.journal.posted.v1' "
            + "AND CompanyId = @c", ("@c", CompanyA))));

    /// <summary>Proposes the reversal, passes the manager and answers the General Manager's status after checking its code (all HTTP).</summary>
    private static async Task<HttpStatusCode> K10ReverseAsync(HttpClient maker, HttpClient checker, HttpClient generalManager, Guid journalId,
        Guid periodId, string name, string? code)
    {
        var proposalId = Guid.NewGuid();
        using var proposed = await maker.SendAsync(Post(ReversalProposalsPath, $"SENTETIK-k10-{name}-propose", Guid.NewGuid().ToString("N"),
            new ProposeAccountingJournalReversalRequestV1(proposalId, journalId, periodId, "2026-09-23", "2026-09-24", null,
                "SENTETIK kur korumasi")));
        Assert.Equal(HttpStatusCode.Created, proposed.StatusCode);
        using (var waiting = await checker.SendAsync(ReversalApproval(proposalId, $"SENTETIK-k10-{name}-approve", 1)))
            Assert.Equal("AwaitingGeneralManager", (await Json(waiting)).GetProperty("status").GetString());
        using var approved = await generalManager.SendAsync(Post($"{ReversalProposalsPath}/{proposalId:D}/general-manager-approval",
            $"SENTETIK-k10-{name}-reversal-gm", Guid.NewGuid().ToString("N"), new ApproveAccountingJournalReversalRequestV1(2)));
        if (code is not null) Assert.Equal(code, Code(await Json(approved)));
        return approved.StatusCode;
    }

    /// <summary>The lines of <paramref name="journalId"/> that carry 100 USD at 34.5 with the seeded rate facts.</summary>
    private static Task<int> K10RatedLinesAsync(Run run, Guid journalId) => run.ScalarAsync<int>(
        "SELECT COUNT(*) FROM accounting.JournalLines WHERE JournalId = @j AND ForeignCurrencyId = @u AND ForeignAmount = 100 "
        + "AND ExchangeRate = 34.5 AND RateDate = @r AND RateType = N'forex-buying' AND RateSource = N'settings-rate'",
        ("@j", journalId), ("@u", K10Usd), ("@r", K10RateDate));

    private static StoreScope K10StoreWithUsdProfile(Run run)
    {
        var company = new CompanyContext();
        company.Set(CompanyA);
        var collector = new AuditEventCollector();
        var context = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseSqlServer(run.Factory.DatabaseConnectionString,
                sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", AccountingDbContext.Schema))
            .AddInterceptors(new AuditSaveChangesInterceptor(collector, company)).Options, company);
        var settings = new K10UsdJournalProfile(new ApprovedSettingsPrerequisiteProvider(company, new FixedCurrentUser(Guid.NewGuid(), CompanyA)));
        return new StoreScope(context, new AccountingStore(context, company, collector, TimeProvider.System,
            new AccountingAmountScaleVerifier(settings), generalManagerLimits: SyntheticJournalGeneralManagerLimit.Limits(),
            generalManagerCurrencies: SyntheticJournalGeneralManagerLimit.Currencies()));
    }

    /// <summary>The approved Settings provider, except that USD answers the approved TRY journal profile. SYNTHETIC.</summary>
    private sealed class K10UsdJournalProfile(ApprovedSettingsPrerequisiteProvider inner) : ISettingsPrerequisiteProvider
    {
        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            inner.GetUnitProfileAsync(unitId, effectiveOn, cancellationToken);

        public async Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default)
        {
            if (currencyId != K10Usd) return await inner.GetMoneyProfileAsync(currencyId, operation, effectiveOn, cancellationToken);
            var lira = await inner.GetMoneyProfileAsync(SettingsCurrencyIdentitiesV1.TurkishLira, operation, effectiveOn, cancellationToken);
            return lira with { CurrencyId = K10Usd, CurrencyCode = "USD" };
        }

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => inner.GetPeriodEligibilityAsync(operation, occurredOn, valueOn, cancellationToken);
    }
}
