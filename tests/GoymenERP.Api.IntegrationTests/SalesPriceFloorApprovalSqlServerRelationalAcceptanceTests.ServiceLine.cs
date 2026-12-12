using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Infrastructure.WorkInbox;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// #1293 B P1-1 on real SQL Server (B2c-2b, SINAN-CEVAP #1189 7567469098 (1)): on a mixed order — a goods line below its floor
/// beside a kg service (HZM) line — the Work source reads the live, non-historical snapshot through the real Sales store, the
/// native decision commits, and the receipt proof matches that snapshot (no post-commit 503), whether the service line's own
/// price is below the floor or not. SENTETIK / NOT_ENV.
/// </summary>
public sealed partial class SalesPriceFloorApprovalSqlServerRelationalAcceptanceTests
{
    private static readonly Guid MixedServiceProduct = Guid.Parse("5e7d0000-0000-4000-8000-000000001294");

    [SqlServerFact]
    public async Task A_floor_decision_on_a_mixed_draft_matches_its_receipt_on_the_live_path_whatever_the_service_line_price()
    {
        await using var run = await Run.StartAsync();
        foreach (var (servicePrice, serviceBelow) in new[] { ("100", false), ("90", true) })
        {
            var draft = await SeedMixedFloor(run, servicePrice);
            var service = draft.Lines.Single(x => x.IsServiceLine);
            Assert.Equal(serviceBelow, SalesOrderDraft.IsBelowPriceFloor(service.Commercial));
            Assert.Null(service.Commercial.FloorException);
            var key = "SENTETIK-mixed-floor-" + servicePrice;
            await using var safe = SafeFloorScope(run);
            var authority = new FloorDecisionAuthority(); var native = FloorDecisionService(safe, authority);
            var live = await native.ReadPriceFloorDecisionAsync(draft.Id, _ => Task.CompletedTask);
            Assert.Equal(SalesPriceFloorDecisionReadStateV1.Found, live.State);
            Assert.Equal(serviceBelow, live.Detail!.Source!.Lines.Single(x => x.LineId == service.Id).IsServiceLine);

            var source = FloorRelationalSource(safe, authority, native);
            var context = new WorkInboxSourceContextV1(Company, Approver, "SENTETIK-mixed-floor", null);
            var selected = Assert.IsType<WorkApprovalDecisionSnapshotV1>(await source.ReadDecisionVersionAsync(context, draft.Id,
                draft.Version.ToString(CultureInfo.InvariantCulture), default));
            Assert.True(selected.Pending);
            Assert.False(selected.SalesPriceFloorProof!.Historical);
            Assert.NotEqual(service.Id, Assert.Single(selected.SalesPriceFloorProof.Lines).LineId);

            var request = new SalesDraftPriceFloorExceptionApprovalRequest(draft.Version.ToString(CultureInfo.InvariantCulture),
                draft.Lines.Where(SalesOrderDraft.IsBelowPriceFloor)
                    .Select(x => new SalesDraftPriceFloorExceptionApprovalLineV1(x.Id, "  SENTETIK gerekçe  ")).ToArray());
            var answer = await native.ApprovePriceFloorExceptionsAsync(draft.Id, request, SafeFloorMetadata(key));
            Assert.NotNull(answer.OriginalFloorApprovalReceipt);
            Assert.True(SalesPriceFloorDecisionBindingV1.MatchesOriginalDecisionReceipt(selected, answer, request, key, Approver));
            Assert.Equal(1, await FloorDecisionCount(run, draft.Id));
        }
    }

    private static async Task<SalesOrderDraft> SeedMixedFloor(Run run, string servicePrice)
    {
        var key = Guid.NewGuid().ToString("N"); await using var scope = run.Store(Company);
        var draft = (await scope.Store.StoreDraftAsync(Envelope(key, Requester), Hash(key), number =>
        {
            var mixed = Draft(number);
            var unit = new UnitProfileSnapshot(Company, Kg, "kg", "weight", UnitProfile, "1", true, 3, 3, true, Day.AddDays(-30), null);
            var binding = new UnitBindingSnapshot(Company, Kg, UnitProfile, "1");
            var product = new ProductSnapshot(MixedServiceProduct, "1", "HZM-BOYA", "Sentetik boya hizmeti", Day, null, binding, binding);
            mixed.AddLine(mixed.Version, new SalesDraftLineInput(Guid.NewGuid(), product, unit, "10", 10m, RequestedDeliveryDate: Day.AddDays(3)), T0);
            return mixed;
        })).Draft;
        var reference = new PriceReferenceSnapshot(PriceList, "SENTETIK fiyat listesi", 3, Day.AddDays(-1), Day.AddDays(30), "TRY", Kg, "100", "95", "ExcludingVat", "0", null);
        var goods = draft.Lines.Single(x => !x.IsServiceLine); var service = draft.Lines.Single(x => x.IsServiceLine);
        var priced = await scope.Store.ReviseDraftCommercialAsync(Envelope(key + "price", Requester), Hash(key + "price"), SalesDraftCommands.ReviseCommercialV1, draft.Id,
            (actual, now) => actual.ReviseCommercial(actual.Version,
                [new LineCommercialInput(goods.Id, new CommercialDraftFields("90", Kg, null, reference)),
                 new LineCommercialInput(service.Id, new CommercialDraftFields(servicePrice, Kg, null, reference))], Requester, now,
                SalesDiscountLimit.Defined(10m, Guid.Parse("4d15c0a1-0000-4000-8000-0000000000c1"), 1)), Priced, _ => Task.CompletedTask);
        return priced!.Draft;
    }
}
