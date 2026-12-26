using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D556: the store's own guard — only a quantity revision moves a stored line's
/// certificate request. A price revision whose change also moved a certificate (no public path can; the line's setter is reached
/// here by reflection, as a faulty command would) is refused before the save on a REAL SQL Server: the order keeps its version,
/// its price and its certificate.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D556_a_price_revision_that_moves_a_certificate_request_is_refused_by_the_store_and_writes_nothing_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
        var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
        var product = new ProductSnapshot(Product, "7", "GDC-001", "Sentetik bant", Day, binding, binding, binding);
        var money = new MoneyProfileSnapshot(CompanyA, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);
        var lineId = Guid.NewGuid();
        Guid orderId;
        long version;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var stored = (await scope.Store.StoreDraftAsync(run.SalesEnvelope("c556g-create"), Hash($"{run.Correlation}-c556g-create"), documentNo =>
            {
                var draft = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, documentNo,
                    new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30), money, T0);
                draft.AddLine(draft.Version, new SalesDraftLineInput(lineId, product, unit, "10", 10m, Day.AddDays(3),
                    CertificateRequest: MaterialCertificateRequestsV1.Type31), T0);
                return draft;
            })).Draft;
            (orderId, version) = (stored.Id, stored.Version);
        }

        var setter = typeof(SalesOrderDraftLine).GetMethod("ReplaceCertificateRequest",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        await using (var scope = run.SalesStore(CompanyA))
        {
            var refused = await Assert.ThrowsAsync<InvalidOperationException>(() => scope.Store.ReviseDraftCommercialAsync(
                run.SalesEnvelope("c556g-price"), Hash($"{run.Correlation}-c556g-price"), SalesDraftCommands.ReviseCommercialV1, orderId,
                (draft, now) =>
                {
                    var archived = draft.ReviseCommercial(draft.Version,
                        [new LineCommercialInput(lineId, new CommercialDraftFields("25", KgUnit, null))], run.Actor, now);
                    setter.Invoke(draft.Lines.Single(line => line.Id == lineId), [MaterialCertificateRequestsV1.Type32]);
                    return archived;
                },
                new SalesDraftStateAudit("sales.order-draft.commercial-revised.v1", "ReviseCommercial", "SENTETIK"), _ => Task.CompletedTask));
            Assert.Contains("yalnız kendi komutunun alanlarını", refused.Message, StringComparison.Ordinal);
        }

        await using (var scope = run.SalesStore(CompanyA))
        {
            var reopened = (await scope.Store.FindDraftAsync(orderId))!;
            var line = reopened.Lines.Single(candidate => candidate.Id == lineId);
            Assert.Equal((version, MaterialCertificateRequestsV1.Type31, (string?)null), (reopened.Version, line.CertificateRequest, line.Commercial.UnitPrice));
        }
    }
}
