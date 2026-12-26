using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;

namespace GoymenERP.Accounting.UnitTests;

public sealed class NormalJournalDraftSourceReadV1Tests
{
    private static readonly Guid Company = Guid.Parse("86000000-0000-0000-0000-000000000001");
    private static readonly Guid Actor = Guid.Parse("86000000-0000-0000-0000-000000000002");
    private static readonly Guid Source = Guid.Parse("86000000-0000-0000-0000-000000000003");
    private static readonly Guid Currency = Guid.Parse("86000000-0000-0000-0000-000000000004");
    private static readonly Guid Debit = Guid.Parse("86000000-0000-0000-0000-000000000005");
    private static readonly Guid Credit = Guid.Parse("86000000-0000-0000-0000-000000000006");

    [Fact]
    public void Fingerprint_is_order_independent_but_binds_source_and_rule_facts()
    {
        var first = SourceSnapshot(reverseMappings: false);
        var reordered = SourceSnapshot(reverseMappings: true);
        var a = NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, first);
        var b = NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, reordered);
        var changedSource = NormalJournalDraftSourcePreparationV1.TryCreate(Company, Guid.NewGuid(), first);
        var changedRule = NormalJournalDraftSourcePreparationV1.TryCreate(
            Company, Source, SourceSnapshot(ruleVersion: "rule-v2"));

        Assert.NotNull(a);
        Assert.Equal(a!.PreparationVersion, b!.PreparationVersion);
        Assert.NotEqual(a.PreparationVersion, changedSource!.PreparationVersion);
        Assert.NotEqual(a.PreparationVersion, changedRule!.PreparationVersion);
        Assert.Collection(a.Mappings,
            mapping => Assert.Equal("credit", mapping.MappingKey),
            mapping => Assert.Equal("debit", mapping.MappingKey));
    }

    [Fact]
    public async Task Read_rechecks_create_authority_after_source_resolution()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var service = new NormalJournalDraftSourceReadServiceV1(
            new FixedSource(SourceSnapshot()),
            new NormalJournalPermissionBindingV1(),
            new SequencedAuthority(Granted(), PermissionScope.Denied),
            company,
            new FixedUser());

        var result = await service.ReadAsync(Source);

        Assert.Equal(AccountingApiStatus.Denied, result.Status);
        Assert.Null(result.Resource);
    }

    [Fact]
    public async Task Missing_legacy_provenance_fails_closed()
    {
        var company = new CompanyContext();
        company.Set(Company);
        var legacy = SourceSnapshot() with
        {
            SourceVersion = null,
            OwnerProfileId = null,
            OwnerProfileVersion = null,
        };
        var service = new NormalJournalDraftSourceReadServiceV1(
            new FixedSource(legacy),
            new NormalJournalPermissionBindingV1(),
            new SequencedAuthority(Granted(), Granted()),
            company,
            new FixedUser());

        var result = await service.ReadAsync(Source);

        Assert.Equal(AccountingApiStatus.Unavailable, result.Status);
    }

    [Fact]
    public void Exact_amount_and_profile_are_bound_into_preparation_and_cannot_cross_company()
    {
        var source = SourceSnapshot() with { ExactSourceAmount = "100.00" };
        var first = NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, source)!;
        var changed = NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, source with { ExactSourceAmount = "101.00" })!;
        var profile = NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source, source with { OwnerProfileVersion = "8" })!;
        Assert.NotEqual(first.PreparationVersion, changed.PreparationVersion);
        Assert.NotEqual(first.PreparationVersion, profile.PreparationVersion);
        Assert.Null(NormalJournalDraftSourcePreparationV1.TryCreate(Guid.NewGuid(), Source, source));
        Assert.Null(NormalJournalDraftSourcePreparationV1.TryCreate(Company, Source,
            source with { ExactSourceAmount = "100.00000000000000000000000000001" }));
    }

    [Fact]
    public async Task The_opening_source_shows_each_foreign_item_with_its_own_rate_and_keeps_its_preparation_version()
    {
        var port = new ForeignItems(new AccountingOpeningForeignItemsAnswerV1(AccountingOpeningForeignItemsStatusV1.Read,
            [new(PostingSide.Debit, Dollar, 42m, 500m, 21_000m, 1), new(PostingSide.Debit, Dollar, 40m, 1_000m, 40_000m, 1)], 1));

        var shown = (await OpeningReader(port, Granted()).ReadAsync(Source)).Resource!;
        var without = (await OpeningReader(null, Granted()).ReadAsync(Source)).Resource!;

        Assert.Equal(CutoffDay, port.Day);
        Assert.Equal(AccountingOpeningForeignItemsViewV1.Read, shown.OpeningForeignItems!.Status);
        Assert.Equal(1, shown.OpeningForeignItems.ItemsWithoutRate);
        Assert.Collection(shown.OpeningForeignItems.Items,
            item => Assert.Equal(new AccountingOpeningForeignItemViewV1("Debit", Dollar, "40", "1000", "40000"), item),
            item => Assert.Equal(new AccountingOpeningForeignItemViewV1("Debit", Dollar, "42", "500", "21000"), item));
        Assert.Null(without.OpeningForeignItems);
        Assert.Equal(without.PreparationVersion, shown.PreparationVersion);
    }

    [Fact]
    public async Task Foreign_items_are_withheld_without_the_figures_permission_and_never_read_as_none_when_unreadable()
    {
        var port = new ForeignItems(new AccountingOpeningForeignItemsAnswerV1(AccountingOpeningForeignItemsStatusV1.Read,
            [new(PostingSide.Debit, Dollar, 40m, 1_000m, 40_000m, 1)], 0));

        var denied = await OpeningReader(port, Granted(), PermissionScope.Denied, Granted()).ReadAsync(Source);
        Assert.Equal(AccountingApiStatus.Ok, denied.Status);
        Assert.Equal(AccountingOpeningForeignItemsViewV1.Without(AccountingOpeningForeignItemsViewV1.Denied).Status, denied.Resource!.OpeningForeignItems!.Status);
        Assert.Empty(denied.Resource.OpeningForeignItems.Items);

        // The permission is taken back while Finance answers.
        var lost = await OpeningReader(port, Granted(), Granted(), PermissionScope.Denied, Granted()).ReadAsync(Source);
        Assert.Equal(AccountingOpeningForeignItemsViewV1.Denied, lost.Resource!.OpeningForeignItems!.Status);
        Assert.Empty(lost.Resource.OpeningForeignItems.Items);

        foreach (var reader in new[]
                 {
                     OpeningReader(new ForeignItems(AccountingOpeningForeignItemsAnswerV1.Unavailable()), Granted()),
                     OpeningReader(new ForeignItems(null), Granted()),
                     OpeningReader(port, (DateOnly?)null, Granted()),
                 })
        {
            Assert.Equal(AccountingOpeningForeignItemsViewV1.Unavailable, (await reader.ReadAsync(Source)).Resource!.OpeningForeignItems!.Status);
        }
    }

    [Fact]
    public async Task A_source_that_is_not_the_opening_asks_for_no_foreign_items()
    {
        var port = new ForeignItems(null);
        var company = new CompanyContext();
        company.Set(Company);
        var service = new NormalJournalDraftSourceReadServiceV1(new FixedSource(SourceSnapshot()), new NormalJournalPermissionBindingV1(),
            new SequencedAuthority(Granted()), company, new FixedUser(), port, new Cutoff(CutoffDay));

        Assert.Null((await service.ReadAsync(Source)).Resource!.OpeningForeignItems);
        Assert.Null(port.Day);
    }

    private static readonly Guid Dollar = Guid.Parse("86000000-0000-0000-0000-000000000007");
    private static readonly DateOnly CutoffDay = new(2026, 11, 30);

    private static NormalJournalDraftSourceReadServiceV1 OpeningReader(IAccountingOpeningForeignItemsReadPortV1? port, params PermissionScope[] answers) =>
        OpeningReader(port, CutoffDay, answers);

    private static NormalJournalDraftSourceReadServiceV1 OpeningReader(IAccountingOpeningForeignItemsReadPortV1? port, DateOnly? cutoff,
        params PermissionScope[] answers)
    {
        var company = new CompanyContext();
        company.Set(Company);
        return new NormalJournalDraftSourceReadServiceV1(new FixedSource(SourceSnapshot(purpose: AccountingOpeningJournalV1.PostingPurpose)),
            new NormalJournalPermissionBindingV1(), new SequencedAuthority(answers), company, new FixedUser(), port, new Cutoff(cutoff));
    }

    /// <summary>SENTETIK Finance answer; null = the read fails.</summary>
    private sealed class ForeignItems(AccountingOpeningForeignItemsAnswerV1? answer) : IAccountingOpeningForeignItemsReadPortV1
    {
        public DateOnly? Day { get; private set; }

        public Task<AccountingOpeningForeignItemsAnswerV1> ReadAsync(Guid companyId, DateOnly cutoff, CancellationToken cancellationToken = default)
        {
            Day = cutoff;
            return answer is null ? throw new InvalidOperationException("SENTETIK") : Task.FromResult(answer);
        }
    }

    private sealed class Cutoff(DateOnly? day) : IAccountingOpeningCutoffReadV1
    {
        public Task<AccountingOpeningCutoffAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountingOpeningCutoffAnswerV1(
                day is null ? AccountingOpeningCutoffReadStatusV1.Missing : AccountingOpeningCutoffReadStatusV1.Approved, day));
    }

    private static NormalJournalDraftServerSourceV1 SourceSnapshot(
        bool reverseMappings = false,
        string ruleVersion = "rule-v1",
        string purpose = "manual-receipt")
    {
        var at = DateTimeOffset.Parse("2026-10-01T10:00:00Z");
        var debit = new AccountRef(Company, Debit);
        var credit = new AccountRef(Company, Credit);
        var mirror = new AccountPlanMirrorV1(Company, "mirror-v1", new string('a', 64), Actor, at,
        [
            new AccountPlanMirrorRowV1(debit, "100", "Cash"),
            new AccountPlanMirrorRowV1(credit, "120", "Customer"),
        ]);
        NormalJournalMappingV1[] mappings =
        [
            new NormalJournalMappingV1("debit", PostingSide.Debit, debit),
            new NormalJournalMappingV1("credit", PostingSide.Credit, credit),
        ];
        if (reverseMappings) Array.Reverse(mappings);
        var rule = new NormalJournalPostingRuleV1(
            mirror, purpose, ruleVersion, Actor, at, mappings);
        return new NormalJournalDraftServerSourceV1(
            rule, Currency, "2", "finance-profile", "7");
    }

    private static PermissionScope Granted() => new(
        true, true, new HashSet<string>(["ACC-V1"]),
        new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>());

    private sealed class FixedSource(NormalJournalDraftServerSourceV1 source)
        : INormalJournalDraftServerSourceProviderV1
    {
        public Task<NormalJournalDraftServerSourceV1?> ResolveAsync(
            Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<NormalJournalDraftServerSourceV1?>(source);
    }

    private sealed class SequencedAuthority(params PermissionScope[] answers)
        : IErpAuthorityRevalidationService
    {
        private int _index;
        public Task<PermissionScope> RevalidatePermissionScopeAsync(
            string permission, Guid companyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(answers[Math.Min(_index++, answers.Length - 1)]);
    }

    private sealed class FixedUser : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string UserId => Actor.ToString("D");
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid>([Company]);
        public bool CanAccessCompany(Guid companyId) => companyId == Company;
    }
}
