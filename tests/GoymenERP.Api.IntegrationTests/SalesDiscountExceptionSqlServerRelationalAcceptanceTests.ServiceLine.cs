using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.WorkInbox;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// #1293 B P1-1 on real SQL Server (B2c-2b, SINAN-CEVAP #1189 7567469098 (1)): on a mixed order — a goods line over its discount
/// limit beside a kg service (HZM) line — the Work source reads the live, non-historical snapshot through the real Sales store,
/// the native decision commits, and the receipt proof matches that snapshot (no post-commit 503), whether the service line's own
/// discount would have waited or not. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesDiscountExceptionSqlServerRelationalAcceptanceTests
{
    private static readonly Guid MixedServiceProduct = Guid.Parse("5e7d0000-0000-4000-8000-000000001295");

    [SqlServerFact]
    public async Task A_discount_decision_on_a_mixed_draft_matches_its_receipt_on_the_live_path_whatever_the_service_line_discount()
    {
        await using var run = await Run.StartAsync();
        foreach (var (serviceDiscount, serviceWouldWait) in new[] { ((string?)null, false), ("15", true) })
        {
            var draft = await SeedMixedDiscount(run, serviceDiscount);
            var service = draft.Lines.Single(x => x.IsServiceLine);
            Assert.Equal(serviceWouldWait, SalesOrderDraft.NeedsDiscountExceptionApproval(service.Commercial));
            Assert.Null(service.Commercial.DiscountCheck);
            var key = "SENTETIK-mixed-discount-" + serviceWouldWait;
            await using var safe = SafeDiscountScope(run);
            var live = await safe.Service.ReadDiscountDecisionAsync(draft.Id, _ => Task.CompletedTask);
            Assert.Equal(SalesDiscountDecisionReadStateV1.Found, live.State);
            Assert.Equal(serviceWouldWait, live.Detail!.Source!.Lines.Single(x => x.LineId == service.Id).IsServiceLine);

            var selected = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await DiscountSource(safe).ReadDecisionVersionAsync(
                DiscountContext(safe), draft.Id, draft.Version.ToString(CultureInfo.InvariantCulture), default));
            Assert.True(selected.Pending);
            Assert.False(selected.SalesDiscountProof!.Historical);
            Assert.NotEqual(service.Id, Assert.Single(selected.SalesDiscountProof.Lines).LineId);

            var body = SafeDiscountRequest(draft);
            var answer = await safe.Service.ApproveDiscountExceptionsAsync(draft.Id, body, SafeDiscountMetadata(key));
            Assert.NotNull(answer.OriginalDiscountApprovalReceipt);
            Assert.True(SalesDiscountDecisionBindingV1.MatchesOriginalDecisionReceipt(selected, answer, body, key, DiscountApprover));
            Assert.Equal(1, await DiscountDecisionCount(run, draft.Id));
        }
    }

    private static async Task<SalesOrderDraft> SeedMixedDiscount(Run run, string? serviceDiscount)
    {
        var key = Guid.NewGuid().ToString("N"); SalesOrderDraft draft;
        await using var raw = run.SalesStore(CompanyA);
        draft = (await raw.Store.StoreDraftAsync(run.SalesEnvelope(key + "-create"), Hash(key + "-create"), number =>
        {
            var header = new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, Day.AddDays(7), DueTerms: TestDueTerms.PointDue30);
            var money = new MoneyProfileSnapshot(CompanyA, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "1", Day, true, Day.AddDays(-30), null, 2);
            var mixed = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, number, header, money, T0);
            var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "1", true, 3, 3, true, Day.AddDays(-30), null);
            var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "1");
            mixed.AddLine(mixed.Version, new SalesDraftLineInput(Guid.NewGuid(),
                new ProductSnapshot(Product, "1", "SENTETIK-API12", "Sentetik iskontolu ürün", Day, binding, binding, binding), unit, "10", 10m), T0);
            mixed.AddLine(mixed.Version, new SalesDraftLineInput(Guid.NewGuid(),
                new ProductSnapshot(MixedServiceProduct, "1", "HZM-BOYA", "Sentetik boya hizmeti", Day, null, binding, binding), unit, "10", 10m), T0);
            return mixed;
        })).Draft;
        var reference = new PriceReferenceSnapshot(Guid.NewGuid(), "SENTETIK liste", 1, Day.AddDays(-1), Day.AddDays(30),
            "TRY", KgUnit, "100", null, "ExcludingVat", "0", null);
        var goods = draft.Lines.Single(x => !x.IsServiceLine); var service = draft.Lines.Single(x => x.IsServiceLine);
        var revised = await raw.Store.ReviseDraftCommercialAsync(run.SalesEnvelope(key + "-list"), Hash(key + "-list"), SalesDraftCommands.ReviseCommercialV1,
            draft.Id, (actual, now) => actual.ReviseCommercial(actual.Version,
                [new LineCommercialInput(goods.Id, new CommercialDraftFields("100", KgUnit, "15", reference)),
                 new LineCommercialInput(service.Id, new CommercialDraftFields("100", KgUnit, serviceDiscount, reference))], run.Actor, now,
                SalesDiscountLimit.Defined(10m, MoneyProfile, 1)),
            new SalesDraftStateAudit("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK karma liste kontrolü"), _ => Task.CompletedTask);
        return revised!.Draft;
    }
}
