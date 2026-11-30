using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Transfers;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
namespace GoymenERP.Api.IntegrationTests;
public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    [SqlServerFact]
    public async Task Native_base_receipt_document_reload_discovers_real_draft_and_latest_effective_history_with_frozen_quantity_proof()
    {
        await using var run = await Run.StartAsync(); var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-DOC-READ");
        var plan = new PlanInventoryTransferV2(Guid.NewGuid(), receipt.Request.LocationId, "Company", CompanyA,
            await TransferLocationAsync(run, CompanyA, 1), "Company", CompanyA, BaseReceiptTime,
            [new(Guid.NewGuid(), receipt.Request.LabelId, receipt.Result.LabelVersion, "3")]); var dispatch = BaseTransferDispatch();
        await using (var stock = run.Store(CompanyA))
        {
            await stock.Store.PlanBaseAsync(plan, Metadata(run), Authorized);
            await stock.Store.DispatchBaseAsync(plan.TransferId, dispatch, EffectiveOutgoing(plan.TransferId, dispatch, plan.Lines[0].LineId), InventoryTransferSourceScaleSetting.Off, Metadata(run), Authorized);
        }
        var create = new CreateInventoryTransferReceiptDocumentV2(Guid.NewGuid(), plan.TransferId, "2", BaseReceiptTime.AddHours(2),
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
    public async Task Native_base_receipt_document_write_and_finalize_refuse_receipt_before_dispatch_without_spending_a_key_or_rewriting_history()
    {
        await using var run = await Run.StartAsync();
        var receipt = await NativeBaseReceiptAsync(run, "TRANSFER-V2-DOC-TIME");
        var plan = await DispatchBaseFixtureAsync(run, receipt.Request, receipt.Result, "3");
        await using var docs = ReceiptDocumentScope(run);
        var source = (await ((IInventoryTransferReaderV2)docs.Transfers).ReadBaseAsync(plan.TransferId))!;
        var dispatchedAt = source.DispatchedAtUtc!.Value;
        var early = new CreateInventoryTransferReceiptDocumentV2(Guid.NewGuid(), plan.TransferId, source.Version,
            dispatchedAt.AddTicks(-1), [new(Guid.NewGuid(), plan.Lines[0].LineId, "1", [new(1, "1")])]);
        var createMetadata = ReceiptDocumentMetadata(run, "base-document-time-create");
        var invalid = await Assert.ThrowsAsync<InventoryTransferException>(() => docs.Owner.CreateBaseAsync(early, createMetadata));
        Assert.Equal((400, InventoryTransferReceiptDocumentV1.Invalid), (invalid.Status, invalid.Code));
        Assert.Equal(0, await docs.Database.TransferReceiptDocumentVersions.CountAsync());
        Assert.Equal(0, await docs.Database.Commands.CountAsync(x => x.TargetId == early.DocumentId));
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityType=N'Inventory.TransferReceiptDocument'"));

        // Equality is valid, exactly as in the kilogram document command. A rejected
        // timestamp did not consume the key or prevent a corrected typed draft.
        var input = early with { ReceivedAtUtc = dispatchedAt };
        var created = await docs.Owner.CreateBaseAsync(input, createMetadata);
        Assert.False(created.IsReplay);
        Assert.Equal(dispatchedAt, (await docs.Owner.ReadBaseAsync(input.DocumentId))!.ReceivedAtUtc);

        // Append one synthetic legacy draft; never update an existing immutable history row.
        // It represents a record admitted before the write-side timestamp guard existed.
        var original = await docs.Database.TransferReceiptDocumentVersions.AsNoTracking().SingleAsync(x => x.DocumentId == input.DocumentId);
        var legacy = (InventoryTransferReceiptDocumentVersionRow)docs.Database.Entry(original).CurrentValues.ToObject();
        legacy.DocumentId = Guid.NewGuid(); legacy.ReceivedAtUtc = early.ReceivedAtUtc;
        docs.Database.TransferReceiptDocumentVersions.Add(legacy);
        await docs.Database.SaveChangesAsync();
        docs.Database.ChangeTracker.Clear();
        var finalizeMetadata = ReceiptDocumentMetadata(run, "base-document-time-finalize-legacy");
        var legacyRequest = new FinalizeInventoryTransferReceiptDocumentV1("1", source.Version, "SENTETIK eski zaman kanıtı");
        var refused = await Assert.ThrowsAsync<InventoryTransferException>(() => docs.Owner.FinalizeBaseAsync(legacy.DocumentId, legacyRequest, finalizeMetadata));
        Assert.Equal((400, InventoryTransferReceiptDocumentV1.Invalid), (refused.Status, refused.Code));
        var preserved = Assert.Single(await docs.Database.TransferReceiptDocumentVersions.AsNoTracking().Where(x => x.DocumentId == legacy.DocumentId).ToArrayAsync());
        Assert.Equal((1L, 1, early.ReceivedAtUtc, original.LinesJson), (preserved.Version, preserved.Status, preserved.ReceivedAtUtc, preserved.LinesJson));
        Assert.Equal(0, await docs.Database.Commands.CountAsync(x => x.TargetId == legacy.DocumentId));
        Assert.Equal(503, (await Assert.ThrowsAsync<InventoryTransferException>(() => docs.Owner.ReadBaseAsync(legacy.DocumentId))).Status);

        var finalize = new FinalizeInventoryTransferReceiptDocumentV1("1", source.Version, "SENTETIK zaman eşitliği doğrulandı");
        var finalMetadata = ReceiptDocumentMetadata(run, "base-document-time-finalize-valid");
        var effective = await docs.Owner.FinalizeBaseAsync(input.DocumentId, finalize, finalMetadata);
        Assert.Equal(("Effective", "2", dispatchedAt), (effective.Document.Status, effective.Document.Version, effective.Document.ReceivedAtUtc));
        Assert.True((await docs.Owner.FinalizeBaseAsync(input.DocumentId, finalize, finalMetadata)).IsReplay);
        Assert.Equal("2", (await docs.Owner.ReadBaseAsync(input.DocumentId))!.Version);
        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.TransferAcceptances WHERE TransferId=@id", ("@id", plan.TransferId)));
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
