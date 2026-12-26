using System.Net;
using System.Text;
using GoymenERP.Api.AccountingRuntime;
using GoymenERP.Api.FinanceRuntime;
using GoymenERP.Api.SettingsRuntime;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// Foreign cheques in the one TL opening, over real SQL: the cheques enter through Finance's own opening file (prepared by one person,
/// approved by another), Finance's own port states them and the opening journal is judged and posted by the real host. SENTETIK stand-ins:
/// the Cari answer, the currency list, the money profile, the Finance opening period and the people's authority over the file.
/// </summary>
public sealed partial class AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests
{
    private const string OpeningChequeHeader =
        "sourceSystem,sourceId,direction,instrumentKind,status,serialNumber,drawer,bankName,branchName,partyCode,"
        + "issuedOrReceivedOn,asOfDate,dueOn,currencyCode,amount,kur,tlKarsiligi,collectionBankAccountCode,endorseePartyCode,"
        + "ownBankAccountCode";
    private const string OpeningDollarBankCode = "SNT-BNK-USD-01";

    [SqlServerFact]
    public async Task A_customer_cheque_and_a_cheque_given_loaded_through_Finances_own_file_open_in_the_one_TL_journal()
    {
        await using var run = await OpeningRunAsync(chequeRows: true);
        await SeedDollarBankAsync(run);
        await LoadChequesAsync(run, "acilis-cek",
            "MIKRO,CK-1,Received,Cheque,InPortfolio,SNT-C-951,SENTETIK Keşideci,SENTETIK Banka,,CAR-000901,2026-11-10,2026-11-30,2027-01-15,USD,100,42,4200,,,",
            $"MIKRO,CK-2,Given,Cheque,Issued,SNT-V-952,,,,CAR-000902,2026-11-12,2026-11-30,2027-02-10,USD,70,41,2870,,,{OpeningDollarBankCode}");
        Assert.Equal((1, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.CustomerInstruments WHERE OpeningOn = '2026-11-30'"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM finance.GivenInstruments WHERE OpeningOn = '2026-11-30'")));
        var dollar = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;

        // Without the cheque the company gave the opening is refused: Finance's file states it.
        var half = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-cheque-half", grant: true,
            new CreateNormalJournalDraftLineRequestV1(Cheque101, "Debit", "4200.00", new NormalJournalDraftForeignRequestV1(dollar, "100.00", "42")),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "4200.00"));
        Assert.Equal([AccountingOpeningJournalCodesV1.ForeignItemsDifference], (await CheckOpeningAsync(run, half.DraftId)).Refusals);

        // The cheque held is an asset and the one given a debt, each at its own rate.
        var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-cheque", grant: false,
            new CreateNormalJournalDraftLineRequestV1(Cheque101, "Debit", "4200.00", new NormalJournalDraftForeignRequestV1(dollar, "100.00", "42")),
            new CreateNormalJournalDraftLineRequestV1(ChequeGiven103, "Credit", "2870.00", new NormalJournalDraftForeignRequestV1(dollar, "70.00", "41")),
            new CreateNormalJournalDraftLineRequestV1(Capital500, "Credit", "1330.00"));
        var check = await CheckOpeningAsync(run, draft.DraftId);
        Assert.True(check.CanApprove, string.Join(",", check.Refusals));
        Assert.Equal([("41", "Credit", "70", "2870"), ("42", "Debit", "100", "4200")],
            check.ForeignItems!.Select(row => (row.ExchangeRate, row.Side, row.Amount, row.LocalAmount)));

        using var approved = await ApproveOpeningAsync(run, Checker, draft.DraftId, Key("opening-cheque-approve"));
        Assert.True(approved.StatusCode == HttpStatusCode.OK, await approved.Content.ReadAsStringAsync());
        Assert.Equal("4200.00|2870.00", await run.ScalarAsync<string>("""
            SELECT CONCAT(CAST(SUM(IIF(AccountId = @held AND ForeignAmount = 100 AND ExchangeRate = 42, Debit, 0)) AS decimal(19,2)), '|',
                CAST(SUM(IIF(AccountId = @given AND ForeignAmount = 70 AND ExchangeRate = 41, Credit, 0)) AS decimal(19,2)))
            FROM accounting.JournalLines WHERE CompanyId = @c AND JournalId = @j AND ForeignCurrencyId = @d
            """, ("@held", Cheque101), ("@given", ChequeGiven103), ("@c", CompanyA), ("@j", draft.DraftId), ("@d", dollar)));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
    }

    /// <summary>What an endorsed or bounced foreign cheque is in the opening is not decided (ASSUMPTION-ACL3-2): the journal waits for each.</summary>
    [SqlServerFact]
    public async Task A_foreign_cheque_endorsed_or_bounced_before_the_opening_makes_the_opening_journal_wait()
    {
        foreach (var (status, endorsee) in new[] { ("Endorsed", "CAR-000902"), ("Bounced", "") })
        {
            await using var run = await OpeningRunAsync(chequeRows: true);
            await LoadChequesAsync(run, "acilis-cek-kararsiz",
                $"MIKRO,CK-3,Received,Cheque,{status},SNT-C-953,SENTETIK Keşideci,SENTETIK Banka,,CAR-000901,2026-10-01,2026-11-30,2026-11-20,USD,100,42,4200,,{endorsee},");
            var draft = await CreateOpeningDraftAsync(run, OpeningSourceTl, "1000.00", "opening-cheque-undecided");
            Assert.Equal([AccountingOpeningJournalCodesV1.ForeignInstrumentPending], (await CheckOpeningAsync(run, draft.DraftId)).Refusals);

            using var refused = await ApproveOpeningAsManagerAsync(run, Checker, draft.DraftId, Key("opening-cheque-undecided-approve"));
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Contains(AccountingOpeningJournalCodesV1.ForeignInstrumentPending, await refused.Content.ReadAsStringAsync(), StringComparison.Ordinal);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c", ("@c", CompanyA)));
        }
    }

    /// <summary>Submits and approves one cheque file through the real service (preparer, then another approver), all lines applied.</summary>
    private static async Task LoadChequesAsync(Run run, string key, params string[] lines)
    {
        var file = Encoding.UTF8.GetBytes(OpeningChequeHeader + "\n" + string.Join("\n", lines) + "\n");
        FinanceInstrumentOpeningBatchViewV1 submitted;
        var parties = CutoffDayAccounts();
        await using (var preparer = ChequeService(run, parties, CutoffDayPreparer))
        {
            var preview = await preparer.Service.PreviewAsync($"SENTETIK-{key}.csv", file, default);
            Assert.True(preview.Issues.Count == 0, string.Join(",", preview.Issues.Select(issue => $"{issue.LineNumber}:{issue.Field}:{issue.Code}")));
            submitted = (await preparer.Service.SubmitAsync($"SENTETIK-{key}.csv", file, preview.ContentSha256, preparer.Context,
                new CommandMetadata($"SENTETIK-{key}"), default)).View;
        }

        await using var approver = ChequeService(run, parties, CutoffDayApprover);
        var decided = await approver.Service.DecideAsync(submitted.BatchId,
            new DecideFinanceInstrumentOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null), approver.Context,
            new CommandMetadata($"SENTETIK-{key}-approve"), default);
        Assert.Equal((lines.Length, lines.Length), (decided.Result.TotalLines, decided.Result.AppliedLines));
    }

    private static ChequeScope ChequeService(Run run, IReadOnlyList<FinanceOpeningPartyCodeV1> parties, string actor)
    {
        var (dbContext, company, collector) = Finance(run);
        var scope = run.Factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        ((CompanyContext)services.GetRequiredService<ICompanyContext>()).Set(CompanyA);
        var user = new ReconciliationFinanceUser(actor);
        var authority = new CutoffDayAuthority(actor);
        var correlation = new CorrelationContext();
        var id = $"acilis-cek-{Guid.NewGuid():N}";
        correlation.Set(id, null, "Web", null, null);
        var service = new FinanceInstrumentOpeningBatchService(dbContext, new CutoffDayParties(parties), new CutoffDayCurrencies(),
            new ChequeMoneyProfiles(), new CutoffDayOpenPeriod(), company, user, authority, collector, correlation, TimeProvider.System,
            // The adapters themselves: the shared test host answers some of these ports with a SENTETIK value.
            ActivatorUtilities.CreateInstance<AccountingFinanceOpeningJournalGatePortV1>(services),
            ActivatorUtilities.CreateInstance<SettingsFinanceOpeningLateTransferDeadlinePortV1>(services),
            ActivatorUtilities.CreateInstance<AccountingFinanceOpeningCutoffDatePortV1>(services),
            ActivatorUtilities.CreateInstance<AccountingFinanceOpeningReleasePortV1>(services),
            new FinanceOpeningLedgerPeriodPortV1(dbContext, company, user, authority));
        return new ChequeScope(scope, dbContext, service, new FinanceContext(CompanyA, actor, id, null));
    }

    private sealed class ChequeScope(AsyncServiceScope scope, FinanceDbContext dbContext, FinanceInstrumentOpeningBatchService service,
        FinanceContext context) : IAsyncDisposable
    {
        public FinanceInstrumentOpeningBatchService Service => service;
        public FinanceContext Context => context;
        public async ValueTask DisposeAsync()
        {
            await dbContext.DisposeAsync();
            await scope.DisposeAsync();
        }
    }

    /// <summary>Master data only: the approved dollar account the given cheque is drawn on. It holds no money.</summary>
    private static async Task SeedDollarBankAsync(Run run)
    {
        var (dbContext, _, _) = Finance(run);
        await using (dbContext)
        {
            dbContext.BankAccounts.Add(new BankAccountRow
            {
                Id = Guid.NewGuid(), CompanyId = CompanyA, CurrencyId = SettingsCurrencyIdentitiesV1.UnitedStatesDollar,
                DisplayName = "SENTETIK dolar hesabı", Code = OpeningDollarBankCode, BankName = "SENTETIK", AccountType = "Vadesiz",
                Iban = "TR330006100519786457841326", MoneyMovementEligible = true, Status = 2, Version = 2,
                ProposedBy = "SENTETIK-bank-maker", ProposedAtUtc = DateTimeOffset.UtcNow,
                ApprovedBy = "SENTETIK-bank-checker", ApprovedAtUtc = DateTimeOffset.UtcNow, UpdatedAtUtc = DateTimeOffset.UtcNow,
            });
            await dbContext.SaveChangesAsync();
        }
    }

    /// <summary>SENTETIK: an active two-digit money profile for the lira and the dollar on any day; not a production scale.</summary>
    private sealed class ChequeMoneyProfiles : ISettingsPrerequisiteProvider
    {
        public Task<MoneyProfileV1> GetMoneyProfileAsync(Guid currencyId, string operation, DateOnly effectiveOn,
            CancellationToken cancellationToken = default) => Task.FromResult(new MoneyProfileV1(CompanyA, currencyId,
            currencyId == SettingsCurrencyIdentitiesV1.TurkishLira ? "TRY" : "USD", operation,
            new ProfileVersionV1(Guid.Parse("e0420000-0000-4000-8000-0000000019e2"), 1), 2, true, new DateOnly(2026, 1, 1), null));

        public Task<UnitProfileV1> GetUnitProfileAsync(Guid unitId, DateOnly effectiveOn, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<PeriodEligibilityV1> GetPeriodEligibilityAsync(string operation, DateOnly occurredOn, DateOnly? valueOn,
            CancellationToken cancellationToken = default) => throw new NotSupportedException();
    }
}
