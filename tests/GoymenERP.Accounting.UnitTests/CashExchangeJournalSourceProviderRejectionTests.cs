using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// Q7: the approved book value source of an exchange compares the live exchange with the recorded
/// snapshot only in the recorded, unchanging content. The exchange's approval (the one post-record decision) may change, e.g.
/// to Rejected, and the book value journal that was never drafted can still be drafted; a real content change is refused.
/// </summary>
public sealed class CashExchangeJournalSourceProviderRejectionTests
{
    private static readonly Guid Company = Guid.Parse("b2980000-0000-4000-8000-0000000000a7");
    private static readonly Guid Usd = SettingsCurrencyIdentitiesV1.UnitedStatesDollar;
    private static readonly DateOnly Day = new(2026, 11, 17);
    private static readonly DateTimeOffset At = new(2026, 11, 17, 9, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task A_rejected_exchange_with_an_approved_book_value_still_resolves_its_book_value_source()
    {
        var (source, value) = Exchange();
        var live = source with
        {
            Approval = new(CashTransferApprovalStatusV1.Rejected, Guid.NewGuid().ToString("D"), At.AddHours(1), "SENTETIK yanlis kur", Day),
        };

        var resolved = await ResolveAsync(source, value, live);

        Assert.NotNull(resolved);
        Assert.Equal(("3300", SettingsCurrencyIdentitiesV1.TurkishLira), (resolved!.ExactSourceAmount, resolved.CurrencyId));
        Assert.Collection(resolved.ExactSourceLines!, x => Assert.Equal("3300", x.Amount), x => Assert.Equal("3100", x.Amount),
            x => Assert.Equal("200", x.Amount));
    }

    [Fact]
    public async Task An_approved_or_pending_exchange_resolves_the_same_book_value_source()
    {
        var (source, value) = Exchange();
        foreach (var approval in new CashTransferApprovalView?[]
                 {
                     null, new(CashTransferApprovalStatusV1.Pending, null, null, null, null),
                     new(CashTransferApprovalStatusV1.Approved, Guid.NewGuid().ToString("D"), At.AddHours(1), null, null),
                 })
            Assert.NotNull(await ResolveAsync(source, value, source with { Approval = approval }));
    }

    [Theory]
    [InlineData("source-amount")]
    [InlineData("target-amount")]
    [InlineData("source-account")]
    [InlineData("rate")]
    [InlineData("occurred-on")]
    [InlineData("recorded-by")]
    [InlineData("version")]
    [InlineData("exchange-snapshot")]
    [InlineData("confirmed")]
    public async Task A_real_content_change_of_a_rejected_exchange_is_still_refused(string change)
    {
        var (source, value) = Exchange();
        var rejected = source with
        {
            Approval = new(CashTransferApprovalStatusV1.Rejected, Guid.NewGuid().ToString("D"), At.AddHours(1), "SENTETIK", Day),
        };
        var p = rejected.Preparation;
        var live = change switch
        {
            "source-amount" => rejected with { Preparation = p with { SourceMoney = p.SourceMoney with { Amount = "101" } } },
            "target-amount" => rejected with { Preparation = p with { TargetMoney = p.TargetMoney with { Amount = "3301" } } },
            "source-account" => rejected with { Preparation = p with { SourceAccountId = Guid.NewGuid() } },
            "rate" => rejected with { Preparation = p with { Rate = "33.01" } },
            "occurred-on" => rejected with { Preparation = p with { OccurredOn = Day.AddDays(1) } },
            "recorded-by" => rejected with { RecordedBy = Guid.NewGuid().ToString("D") },
            "version" => rejected with { Version = "2" },
            "exchange-snapshot" => rejected with { Exchange = rejected.Exchange! with { SourceReferenceTl = rejected.Exchange.SourceReferenceTl! with { Amount = "1" } } },
            "confirmed" => rejected with { TransferConfirmed = false },
            _ => throw new ArgumentOutOfRangeException(nameof(change)),
        };

        Assert.Null(await ResolveAsync(source, value, live));
        Assert.False(FinanceCashExchangeJournalSourceProviderV1.SameRecordedContent(live, source));
    }

    [Fact]
    public void Only_the_approval_is_left_out_of_the_comparison()
    {
        var (source, _) = Exchange();
        Assert.True(FinanceCashExchangeJournalSourceProviderV1.SameRecordedContent(source with
        {
            Approval = new(CashTransferApprovalStatusV1.Rejected, "x", At, "r", Day),
        }, source));
        Assert.False(FinanceCashExchangeJournalSourceProviderV1.SameRecordedContent(null, source));
        Assert.False(FinanceCashExchangeJournalSourceProviderV1.SameRecordedContent(source with { Id = Guid.NewGuid() }, source));
        Assert.False(FinanceCashExchangeJournalSourceProviderV1.SameRecordedContent(source with { CompanyId = Guid.NewGuid() }, source));
    }

    private static async Task<NormalJournalDraftServerSourceV1?> ResolveAsync(CashTransferView recorded,
        CashExchangeBookValueViewV1 value, CashTransferView live)
    {
        var company = new CompanyContext(); company.Set(Company);
        await using var db = new AccountingDbContext(new DbContextOptionsBuilder<AccountingDbContext>()
            .UseInMemoryDatabase("q7-exchange-" + Guid.NewGuid()).Options, company);
        var eventId = Guid.NewGuid();
        var json = JsonSerializer.Serialize(new FinanceCashExchangeBookValueApprovedV1(eventId, recorded, value), FinanceJson.CreateOptions());
        db.FinanceJournalSources.Add(new FinanceJournalSourceRow
        {
            Id = eventId, CompanyId = Company, SourceId = value.Id, SourceKind = NormalJournalSourceKindsV1.ApprovedCashExchangeBookValue,
            SourceVersion = value.Version, CurrencyId = SettingsCurrencyIdentitiesV1.TurkishLira, AmountText = value.SourceBookValueTl,
            OwnerProfileId = recorded.Preparation.SourceProfile.ProfileId, OwnerProfileVersion = recorded.Preparation.SourceProfile.Version,
            OccurredOn = Day, RecordedAtUtc = At, ReceivedAtUtc = At, SourceJson = json,
            SourceHash = AccountingInventoryCostSourceValidationV1.Sha256(json),
        });
        await db.SaveChangesAsync();
        var correlation = new CorrelationContext(); correlation.Set("SENTETIK-q7", null, SourceChannels.Integration, null, null);
        var provider = new FinanceCashExchangeJournalSourceProviderV1(db, company, new User(), correlation,
            new Owner(new(Company, live, [value])), new ApprovedNormalJournalSourceBindingCatalogV1([Binding(recorded, value)]));
        return await provider.ResolveAsync(Company, value.Id, default);
    }

    private static (CashTransferView Source, CashExchangeBookValueViewV1 Value) Exchange()
    {
        var preparation = new CashTransferPreparation(CashTransferKind.CurrencyExchange, CashTransferAccountKind.Bank, Guid.NewGuid(),
            new("100", Usd), new("SENTETIK-usd", "1"), CashTransferAccountKind.Bank, Guid.NewGuid(),
            new("3300", SettingsCurrencyIdentitiesV1.TurkishLira), new("SENTETIK-target", "1"), null, Day, null, null, "SENTETIK exchange");
        var exchange = CashTransferExchangeCalculatorV1.Calculate(Company, Day, preparation.SourceMoney, preparation.TargetMoney,
            preparation.SourceProfile, preparation.TargetProfile,
            new(Usd, "34", Day, "TCMB", Guid.NewGuid(), "1", Day.AddDays(-1), "SENTETIK / NOT_ENV"),
            new(SettingsCurrencyIdentitiesV1.TurkishLira, "1", Day, "FunctionalCurrency", null, null, null, null));
        var source = new CashTransferView(Guid.NewGuid(), Company, preparation, Guid.NewGuid().ToString("D"), At, true, "1", exchange);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(source, FinanceJson.CreateOptions())))).ToLowerInvariant();
        return (source, new(Guid.NewGuid(), Company, source.Id, "1", hash, "3100", new(Guid.NewGuid(), 1, new string('a', 64)),
            "SENTETIK actual carrying proof", Guid.NewGuid().ToString("D"), At.AddMinutes(1), CashExchangeBookValueStatusV1.Approved, "2",
            Guid.NewGuid().ToString("D"), At.AddMinutes(2), null));
    }

    private static ApprovedNormalJournalSourceBindingV1 Binding(CashTransferView source, CashExchangeBookValueViewV1 value)
    {
        var accounts = Enumerable.Range(1, 3).Select(_ => new AccountRef(Company, Guid.NewGuid())).ToArray(); var actor = Guid.NewGuid();
        var mirror = new AccountPlanMirrorV1(Company, "SENTETIK-exchange-plan", new string('a', 64), actor, At,
            accounts.Select((account, index) => new AccountPlanMirrorRowV1(account, "SENTETIK-" + index, "SENTETIK account")).ToArray());
        var rule = new NormalJournalPostingRuleV1(mirror, CashExchangeJournalAmountsV1.PostingPurpose, "1", actor, At,
            [new(CashExchangeJournalAmountsV1.TargetReceipt, PostingSide.Debit, accounts[0]),
             new(CashExchangeJournalAmountsV1.SourceCarrying, PostingSide.Credit, accounts[1]),
             new(CashExchangeJournalAmountsV1.RealizedGain, PostingSide.Credit, accounts[2])]);
        return new(Company, value.Id, NormalJournalSourceKindsV1.ApprovedCashExchangeBookValue, value.Version,
            source.Preparation.SourceProfile.ProfileId, source.Preparation.SourceProfile.Version, SettingsCurrencyIdentitiesV1.TurkishLira, rule);
    }

    private sealed class User : ICurrentUser
    {
        private readonly Guid actor = Guid.NewGuid();
        public bool IsAuthenticated => true;
        public string UserId => actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { Company };
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }

    private sealed class Owner(CashExchangeBookValueWorkspaceV1 value) : ICashExchangeBookValueServiceV1
    {
        public Task<ReadResult<CashExchangeBookValueWorkspaceV1>> GetAsync(FinanceContext context, Guid id, CancellationToken ct) =>
            Task.FromResult(new ReadResult<CashExchangeBookValueWorkspaceV1>(ReadOutcome.Found, value));
        public Task<ReadResult<CashExchangeBookValueCandidatePageV1>> ListAsync(FinanceContext context, Guid? cursor, CancellationToken ct) =>
            throw new NotSupportedException();
        public Task<CashExchangeBookValueCommandResultV1> ProposeAsync(FinanceContext context, CommandMetadata metadata,
            ProposeCashExchangeBookValueV1 request, CancellationToken ct) => throw new NotSupportedException();
        public Task<CashExchangeBookValueCommandResultV1> DecideAsync(FinanceContext context, CommandMetadata metadata,
            DecideCashExchangeBookValueV1 request, CancellationToken ct) => throw new NotSupportedException();
    }
}
