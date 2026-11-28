using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_receipt_document_reload_discovers_real_draft_and_latest_effective_history_with_frozen_quantity_proof()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-DOC-READ");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]); var dispatch = TransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var create = new CreateInventoryTransferReceiptDocumentV2(Guid.NewGuid(), plan.TransferId, "2", At.AddHours(2),
            [new(Guid.NewGuid(), plan.Lines[0].LineId, "1", [new(1, "1")])]);
        await using (var docs = ReceiptDocumentScope(run))
            await docs.Owner.CreateBaseAsync(create, ReceiptDocumentMetadata(run, Guid.NewGuid().ToString("N")));
        await using (var docs = ReceiptDocumentScope(run))
        {
            var page = await docs.Owner.ListBaseAsync(plan.TransferId); var draft = Assert.Single(page.Items);
            Assert.Equal(create.DocumentId, draft.DocumentId); Assert.Equal("Draft", draft.Status); Assert.Equal("1", draft.Version);
            Assert.Equal("inventory.transfer-receipt-document.v2", draft.SourceVersion);
            Assert.Equal("1", draft.Lines[0].ReceivedQuantity); Assert.Equal(1, draft.Lines[0].Buckets![0].Sequence);
            Assert.False(page.SearchWindowFull); Assert.Null(page.NextCursor);
            var exact = (await docs.Owner.ReadBaseAsync(create.DocumentId))!;
            Assert.Equal(draft, exact with { Lines = draft.Lines });
            await docs.Owner.FinalizeBaseAsync(create.DocumentId, new("1", "2", "SENTETIK gerçek fiziksel kanıt doğrulandı"),
                ReceiptDocumentMetadata(run, Guid.NewGuid().ToString("N")));
        }
        await using (var docs = ReceiptDocumentScope(run))
        {
            var effective = (await docs.Owner.ReadBaseAsync(create.DocumentId))!;
            Assert.Equal("2", effective.Version); Assert.Equal("Effective", effective.Status);
            Assert.Equal("2", Assert.Single((await docs.Owner.ListBaseAsync(plan.TransferId)).Items).Version);
            await using var stock = run.Store(CompanyA);
            await stock.Store.AcceptBaseAsync(plan.TransferId, plan.Lines[0].LineId,
                new("2", effective.ReceivedAtUtc, new(InventoryTransferReceiptDocumentV1.Kind, effective.DocumentId, effective.Lines[0].DocumentLineId), effective.Version, "1", effective.Lines[0].Buckets),
                Metadata(run), Authorized);
        }
        // Source version advanced after the real physical event; immutable document evidence remains readable history.
        await using (var docs = ReceiptDocumentScope(run))
        {
            var historical = Assert.Single((await docs.Owner.ListBaseAsync(plan.TransferId)).Items);
            Assert.Equal("2", historical.SourceTransferVersion); Assert.Equal("1", historical.Lines[0].ReceivedQuantity);
            Assert.Equal("2", historical.Version); Assert.NotNull(await docs.Owner.ReadBaseAsync(create.DocumentId));
        }
        await using (var foreign = ReceiptDocumentScope(run, CompanyB))
        {
            Assert.Null(await foreign.Owner.ReadBaseAsync(create.DocumentId));
            Assert.Equal(404, (await Assert.ThrowsAsync<InventoryTransferException>(() => foreign.Owner.ListBaseAsync(plan.TransferId))).Status);
        }
    }

    [SqlServerFact]
    public async Task Native_base_receipt_document_read_refuses_late_authority_loss_instead_of_returning_an_empty_success()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-DOC-READ-FENCE");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, At,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]);
        await using (var stock = run.Store(CompanyA)) await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
        var calls = 0; var authority = new ReceiptDocumentAuthority { Probe = _ => Task.FromResult(Interlocked.Increment(ref calls) > 1) };
        await using var docs = ReceiptDocumentScope(run, authority: authority);
        var refusal = await Assert.ThrowsAsync<InventoryTransferException>(() => docs.Owner.ListBaseAsync(plan.TransferId));
        Assert.Equal(403, refusal.Status);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferReceiptDocumentVersions"));
    }
}
