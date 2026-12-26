using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using GoymenERP.Modules.Sales.Domain.Quotes;
using GoymenERP.Modules.Sales.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// SAT-D556 on a REAL SQL Server through the REAL Sales store and line port (the answer the dispatch preparation reads).
/// A quote's line 1 asks for 3.1 and line 2 for İstenmiyor; stored and reopened they are the same. An order with the same choices
/// is approved; the port answers each line's own choice. A revision changes line 2 to 3.2 with its reason: while it waits for the
/// approval the port still answers İstenmiyor (the shipment runs on the approved revision) and line 1 stays 3.1; reopened, the
/// order holds 3.2 and the archive İstenmiyor; approved, the port answers 3.2. Migration Down: refused with 52766 while a real
/// choice exists; with only "Belirtilmedi" it rolls back and forward again.
/// </summary>
public sealed partial class SalesRiskCheckSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task SAT_D556_the_certificate_request_is_kept_per_line_changed_only_by_an_approved_revision_and_read_by_the_dispatch_on_real_sql()
    {
        await using var run = await Run.StartAsync();
        var unit = new UnitProfileSnapshot(CompanyA, KgUnit, "kg", "weight", KgProfile, "4", true, 3, 3, true, From, null);
        var binding = new UnitBindingSnapshot(CompanyA, KgUnit, KgProfile, "4");
        var product = new ProductSnapshot(Product, "7", "GDC-001", "Sentetik bant", Day, binding, binding, binding);
        var money = new MoneyProfileSnapshot(CompanyA, Currency, SalesOrderDraft.MoneyOperation, MoneyProfile, "3", Day, true, From, null, 2);

        // The quote: stored and reopened with each line's own choice.
        Guid quoteId;
        await using (var scope = run.SalesStore(CompanyA))
        {
            quoteId = (await ((ISalesQuoteStore)scope.Store).StoreQuoteAsync(run.SalesEnvelope("c556-quote"), Hash($"{run.Correlation}-c556-quote"),
                documentNo => SalesQuote.Create(Guid.NewGuid(), CompanyA, documentNo, new SalesQuoteHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day),
                    money, [], new SalesQuoteTerms(), [
                        new SalesQuoteLineInput(Guid.NewGuid(), product, unit, "10", 10m, CertificateRequest: MaterialCertificateRequestsV1.Type31),
                        new SalesQuoteLineInput(Guid.NewGuid(), product, unit, "20", 20m, CertificateRequest: MaterialCertificateRequestsV1.NotRequired)],
                    run.Actor, T0))).Quote.Id;
        }

        await using (var scope = run.SalesStore(CompanyA))
        {
            var quote = (await ((ISalesQuoteStore)scope.Store).FindQuoteAsync(quoteId))!;
            Assert.Equal([MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired],
                quote.Lines.OrderBy(line => line.LineNo).Select(line => line.CertificateRequest));
        }

        // The order: the same two choices, approved.
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        Guid orderId;
        await using (var scope = run.SalesStore(CompanyA))
        {
            orderId = (await scope.Store.StoreDraftAsync(run.SalesEnvelope("c556-create"), Hash($"{run.Correlation}-c556-create"), documentNo =>
            {
                var draft = SalesOrderDraft.Create(Guid.NewGuid(), CompanyA, documentNo,
                    new SalesDraftHeader(Guid.NewGuid(), Guid.NewGuid(), Currency, Day, Day.AddDays(10), DueTerms: TestDueTerms.PointDue30), money, T0);
                draft.AddLine(draft.Version, new SalesDraftLineInput(first, product, unit, "10", 10m, Day.AddDays(3),
                    CertificateRequest: MaterialCertificateRequestsV1.Type31), T0);
                draft.AddLine(draft.Version, new SalesDraftLineInput(second, product, unit, "20", 20m, Day.AddDays(3),
                    CertificateRequest: MaterialCertificateRequestsV1.NotRequired), T0);
                return draft;
            })).Draft.Id;
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("c556-submit"), Hash($"{run.Correlation}-c556-submit"), SalesDraftCommands.SubmitV1,
                orderId, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("c556-approve", actor: "SENTETIK-approver"), Hash($"{run.Correlation}-c556-approve"),
                SalesDraftCommands.ApproveV1, orderId, (d, now) => d.Approve(d.Version, "SENTETIK-approver", now), Approved);
        }

        Assert.Equal((MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired),
            (await DispatchCertificateAsync(run, orderId, first), await DispatchCertificateAsync(run, orderId, second)));

        // Line 2 → 3.2 by a revision with its reason; the dispatch keeps reading the approved revision until the new one is approved.
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.ReviseDraftQuantityAsync(run.SalesEnvelope("c556-revise"), Hash($"{run.Correlation}-c556-revise"),
                SalesDraftCommands.ReviseQuantityV1, orderId, (d, now) => d.ReviseQuantities(d.Version,
                    [new LineQuantityInput(first, "10", 10m), new LineQuantityInput(second, "20", 20m, MaterialCertificateRequestsV1.Type32)],
                    run.Actor, "SENTETIK müşteri 3.2 istedi", now), QuantityRevised, (_, _) => Task.CompletedTask);
        }

        Assert.Equal((MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired),
            (await DispatchCertificateAsync(run, orderId, first), await DispatchCertificateAsync(run, orderId, second)));
        await using (var scope = run.SalesStore(CompanyA))
        {
            var reopened = (await scope.Store.FindDraftAsync(orderId))!;
            Assert.Equal((1, MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.Type32), (reopened.Revision,
                reopened.Lines.Single(line => line.Id == first).CertificateRequest, reopened.Lines.Single(line => line.Id == second).CertificateRequest));
            var archive = Assert.Single(reopened.ArchivedRevisions);
            Assert.Equal((MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.NotRequired, "SENTETIK müşteri 3.2 istedi"),
                (archive.Lines.Single(line => line.LineId == first).CertificateRequest, archive.Lines.Single(line => line.LineId == second).CertificateRequest,
                archive.Reason));
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("c556-submit-1"), Hash($"{run.Correlation}-c556-submit-1"), SalesDraftCommands.SubmitV1,
                orderId, (d, now) => d.Submit(d.Version, run.Actor, now), Submitted);
            await scope.Store.UpdateDraftStateAsync(run.SalesEnvelope("c556-approve-1", actor: "SENTETIK-approver"), Hash($"{run.Correlation}-c556-approve-1"),
                SalesDraftCommands.ApproveV1, orderId, (d, now) => d.Approve(d.Version, "SENTETIK-approver", now), Approved);
        }

        Assert.Equal((MaterialCertificateRequestsV1.Type31, MaterialCertificateRequestsV1.Type32),
            (await DispatchCertificateAsync(run, orderId, first), await DispatchCertificateAsync(run, orderId, second)));

        // The column refuses anything but the four codes.
        var refused = await Assert.ThrowsAsync<SqlException>(() => run.ScalarAsync<int>(
            "UPDATE [sales].[DraftLines] SET [CertificateRequest] = N'3.1' WHERE [DraftId] = @id; SELECT @@ROWCOUNT;", ("@id", orderId)));
        Assert.Equal(547, refused.Number);

        // Down: refused while a real choice exists in any one of the three tables (52766); with only "Belirtilmedi" it rolls back and forward again.
        await using (var scope = run.SalesStore(CompanyA))
        {
            var context = scope.Context;
            var applied = (await context.Database.GetAppliedMigrationsAsync()).ToArray();
            var index = Array.FindIndex(applied, id => id.EndsWith("_AddLineCertificateRequests", StringComparison.Ordinal));
            Assert.Equal(applied.Length - 1, index);
            var migrator = context.GetService<IMigrator>();
            await run.ScalarAsync<int>("UPDATE [sales].[QuoteLines] SET [CertificateRequest] = N'NotSpecified'; "
                + "UPDATE [sales].[DraftLines] SET [CertificateRequest] = N'NotSpecified'; "
                + "UPDATE [sales].[DraftRevisionLines] SET [CertificateRequest] = N'NotSpecified'; SELECT 1;");

            // inceleme: each table is measured alone — one real choice in that table only is enough to refuse.
            foreach (var table in new[] { "QuoteLines", "DraftLines", "DraftRevisionLines" })
            {
                Assert.Equal(1, await run.ScalarAsync<int>($"UPDATE TOP (1) [sales].[{table}] SET [CertificateRequest] = @value; SELECT @@ROWCOUNT;",
                    ("@value", MaterialCertificateRequestsV1.Type32)));
                var blocked = await Assert.ThrowsAsync<SqlException>(() => migrator.MigrateAsync(applied[index - 1]));
                Assert.Equal((table, 52766), (table, blocked.Number));
                Assert.Equal(applied, await context.Database.GetAppliedMigrationsAsync());
                await run.ScalarAsync<int>($"UPDATE [sales].[{table}] SET [CertificateRequest] = N'NotSpecified'; SELECT 1;");
            }

            await migrator.MigrateAsync(applied[index - 1]);
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE [name] = N'CertificateRequest' "
                + "AND [object_id] IN (OBJECT_ID(N'[sales].[QuoteLines]'), OBJECT_ID(N'[sales].[DraftLines]'), OBJECT_ID(N'[sales].[DraftRevisionLines]'))"));
            await context.Database.MigrateAsync();
            Assert.Equal(3, await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.columns WHERE [name] = N'CertificateRequest' "
                + "AND [object_id] IN (OBJECT_ID(N'[sales].[QuoteLines]'), OBJECT_ID(N'[sales].[DraftLines]'), OBJECT_ID(N'[sales].[DraftRevisionLines]'))"));
        }
    }

    /// <summary>The certificate request the dispatch preparation reads for the line (the real port over the real store).</summary>
    private static async Task<string> DispatchCertificateAsync(Run run, Guid orderId, Guid lineId)
    {
        await using var scope = run.SalesStore(CompanyA);
        var context = new CompanyContext();
        context.Set(CompanyA);
        var answer = await new SalesOrderLineReferencePort(scope.Store, context).GetApprovedLineForLoadingAsync(orderId, lineId, Day);
        return Assert.IsType<SalesOrderLineReferenceV1>(answer.Line).CertificateRequest;
    }
}
