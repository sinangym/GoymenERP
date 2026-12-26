using System.Globalization;
using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-078: the real receipt source provider, host and SQL refuse a balanced voucher that does not total the collected amount.</summary>
public sealed partial class AccountingApiSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_receipt_voucher_for_less_than_the_collected_amount_stores_nothing_and_the_exact_amount_stores_one_draft()
    {
        var sourceId = Guid.NewGuid();
        var draftId = Guid.NewGuid();
        var debitId = Guid.NewGuid();
        var creditId = Guid.NewGuid();
        var rule = PreparedSource(debitId, creditId, "mirror-v1", 'a', "rule-v1").Rule;
        await using var run = await Run.StartAsync(services => UseReceipt(services, sourceId, rule, () => new ReceiptState("1000")));
        await run.GrantAsync(Preparer, CompanyA, NormalJournalPermissionNamesV1.DraftCreate);
        using var client = run.Client(Preparer, CompanyA);
        using var preparation = await client.GetAsync($"{NormalDraftSourcesPath}/{sourceId:D}");
        Assert.Equal(HttpStatusCode.OK, preparation.StatusCode);
        var version = (await Json(preparation)).GetProperty("preparationVersion").GetString()!;

        using (var refused = await client.SendAsync(Post(NormalDraftsPath, $"SENTETIK-short-{Guid.NewGuid():N}",
                   Guid.NewGuid().ToString("N"), PreparedRequest(draftId, sourceId, debitId, creditId, version, "900"))))
        {
            Assert.Equal(HttpStatusCode.UnprocessableEntity, refused.StatusCode);
            Assert.Equal(NormalJournalDraftPreparationCodesV1.SourceAmountMismatch, Code(await Json(refused)));
        }

        const string drafts = "SELECT COUNT(*) FROM accounting.NormalJournalDrafts WHERE SourceId = @id";
        Assert.Equal(0, await run.ScalarAsync<int>(drafts, ("@id", sourceId)));
        using (var created = await client.SendAsync(Post(NormalDraftsPath, $"SENTETIK-exact-{Guid.NewGuid():N}",
                   Guid.NewGuid().ToString("N"), PreparedRequest(draftId, sourceId, debitId, creditId, version, "1000"))))
        {
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }

        Assert.Equal(1, await run.ScalarAsync<int>(drafts, ("@id", sourceId)));
    }

    [SqlServerFact]
    public async Task Approval_reads_the_receipt_again_and_posts_only_a_draft_that_totals_the_collected_amount()
    {
        var sourceId = Guid.NewGuid();
        var debitId = Guid.NewGuid();
        var creditId = Guid.NewGuid();
        var rule = PreparedSource(debitId, creditId, "mirror-v1", 'a', "rule-v1").Rule;
        var receipt = new ReceiptState("900");
        await using var run = await Run.StartAsync(services => UseReceipt(services, sourceId, rule, () => receipt));
        await run.GrantAsync(Preparer, CompanyA, [.. PreparerGrants, NormalJournalPermissionNamesV1.DraftCreate]);
        await run.GrantAsync(Approver, CompanyA, [.. ApproverGrants, NormalJournalPermissionNamesV1.DraftApprove]);
        using var maker = run.Client(Preparer, CompanyA);
        using var checker = run.Client(Approver, CompanyA);
        var periodId = Guid.NewGuid();
        Assert.Equal(HttpStatusCode.Created, (await maker.SendAsync(Post(PeriodsPath, "SENTETIK-receipt-period-propose",
            Guid.NewGuid().ToString("N"), new ProposePeriodRequestV1(periodId, September1, September30)))).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await checker.SendAsync(Approval(periodId, "SENTETIK-receipt-period-approve", 1))).StatusCode);

        // A draft of 900 stands for one stored before the amount rule: the receipt it books is 1,000.
        var old = await CreateAsync("900");
        receipt = new("1000");
        var exact = await CreateAsync("1000");
        var duplicate = await CreateAsync("1000");

        using (var short900 = await ApproveAsync(old))
        {
            Assert.Equal(HttpStatusCode.Conflict, short900.StatusCode);
            Assert.Equal(NormalJournalDraftPreparationCodesV1.VersionConflict, Code(await Json(short900)));
        }

        // Reversed, no longer recorded, another version or currency: the draft is no longer this receipt's. The comparison itself is
        // Finance's and is proven on real Finance rows in the subledger reconciliation suite.
        foreach (var changed in new[]
                 {
                     new ReceiptState("1000", Reversed: true), new ReceiptState("1000", Stage: SourceStage.Draft),
                     new ReceiptState("1000", Version: "3"), new ReceiptState("1000", Currency: Guid.NewGuid()),
                 })
        {
            receipt = changed;
            using var refused = await ApproveAsync(exact);
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(NormalJournalDraftPreparationCodesV1.VersionConflict, Code(await Json(refused)));
        }

        const string journals = "SELECT COUNT(*) FROM accounting.Journals WHERE CompanyId = @c";
        Assert.Equal(0, await run.ScalarAsync<int>(journals, ("@c", CompanyA)));
        receipt = new("1000", Pos: ("980", "20"));

        // Two exact drafts of one receipt approved at the same time, and the loser again afterwards: one journal.
        var racing = await Task.WhenAll(ApproveAsync(exact), ApproveAsync(duplicate));
        Assert.Single(racing, answer => answer.StatusCode == HttpStatusCode.OK);
        using (var again = await ApproveAsync(racing[0].StatusCode == HttpStatusCode.OK ? duplicate : exact))
        {
            Assert.Equal(HttpStatusCode.Conflict, again.StatusCode);
            Assert.Equal(NormalJournalDraftStoreCodesV1.PostingConflict, Code(await Json(again)));
        }

        Assert.Equal(1, await run.ScalarAsync<int>(journals, ("@c", CompanyA)));

        async Task<Guid> CreateAsync(string amount)
        {
            var draftId = Guid.NewGuid();
            using var preparation = await maker.GetAsync($"{NormalDraftSourcesPath}/{sourceId:D}");
            var version = (await Json(preparation)).GetProperty("preparationVersion").GetString()!;
            using var created = await maker.SendAsync(Post(NormalDraftsPath, $"SENTETIK-{draftId:N}", Guid.NewGuid().ToString("N"),
                PreparedRequest(draftId, sourceId, debitId, creditId, version, amount)));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            return draftId;
        }

        Task<HttpResponseMessage> ApproveAsync(Guid draftId) => checker.SendAsync(Post($"{NormalDraftsPath}/{draftId:D}/approval",
            $"SENTETIK-approve-{Guid.NewGuid():N}", Guid.NewGuid().ToString("N"), new ApproveNormalJournalDraftRequestV1(1, periodId)));
    }

    private static void UseReceipt(IServiceCollection services, Guid sourceId, NormalJournalPostingRuleV1 rule,
        Func<ReceiptState> state)
    {
        services.RemoveAll<INormalJournalDraftServerSourceProviderV1>();
        services.AddScoped<INormalJournalDraftServerSourceProviderV1>(provider => new FinanceManualReceiptNormalJournalSourceProviderV1(
            new RecordedReceipt(sourceId, state), new AllowedFinance(),
            new ApprovedNormalJournalSourceBindingCatalogV1([new(CompanyA, sourceId, NormalJournalSourceKindsV1.RecordedManualReceipt,
                "2", "finance-profile", "7", Lira, rule)]),
            provider.GetRequiredService<ICompanyContext>(), provider.GetRequiredService<ICurrentUser>(),
            provider.GetRequiredService<ICorrelationContext>()));
        services.RemoveAll<INormalJournalDraftSourceHoldPortV1>();
        services.AddScoped<INormalJournalDraftSourceHoldPortV1>(provider =>
        {
            var catalog = new ApprovedNormalJournalSourceBindingCatalogV1([new(CompanyA, sourceId,
                NormalJournalSourceKindsV1.RecordedManualReceipt, "2", "finance-profile", "7", Lira, rule)]);
            return new NormalJournalDraftSourceHoldPortV1(provider.GetRequiredService<AccountingDbContext>(), catalog, new PackagedReceipt(),
                provider.GetRequiredService<FinanceNormalJournalRuleResolverV1>(), new ReceiptHold(state));
        });
    }

    private sealed class PackagedReceipt : IApprovedNormalJournalSourceKindCatalogV1
    {
        public Task<string?> ResolveKindAsync(Guid companyId, Guid sourceId, CancellationToken cancellationToken = default) =>
            Task.FromResult<string?>(NormalJournalSourceKindsV1.RecordedManualReceipt);
    }

    /// <summary>SENTETIK: Finance's answer about the one receipt, in its present state.</summary>
    private sealed class ReceiptHold(Func<ReceiptState> state) : IFinanceJournalSourceHoldPortV1
    {
        public Task<IFinanceJournalSourceHoldV1> HoldAsync(Guid companyId, FinanceJournalSourceExpectationV1 expected,
            CancellationToken cancellationToken = default)
        {
            var now = state();
            return Task.FromResult<IFinanceJournalSourceHoldV1>(new Held(
                now.Reversed || now.Stage != SourceStage.Recorded ? FinanceJournalSourceHoldStateV1.Withdrawn
                : expected.CurrencyId != (now.Currency ?? Lira) || expected.Amount != decimal.Parse(now.Amount, CultureInfo.InvariantCulture)
                    ? FinanceJournalSourceHoldStateV1.Changed : FinanceJournalSourceHoldStateV1.Matches, now.Version));
        }

        public Task<Guid?> CashTransferRecorderAsync(Guid companyId, Guid transferId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        private sealed record Held(FinanceJournalSourceHoldStateV1 State, string? Version) : IFinanceJournalSourceHoldV1
        {
            public ProfileReference? Profile { get; } = new("finance-profile", "7");

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }

    private sealed record ReceiptState(string Amount, bool Reversed = false, string Version = "2", SourceStage Stage = SourceStage.Recorded,
        Guid? Currency = null, (string BankNet, string Commission)? Pos = null);

    private sealed class AllowedFinance : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class RecordedReceipt(Guid sourceId, Func<ReceiptState> state) : IManualReceiptService
    {
        public Task<ReadResult<SourceDetail>> DetailAuthorizedAsync(FinanceContext context, SourceDetailRequest request,
            CancellationToken cancellationToken)
        {
            var now = state();
            var currency = now.Currency ?? Lira;
            var money = new AmountView(AmountDisclosure.Visible, new MoneyText(now.Amount, currency));
            var source = new SourceSummary(sourceId, CompanyA, "SENTETIK-FIN-1", now.Version, now.Stage, Guid.NewGuid(),
                Guid.NewGuid(), Guid.NewGuid(), currency, new DateOnly(2026, 9, 24), null, money);
            return Task.FromResult(new ReadResult<SourceDetail>(ReadOutcome.Found, new SourceDetail(source,
                new ProfileReference("finance-profile", "7"), null, null, DateTimeOffset.Parse("2026-09-24T12:00:00Z"),
                now.Reversed ? Guid.NewGuid() : null, null,
                new UnallocatedView(AllocationKnowledge.Known, money),
                now.Pos is { } pos ? new PosCollectionView(PosCommissionBearer.Company, View(pos.Commission), View(pos.BankNet)) : null)));

            AmountView View(string amount) => new(AmountDisclosure.Visible, new MoneyText(amount, currency));
        }

        public Task<CommandResult> DraftSaveAsync(FinanceContext context, CommandMetadata metadata, DraftSaveRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommandResult> RecordAsync(FinanceContext context, CommandMetadata metadata, RecordRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<CommandResult> ReverseAsync(FinanceContext context, CommandMetadata metadata, ReverseRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<ReadResult<SourcePage>> ListAuthorizedAsync(FinanceContext context, SourceListRequest request,
            CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
