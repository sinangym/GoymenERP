using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D541 (a) on a REAL SQL Server through the REAL Sales store, with the Settings unit identities: 10 sheets ordered in pieces
/// and priced 25 TL per kg. Stored and reloaded (the store gives the kilogram identity back), the line has no amount before the
/// approval; approved with the kg/piece 78.5 pinned in the same save, the reloaded order is valued 19 625.00 "tahmini". inceleme
/// P3: a piece line made kg-priced by raw SQL (as an older store could hold it) still loads and is valued only once a figure is
/// pinned — never zero, never guessed.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    private static readonly SalesDraftStateAudit KgApproved = new("sales.order-draft.approved.v1", "Approve", "SENTETIK onaylandı");

    [SqlServerFact]
    public async Task SAT_D541_a_a_kg_priced_piece_order_is_stored_reloaded_pinned_and_valued_on_its_estimate_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var piece = new UnitProfileSnapshot(CompanyA, SettingsUnitIdentitiesV1.Piece, "adet", "count", KgProfile, "4", false, 0, 0, true, From, null);
        var stock = new UnitBindingSnapshot(CompanyA, SettingsUnitIdentitiesV1.Kilogram, KgProfile, "4");
        var sold = new UnitBindingSnapshot(CompanyA, SettingsUnitIdentitiesV1.Piece, KgProfile, "4");
        var lineId = Guid.NewGuid();

        SalesOrderDraft NewDraft(string documentNo)
        {
            var header = new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30);
            var money = new MoneyProfileSnapshot(CompanyA, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);
            var draft = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, documentNo, header, money, T0);
            draft.UseKilogramUnit(SettingsUnitIdentitiesV1.Kilogram);
            draft.AddLine(draft.Version, new SalesDraftLineInput(lineId, new ProductSnapshot(Product, "7", "LVH-001", "Sentetik levha", Day,
                stock, sold, sold), piece, "10", 10m, Day.AddDays(3),
                Commercial: SalesOrderDraft.WithDiscountLimitCheck(new CommercialDraftFields("25", SettingsUnitIdentitiesV1.Kilogram, null),
                    SalesDiscountLimit.Undefined, "SENTETIK-preparer", T0)), T0);
            return draft;
        }

        Guid draftId;
        await using (var scope = run.SalesStore(CompanyA))
        {
            draftId = (await scope.Store.StoreDraftAsync(run.SalesEnvelope("kgp-create"), Hash($"{run.Correlation}-kgp-create"), NewDraft)).Draft.Id;
        }

        await using (var scope = run.SalesStore(CompanyA))
        {
            var stored = (await scope.Store.FindDraftAsync(draftId))!;
            Assert.Equal(SettingsUnitIdentitiesV1.Kilogram, stored.KilogramUnitId);
            Assert.True(stored.IsKilogramPricedPiece(Assert.Single(stored.Lines)));
            Assert.Equal(SalesLineTotalState.PriceUnitNotOrderUnit, Assert.Single(SalesOrderTotalsCalculator.Calculate(stored).Lines).State);

            await scope.Store.ReviseDraftCommercialAsync(run.SalesEnvelope("kgp-discount", actor: "SENTETIK-manager"), Hash($"{run.Correlation}-kgp-discount"),
                SalesDraftCommands.ApproveDiscountExceptionsV1, draftId, (target, now) =>
                {
                    target.ApproveDiscountExceptions(target.Version, [new LineDiscountExceptionApprovalInput(lineId, "SENTETIK liste dışı")],
                        "SENTETIK-manager", now);
                    return null;
                }, new SalesDraftStateAudit("sales.order-draft.discount-exceptions-approved.v1", "ApproveDiscountExceptions", "SENTETIK"),
                _ => Task.CompletedTask, default, ReplayResult);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("kgp-submit"), Hash($"{run.Correlation}-kgp-submit"), SalesDraftCommands.SubmitV1,
                draftId, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("kgp-approve", actor: "SENTETIK-approver"), Hash($"{run.Correlation}-kgp-approve"),
                SalesDraftCommands.ApproveV1, draftId, (d, now) =>
                {
                    d.Approve(d.Version, "SENTETIK-approver", now);
                    d.PinKilogramsPerUnit([new SalesLineKilogramsPerUnitSnapshot(lineId, d.Revision, Product, SettingsUnitIdentitiesV1.Piece, 78.5m,
                        "{\"source\":\"SENTETIK\"}", now.ToUniversalTime())]);
                }, KgApproved);
        }

        await using (var scope = run.SalesStore(CompanyA))
        {
            var approved = (await scope.Store.FindDraftAsync(draftId))!;
            Assert.Equal(785m, approved.EstimatedKilograms(Assert.Single(approved.Lines), 10m));
            var totals = SalesOrderTotalsCalculator.Calculate(approved);
            Assert.Equal((19625.00m, true), (totals.Document.NetAmount!.Value.Amount, totals.IsEstimate));
        }

        // inceleme: an older piece line made kg-priced by raw SQL loads; with no pinned figure it has no amount.
        Guid olderId;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var older = NewDraft("ignored");
            olderId = (await scope.Store.StoreDraftAsync(run.SalesEnvelope("kgp-older"), Hash($"{run.Correlation}-kgp-older"), documentNo =>
            {
                var draft = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, documentNo, older.Header, older.Money, T0);
                draft.AddLine(draft.Version, new SalesDraftLineInput(Guid.NewGuid(), new ProductSnapshot(Product, "7", "LVH-001", "Sentetik levha",
                    Day, stock, sold, sold), piece, "4", 4m, Day.AddDays(3)), T0);
                return draft;
            })).Draft.Id;
        }

        Assert.Equal(1, await run.ScalarAsync<int>("UPDATE [sales].[DraftLines] SET [UnitPrice] = N'25', [PriceUnitId] = @kg WHERE [DraftId] = @id; "
            + "SELECT @@ROWCOUNT;", ("@kg", SettingsUnitIdentitiesV1.Kilogram), ("@id", olderId)));
        await using (var scope = run.SalesStore(CompanyA))
        {
            var loaded = (await scope.Store.FindDraftAsync(olderId))!;
            var line = Assert.Single(loaded.Lines);
            Assert.Equal((SettingsUnitIdentitiesV1.Kilogram, "25"), (line.Commercial.PriceUnitId!.Value, line.Commercial.UnitPrice));
            Assert.True(loaded.IsKilogramPricedPiece(line));
            Assert.Null(loaded.EstimatedKilograms(line, 4m));
            Assert.Equal(SalesLineTotalState.PriceUnitNotOrderUnit, Assert.Single(SalesOrderTotalsCalculator.Calculate(loaded).Lines).State);
        }
    }
}
