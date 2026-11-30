using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Finance.UnitTests;

public sealed partial class FinanceOpenItemReadServiceTests
{
    private static readonly Guid Company = Guid.Parse("11111111-1111-4111-8111-111111111111");
    private static readonly Guid OtherCompany = Guid.Parse("22222222-2222-4222-8222-222222222222");
    private static readonly Guid OpenItem = Guid.Parse("33333333-3333-4333-8333-333333333333");
    private static readonly Guid Source = Guid.Parse("44444444-4444-4444-8444-444444444444");
    private static readonly Guid SourceLine = Guid.Parse("55555555-5555-4555-8555-555555555555");
    private static readonly Guid Party = Guid.Parse("66666666-6666-4666-8666-666666666666");
    private static readonly Guid CompanyAccount = Guid.Parse("77777777-7777-4777-8777-777777777777");
    private static readonly Guid Currency = Guid.Parse("88888888-8888-4888-8888-888888888888");
    private static readonly DateTimeOffset CreatedAtUtc =
        new(2026, 10, 13, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Separate_read_and_amount_authorities_return_stored_metadata_and_money_without_writes()
    {
        await using var run = await Run.CreateAsync(Row());
        var permissions = Allowed(8);
        var service = run.Service(Company, "reader", permissions);

        var list = await service.ListAuthorizedAsync(
            Context(Company, "reader"), new SourceListRequest(null), CancellationToken.None);
        var detail = await service.DetailAuthorizedAsync(
            Context(Company, "reader"), OpenItem, CancellationToken.None);

        var listed = Assert.Single(Assert.IsType<FinanceOpenItemPageV1>(list.Resource).Items);
        var reopened = Assert.IsType<FinanceOpenItemViewV1>(detail.Resource);
        Assert.Equal(listed, reopened);
        Assert.Equal(OpenItem, reopened.Id);
        Assert.Equal(Company, reopened.CompanyId);
        Assert.Equal("official.invoice-installment.v1", reopened.SourceKind);
        Assert.Equal(Source, reopened.SourceId);
        Assert.Equal(SourceLine, reopened.SourceLineId);
        Assert.Equal("invoice:v3", reopened.SourceVersion);
        Assert.Equal(Party, reopened.PartyId);
        Assert.Equal(CompanyAccount, reopened.CompanyAccountId);
        Assert.Equal(Currency, reopened.CurrencyId);
        Assert.Equal("7", reopened.Version);
        Assert.Equal(new DateOnly(2026, 11, 1), reopened.DueOn);
        Assert.Equal(FinanceOpenItemStatusV1.Open, reopened.Status);
        Assert.Equal(CreatedAtUtc, reopened.CreatedAtUtc);
        Assert.Equal(AmountDisclosure.Visible, reopened.InitialAmount.Disclosure);
        Assert.Equal(new MoneyText("125.50", Currency), reopened.InitialAmount.Money);
        Assert.Equal(new MoneyText("75.25", Currency), reopened.OutstandingAmount.Money);
        Assert.Equal(FinanceOpenItemDirectionV1.Receivable, reopened.Direction);
        Assert.Equal(
            new (FinanceAction Action, Guid? SourceId)[]
            {
                (FinanceAction.ReadOpenItems, (Guid?)null),
                (FinanceAction.ReadOpenItemAmount, (Guid?)null),
                (FinanceAction.ReadOpenItemAmount, (Guid?)null),
                (FinanceAction.ReadOpenItems, (Guid?)null),
                (FinanceAction.ReadOpenItems, (Guid?)OpenItem),
                (FinanceAction.ReadOpenItemAmount, (Guid?)OpenItem),
                (FinanceAction.ReadOpenItemAmount, (Guid?)OpenItem),
                (FinanceAction.ReadOpenItems, (Guid?)OpenItem),
            },
            permissions.Asked);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(PermissionDecision.Denied, PermissionDecision.Allowed, AmountDisclosure.Redacted)]
    [InlineData(PermissionDecision.Allowed, PermissionDecision.Denied, AmountDisclosure.Redacted)]
    [InlineData(PermissionDecision.Unavailable, PermissionDecision.Allowed, AmountDisclosure.Unavailable)]
    [InlineData(PermissionDecision.Allowed, PermissionDecision.Unavailable, AmountDisclosure.Unavailable)]
    public async Task Amount_is_released_only_when_both_fresh_measurements_allow_it(
        PermissionDecision amountBefore,
        PermissionDecision amountAfter,
        AmountDisclosure expected)
    {
        await using var run = await Run.CreateAsync(Row());
        var result = await run.Service(Company, "reader", new SequencePermission(
                PermissionDecision.Allowed, amountBefore, amountAfter, PermissionDecision.Allowed))
            .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);

        var resource = Assert.IsType<FinanceOpenItemViewV1>(result.Resource);
        Assert.Equal(ReadOutcome.Found, result.Outcome);
        Assert.Equal(expected, resource.InitialAmount.Disclosure);
        Assert.Null(resource.InitialAmount.Money);
        Assert.Equal(expected, resource.OutstandingAmount.Disclosure);
        Assert.Null(resource.OutstandingAmount.Money);
        Assert.Null(resource.Status);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(FinanceOpenItemStatuses.Open, "75.25")]
    [InlineData(FinanceOpenItemStatuses.Closed, "0")]
    public async Task Metadata_only_list_and_detail_hide_status_for_valid_open_and_closed_rows(
        int storedStatus,
        string outstandingAmount)
    {
        var row = Row();
        row.Status = storedStatus;
        row.OutstandingAmountText = outstandingAmount;
        await using var run = await Run.CreateAsync(row);
        var service = run.Service(Company, "reader", new SequencePermission(
            PermissionDecision.Allowed,
            PermissionDecision.Denied,
            PermissionDecision.Denied,
            PermissionDecision.Allowed,
            PermissionDecision.Allowed,
            PermissionDecision.Denied,
            PermissionDecision.Denied,
            PermissionDecision.Allowed));

        var list = await service.ListAuthorizedAsync(
            Context(Company, "reader"), new SourceListRequest(null), CancellationToken.None);
        var detail = await service.DetailAuthorizedAsync(
            Context(Company, "reader"), OpenItem, CancellationToken.None);

        Assert.Equal(ReadOutcome.Found, list.Outcome);
        Assert.Equal(ReadOutcome.Found, detail.Outcome);
        var listed = Assert.Single(Assert.IsType<FinanceOpenItemPageV1>(list.Resource).Items);
        var reopened = Assert.IsType<FinanceOpenItemViewV1>(detail.Resource);
        Assert.Equal(listed, reopened);
        foreach (var resource in new[] { listed, reopened })
        {
            Assert.Equal(OpenItem, resource.Id);
            Assert.Equal("7", resource.Version);
            Assert.Null(resource.Status);
            Assert.Equal(AmountDisclosure.Redacted, resource.InitialAmount.Disclosure);
            Assert.Null(resource.InitialAmount.Money);
            Assert.Equal(AmountDisclosure.Redacted, resource.OutstandingAmount.Disclosure);
            Assert.Null(resource.OutstandingAmount.Money);
        }
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData(FinanceOpenItemStatuses.Open, "0", FinanceOpenItemStatusV1.Open)]
    [InlineData(FinanceOpenItemStatuses.Closed, "75.25", FinanceOpenItemStatusV1.Closed)]
    public async Task Visible_status_is_the_stored_value_not_an_inference_from_outstanding_amount(
        int storedStatus,
        string outstandingAmount,
        FinanceOpenItemStatusV1 expectedStatus)
    {
        var row = Row();
        row.Status = storedStatus;
        row.OutstandingAmountText = outstandingAmount;
        await using var run = await Run.CreateAsync(row);

        var result = await run.Service(Company, "reader", Allowed(4))
            .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);

        var resource = Assert.IsType<FinanceOpenItemViewV1>(result.Resource);
        Assert.Equal(ReadOutcome.Found, result.Outcome);
        Assert.Equal(expectedStatus, resource.Status);
        Assert.Equal(AmountDisclosure.Visible, resource.OutstandingAmount.Disclosure);
        Assert.Equal(outstandingAmount, resource.OutstandingAmount.Money!.Amount);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Metadata_revocation_after_the_query_refuses_the_whole_response()
    {
        await using var run = await Run.CreateAsync(Row());
        var result = await run.Service(Company, "reader", new SequencePermission(
                PermissionDecision.Allowed,
                PermissionDecision.Allowed,
                PermissionDecision.Allowed,
                PermissionDecision.Denied))
            .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);

        Assert.Equal(ReadOutcome.Denied, result.Outcome);
        Assert.Null(result.Resource);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Malformed_stored_source_identity_fails_closed()
    {
        var malformed = Row();
        malformed.SourceVersion = " invoice:v3 ";
        await using var run = await Run.CreateAsync(malformed);

        var result = await run.Service(Company, "reader", Allowed(4))
            .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);

        Assert.Equal(ReadOutcome.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task A_payable_reads_as_a_payable_and_an_unknown_stored_direction_fails_closed()
    {
        var payable = Row();
        payable.SourceKind = FinanceOpenItemSourceKinds.ApprovedOfficialIncomingInvoiceInstallment;
        payable.Direction = FinanceOpenItemDirectionCodes.Payable;
        await using (var run = await Run.CreateAsync(payable))
        {
            var result = await run.Service(Company, "reader", Allowed(4))
                .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);
            Assert.Equal(FinanceOpenItemDirectionV1.Payable, Assert.IsType<FinanceOpenItemViewV1>(result.Resource).Direction);
        }

        var unknown = Row();
        unknown.Direction = 3;
        await using (var run = await Run.CreateAsync(unknown))
        {
            var result = await run.Service(Company, "reader", Allowed(4))
                .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);
            Assert.Equal(ReadOutcome.Unavailable, result.Outcome);
            Assert.Null(result.Resource);
        }
    }

    [Fact]
    public async Task Malformed_stored_status_fails_closed_even_when_amount_is_redacted()
    {
        var malformed = Row();
        malformed.Status = int.MaxValue;
        await using var run = await Run.CreateAsync(malformed);

        var result = await run.Service(Company, "reader", new SequencePermission(
                PermissionDecision.Allowed,
                PermissionDecision.Denied,
                PermissionDecision.Denied,
                PermissionDecision.Allowed))
            .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, CancellationToken.None);

        Assert.Equal(ReadOutcome.Unavailable, result.Outcome);
        Assert.Null(result.Resource);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Fact]
    public async Task Stable_keyset_page_is_actor_bound_and_does_not_cross_company()
    {
        var rows = Enumerable.Range(0, FinanceOpenItemReadService.PageSize + 1)
            .Select(index => Row(Guid.NewGuid(), CreatedAtUtc.AddMinutes(-index)))
            .ToArray();
        await using var run = await Run.CreateAsync(rows);
        var permissions = Allowed(8);
        var service = run.Service(Company, "reader", permissions);

        var first = await service.ListAuthorizedAsync(
            Context(Company, "reader"), new SourceListRequest(null), CancellationToken.None);
        var firstPage = Assert.IsType<FinanceOpenItemPageV1>(first.Resource);
        Assert.Equal(FinanceOpenItemReadService.PageSize, firstPage.Items.Count);
        Assert.NotNull(firstPage.NextCursor);
        Assert.Equal(rows.Take(FinanceOpenItemReadService.PageSize).Select(row => row.Id),
            firstPage.Items.Select(item => item.Id));

        var second = await service.ListAuthorizedAsync(
            Context(Company, "reader"), new SourceListRequest(firstPage.NextCursor), CancellationToken.None);
        var secondPage = Assert.IsType<FinanceOpenItemPageV1>(second.Resource);
        Assert.Equal(rows[^1].Id, Assert.Single(secondPage.Items).Id);
        Assert.Null(secondPage.NextCursor);

        var wrongActor = await run.Service(Company, "other-reader", Allowed(1)).ListAuthorizedAsync(
            Context(Company, "other-reader"), new SourceListRequest(firstPage.NextCursor), CancellationToken.None);
        Assert.Equal(ReadOutcome.NotFound, wrongActor.Outcome);
        Assert.Null(wrongActor.Resource);

        var otherCompany = await run.Service(OtherCompany, "reader", Allowed(4)).DetailAuthorizedAsync(
            Context(OtherCompany, "reader"), rows[0].Id, CancellationToken.None);
        Assert.Equal(ReadOutcome.NotFound, otherCompany.Outcome);
        Assert.Null(otherCompany.Resource);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    private static SequencePermission Allowed(int count) =>
        new(Enumerable.Repeat(PermissionDecision.Allowed, count).ToArray());

    [Theory]
    [InlineData("list")][InlineData("detail")][InlineData("positions")]
    public async Task Final_metadata_measurement_cannot_keep_money_visible_after_the_same_native_image_loses_amount_authority(string path)
    {
        await using var run = await Run.CreateAsync(DatedRow());
        var company = new CompanyContext(); company.Set(Company);
        var authority = new OpenItemAuthority();
        var port = new FinancePermissionPort(authority, company, new User("reader", Company));
        var service = run.Service(Company, "reader", port);
        var item = path == "detail"
            ? (await service.DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, default)).Resource
            : Assert.Single((path == "positions"
                ? await service.ListPositionsAsOfAuthorizedAsync(Context(Company, "reader"), new(2026,11,30), FinanceOpenItemDirectionV1.Receivable, new(null), default)
                : await service.ListAuthorizedAsync(Context(Company, "reader"), new(null), default)).Resource!.Items);
        Assert.NotNull(item); Assert.Null(item.Status);
        Assert.Equal(AmountDisclosure.Redacted, item.InitialAmount.Disclosure); Assert.Null(item.InitialAmount.Money);
        Assert.Equal(AmountDisclosure.Redacted, item.OutstandingAmount.Disclosure); Assert.Null(item.OutstandingAmount.Money);
        Assert.Null(item.HistoricalPositions);
        Assert.Equal(2, authority.Batches); Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    [Theory]
    [InlineData("unsupported")][InlineData("actor")][InlineData("company")][InlineData("enum")]
    public async Task Open_item_reads_do_not_release_metadata_or_money_from_unsupported_or_mismatched_pair_contracts(string fault)
    {
        await using var run = await Run.CreateAsync(Row());
        var result = await run.Service(Company, "reader", new InvalidReadPair(fault))
            .DetailAuthorizedAsync(Context(Company, "reader"), OpenItem, default);
        Assert.Equal(ReadOutcome.Unavailable, result.Outcome); Assert.Null(result.Resource);
        Assert.False(run.Db.ChangeTracker.HasChanges());
    }

    private sealed class InvalidReadPair(string fault) : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? source, CancellationToken token) =>
            throw new InvalidOperationException("No sequential fallback is permitted.");
        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? source, CancellationToken token) =>
            Task.FromResult<FinanceOpenItemReadAuthorityV1?>(fault == "unsupported" ? null : new(fault == "company" ? OtherCompany : Company,
                fault == "actor" ? "SENTETIK-other" : "reader", fault == "enum" ? (PermissionDecision)99 : PermissionDecision.Allowed, PermissionDecision.Allowed));
    }

    private sealed class OpenItemAuthority : IErpAuthorityRevalidationService
    {
        public int Batches { get; private set; }
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken token = default) =>
            throw new InvalidOperationException("Metadata and amount cannot be read sequentially.");
        public Task<AuthorityRevalidationBatch?> RevalidatePermissionScopesAsync(IReadOnlyCollection<string> permissions, Guid companyId, CancellationToken token = default)
        {
            Assert.Equal(Company, companyId); Batches++;
            var scopes = permissions.ToDictionary(name => name, name => new PermissionScope(
                Batches == 1 || name != FinancePermissionNames.OpenItemAmountRead, true,
                new HashSet<string>(), new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
            return Task.FromResult<AuthorityRevalidationBatch?>(new(Company, "reader", new AuthorizationSnapshot("SENTETIK-native-pair-" + Batches,
                new HashSet<Guid> { Company }, scopes)));
        }
    }

    private static FinanceContext Context(Guid company, string actor) =>
        new(company, actor, "SENTETIK-correlation", null);

    private static FinanceOpenItemRow Row(Guid? id = null, DateTimeOffset? createdAtUtc = null) => new()
    { Direction = FinanceOpenItemDirectionCodes.Receivable,
        Id = id ?? OpenItem,
        CompanyId = Company,
        SourceKind = "official.invoice-installment.v1",
        SourceId = Source,
        SourceLineId = id ?? SourceLine,
        SourceVersion = "invoice:v3",
        SourceBatchId = Guid.NewGuid(),
        SourceBatchVersion = "batch:v1",
        SourceBatchChecksum = new string('a', 64),
        PartyId = Party,
        CompanyAccountId = CompanyAccount,
        CurrencyId = Currency,
        OriginalAmountText = "125.50",
        OutstandingAmountText = "75.25",
        DueOn = new DateOnly(2026, 11, 1),
        Status = FinanceOpenItemStatuses.Open,
        Version = 7,
        CreatedBy = "SENTETIK-seed",
        CreatedAtUtc = createdAtUtc ?? CreatedAtUtc,
        UpdatedBy = "SENTETIK-seed",
        UpdatedAtUtc = createdAtUtc ?? CreatedAtUtc,
    };

    private sealed class SequencePermission(params PermissionDecision[] decisions) : IFinancePermissionPort
    {
        private int _index;
        public List<(FinanceAction Action, Guid? SourceId)> Asked { get; } = [];

        public Task<FinanceOpenItemReadAuthorityV1?> CheckOpenItemReadAsync(FinanceContext context, Guid? sourceId, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            // Each synthetic pair is one predeclared image, preserving the existing before/after decision matrix.
            var first = decisions[Math.Min(_index, decisions.Length - 1)];
            var second = decisions[Math.Min(_index + 1, decisions.Length - 1)];
            var initial = _index % 4 == 0; _index += 2;
            Asked.Add((initial ? FinanceAction.ReadOpenItems : FinanceAction.ReadOpenItemAmount, sourceId));
            Asked.Add((initial ? FinanceAction.ReadOpenItemAmount : FinanceAction.ReadOpenItems, sourceId));
            return Task.FromResult<FinanceOpenItemReadAuthorityV1?>(new(context.CompanyId, context.ActorId,
                initial ? first : second, initial ? second : first));
        }

        public Task<PermissionDecision> CheckAsync(
            FinanceContext context,
            FinanceAction action,
            Guid? sourceId,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Asked.Add((action, sourceId));
            var decision = decisions[Math.Min(_index, decisions.Length - 1)];
            _index++;
            return Task.FromResult(decision);
        }
    }

    private sealed class User(string actor, Guid company) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public string? UserId => actor;
        public IReadOnlySet<Guid> AllowedCompanyIds { get; } = new HashSet<Guid> { company };
        public bool CanAccessCompany(Guid companyId) => AllowedCompanyIds.Contains(companyId);
    }

    private sealed class Run : IAsyncDisposable
    {
        private readonly string _database = $"open-item-read-{Guid.NewGuid():N}";
        public FinanceDbContext Db { get; private set; } = null!;

        public static async Task<Run> CreateAsync(params FinanceOpenItemRow[] rows)
        {
            var run = new Run();
            var seedCompany = new CompanyContext();
            seedCompany.Set(Company);
            run.Db = run.Context(seedCompany);
            run.Db.OpenItems.AddRange(rows);
            await run.Db.SaveChangesAsync();
            run.Db.ChangeTracker.Clear();
            return run;
        }

        public FinanceOpenItemReadService Service(
            Guid company,
            string actor,
            IFinancePermissionPort permissions)
        {
            var context = new CompanyContext();
            context.Set(company);
            Db = Context(context);
            return new FinanceOpenItemReadService(Db, context, new User(actor, company), permissions);
        }

        private FinanceDbContext Context(ICompanyContext company) => new(
            new DbContextOptionsBuilder<FinanceDbContext>()
                .UseInMemoryDatabase(_database)
                .Options,
            company);

        public async ValueTask DisposeAsync() => await Db.DisposeAsync();
    }
}
