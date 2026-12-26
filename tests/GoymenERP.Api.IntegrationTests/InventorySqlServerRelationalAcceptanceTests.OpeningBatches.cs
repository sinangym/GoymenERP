using System.Text;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Infrastructure;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Migrations.Operations;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations;

namespace GoymenERP.Api.IntegrationTests;

public sealed partial class InventorySqlServerRelationalAcceptanceTests
{
    /// <summary>
    /// W5-MIGRASYON/CUTOVER P2-b (YOL-D51, DEC-MIG-001) on real SQL: a preview writes nothing and names every refused line;
    /// the submitted batch stores its lines but records no stock, and its key replays as a replay; the preparer cannot decide
    /// it; a stale version is refused; the approval re-validates the stored lines first (an inactive location refuses it,
    /// nothing changes); a core refusal while applying keeps the batch approved with the code (audited) and in the queue; a
    /// refusal the core keeps for good under its key (location not found) blocks neither another approver (no
    /// idempotency_conflict, the real code stays) nor the same approver's next continuation, which records one opening count
    /// per location (book = count) whose replay records nothing more; a key reused with another payload is
    /// idempotency_conflict; another company neither sees, decides nor is blocked by the batch; the same source records
    /// cannot be loaded again while held; a rejection needs a reason, records nothing and releases the lines so the corrected
    /// file with the same source records loads; two approvers deciding it at once record it once (one wins, the other is a
    /// version conflict); and the migration's Down refuses (52540) while a batch exists. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_is_previewed_submitted_decided_by_another_person_and_recorded_once()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var submitter = run.Actor;
        var approver = Guid.NewGuid();
        var secondApprover = Guid.NewGuid();
        var file = Csv(locationCode, ("STOKERP", "S-1", "SYN-BATCH-1", "SYN-OLD-1", "1250.5"),
            ("STOKERP", "S-2", "SYN-BATCH-2", "SYN-OLD-1", "980"), ("STOKERP", "S-3", "SYN-BATCH-3", "SYN-OLD-1", "12.1250"));
        // YOL-D268: 12.125 kg comes as the converter's system form "12.1250" ("12.125" is the refused ambiguous shape);
        // the approval writes it to the count the same way, so the batch is applied with the same value.

        InventoryOpeningBatchPreviewV1 preview;
        await using (var scope = BatchService(run, submitter, codes))
            preview = await scope.Service.PreviewAsync("SYN-acilis.csv", file, CountedOn, default);
        Assert.Empty(preview.Issues);
        Assert.Equal((3, "2242.625"), (preview.LineCount, preview.TotalKg));
        Assert.Equal((locationCode, 3, "2242.625"), (preview.Locations.Single().LocationCode, preview.Locations.Single().Pieces, preview.Locations.Single().TotalKg));

        var refused = Csv(locationCode, ("STOKERP", "B-1", "SYN-BAD-1", "SYN-OLD-1", "1"), ("STOKERP", "B-1", "SYN-BAD-1", "SYN-OLD-9", "0"))
            .Concat(Encoding.UTF8.GetBytes($"STOKERP,B-3,NOWHERE,SYN-BAD-3,SYN-OLD-1,MIKRO-1,,,5,,Weighed,,\n"
                + $"STOKERP,B-4,{locationCode},SYN-BAD-4,SYN-OLD-1,,,,,0,X,CARI-1,\n"
                + $"SAYIM,B-5,{locationCode},SYN-BAD-5,SYN-OLD-1,MIKRO-1,,,3,,Theoretical,,\n"
                + $"MİKRO,B-6,{locationCode},SYN-BAD-6,SYN-OLD-1,MIKRO-1,,,3,,Weighed,,\n")).ToArray();
        await using (var scope = BatchService(run, submitter, codes))
        {
            var bad = await scope.Service.PreviewAsync("SYN-hatali.csv", refused, CountedOn, default);
            Assert.Equal([
                    (3, "labelCode", InventoryOpeningBatchCodesV1.Duplicate), (3, "productCode", InventoryOpeningBatchCodesV1.ProductUnknown),
                    (3, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid), (3, "sourceId", InventoryOpeningBatchCodesV1.Duplicate),
                    (4, "locationCode", InventoryOpeningBatchCodesV1.LocationUnknown),
                    // B5: an owner code naming no Cari, a zero piece count, an unknown theoretical-weight value; YOL-D82: an
                    // unweighed label needs its note.
                    // KIM-D100: the Mikro code is required.
                    (5, "mikroStockCode", InventoryOpeningBatchCodesV1.Required),
                    (5, "ownerPartyCode", InventoryOpeningBatchCodesV1.OwnerUnknown), (5, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountInvalid),
                    (5, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid), (5, "weightBasis", InventoryOpeningBatchCodesV1.ValueInvalid),
                    (6, "note", InventoryOpeningBatchCodesV1.NoteRequired),
                    (7, "sourceSystem", InventoryOpeningBatchCodesV1.SourceSystemNotAscii)],
                bad.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(422, (await Assert.ThrowsAsync<InventoryOpeningBatchException>(() => scope.Service.SubmitAsync("SYN-hatali.csv",
                refused, CountedOn, bad.ContentSha256, Metadata(run, "batch-bad", "corr-bad"), default))).Status);
            // decimal(18,3): a line above the column's maximum, and a line that would carry the file total over it, are refused.
            var bounded = await scope.Service.PreviewAsync("SYN-buyuk.csv", Csv(locationCode, ("STOKERP", "H-1", "SYN-HUGE-1", "SYN-OLD-1", "1000000000000000"),
                ("STOKERP", "H-2", "SYN-HUGE-2", "SYN-OLD-1", "600000000000000"), ("STOKERP", "H-3", "SYN-HUGE-3", "SYN-OLD-1", "600000000000000")), CountedOn, default);
            Assert.Equal([(2, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid), (4, "quantityKg", InventoryOpeningBatchCodesV1.QuantityInvalid)],
                bounded.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal("600000000000000.000", bounded.TotalKg);
        }

        Assert.Equal((0, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines")));

        InventoryOpeningBatchViewV1 submitted;
        await using (var scope = BatchService(run, submitter, codes))
        {
            Assert.Equal(InventoryOpeningBatchCodesV1.HashMismatch, (await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SYN-acilis.csv", file, CountedOn, new string('0', 64), Metadata(run, "batch-1", "corr-submit"), default))).Code);
            var first = await scope.Service.SubmitAsync("SYN-acilis.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "batch-1", "corr-submit"), default);
            Assert.Equal((false, null), (first.Replayed, first.OriginalCorrelationId));
            submitted = first.View;
            // ADR-011: the same key and payload is a replay of the first answer with its first correlation.
            var replayed = await scope.Service.SubmitAsync("SYN-acilis.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "batch-1", "corr-submit-again"), default);
            Assert.Equal((true, "corr-submit", submitted.BatchId), (replayed.Replayed, replayed.OriginalCorrelationId, replayed.View.BatchId));
        }

        Assert.Equal((InventoryOpeningBatchStatusesV1.Submitted, 1L, 3, 0, null),
            (submitted.Status, submitted.Version, submitted.LineCount, submitted.AppliedPieces, submitted.ApplyFailureCode));
        Assert.Equal((3, 0), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts")));

        var approve = new DecideInventoryOpeningBatchV1(true, submitted.Version, submitted.ContentSha256, null);
        await using (var scope = BatchService(run, submitter, codes))
            Assert.Equal((409, InventoryOpeningBatchCodesV1.SelfDecision), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Metadata(run, "self", "corr-self") with { ActorId = submitter.ToString("D") }, default))));
        await using (var scope = BatchService(run, approver, codes))
        {
            // The approver finds the batch in the queue and reads it on the review route (approve name); an unknown id is 404.
            Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            var reviewed = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Submitted, submitted.ContentSha256, "2242.625", submitter.ToString("D")),
                (reviewed.Status, reviewed.ContentSha256, reviewed.TotalKg, reviewed.SubmittedBy));
            Assert.Equal((404, InventoryOpeningBatchCodesV1.NotFound), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ReadAsync(Guid.NewGuid(), forDecision: true, default))));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.VersionConflict), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve with { ExpectedVersion = 7 }, Approver(run, approver, "stale"), default))));
        }

        // Re-validation before the approval: the location went inactive after the submit, so nothing changes.
        await using (var scope = BatchService(run, approver, codes, batchLocations: new Locations((location, InventoryLocationStatus.Inactive))))
        {
            var stale = await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "approve-stale"), default));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.Stale), Batch(stale));
            Assert.Equal([(2, "locationCode", InventoryOpeningBatchCodesV1.LocationInactive), (3, "locationCode", InventoryOpeningBatchCodesV1.LocationInactive),
                    (4, "locationCode", InventoryOpeningBatchCodesV1.LocationInactive)],
                stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal((InventoryOpeningBatchStatusesV1.Submitted, 1L),
                (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default)) is var unchanged ? (unchanged.Status, unchanged.Version) : default);
        }

        // A core refusal while applying (a race after the re-validation): the batch stays approved with the code, visible in the queue.
        await using (var scope = BatchService(run, approver, codes, coreProducts: new Products(Product)))
        {
            var applyRefused = await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, approve, Approver(run, approver, "approve"), default));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused), Batch(applyRefused));
            Assert.Equal([2, 3, 4], applyRefused.Issues.Select(issue => issue.LineNumber));
            var stopped = await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, 2L, 0, InventoryOpeningCodesV1.ProductIneligible),
                (stopped.Status, stopped.Version, stopped.AppliedPieces, stopped.ApplyFailureCode));
            Assert.Equal([submitted.BatchId], (await scope.Service.ListForDecisionAsync(default)).Items.Select(item => item.BatchId));
            // ADR-011: the decision's key with another payload is a conflict and changes nothing.
            Assert.Equal((409, InventoryOpeningCodesV1.IdempotencyConflict), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, new DecideInventoryOpeningBatchV1(false, 2, submitted.ContentSha256, "SENTETIK"),
                    Approver(run, approver, "approve"), default))));
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"));
        var continueApplying = approve with { ExpectedVersion = 2 };
        // A refusal the core keeps for good under its key (the location is gone for the core): the next continuation of
        // another approver is evaluated afresh (the real code, never idempotency_conflict), and the code stays on the batch.
        var lostLocation = new Locations();
        await using (var scope = BatchService(run, secondApprover, codes, coreLocations: lostLocation))
            Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused, InventoryOpeningCodesV1.LocationNotFound), await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, continueApplying, Approver(run, secondApprover, "continue-lost"), default)) is var lost
                ? (lost.Status, lost.Code, lost.Issues.Select(issue => issue.Code).Distinct().Single()) : default);
        await using (var scope = BatchService(run, approver, codes, coreLocations: lostLocation))
        {
            Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused, InventoryOpeningCodesV1.LocationNotFound), await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, continueApplying, Approver(run, approver, "continue-other"), default)) is var other
                ? (other.Status, other.Code, other.Issues.Select(issue => issue.Code).Distinct().Single()) : default);
            Assert.Equal((0, InventoryOpeningCodesV1.LocationNotFound), (await scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default)) is var held
                ? (held.AppliedPieces, held.ApplyFailureCode) : default);
        }

        Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"));
        // The same approver continues again once the location is back: a new decision key, a fresh core evaluation; its replay
        // is a replay and records nothing more.
        await using (var scope = BatchService(run, secondApprover, codes))
        {
            var decided = await scope.Service.DecideAsync(submitted.BatchId, continueApplying, Approver(run, secondApprover, "continue"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, approver.ToString("D"), 3, 3, 3, null, false),
                (decided.Result.Batch.Status, decided.Result.Batch.DecidedBy, decided.Result.RecordedPieces, decided.Result.TotalPieces,
                    decided.Result.Batch.AppliedPieces, decided.Result.Batch.ApplyFailureCode, decided.Replayed));
            var replay = await scope.Service.DecideAsync(submitted.BatchId, continueApplying, Approver(run, secondApprover, "continue"), default);
            Assert.Equal((true, "corr-continue", 3), (replay.Replayed, replay.OriginalCorrelationId, replay.Result.RecordedPieces));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.Equal((409, InventoryOpeningBatchCodesV1.AlreadyDecided), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, new DecideInventoryOpeningBatchV1(false, 2, submitted.ContentSha256, "SENTETIK geç ret"),
                    Approver(run, secondApprover, "late-reject"), default))));
        }

        // Each change of the stopped code is one audit event (two stops, one completion); an unchanged code writes none.
        Assert.Equal((2, 1), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'inventory.opening-batch.apply-stopped.v1'",
                ("@id", submitted.BatchId.ToString("D"))),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'inventory.opening-batch.apply-completed.v1'",
                ("@id", submitted.BatchId.ToString("D")))));
        Assert.Equal((1, 3, "2242.625"), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceKind = N'inventory.opening-count'"),
            (await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LocationId = @location", ("@location", location)))
                .ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));

        await using (var scope = BatchService(run, submitter, codes))
        {
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, approver.ToString("D")),
                (await scope.Service.ReadAsync(submitted.BatchId, forDecision: false, default)) is var read ? (read.Status, read.DecidedBy) : default);
            var again = await scope.Service.PreviewAsync("SYN-acilis-tekrar.csv", file.Concat(Encoding.UTF8.GetBytes("\n")).ToArray(), CountedOn, default);
            Assert.Contains(again.Issues, issue => issue is { LineNumber: 2, Code: InventoryOpeningBatchCodesV1.SourceAlreadyLoaded });
            Assert.Contains(again.Issues, issue => issue is { LineNumber: 2, Code: InventoryOpeningBatchCodesV1.LabelCodeTaken });
            // ADR-011: the submit key with another file is a conflict and stores nothing.
            Assert.Equal((409, InventoryOpeningCodesV1.IdempotencyConflict), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.SubmitAsync("SYN-acilis-tekrar.csv", file.Concat(Encoding.UTF8.GetBytes("\n")).ToArray(), CountedOn,
                    again.ContentSha256, Metadata(run, "batch-1", "corr-other-file"), default))));
        }

        // Another company neither sees nor decides the batch, and its holds are the company's own.
        var foreigner = Guid.NewGuid();
        await using (var scope = BatchService(run, foreigner, codes, company: CompanyB))
        {
            Assert.Equal((404, InventoryOpeningBatchCodesV1.NotFound), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ReadAsync(submitted.BatchId, forDecision: true, default))));
            Assert.Equal((404, InventoryOpeningBatchCodesV1.NotFound), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(submitted.BatchId, new DecideInventoryOpeningBatchV1(false, 2, submitted.ContentSha256, "SENTETIK"),
                    Approver(run, foreigner, "foreign-reject"), default))));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.Empty((await scope.Service.PreviewAsync("SYN-acilis.csv", file, CountedOn, default)).Issues);
        }

        var second = Csv(locationCode, ("STOKERP", "R-1", "SYN-REJECT-1", "SYN-OLD-1", "4"));
        InventoryOpeningBatchViewV1 toReject;
        await using (var scope = BatchService(run, submitter, codes))
        {
            var previewSecond = await scope.Service.PreviewAsync("SYN-ret.csv", second, CountedOn, default);
            toReject = (await scope.Service.SubmitAsync("SYN-ret.csv", second, CountedOn, previewSecond.ContentSha256, Metadata(run, "batch-2", "corr-2"), default)).View;
            // While the batch waits, its source record and label code are held.
            var held = await scope.Service.PreviewAsync("SYN-ret-2.csv", Csv(locationCode, ("STOKERP", "R-1", "SYN-REJECT-1", "SYN-OLD-1", "5")), CountedOn, default);
            Assert.Equal([(2, "labelCode", InventoryOpeningBatchCodesV1.LabelCodeTaken), (2, "sourceId", InventoryOpeningBatchCodesV1.SourceAlreadyLoaded)],
                held.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
        }

        await using (var scope = BatchService(run, approver, codes))
        {
            var reject = new DecideInventoryOpeningBatchV1(false, toReject.Version, toReject.ContentSha256, null);
            Assert.Equal((400, InventoryOpeningBatchCodesV1.ReasonRequired), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(toReject.BatchId, reject, Approver(run, approver, "reject-empty"), default))));
            var rejected = await scope.Service.DecideAsync(toReject.BatchId, reject with { Reason = "SENTETIK: sayım tekrarlanacak" },
                Approver(run, approver, "reject"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Rejected, 0), (rejected.Result.Batch.Status, rejected.Result.RecordedPieces));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
        }

        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"));
        Assert.Equal(1, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines WHERE Released = 1"));
        // Design "Ortak akış" step 2: the corrected file carries the same source record and label code again.
        await using (var scope = BatchService(run, submitter, codes))
        {
            var corrected = Csv(locationCode, ("STOKERP", "R-1", "SYN-REJECT-1", "SYN-OLD-1", "4.5"));
            var previewCorrected = await scope.Service.PreviewAsync("SYN-ret-duzeltilmis.csv", corrected, CountedOn, default);
            Assert.Empty(previewCorrected.Issues);
            var resubmitted = await scope.Service.SubmitAsync("SYN-ret-duzeltilmis.csv", corrected, CountedOn, previewCorrected.ContentSha256,
                Metadata(run, "batch-3", "corr-3"), default);
            Assert.Equal(InventoryOpeningBatchStatusesV1.Submitted, resubmitted.View.Status);
            Assert.NotEqual(toReject.BatchId, resubmitted.View.BatchId);
            toReject = resubmitted.View;
        }

        // Two approvers decide the corrected file at once: one approval wins and records it once, the other is a version conflict.
        var racers = new[] { approver, secondApprover };
        var raced = await Task.WhenAll(racers.Select(async racer =>
        {
            await using var scope = BatchService(run, racer, codes);
            try
            {
                var won = await scope.Service.DecideAsync(toReject.BatchId, new DecideInventoryOpeningBatchV1(true, toReject.Version, toReject.ContentSha256, null),
                    Approver(run, racer, "race-" + racer.ToString("N")), default);
                return (Won: true, Code: won.Result.Batch.Status);
            }
            catch (InventoryOpeningBatchException refusal) when (refusal.Status == 409)
            {
                return (Won: false, Code: refusal.Code);
            }
        }));
        Assert.Equal([(false, InventoryOpeningBatchCodesV1.VersionConflict), (true, InventoryOpeningBatchStatusesV1.Approved)],
            raced.OrderBy(result => result.Won).ToArray());
        Assert.Equal((2, 4), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceKind = N'inventory.opening-count'")));

        var guard = Assert.IsType<Microsoft.EntityFrameworkCore.Migrations.Operations.SqlOperation>(
            new GoymenERP.Modules.Inventory.Infrastructure.Persistence.Migrations.AddInventoryOpeningBatches().DownOperations[0]).Sql;
        Assert.Equal(52540, (await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => run.ExecuteAsync(guard))).Number);
    }

    /// <summary>
    /// YOL-D55 (Sinan 7357891411) on real SQL: an approved batch whose application stopped lists its pending lines with what
    /// blocks each now (a label code a single opening count took meanwhile names that label); the submitter cannot exclude,
    /// an exclusion needs a reason and blocked pending lines at the shown version (a pending line nothing blocks is refused,
    /// it waits for its location's count); another approver excludes the blocked line with a
    /// reason and the rest is recorded at once in one count (book = count), its replay records nothing more; the excluded
    /// line releases its source record for a corrected file, one audit event names the lines and the reason, and a completed
    /// batch is neither listed nor excluded again. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_pending_lines_show_their_block_and_another_approver_excludes_them_with_a_reason()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var submitter = run.Actor;
        var approver = Guid.NewGuid();
        var secondApprover = Guid.NewGuid();
        var counter = Guid.NewGuid();
        var file = Csv(locationCode, ("STOKERP", "X-1", "SYN-EXC-1", "SYN-OLD-1", "10"), ("STOKERP", "X-2", "SYN-EXC-2", "SYN-OLD-1", "20"),
            ("STOKERP", "X-3", "SYN-EXC-3", "SYN-OLD-1", "30.5"));

        InventoryOpeningBatchViewV1 batch;
        await using (var scope = BatchService(run, submitter, codes))
        {
            var preview = await scope.Service.PreviewAsync("SYN-cikarma.csv", file, CountedOn, default);
            batch = (await scope.Service.SubmitAsync("SYN-cikarma.csv", file, CountedOn, preview.ContentSha256, Metadata(run, "exc-batch", "corr-exc"), default)).View;
        }

        await using (var scope = BatchService(run, approver, codes, coreLocations: new Locations()))
        {
            Assert.Equal((409, InventoryOpeningBatchCodesV1.NotIncomplete), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ReadPendingLinesAsync(batch.BatchId, default))));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(batch.BatchId, new DecideInventoryOpeningBatchV1(true, 1, batch.ContentSha256, null),
                    Approver(run, approver, "exc-approve"), default))));
        }

        // Meanwhile a single opening count takes the second line's label code (the race the approval cannot see). The single
        // route is closed by default; this race is shown with the setting on.
        var single = OpeningRequest(location, ("SYN-EXC-2", Product, "5"));
        await using (var scope = BatchService(run, counter, codes,
            singleEntry: Microsoft.Extensions.Options.Options.Create(new InventoryOpeningCountOptions { SingleEntryEnabled = true })))
            await scope.Counts.RecordAsync(single, Metadata(run, "exc-single", "corr-exc-single") with { ActorId = counter.ToString("D") }, default);

        InventoryOpeningBatchPendingLinesV1 pending;
        await using (var scope = BatchService(run, secondApprover, codes))
            pending = await scope.Service.ReadPendingLinesAsync(batch.BatchId, default);
        Assert.Equal((batch.BatchId, 2L), (pending.BatchId, pending.Version));
        Assert.Equal([2, 3, 4], pending.Items.Select(item => item.LineNumber));
        Assert.Equal(("X-2", "SYN-EXC-2", "20.000"), (pending.Items[1].SourceId, pending.Items[1].LabelCode, pending.Items[1].QuantityKg));
        Assert.Equal([("labelCode", InventoryOpeningBatchCodesV1.LabelCodeTaken, (Guid?)single.Lines[0].LabelId)],
            pending.Items[1].Blocks.Select(block => (block.Field, block.Code, block.ConflictLabelId)));
        Assert.All([pending.Items[0], pending.Items[2]], item => Assert.Empty(item.Blocks));

        var exclude = new ExcludeInventoryOpeningBatchLinesV1(2, batch.ContentSha256, [3], "SENTETIK: etiket kodu tekil sayımda kullanıldı");
        await using (var scope = BatchService(run, submitter, codes))
            Assert.Equal((409, InventoryOpeningBatchCodesV1.SelfDecision), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude, Metadata(run, "exc-self", "corr-exc-self"), default))));
        await using (var scope = BatchService(run, secondApprover, codes))
        {
            Assert.Equal((400, InventoryOpeningBatchCodesV1.ReasonRequired), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude with { Reason = " " }, Approver(run, secondApprover, "exc-no-reason"), default))));
            Assert.Equal((400, InventoryOpeningBatchCodesV1.LinesRequired), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude with { LineNumbers = [3, 3] }, Approver(run, secondApprover, "exc-twice"), default))));
            var notPending = await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude with { LineNumbers = [3, 9] }, Approver(run, secondApprover, "exc-unknown"), default));
            Assert.Equal((422, InventoryOpeningBatchCodesV1.LinesInvalid), Batch(notPending));
            Assert.Equal([(9, "lineNumbers", InventoryOpeningBatchCodesV1.LineNotPending)],
                notPending.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            // Only a blocked line is excluded: a pending line nothing blocks waits for its location's count.
            var notBlocked = await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude with { LineNumbers = [2, 3] }, Approver(run, secondApprover, "exc-unblocked"), default));
            Assert.Equal((422, InventoryOpeningBatchCodesV1.LinesInvalid), Batch(notBlocked));
            Assert.Equal([(2, "lineNumbers", InventoryOpeningBatchCodesV1.LineNotBlocked)],
                notBlocked.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.VersionConflict), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude with { ExpectedVersion = 1 }, Approver(run, secondApprover, "exc-stale"), default))));

            var excluded = await scope.Service.ExcludeLinesAsync(batch.BatchId, exclude, Approver(run, secondApprover, "exc"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, 3L, 2, 1, 2, 2, null, false),
                (excluded.Result.Batch.Status, excluded.Result.Batch.Version, excluded.Result.Batch.AppliedPieces, excluded.Result.Batch.ExcludedPieces,
                    excluded.Result.RecordedPieces, excluded.Result.TotalPieces, excluded.Result.Batch.ApplyFailureCode, excluded.Replayed));
            var replay = await scope.Service.ExcludeLinesAsync(batch.BatchId, exclude, Approver(run, secondApprover, "exc"), default);
            Assert.Equal((true, "corr-exc", 2), (replay.Replayed, replay.OriginalCorrelationId, replay.Result.RecordedPieces));
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
            Assert.Equal((409, InventoryOpeningBatchCodesV1.NotIncomplete), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ReadPendingLinesAsync(batch.BatchId, default))));
            Assert.Equal((409, InventoryOpeningBatchCodesV1.NotIncomplete), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.ExcludeLinesAsync(batch.BatchId, exclude with { ExpectedVersion = 3, LineNumbers = [2] },
                    Approver(run, secondApprover, "exc-late"), default))));
        }

        // Book = count: the batch's count carries the two remaining pieces; the single count keeps its own.
        Assert.Equal((2, 3, "45.500"), (await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts"),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.Movements WHERE SourceKind = N'inventory.opening-count'"),
            (await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.Balances WHERE LocationId = @location", ("@location", location)))
                .ToString("0.000", System.Globalization.CultureInfo.InvariantCulture)));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'inventory.opening-batch.lines-excluded.v1' AND Reason LIKE N'%(3): SENTETIK%'",
            ("@id", batch.BatchId.ToString("D"))));
        // The excluded line no longer holds its source record: a corrected file carries it again (its label code is the single count's).
        await using (var scope = BatchService(run, submitter, codes))
            Assert.Empty((await scope.Service.PreviewAsync("SYN-cikarma-duzeltilmis.csv", Csv(locationCode, ("STOKERP", "X-2", "SYN-EXC-2B", "SYN-OLD-1", "20")),
                CountedOn, default)).Issues);
    }

    /// <summary>
    /// YOL-D55 race fences on real SQL: an exclusion and a count of the same approved batch never both take a line. (1) Another
    /// approver excludes a blocked line while a continuation's count of that location is being saved: the count's save fails
    /// on the batch version the exclusion moved and records nothing, the continuation reads the location's lines again and
    /// records one count without the excluded line (book = count), and the batch completes with no apply code. (2) An
    /// exclusion that starts while a count of the batch is being committed waits for the batch's lock and then reads that
    /// count as recorded: the batch is complete, the exclusion is refused and releases nothing. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_exclusion_and_a_count_of_the_batch_never_both_take_a_line()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-OLD-1", Product));
        var approver = Guid.NewGuid();
        var resumer = Guid.NewGuid();
        var excluder = Guid.NewGuid();
        // The excluder's re-check sees the location inactive, so every pending line is blocked for it.
        var inactive = new Locations((location, InventoryLocationStatus.Inactive));

        // (1) The exclusion commits after the count's fence read and before its save.
        var first = await StoppedBatchAsync(run, codes, approver, "race-one", Csv(locationCode,
            ("STOKERP", "R-1", "SYN-RACE-1", "SYN-OLD-1", "10"), ("STOKERP", "R-2", "SYN-RACE-2", "SYN-OLD-1", "20"),
            ("STOKERP", "R-3", "SYN-RACE-3", "SYN-OLD-1", "30")));
        InventoryOpeningBatchException? excluderAnswer = null;
        var hook = new CountSaveHook(async () =>
        {
            var version = await run.ScalarAsync<long>("SELECT Version FROM inventory.OpeningBatches WHERE Id = @id", ("@id", first.BatchId));
            // The excluder's own count meets a location the core no longer finds, so its run records nothing.
            await using var scope = BatchService(run, excluder, codes, batchLocations: inactive, coreLocations: new Locations());
            excluderAnswer = await Assert.ThrowsAsync<InventoryOpeningBatchException>(() => scope.Service.ExcludeLinesAsync(first.BatchId,
                new ExcludeInventoryOpeningBatchLinesV1(version, first.ContentSha256, [3], "SENTETIK: yaris"),
                Approver(run, excluder, "race-one-exclude"), default));
        });
        InventoryOpeningBatchDecisionOutcomeV1 resumed;
        await using (var scope = BatchService(run, resumer, codes, interceptor: hook))
            resumed = await scope.Service.DecideAsync(first.BatchId, new DecideInventoryOpeningBatchV1(true, 2, first.ContentSha256, null),
                Approver(run, resumer, "race-one-resume"), default);
        Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused), Batch(excluderAnswer!));
        Assert.Equal(2, hook.CountSaves);
        Assert.Equal((2, 1, 2, 2, null), (resumed.Result.Batch.AppliedPieces, resumed.Result.Batch.ExcludedPieces,
            resumed.Result.RecordedPieces, resumed.Result.TotalPieces, resumed.Result.Batch.ApplyFailureCode));
        var firstCount = await run.ScalarAsync<Guid>("SELECT CountId FROM inventory.OpeningBatchLines WHERE BatchId = @id AND LineNumber = 2",
            ("@id", first.BatchId));
        Assert.Equal((1, 2, "40.000", 3), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts WHERE Id = @count", ("@count", firstCount)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCountLines WHERE CountId = @count", ("@count", firstCount)),
            (await run.ScalarAsync<decimal>("SELECT SUM(QuantityKg) FROM inventory.OpeningCountLines WHERE CountId = @count", ("@count", firstCount)))
                .ToString("0.000", System.Globalization.CultureInfo.InvariantCulture),
            await run.ScalarAsync<int>("SELECT LineNumber FROM inventory.OpeningBatchLines WHERE BatchId = @id AND Released = 1", ("@id", first.BatchId))));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.OpeningBatches WHERE Id = @id AND ApplyFailureCode IS NULL", ("@id", first.BatchId)));

        // (2) A count of the batch is being committed (its save holds the batch row at the fence's unchanged version).
        var second = await StoppedBatchAsync(run, codes, approver, "race-two", Csv(locationCode,
            ("STOKERP", "Q-1", "SYN-RACE-4", "SYN-OLD-1", "5"), ("STOKERP", "Q-2", "SYN-RACE-5", "SYN-OLD-1", "6")));
        var secondCount = await run.ScalarAsync<Guid>("SELECT CountId FROM inventory.OpeningBatchLines WHERE BatchId = @id AND LineNumber = 2",
            ("@id", second.BatchId));
        await using var holder = new SqlConnection(run.Factory.DatabaseConnectionString);
        await holder.OpenAsync();
        await using var commit = (SqlTransaction)await holder.BeginTransactionAsync();
        await using (var hold = new SqlCommand("""
            UPDATE inventory.OpeningBatches SET Version = Version WHERE Id = @id;
            INSERT INTO inventory.OpeningCounts (Id, CompanyId, LocationId, CountedOn, SheetReference, ContentHash, RecordedAtUtc, RecordedBy, CorrelationId)
            VALUES (@count, @company, @location, @countedOn, N'SYN-RACE-COUNT', REPLICATE('C', 64), SYSDATETIMEOFFSET(), N'synthetic-counter', N'corr-race-count');
            """, holder, commit))
        {
            hold.Parameters.AddWithValue("@id", second.BatchId);
            hold.Parameters.AddWithValue("@count", secondCount);
            hold.Parameters.AddWithValue("@company", CompanyA);
            hold.Parameters.AddWithValue("@location", location);
            hold.Parameters.AddWithValue("@countedOn", CountedOn.ToDateTime(TimeOnly.MinValue));
            Assert.Equal(2, await hold.ExecuteNonQueryAsync());
        }

        int holderSession;
        await using (var session = new SqlCommand("SELECT @@SPID", holder, commit))
            holderSession = Convert.ToInt32(await session.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
        var exclusion = Task.Run(async () =>
        {
            await using var scope = BatchService(run, excluder, codes, batchLocations: inactive);
            return await scope.Service.ExcludeLinesAsync(second.BatchId, new ExcludeInventoryOpeningBatchLinesV1(2, second.ContentSha256, [2],
                "SENTETIK: yaris"), Approver(run, excluder, "race-two-exclude"), default);
        });
        await WaitUntilBlockedAsync(run, holderSession, exclusion);
        await commit.CommitAsync();
        Assert.Equal((409, InventoryOpeningBatchCodesV1.NotIncomplete), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(() => exclusion)));
        Assert.Equal((0, 2L, 0), (
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatchLines WHERE BatchId = @id AND Released = 1", ("@id", second.BatchId)),
            await run.ScalarAsync<long>("SELECT Version FROM inventory.OpeningBatches WHERE Id = @id", ("@id", second.BatchId)),
            await run.ScalarAsync<int>("SELECT COUNT(*) FROM audit.AuditEvents WHERE EntityId = @id AND EventType = N'inventory.opening-batch.lines-excluded.v1'",
                ("@id", second.BatchId.ToString("D")))));
        await using (var scope = BatchService(run, excluder, codes))
            Assert.Empty((await scope.Service.ListForDecisionAsync(default)).Items);
    }

    /// <summary>A submitted batch whose first approval stopped (the core no longer finds the location): approved, version 2.</summary>
    private static async Task<InventoryOpeningBatchViewV1> StoppedBatchAsync(Run run, BatchCodes codes, Guid approver, string key, byte[] file)
    {
        InventoryOpeningBatchViewV1 batch;
        await using (var scope = BatchService(run, run.Actor, codes))
        {
            var preview = await scope.Service.PreviewAsync($"SYN-{key}.csv", file, CountedOn, default);
            Assert.Empty(preview.Issues);
            batch = (await scope.Service.SubmitAsync($"SYN-{key}.csv", file, CountedOn, preview.ContentSha256, Metadata(run, key, "corr-" + key), default)).View;
        }

        await using (var scope = BatchService(run, approver, codes, coreLocations: new Locations()))
            Assert.Equal((409, InventoryOpeningBatchCodesV1.ApplyRefused), Batch(await Assert.ThrowsAsync<InventoryOpeningBatchException>(
                () => scope.Service.DecideAsync(batch.BatchId, new DecideInventoryOpeningBatchV1(true, 1, batch.ContentSha256, null),
                    Approver(run, approver, key + "-approve"), default))));
        return batch;
    }

    /// <summary>Waits until a request of the database waits for <paramref name="holderSession"/>'s lock; the waiter must not finish first.</summary>
    private static async Task WaitUntilBlockedAsync(Run run, int holderSession, Task waiter)
    {
        for (var attempt = 0; attempt < 1200; attempt++)
        {
            Assert.False(waiter.IsCompleted, "The exclusion finished without waiting for the batch's lock.");
            if (await run.ScalarAsync<int>("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @holder",
                    ("@holder", holderSession)) > 0)
                return;
            await Task.Delay(25);
        }

        Assert.Fail("The exclusion never waited for the batch's lock.");
    }

    /// <summary>Runs <paramref name="race"/> once, just before the first save that records an opening count.</summary>
    private sealed class CountSaveHook(Func<Task> race) : SaveChangesInterceptor
    {
        public int CountSaves { get; private set; }

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<OpeningCountRow>().Any(entry => entry.State == EntityState.Added) && ++CountSaves == 1)
                await race();
            return result;
        }
    }

    private static (int, string) Batch(InventoryOpeningBatchException exception) => (exception.Status, exception.Code);

    private static InventoryCommandMetadata Approver(Run run, Guid approver, string key) =>
        Metadata(run, key, "corr-" + key) with { ActorId = approver.ToString("D") };

    [SqlServerFact]
    public async Task B5_opening_batch_records_pieces_and_an_owners_stock_under_its_owner_and_keeps_the_counters_facts()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-ERP-1", Product));
        var ownerParty = Guid.NewGuid();
        var ownerAccount = Guid.NewGuid();
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-EMANET", ownerParty, ownerAccount, true));
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-PASIF", Guid.NewGuid(), Guid.NewGuid(), false));
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-IKI", Guid.NewGuid(), Guid.NewGuid(), true));
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-IKI", Guid.NewGuid(), Guid.NewGuid(), true));
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-FASON", Guid.NewGuid(), Guid.NewGuid(), true, HasCustomerRole: false));
        // SINAN-CEVAP 7547327950: a supplier (consignment, goods awaiting return) may own an opening line too.
        codes.Owners.Add(new InventoryOpeningOwnerCodeV1("CAR-SYN-TEDARIKCI", Guid.NewGuid(), Guid.NewGuid(), true, HasCustomerRole: false,
            HasSupplierRole: true));
        var header = string.Join(',', InventoryOpeningBatchFormatV1.Columns.SkipLast(1)) + "\n";
        // KIM-D90: the ERP card by its code, the Mikro code only as a comparison; KIM-D128: pieces; YOL-D82: a SAYIM row, an
        // unweighed label with its note, and a consignment row under its owner.
        var file = Encoding.UTF8.GetBytes(header
            + $"SAYIM,F-1/1,{locationCode},SYN-B5-1,SYN-ERP-1,MIKRO-HEA200,,,1200.5,12,Weighed,,\n"
            + $"SAYIM,F-1/2,{locationCode},TMP-0001,SYN-ERP-1,MIKRO-HEA200,,,600,6,Theoretical,,\"Tartilmadi; teorik kg\"\n"
            + $"SAYIM,F-1/3,{locationCode},SYN-B5-3,SYN-ERP-1,MIKRO-FASON,,,300,,Weighed,CAR-SYN-EMANET,Fason emanet\n");
        var submitter = run.Actor;
        var approver = Guid.NewGuid();

        await using (var scope = BatchService(run, submitter, codes))
        {
            var refused = await scope.Service.PreviewAsync("SYN-b5-hatali.csv", Encoding.UTF8.GetBytes(header
                + $"SAYIM,G-1,{locationCode},SYN-B5-9,SYN-ERP-1,MIKRO-X,,,1,,Weighed,CAR-SYN-PASIF,\n"
                + $"SAYIM,G-2,{locationCode},SYN-B5-8,SYN-ERP-1,MIKRO-X,,,1,,Weighed,CAR-SYN-IKI,\n"
                + $"SAYIM,G-3,{locationCode},SYN-B5-7,SYN-ERP-1,MIKRO-X,,,1,,Weighed,CAR-SYN-FASON,\n"
                + $"SAYIM,G-4,{locationCode},SYN-B5-6,SYN-ERP-1,MIKRO-X,,,1,,Weighed,CAR-SYN-TEDARIKCI,\n"), CountedOn, default);
            // Line 5 (a supplier owner) is accepted; only the passive, ambiguous and role-less owners are refused.
            Assert.Equal([(2, "ownerPartyCode", InventoryOpeningBatchCodesV1.OwnerInactive), (3, "ownerPartyCode", InventoryOpeningBatchCodesV1.OwnerAmbiguous),
                    (4, "ownerPartyCode", InventoryOpeningBatchCodesV1.OwnerRoleMissing)],
                refused.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));

            var preview = await scope.Service.PreviewAsync("SYN-b5.csv", file, CountedOn, default);
            Assert.Empty(preview.Issues);
            var submitted = await scope.Service.SubmitAsync("SYN-b5.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "b5-submit", "corr-b5-submit"), default);
            // Review B P1-1: the approval re-checks the owner account with the core's rule; an owner that lost the customer role
            // after the submit makes the file stale (409, the owner's line named) instead of a core refusal mid-apply.
            await using (var roleLost = BatchService(run, approver, codes, ownerAccounts: new OwnerAccounts(customer: false)))
            {
                var stale = await Assert.ThrowsAsync<InventoryOpeningBatchException>(() => roleLost.Service.DecideAsync(submitted.View.BatchId,
                    new DecideInventoryOpeningBatchV1(true, submitted.View.Version, preview.ContentSha256, null),
                    Approver(run, approver, "b5-approve-role-lost"), default));
                Assert.Equal((409, InventoryOpeningBatchCodesV1.Stale), (stale.Status, stale.Code));
                Assert.Equal([(4, "ownerPartyCode", InventoryOpeningBatchCodesV1.OwnerRoleMissing)],
                    stale.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            }

            await using var decider = BatchService(run, approver, codes);
            var decided = await decider.Service.DecideAsync(submitted.View.BatchId,
                new DecideInventoryOpeningBatchV1(true, submitted.View.Version, preview.ContentSha256, null),
                Approver(run, approver, "b5-approve"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, 3), (decided.Result.Batch.Status, decided.Result.Batch.AppliedPieces));
        }

        // Two counts: the company's own (two labels, with their pieces) and the owner's (one label, owner = the Cari).
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCounts WHERE LocationId = @l", ("@l", location)));
        Assert.Equal("1200.500|12|1;600.000|6|1;300.000||2", await run.ScalarAsync<string>("""
            SELECT STRING_AGG(CONCAT(b.QuantityKg, '|', b.PieceCount, '|', b.OwnerKind), ';') WITHIN GROUP (ORDER BY b.QuantityKg DESC)
            FROM inventory.Balances b JOIN inventory.Labels l ON l.Id = b.LabelId
            WHERE l.Code IN ('SYN-B5-1', 'TMP-0001', 'SYN-B5-3')
            """));
        Assert.Equal(1, await run.ScalarAsync<int>(
            "SELECT COUNT(*) FROM inventory.Balances b JOIN inventory.Labels l ON l.Id = b.LabelId WHERE l.Code = 'SYN-B5-3' AND b.OwnerId = @o",
            ("@o", ownerParty)));
        Assert.Equal(2, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningCountLines WHERE PieceCount IS NOT NULL"));
        // The counter's facts stay on the batch lines: the Mikro comparison code, the theoretical flag with its note, the owner.
        Assert.Equal("1|MIKRO-HEA200|12|0|||;2|MIKRO-HEA200|6|1||Tartilmadi; teorik kg|;3|MIKRO-FASON||0|" + ownerAccount.ToString("D").ToUpperInvariant() + "|Fason emanet|",
            await run.ScalarAsync<string>("""
                SELECT STRING_AGG(CONCAT(LineNumber - 1, '|', MikroStockCode, '|', PieceCount, '|', CAST(TheoreticalWeight AS int), '|',
                    CONVERT(varchar(36), OwnerCompanyAccountId), '|', Note, '|'), ';') WITHIN GROUP (ORDER BY LineNumber)
                FROM inventory.OpeningBatchLines WHERE SourceSystem = 'SAYIM'
                """));

        // B5 migration: Down refuses (52552) while a count line or batch line carries these facts.
        var guard = Assert.IsType<SqlOperation>(new AddOpeningCountPiecesAndBatchFacts().DownOperations[0]).Sql;
        var refusedDown = await Assert.ThrowsAsync<SqlException>(() => run.ExecuteAsync(guard));
        Assert.Equal(52552, refusedDown.Number);
    }

    /// <summary>AG-020 (KIM-D66, KIM-D128): a file line of a family counted in pieces needs its count; another family does not.</summary>
    [SqlServerFact]
    public async Task Opening_batch_asks_for_the_pieces_of_a_family_counted_in_pieces()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-BORU", Product), ("SYN-SAC", OtherProduct));
        await using var scope = BatchService(run, run.Actor, codes, batchProducts: new Products { Counted = Product });

        var preview = await scope.Service.PreviewAsync("SYN-adet.csv", Encoding.UTF8.GetBytes(
            string.Join(',', InventoryOpeningBatchFormatV1.Columns.SkipLast(1)) + "\n"
            + $"SAYIM,P-1,{locationCode},SYN-BORU-1,SYN-BORU,MIKRO-1,,,100,,Weighed,,\n"
            + $"SAYIM,P-2,{locationCode},SYN-BORU-2,SYN-BORU,MIKRO-1,,,100,10,Weighed,,\n"
            + $"SAYIM,P-3,{locationCode},SYN-BORU-3,SYN-BORU,MIKRO-1,,,100,0,Weighed,,\n"
            + $"SAYIM,P-4,{locationCode},SYN-SAC-1,SYN-SAC,MIKRO-1,,,20,,Weighed,,\n"), CountedOn, default);

        Assert.Equal([(2, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountRequired),
                (4, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountInvalid)],
            preview.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
    }

    /// <summary>
    /// AG-020 (KIM-D66, KIM-D128): the preview names every line of a family counted in pieces whose count is empty, each by its
    /// file line, and only those; a kilogram-only family needs no count. The corrected file (1200 kg with 100 pieces next to a
    /// kilogram-only line) previews clean, is approved by another person and records both pieces as written. SENTETIK codes only.
    /// </summary>
    [SqlServerFact]
    public async Task Opening_batch_preview_names_each_line_missing_its_pieces_and_records_1200_kg_with_100_pieces()
    {
        await using var run = await Run.StartAsync();
        var location = await run.LocationOfAsync(CompanyA);
        var locationCode = await run.ScalarAsync<string>("SELECT Code FROM organization.Locations WHERE Id = @id", ("@id", location));
        var codes = new BatchCodes(locationCode, location, ("SYN-BORU", Product), ("SYN-SAC", OtherProduct));
        var header = string.Join(',', InventoryOpeningBatchFormatV1.Columns.SkipLast(1)) + "\n";
        var products = new Products { Counted = Product };

        await using (var scope = BatchService(run, run.Actor, codes, coreProducts: products, batchProducts: products))
        {
            var missing = await scope.Service.PreviewAsync("SYN-adet-eksik.csv", Encoding.UTF8.GetBytes(header
                + $"SAYIM,Q-1,{locationCode},SYN-BORU-Q1,SYN-BORU,MIKRO-1,,,1200,,Weighed,,\n"
                + $"SAYIM,Q-2,{locationCode},SYN-BORU-Q2,SYN-BORU,MIKRO-1,,,1200,100,Weighed,,\n"
                + $"SAYIM,Q-3,{locationCode},SYN-SAC-Q3,SYN-SAC,MIKRO-2,,,20,,Weighed,,\n"
                + $"SAYIM,Q-4,{locationCode},SYN-BORU-Q4,SYN-BORU,MIKRO-1,,,50,,Weighed,,\n"), CountedOn, default);

            // Lines 2 and 5 (the counted family without a count) are named; line 3 (1200 kg / 100) and line 4 (kg only) are not.
            Assert.Equal(4, missing.LineCount);
            Assert.Equal([(2, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountRequired),
                    (5, "pieceCount", InventoryOpeningBatchCodesV1.PieceCountRequired)],
                missing.Issues.Select(issue => (issue.LineNumber, issue.Field, issue.Code)));
            Assert.Equal(2, missing.Issues.Count(issue => issue.Code == InventoryOpeningBatchCodesV1.PieceCountRequired));
            Assert.Equal(0, await run.ScalarAsync<int>("SELECT COUNT(*) FROM inventory.OpeningBatches"));
        }

        var file = Encoding.UTF8.GetBytes(header
            + $"SAYIM,R-1,{locationCode},SYN-BORU-R1,SYN-BORU,MIKRO-1,,,1200,100,Weighed,,\n"
            + $"SAYIM,R-2,{locationCode},SYN-SAC-R2,SYN-SAC,MIKRO-2,,,20,,Weighed,,\n");
        var approver = Guid.NewGuid();
        InventoryOpeningBatchPreviewV1 preview;
        InventoryOpeningBatchSubmitResultV1 submitted;
        await using (var scope = BatchService(run, run.Actor, codes, coreProducts: products, batchProducts: products))
        {
            preview = await scope.Service.PreviewAsync("SYN-adet.csv", file, CountedOn, default);
            Assert.Empty(preview.Issues);
            Assert.Equal(2, preview.LineCount);
            submitted = await scope.Service.SubmitAsync("SYN-adet.csv", file, CountedOn, preview.ContentSha256,
                Metadata(run, "adet-submit", "corr-adet-submit"), default);
        }

        await using (var decider = BatchService(run, approver, codes, coreProducts: products, batchProducts: products))
        {
            var decided = await decider.Service.DecideAsync(submitted.View.BatchId,
                new DecideInventoryOpeningBatchV1(true, submitted.View.Version, preview.ContentSha256, null),
                Approver(run, approver, "adet-approve"), default);
            Assert.Equal((InventoryOpeningBatchStatusesV1.Approved, 2), (decided.Result.Batch.Status, decided.Result.Batch.AppliedPieces));
        }

        Assert.Equal("SYN-BORU-R1|1200.000|100;SYN-SAC-R2|20.000|", await run.ScalarAsync<string>("""
            SELECT STRING_AGG(CONCAT(l.Code, '|', b.QuantityKg, '|', b.PieceCount), ';') WITHIN GROUP (ORDER BY l.Code)
            FROM inventory.Balances b JOIN inventory.Labels l ON l.CompanyId = b.CompanyId AND l.Id = b.LabelId
            WHERE l.Code IN (N'SYN-BORU-R1', N'SYN-SAC-R2')
            """));
    }

    /// <summary>Files prepared before the cost class column existed (URT-D128); they still load.</summary>
    private static byte[] Csv(string locationCode, params (string System, string Source, string Label, string Product, string Kg)[] lines) =>
        Encoding.UTF8.GetBytes(string.Join(',', InventoryOpeningBatchFormatV1.Columns.SkipLast(1)) + "\n"
            + string.Concat(lines.Select(line => $"{line.System},{line.Source},{locationCode},{line.Label},{line.Product},MIKRO-1,,,{line.Kg},,Weighed,,\n")));

    /// <summary>
    /// The batch service over real SQL. <paramref name="batchLocations"/> is the location port the approval's re-validation reads;
    /// <paramref name="coreProducts"/> and <paramref name="coreLocations"/> are the ports the opening-count core reads while
    /// applying (so a race after the re-validation can be shown); <paramref name="company"/> is the request company (A);
    /// <paramref name="interceptor"/> joins the store's DbContext (a race at a save).
    /// </summary>
    private static BatchScope BatchService(Run run, Guid actor, BatchCodes codes, IInventoryLocationStatusPort? batchLocations = null,
        IInventoryProductStockPort? coreProducts = null, IInventoryLocationStatusPort? coreLocations = null, Guid? company = null,
        IInterceptor? interceptor = null, IInventoryOpeningOwnerAccountPortV1? ownerAccounts = null,
        Microsoft.Extensions.Options.IOptions<InventoryOpeningCountOptions>? singleEntry = null,
        IInventoryOpeningPeriodReaderV1? openingPeriod = null, IInventoryOpeningPeriodReaderV1? corePeriod = null,
        IInventoryProductStockPort? batchProducts = null)
    {
        openingPeriod ??= new OpeningPeriod();
        var companyId = company ?? CompanyA;
        var store = interceptor is null ? run.Store(companyId) : run.Store(companyId, interceptor);
        var context = new CompanyContext();
        context.Set(companyId);
        var user = new FixedCurrentUser(actor, companyId);
        var authority = new BatchAuthority();
        var active = new Locations((codes.LocationId, InventoryLocationStatus.Active));
        var counts = new InventoryOpeningCommandService(store.DbContext, store.Store, coreLocations ?? active,
            coreProducts ?? new Products(), context, user, authority, TimeProvider.System, ownerAccounts ?? new OwnerAccounts(),
            singleEntry, corePeriod ?? openingPeriod);
        return new BatchScope(store, counts, new InventoryOpeningBatchService(store.Store, counts, codes, batchLocations ?? active,
            batchProducts ?? new Products(),
            context, user, authority, ownerAccounts ?? new OwnerAccounts(), openingPeriod));
    }

    private sealed class BatchScope(StoreScope store, InventoryOpeningCommandService counts, InventoryOpeningBatchService service) : IAsyncDisposable
    {
        public InventoryOpeningBatchService Service => service;

        public InventoryOpeningCommandService Counts => counts;

        public StoreScope Store => store;

        public ValueTask DisposeAsync() => store.DisposeAsync();
    }

    /// <summary>Both opening names granted company-wide; any other name is a test fault.</summary>
    private sealed class BatchAuthority : IErpAuthorityRevalidationService
    {
        public Task<PermissionScope> RevalidatePermissionScopeAsync(string permission, Guid companyId, CancellationToken cancellationToken = default)
        {
            Assert.Contains(permission, new[] { InventoryPermissionManifestV1.OpeningStockRecord, InventoryPermissionManifestV1.OpeningStockApprove });
            return Task.FromResult(new PermissionScope(true, true, new HashSet<string>(StringComparer.Ordinal) { "SYNTHETIC-OPENING" },
                new HashSet<Guid>(), new HashSet<Guid>(), new HashSet<Guid>()));
        }
    }

    /// <summary>
    /// The test's own code resolution: one active internal location, the named ERP product codes at version "1" and the
    /// owner Cari codes of <see cref="Owners"/>.
    /// </summary>
    private sealed class BatchCodes(string locationCode, Guid locationId, params (string Code, Guid Product)[] products) : IInventoryOpeningCodeResolutionPortV1
    {
        public Guid LocationId => locationId;

        public List<InventoryOpeningOwnerCodeV1> Owners { get; } = [];

        public Task<IReadOnlyList<InventoryOpeningOwnerCodeV1>> ResolveOwnersAsync(IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InventoryOpeningOwnerCodeV1>>([.. Owners.Where(owner => codes.Contains(owner.Code))]);

        public Task<IReadOnlyList<InventoryOpeningLocationCodeV1>> ResolveLocationsAsync(Guid companyId, IReadOnlyCollection<string> codes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InventoryOpeningLocationCodeV1>>(codes.Contains(locationCode, StringComparer.OrdinalIgnoreCase)
                ? [new InventoryOpeningLocationCodeV1(locationCode, locationId, true, false)] : []);

        public Task<IReadOnlyList<InventoryOpeningProductCodeV1>> ResolveProductsAsync(IReadOnlyCollection<string> productCodes,
            CancellationToken cancellationToken) =>
            Task.FromResult<IReadOnlyList<InventoryOpeningProductCodeV1>>([.. products.Where(product => productCodes.Contains(product.Code))
                .Select(product => new InventoryOpeningProductCodeV1(product.Code, product.Product, "1"))]);
    }
}
