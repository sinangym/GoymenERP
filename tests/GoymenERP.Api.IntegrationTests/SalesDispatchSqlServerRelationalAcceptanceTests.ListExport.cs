using System.Net;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>AG-039 (KLN-D152): the Sales orders and dispatch notes as files on real SQL Server, with real grants and real Cari names. SENTETIK / NOT_ENV.</summary>
public sealed partial class SalesDispatchSqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Sales_orders_and_dispatch_notes_leave_with_their_filters_and_never_another_companys_row()
    {
        await using var run = await Run.StartAsync();
        const string orders = "/api/v1/sales/drafts/export?format=csv";
        const string dispatches = "/api/v1/sales/dispatches/export?format=csv";
        var customer = await run.CustomerAsync(CompanyA, "SENTETIK Sevk Müşterisi A.Ş.");
        var order = await run.ApprovedDraftAsync(CompanyA, customer, "x1", "6", "3");
        var shipped = await run.ShippedAsync(CompanyA, order, order.Lines.Single(line => line.LineNo == 1), "x1", 4m);
        var note = await run.DraftNoteAsync(CompanyA, shipped, "x1");
        await run.ApproveNoteAsync(CompanyA, shipped, note, "x1");
        await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyA, CompanyA, ErpPermissions.SalesDraftsRead);
        await ListExportEvidence.GrantAsync(run.Factory, TestUsers.CompanyB, CompanyB, ErpPermissions.SalesDraftsRead);
        await using (var scope = run.SalesStore(CompanyA))
        {
            await scope.Store.StoreDraftAsync(run.SalesEnvelope("x-new"), Hash("x-new"), documentNo => Draft(CompanyA, customer, documentNo, ["2"]));
        }

        using (var client = run.Client(TestUsers.CompanyA, CompanyA))
        {
            Assert.Equal(3, (await ListExportEvidence.CsvAsync(client, orders)).Length);
            var file = await ListExportEvidence.CsvAsync(client, orders + "&approvalState=Preparing");
            Assert.Equal("Belge no,Cari kodu,Cari,Sipariş tarihi,Ticari aşama,Durum,İç onay,Revizyon,Satır,Oluşturulma", file[0]);
            var row = Assert.Single(file[1..]);
            Assert.Contains($",{customer.Code},{customer.LegalName},2026-10-20,", row, StringComparison.Ordinal);
            Assert.Contains(",Taslak,Hazırlanıyor,", row, StringComparison.Ordinal);
            Assert.DoesNotContain(order.DocumentNo, row, StringComparison.Ordinal);
            Assert.StartsWith(order.DocumentNo + ",", Assert.Single((await ListExportEvidence.CsvAsync(client, orders + "&approvalState=Approved"))[1..]), StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, orders + "&approvalState=Rejected"));
            await ListExportEvidence.RefusedAsync(client, orders + "&approvalState=x", HttpStatusCode.BadRequest);
            await ListExportEvidence.RefusedAsync(client, orders + "&pageSize=1", HttpStatusCode.BadRequest);

            var notes = await ListExportEvidence.CsvAsync(client, dispatches + "&state=Approved");
            Assert.Equal("İrsaliye (teknik referans),İrsaliye no,Durum,e-İrsaliye no,Müşteri kodu,Müşteri,Sipariş,Sipariş satırı,Ürün kodu,Ürün,"
                + "Miktar,Birim,Sevk zamanı,Oluşturma,Onay zamanı", notes[0]);
            Assert.StartsWith($"{note.NoteId:D},IRS-000001,Onaylı,,{customer.Code},{customer.LegalName},{order.DocumentNo},1,GDC-001,Sentetik bant,4,kg,",
                Assert.Single(notes[1..]), StringComparison.Ordinal);
            Assert.Single(await ListExportEvidence.CsvAsync(client, dispatches + "&state=Draft"));
            await ListExportEvidence.RefusedAsync(client, dispatches + "&state=x", HttpStatusCode.BadRequest);
        }

        using (var client = run.Client(TestUsers.CompanyB, CompanyB))
        {
            Assert.Single(await ListExportEvidence.CsvAsync(client, orders));
            Assert.Single(await ListExportEvidence.CsvAsync(client, dispatches));
        }

        using (var client = run.Client(TestUsers.CompanyAViewer, CompanyA))
        {
            await ListExportEvidence.RefusedAsync(client, orders, HttpStatusCode.Forbidden);
            await ListExportEvidence.RefusedAsync(client, dispatches, HttpStatusCode.Forbidden);
        }

        var record = (await ListExportEvidence.RecordsAsync(run.Factory.DatabaseConnectionString)).First(item => item.List == "list.satis-irsaliyeleri");
        Assert.Equal((1, """{"state":"Approved"}""", ErpPermissions.SalesDraftsRead), (record.Rows, record.Filters, record.Right));
    }
}
