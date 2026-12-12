using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// B2c-2b, SINAN-CEVAP on Issue #1189 7567469098 on real SQL Server: a priced service (HZM) line — no stock unit — is submitted and
/// approved through the real Sales store without a discount check (1), restores as a service line, and is never offered to a
/// physical consumer: the real line port answers NotFound, the loading page leaves it out and the Inventory future demand read
/// answers NotFound (2; #1279 A P3-4). A goods order of the same company is still offered. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesOrderUserCloseSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task A_priced_service_line_is_approved_without_a_discount_check_and_no_physical_consumer_is_offered_it()
    {
        await using var run = await Run.StartAsync();
        var service = await run.ApprovedServiceDraftAsync(CompanyA, "svc-b2c2b");
        var goods = await run.ApprovedDraftAsync(CompanyA, "goods-b2c2b", "6");

        await using (var scope = run.SalesStore(CompanyA))
        {
            var restored = (await scope.Store.FindDraftAsync(service.Id))!;
            Assert.Equal(InternalApprovalState.Approved, restored.ApprovalState);
            var line = Assert.Single(restored.Lines);
            Assert.True(line.IsServiceLine);
            Assert.Equal("100.00", line.Commercial.UnitPrice);
            Assert.Null(line.Commercial.DiscountCheck);
            Assert.Null(line.Commercial.FloorException);

            var context = new CompanyContext();
            context.Set(CompanyA);
            var port = new SalesOrderLineReferencePort(scope.Store, context);
            Assert.Equal(SalesOrderLineReferenceOutcomeV1.NotFound, (await port.GetApprovedLineAsync(service.Id, line.Id)).Outcome);
            Assert.Equal(SalesOrderLineReferenceOutcomeV1.NotFound,
                (await port.GetApprovedLineForLoadingAsync(service.Id, line.Id, Day)).Outcome);
            Assert.Equal(SalesOrderLineReferenceOutcomeV1.Approved,
                (await port.GetApprovedLineAsync(goods.Id, Assert.Single(goods.Lines).Id)).Outcome);
            var page = await port.ListApprovedLinesAsync(100, null);
            Assert.DoesNotContain(page.Items, item => item.OrderId == service.Id);
            Assert.Contains(page.Items, item => item.OrderId == goods.Id);
        }

        await using (var host = run.Factory.Services.CreateAsyncScope())
        {
            host.ServiceProvider.GetRequiredService<ICompanyContext>().Set(CompanyA);
            var demand = host.ServiceProvider.GetRequiredService<IInventoryFutureDemandSourceV1>();
            Assert.Equal(InventoryFutureDemandSourceOutcomeV1.NotFound,
                (await demand.GetDemandLineAsync(service.Id, Assert.Single(service.Lines).Id)).Outcome);
        }
    }

    private sealed partial class Run
    {
        /// <summary>A stored service (HZM) order of one saat line priced by hand, submitted and approved through the real Sales store.</summary>
        public async Task<SalesOrderDraft> ApprovedServiceDraftAsync(Guid company, string keyPrefix)
        {
            await using var scope = SalesStore(company);
            var draft = (await scope.Store.StoreDraftAsync(SalesEnvelope($"{keyPrefix}-create"), Hash($"{keyPrefix}-create"),
                documentNo => ServiceDraft(company, documentNo))).Draft;
            await scope.Store.UpdateDraftStateAsync(SalesEnvelope($"{keyPrefix}-submit"), Hash($"{keyPrefix}-submit"), SalesDraftCommands.SubmitV1, draft.Id,
                (d, now) => d.Submit(2, Actor, now), Submitted);
            var approved = await scope.Store.UpdateDraftStateAsync(SalesEnvelope($"{keyPrefix}-approve", actor: "SENTETIK-approver"), Hash($"{keyPrefix}-approve"),
                SalesDraftCommands.ApproveV1, draft.Id, (d, now) => d.Approve(3, "SENTETIK-approver", now), Approved);
            return approved!.Draft;
        }
    }

    private static SalesOrderDraft ServiceDraft(Guid company, string documentNo)
    {
        var header = new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30);
        var money = new MoneyProfileSnapshot(company, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);
        var draft = SalesOrderDraft.Create(Guid.NewGuid(), company, documentNo, header, money, T0);
        var hour = SettingsUnitIdentitiesV1.Hour;
        var unit = new UnitProfileSnapshot(company, hour, "saat", "time", KgProfile, "4", false, 2, 2, true, From, null);
        var binding = new UnitBindingSnapshot(company, hour, KgProfile, "4");
        var product = new ProductSnapshot(Product, "7", "HZM-001", "Sentetik nakliye hizmeti", Day, null, binding, binding);
        draft.AddLine(draft.Version, new SalesDraftLineInput(Guid.NewGuid(), product, unit, "7.25", 7.25m, Day.AddDays(3),
            Commercial: new CommercialDraftFields("100.00", hour, null)), T0);
        return draft;
    }
}
