using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Api.SettingsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S4 (FNS-D310): the opening journal's party comparison at the cutoff.
/// The cutoff is approved for 30.11.2026 (a day before today — the services run on the real clock, so "cutoff 31.12, loaded
/// 02.01" is played as "cutoff some days before today, loaded today"); opening open items (receivables 120.000 and 1.250.000,
/// payable 80.000; document dates 20.11.2026) are loaded and approved TODAY through the real opening batch service (the Cari
/// answer is synthetic, as in the Finance batch suite; the cut-off, release, period, gate and last-day answers are the
/// host's own adapters). Before FNS-D310 the items lay on the loading day and the party line differed by 1.290.000. The opening draft carries the matching trial balance (120 debit,
/// 120 credit for the payable; this suite's account roots have no 3xx). The business rule expects the party line Equal and the gate clear; the assertion message records the real
/// figures. SENTETIK data only.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string CutoffDayHeader =
        "sourceSystem,sourceId,partyCode,kalemTuru,documentNumber,documentDate,dueOn,currencyCode,originalAmount,outstandingAmount,faturaKuru,tlKarsiligi";
    private const string CutoffDayPreparer = "SENTETIK-acilis-hazirlayan";
    private const string CutoffDayApprover = "SENTETIK-acilis-onaylayan";

    [SqlServerFact]
    public async Task Opening_open_items_loaded_after_the_cutoff_day_are_compared_with_the_party_control_accounts_at_the_cutoff()
    {
        // The approved opening rows of this suite map 120 as credit only and have no 320 row; a draft line outside the rows is
        // refused (accounting_invalid_reference, runs 07:30 and 07:56 UTC). A SENTETIK party DEBIT row is added and the payable
        // side is netted on the one party control account 120.
        await using var run = await OpeningRunAsync();
        var customer = new FinanceOpeningPartyCodeV1("CAR-000901", FinanceOpeningPartyCodeMatchV1.PartyCode, Guid.NewGuid(), "CAR-000901",
            "SENTETIK KESIM ALICI", true, Guid.NewGuid(), true, true, false);
        var supplier = new FinanceOpeningPartyCodeV1("CAR-000902", FinanceOpeningPartyCodeMatchV1.PartyCode, Guid.NewGuid(), "CAR-000902",
            "SENTETIK KESIM SATICI", true, Guid.NewGuid(), true, false, true);
        var parties = new[] { customer, supplier };

        // Loaded and approved TODAY, document dates before the cutoff (20.11.2026), through the real batch service.
        await LoadOpeningBatchAsync(run, parties, FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "kesim-alacak",
            "MIKRO,KG-1,CAR-000901,Fatura,SNT-KG-1,2026-11-20,,TRY,120000,120000,,",
            "MIKRO,KG-2,CAR-000901,Fatura,SNT-KG-2,2026-11-20,,TRY,1250000,1250000,,");
        await LoadOpeningBatchAsync(run, parties, FinanceOpenItemOpeningBatchFormatV1.PayablesKind, "kesim-borc",
            "MIKRO,KG-3,CAR-000902,Fatura,SNT-KG-3,2026-11-20,,TRY,80000,80000,,");
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyId = @c AND SourceKind LIKE N'opening.%' AND EconomicDate = '2026-11-20' "
            + "AND CAST(CreatedAtUtc AS date) > @cut", ("@c", CompanyA), ("@cut", OpeningDate.ToDateTime(TimeOnly.MinValue))));
        // FNS-D310: loaded after the cut-off, they still lie in the ledger on the cut-off day.
        Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyId = @c AND LedgerOn = @cut",
            ("@c", CompanyA), ("@cut", OpeningDate.ToDateTime(TimeOnly.MinValue))));

        // The trial balance the person enters: the receipt (102/120 1.000) plus the opening items net on 120: debit
        // 1.290.000 (receivables 1.370.000 - payable 80.000; one line per account and side) against the counter account 500. Business rule: party subledger at
        // 30.11 = -1.000 + 1.370.000 - 80.000 = 1.289.000 = 120 net.
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "kesim-gunu-draft", grant: true,
            new CreateNormalJournalDraftLineRequestV1(Receivable120, "Debit", "1290000.00"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1290000.00"));
        var check = await CheckOpeningAsync(run, draft.DraftId);
        var party = check.Lines.Where(line => line.SubledgerKind == AccountingSubledgerKindsV1.Party).ToArray();
        var figures = string.Join(" | ", check.Lines.Select(line =>
            $"{line.SubledgerKind}/{line.ScopeId}: mizan={line.TrialBalance} altdefter={line.Subledger} fark={line.Difference} durum={line.Status}"));
        var message = $"S4 kesim günü: canApprove={check.CanApprove}; refusals=[{string.Join(",", check.Refusals)}]; {figures}";
        Assert.True(party.Length > 0, message);
        Assert.True(party.All(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Equal && line.Difference == "0"), message);
        Assert.True(check.CanApprove, message);
    }

    /// <summary>
    /// S4 (a), SENTETIK: receivable on 120 and payable on 320 in SEPARATE party control accounts, no netting. The suite's
    /// approved opening rows get a SENTETIK 120 debit row and a SENTETIK 320 credit row; 320 is mapped as a party control account.
    /// Business rule: Party (120 + 320) = -1.000 + 1.370.000 - 80.000 = 1.289.000. The message records the real figures.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_receivables_on_120_and_payables_on_320_loaded_after_the_cutoff_day_are_compared_separately_at_the_cutoff()
    {
        await using var run = await OpeningRunAsync(payableRow: true);
        await MapControlAccountAsync(run, "opening-party-320", new { accountId = Payable320, subledgerKind = AccountingSubledgerKindsV1.Party });
        var parties = CutoffDayAccounts();
        await LoadCutoffDayItemsAsync(run, parties, TimeProvider.System, "ayri");
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "kesim-gunu-ayri-draft", grant: true,
            new CreateNormalJournalDraftLineRequestV1(Receivable120, "Debit", "1370000.00"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1290000.00"),
            new CreateNormalJournalDraftLineRequestV1(Payable320, "Credit", "80000.00"));
        await AssertCutoffDayEqualAsync(run, draft.DraftId, "S4 (a) 120/320 ayrı");
    }

    /// <summary>
    /// S4 (b): the opening batch service writes with a FIXED clock the first day after the cutoff (01.12.2026 10:00 UTC for the
    /// suite's cutoff 30.11.2026 — the equivalent of "cutoff 31.12, loaded 02.01"); the Accounting host and the cutoff approval use
    /// the real clock. Business rule: the party line Equal. SENTETIK.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_items_written_the_day_after_the_cutoff_by_a_fixed_clock_are_compared_with_the_party_control_account()
    {
        await using var run = await OpeningRunAsync();
        var parties = CutoffDayAccounts();
        var dayAfter = new CutoffDayClock(new DateTimeOffset(OpeningDate.AddDays(1).ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        await LoadCutoffDayItemsAsync(run, parties, dayAfter, "ertesi-gun");
        Assert.Equal(3, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM finance.OpenItems WHERE CompanyId = @c AND SourceKind LIKE N'opening.%' AND CAST(CreatedAtUtc AS date) = @d",
            ("@c", CompanyA), ("@d", OpeningDate.AddDays(1).ToDateTime(TimeOnly.MinValue))));
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "kesim-gunu-ertesi-draft", grant: true,
            new CreateNormalJournalDraftLineRequestV1(Receivable120, "Debit", "1290000.00"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1290000.00"));
        await AssertCutoffDayEqualAsync(run, draft.DraftId, "S4 (b) ertesi gün sabit saat");
    }

    /// <summary>
    /// S4 rehearsal fallback (REHEARSAL ONLY, never production): the approved cutoff is on or after the loading day. Played with
    /// the fixed clock: the opening batch writes ON the cutoff day (30.11.2026 10:00 UTC). Expected: the party line Equal and the
    /// gate clear with the same items, without the fix. SENTETIK.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_items_written_on_the_cutoff_day_let_the_opening_gate_clear_as_a_rehearsal_fallback()
    {
        await using var run = await OpeningRunAsync();
        var parties = CutoffDayAccounts();
        var onCutoff = new CutoffDayClock(new DateTimeOffset(OpeningDate.ToDateTime(new TimeOnly(10, 0)), TimeSpan.Zero));
        await LoadCutoffDayItemsAsync(run, parties, onCutoff, "kesim-gunu-prova");
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "kesim-gunu-prova-draft", grant: true,
            new CreateNormalJournalDraftLineRequestV1(Receivable120, "Debit", "1290000.00"),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1290000.00"));
        await AssertCutoffDayEqualAsync(run, draft.DraftId, "S4 prova geri dönüşü (kesim günü yükleme)");
    }

    /// <summary>
    /// FNS-D310, kural over the real host: the cut-off is proposed and approved by two people, the cut-off month is closed, and
    /// the line an approved opening file could not write gets its late day over HTTP. The last day is what Settings really answers
    /// today — the decided default, version 0 — and a Settings that cannot be read stops the proposal (503). SENTETIK.
    /// </summary>
    [SqlServerFact]
    public async Task A_late_day_is_proposed_over_HTTP_with_the_last_day_Settings_really_answers_and_not_without_an_answer()
    {
        var settings = new LastDaySwitch();
        await using var run = await OpeningRunAsync(services: collection =>
        {
            // The shared test host answers the cut-off with a SENTETIK day; this fact needs the approved one.
            collection.RemoveAll<IFinanceOpeningCutoffDateReadPortV1>();
            collection.AddScoped<IFinanceOpeningCutoffDateReadPortV1, AccountingFinanceOpeningCutoffDatePortV1>();
            var real = collection.Last(item => item.ServiceType == typeof(ISettingsFinanceOpeningLateTransferDeadlineProviderV1));
            collection.Remove(real);
            collection.AddScoped<ISettingsFinanceOpeningLateTransferDeadlineProviderV1>(provider => settings.Over(
                (ISettingsFinanceOpeningLateTransferDeadlineProviderV1)(real.ImplementationFactory?.Invoke(provider)
                    ?? ActivatorUtilities.CreateInstance(provider, real.ImplementationType!))));
        });
        var late = new DateOnly(2026, 12, 10);
        await using (var scope = run.Factory.Services.CreateAsyncScope())
        {
            scope.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var periods = scope.ServiceProvider.GetRequiredService<IAccountingPeriodStore>();
            var maker = Request(CompanyA).SourceActorId;
            var december = Guid.NewGuid();
            var (created, _) = await periods.ProposePeriodAsync(december, new(2026, 12, 1), new(2026, 12, 31), maker, VoucherMetadata(maker));
            await periods.ApprovePeriodAsync(december, created.Version, VoucherChecker, VoucherMetadata(VoucherChecker));
        }

        var november = await run.ScalarAsync<Guid>("SELECT Id FROM accounting.Periods WHERE CompanyId = @c AND StartsOn = '2026-11-01'",
            ("@c", CompanyA));
        await run.GrantAsync(Checker, AccountingPermissionManifestV1.PeriodsRead, AccountingPermissionManifestV1.PeriodsClose);
        using (var closer = run.Client(Checker))
        using (var closed = await SendAsync(closer, $"/api/v1/accounting/periods/{november:D}/close", "gec-kapat", new PeriodCommandRequestV1(2)))
        {
            Assert.True(closed.StatusCode == HttpStatusCode.OK, await closed.Content.ReadAsStringAsync());
        }

        // Approved, but the cut-off month is closed: the line waits for its own decision.
        var file = Encoding.UTF8.GetBytes(CutoffDayHeader + "\nMIKRO,KG-9,CAR-000901,Fatura,SNT-KG-9,2026-11-20,,TRY,70,70,,\n");
        var parties = CutoffDayAccounts();
        FinanceOpenItemOpeningBatchViewV1 batch;
        await using (var preparer = CutoffDayService(run, parties, CutoffDayPreparer, TimeProvider.System))
        {
            var preview = await preparer.Service.PreviewAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec.csv", file, default);
            Assert.Empty(preview.Issues);
            batch = (await preparer.Service.SubmitAsync(FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, "SENTETIK-gec.csv", file,
                preview.ContentSha256, preparer.Context, new CommandMetadata("SENTETIK-gec"), default)).View;
        }

        await using var approver = CutoffDayService(run, parties, CutoffDayApprover, TimeProvider.System);
        var approve = new DecideFinanceOpenItemOpeningBatchV1(true, batch.Version, batch.ContentSha256, null);
        await Assert.ThrowsAsync<FinanceOpenItemOpeningBatchException>(() => approver.Service.DecideAsync(batch.BatchId, approve,
            approver.Context, new CommandMetadata("SENTETIK-gec-onay"), default));
        batch = await approver.Service.ReadAsync(batch.BatchId, forDecision: true, default);
        Assert.Equal((0, FinanceOpeningLedgerDayCodesV1.PeriodNotOpen), (batch.AppliedLines, batch.ApplyFailureCode));

        await run.GrantAsync(Preparer, ErpPermissions.FinanceOpeningBalancesPropose);
        await run.GrantAsync(Checker, ErpPermissions.FinanceOpeningBalancesApprove);
        using var proposer = run.Client(Preparer);
        using var decider = run.Client(Checker);
        var body = new ProposeFinanceOpeningLateLedgerV1(FinanceOpeningLateLedgerFormatV1.OpenItems, batch.BatchId, batch.Version,
            batch.ContentSha256, 2, late, "SENTETIK gec belge", true);

        settings.Readable = false;
        using (var unread = await SendAsync(proposer, FinanceOpeningLateLedgerHttpCodesV1.Path, "gec-503", body))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, unread.StatusCode);
            Assert.Contains(FinanceOpeningLateLedgerCodesV1.OwnerUnavailable, await unread.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.OpeningLateLedgerDecisions"));

        settings.Readable = true;
        Guid decision;
        using (var proposed = await SendAsync(proposer, FinanceOpeningLateLedgerHttpCodesV1.Path, "gec-200", body))
        {
            Assert.True(proposed.StatusCode == HttpStatusCode.OK, await proposed.Content.ReadAsStringAsync());
            using var view = JsonDocument.Parse(await proposed.Content.ReadAsStringAsync());
            decision = view.RootElement.GetProperty("id").GetGuid();
        }

        Assert.Equal("2|2027-01-15|0|1", await run.ScalarAsync<string>(
            "SELECT CONCAT(LineNumber, '|', CONVERT(char(10), AppliedLastDay, 23), '|', AppliedLastDayVersion, '|', [Status]) "
            + "FROM finance.OpeningLateLedgerDecisions"));
        using (var approved = await SendAsync(decider, $"{FinanceOpeningLateLedgerHttpCodesV1.Path}/{decision:D}/decision", "gec-karar",
                   new DecideFinanceOpeningLateLedgerV1(true, 1, null)))
        {
            Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        }

        var done = await approver.Service.DecideAsync(batch.BatchId, approve with { ExpectedVersion = batch.Version }, approver.Context,
            new CommandMetadata("SENTETIK-gec-devam"), default);
        Assert.Equal((1, 1), (done.Result.AppliedLines, done.Result.TotalLines));
        Assert.Equal("70|2026-11-20|2026-12-10", await run.ScalarAsync<string>(
            "SELECT CONCAT(OriginalAmountText, '|', CONVERT(char(10), EconomicDate, 23), '|', CONVERT(char(10), LedgerOn, 23)) FROM finance.OpenItems"));

        static async Task<HttpResponseMessage> SendAsync(HttpClient client, string path, string key, object request)
        {
            using var message = new HttpRequestMessage(HttpMethod.Post, path) { Content = JsonContent.Create(request) };
            message.Headers.Add("Idempotency-Key", $"SENTETIK-{key}");
            message.Headers.Add("X-Correlation-Id", $"sentetik-{key}");
            return await client.SendAsync(message);
        }
    }

    /// <summary>The host's own Settings provider behind a switch: off, the read fails.</summary>
    private sealed class LastDaySwitch
    {
        public bool Readable { get; set; } = true;

        public ISettingsFinanceOpeningLateTransferDeadlineProviderV1 Over(ISettingsFinanceOpeningLateTransferDeadlineProviderV1 real) =>
            new Provider(this, real);

        private sealed class Provider(LastDaySwitch state, ISettingsFinanceOpeningLateTransferDeadlineProviderV1 real)
            : ISettingsFinanceOpeningLateTransferDeadlineProviderV1
        {
            public Task<SettingsFinanceOpeningLateTransferDeadlineV1> GetOpeningLateTransferDeadlineAsync(Guid companyId,
                CancellationToken cancellationToken = default) => state.Readable
                ? real.GetOpeningLateTransferDeadlineAsync(companyId, cancellationToken)
                : throw new InvalidOperationException("SENTETIK: Ayarlar okunamadı");
        }
    }

    private static FinanceOpeningPartyCodeV1[] CutoffDayAccounts() =>
    [
        new("CAR-000901", FinanceOpeningPartyCodeMatchV1.PartyCode, Guid.NewGuid(), "CAR-000901", "SENTETIK KESIM ALICI", true, Guid.NewGuid(),
            true, true, false),
        new("CAR-000902", FinanceOpeningPartyCodeMatchV1.PartyCode, Guid.NewGuid(), "CAR-000902", "SENTETIK KESIM SATICI", true, Guid.NewGuid(),
            true, false, true),
    ];

    private static async Task LoadCutoffDayItemsAsync(Run run, IReadOnlyList<FinanceOpeningPartyCodeV1> parties, TimeProvider clock,
        string key)
    {
        await LoadOpeningBatchAsync(run, parties, FinanceOpenItemOpeningBatchFormatV1.ReceivablesKind, $"kesim-alacak-{key}", clock,
            "MIKRO,KA-1,CAR-000901,Fatura,SNT-KA-1,2026-11-20,,TRY,120000,120000,,",
            "MIKRO,KA-2,CAR-000901,Fatura,SNT-KA-2,2026-11-20,,TRY,1250000,1250000,,");
        await LoadOpeningBatchAsync(run, parties, FinanceOpenItemOpeningBatchFormatV1.PayablesKind, $"kesim-borc-{key}", clock,
            "MIKRO,KA-3,CAR-000902,Fatura,SNT-KA-3,2026-11-20,,TRY,80000,80000,,");
    }

    private static async Task AssertCutoffDayEqualAsync(Run run, Guid draftId, string label)
    {
        var check = await CheckOpeningAsync(run, draftId);
        var party = check.Lines.Where(line => line.SubledgerKind == AccountingSubledgerKindsV1.Party).ToArray();
        var figures = string.Join(" | ", check.Lines.Select(line =>
            $"{line.SubledgerKind}/{line.ScopeId}: mizan={line.TrialBalance} altdefter={line.Subledger} fark={line.Difference} durum={line.Status}"));
        var message = $"{label}: canApprove={check.CanApprove}; refusals=[{string.Join(",", check.Refusals)}]; {figures}";
        Assert.True(party.Length > 0, message);
        Assert.True(party.All(line => line.Status == AccountingSubledgerReconciliationStatusesV1.Equal && line.Difference == "0"), message);
        Assert.True(check.CanApprove, message);
    }

    private sealed class CutoffDayClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    /// <summary>Submits and approves one opening batch through the real service (preparer → another approver), all lines applied.</summary>
    private static Task LoadOpeningBatchAsync(Run run, IReadOnlyList<FinanceOpeningPartyCodeV1> parties, string kind, string key,
        params string[] lines) => LoadOpeningBatchAsync(run, parties, kind, key, TimeProvider.System, lines);

    private static async Task LoadOpeningBatchAsync(Run run, IReadOnlyList<FinanceOpeningPartyCodeV1> parties, string kind, string key,
        TimeProvider clock, params string[] lines)
    {
        var file = Encoding.UTF8.GetBytes(CutoffDayHeader + "\n" + string.Join("\n", lines) + "\n");
        FinanceOpenItemOpeningBatchViewV1 submitted;
        await using (var preparer = CutoffDayService(run, parties, CutoffDayPreparer, clock))
        {
            var preview = await preparer.Service.PreviewAsync(kind, $"SENTETIK-{key}.csv", file, default);
            Assert.True(preview.Issues.Count == 0, string.Join(",", preview.Issues.Select(issue => $"{issue.LineNumber}:{issue.Field}:{issue.Code}")));
            submitted = (await preparer.Service.SubmitAsync(kind, $"SENTETIK-{key}.csv", file, preview.ContentSha256, preparer.Context,
                new CommandMetadata($"SENTETIK-{key}"), default)).View;
        }

        await using var approver = CutoffDayService(run, parties, CutoffDayApprover, clock);
        var decided = await approver.Service.DecideAsync(submitted.BatchId,
            new DecideFinanceOpenItemOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), approver.Context,
            new CommandMetadata($"SENTETIK-{key}-approve"), default);
        Assert.Equal(decided.Result.TotalLines, decided.Result.AppliedLines);
    }

    private static CutoffDayScope CutoffDayService(Run run, IReadOnlyList<FinanceOpeningPartyCodeV1> parties, string actor,
        TimeProvider clock)
    {
        var (dbContext, company, collector) = Finance(run);
        var scope = run.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        ((CompanyContext)services.GetRequiredService<ICompanyContext>()).Set(CompanyA);
        var user = new ReconciliationFinanceUser(actor);
        var authority = new CutoffDayAuthority(actor);
        var correlation = new CorrelationContext();
        var id = $"kesim-gunu-{Guid.NewGuid():N}";
        correlation.Set(id, null, "Web", null, null);
        var service = new FinanceOpenItemOpeningBatchService(dbContext, new CutoffDayParties(parties), new CutoffDayCurrencies(),
            new CutoffDayOpenPeriod(), company, user, authority, collector, correlation, clock,
            // The adapters themselves: the shared test host answers some of these ports with a SENTETIK value.
            ActivatorUtilities.CreateInstance<AccountingFinanceOpeningJournalGatePortV1>(services),
            ActivatorUtilities.CreateInstance<SettingsFinanceOpeningLateTransferDeadlinePortV1>(services),
            ActivatorUtilities.CreateInstance<AccountingFinanceOpeningCutoffDatePortV1>(services),
            ActivatorUtilities.CreateInstance<AccountingFinanceOpeningReleasePortV1>(services),
            new FinanceOpeningLedgerPeriodPortV1(dbContext, company, user, authority));
        return new CutoffDayScope(scope, dbContext, service, new FinanceContext(CompanyA, actor, id, null));
    }

    private sealed class CutoffDayScope(AsyncServiceScope scope, Modules.Finance.Infrastructure.Persistence.FinanceDbContext dbContext,
        FinanceOpenItemOpeningBatchService service, FinanceContext context) : IAsyncDisposable
    {
        public FinanceOpenItemOpeningBatchService Service => service;
        public FinanceContext Context => context;
        public async ValueTask DisposeAsync()
        {
            await dbContext.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    /// <summary>SENTETIK Cari answer (not a Counterparty source).</summary>
    private sealed class CutoffDayParties(IReadOnlyList<FinanceOpeningPartyCodeV1> accounts) : IFinanceOpeningPartyCodePortV1
    {
        public Task<IReadOnlyList<FinanceOpeningPartyCodeV1>> ResolveAsync(IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<FinanceOpeningPartyCodeV1>>([.. accounts.Where(account => codes.Contains(account.Code))]);
    }

    /// <summary>SENTETIK: the Finance opening period is open (not a Settings source).</summary>
    private sealed class CutoffDayOpenPeriod : IFinanceOpeningPeriodReader
    {
        public Task<FinanceOpeningPeriodAnswer> ReadAsync(Guid companyId, CancellationToken cancellationToken) =>
            Task.FromResult(new FinanceOpeningPeriodAnswer(OpeningPeriodState.Open, "1"));
    }

    /// <summary>SENTETIK: TL and the dollar are the currency candidates (the Settings identities).</summary>
    private sealed class CutoffDayCurrencies : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>(
                [
                    new MoneyCurrencyCandidateV1(SettingsCurrencyIdentitiesV1.TurkishLira, "TRY", "SENTETIK TL"),
                    new MoneyCurrencyCandidateV1(SettingsCurrencyIdentitiesV1.UnitedStatesDollar, "USD", "SENTETIK dolar"),
                ]);
    }

    /// <summary>SENTETIK fresh authority: the preparer proposes, the approver approves (company-wide). Not a grant.</summary>
    private sealed class CutoffDayAuthority(string actor) : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId,
            CancellationToken cancellationToken = default) => Task.FromResult(
            (actor == CutoffDayPreparer && permission == ErpPermissions.FinanceOpeningBalancesPropose)
            || (actor == CutoffDayApprover && permission == ErpPermissions.FinanceOpeningBalancesApprove)
                ? new PermissionScope(true, true, new HashSet<string>(["SENTETIK-FINANCE"], StringComparer.Ordinal), new HashSet<Guid>(),
                    new HashSet<Guid>(), new HashSet<Guid>())
                : PermissionScope.Denied);
    }
}
