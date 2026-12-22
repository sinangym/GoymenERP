using System.Net;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Infrastructure;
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
        await using var run = await Run.StartAsync(services =>
        {
            services.RemoveAll<INormalJournalDraftServerSourceProviderV1>();
            services.AddScoped<INormalJournalDraftServerSourceProviderV1>(provider => new FinanceManualReceiptNormalJournalSourceProviderV1(
                new RecordedReceipt(sourceId, "1000"), new AllowedFinance(),
                new ApprovedNormalJournalSourceBindingCatalogV1([new(CompanyA, sourceId, NormalJournalSourceKindsV1.RecordedManualReceipt,
                    "2", "finance-profile", "7", Lira, rule)]),
                provider.GetRequiredService<ICompanyContext>(), provider.GetRequiredService<ICurrentUser>(),
                provider.GetRequiredService<ICorrelationContext>()));
        });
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

    private sealed class AllowedFinance : IFinancePermissionPort
    {
        public Task<PermissionDecision> CheckAsync(FinanceContext context, FinanceAction action, Guid? sourceId,
            CancellationToken cancellationToken) => Task.FromResult(PermissionDecision.Allowed);
    }

    private sealed class RecordedReceipt(Guid sourceId, string amount) : IManualReceiptService
    {
        public Task<ReadResult<SourceDetail>> DetailAuthorizedAsync(FinanceContext context, SourceDetailRequest request,
            CancellationToken cancellationToken)
        {
            var money = new AmountView(AmountDisclosure.Visible, new MoneyText(amount, Lira));
            var source = new SourceSummary(sourceId, CompanyA, "SENTETIK-FIN-1", "2", SourceStage.Recorded, Guid.NewGuid(), Guid.NewGuid(),
                Guid.NewGuid(), Lira, new DateOnly(2026, 9, 24), null, money);
            return Task.FromResult(new ReadResult<SourceDetail>(ReadOutcome.Found, new SourceDetail(source,
                new ProfileReference("finance-profile", "7"), null, null, DateTimeOffset.Parse("2026-09-24T12:00:00Z"), null, null,
                new UnallocatedView(AllocationKnowledge.Known, money))));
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
