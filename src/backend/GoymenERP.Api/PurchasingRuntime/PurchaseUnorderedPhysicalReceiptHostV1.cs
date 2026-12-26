using System.Data;
using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Inventory.Application;
using GoymenERP.Modules.Inventory.Domain.Stock;
using GoymenERP.Modules.Inventory.Infrastructure.Persistence;
using GoymenERP.Modules.Organization.Application.Contracts;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Product.Application;
using GoymenERP.Modules.Product.Application.Contracts;
using GoymenERP.Modules.Purchasing.Infrastructure.Persistence;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Api.PurchasingRuntime;

/// <summary>One native Purchasing occurrence claim plus Inventory's receipt in the same transaction.
/// No order, valuation, invoice, payable, permission grant or payment is manufactured.</summary>
public sealed class PurchaseUnorderedPhysicalReceiptHostV1(PurchasingDbContext db, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, ICorrelationContext correlation,
    PurchaseUnorderedPhysicalReceiptStoreV1 owner, IPurchaseUnorderedAcceptancePrerequisitesV1 prerequisites,
    ISettingsPrerequisiteProvider settings, IOrganizationLocationStatusReaderV1 locations,
    IOrganizationLocationCandidatesV1 locationCandidates, IAuditTransactionWriterV1 auditWriter, TimeProvider clock,
    IProductUnorderedAcceptanceSelectionV1? productOwner = null, IPurchasingRecordGateV1? records = null)
    : IPurchaseUnorderedPhysicalReceiptServiceV1
{
    public async Task<PurchaseUnorderedPhysicalReceiptOptionsV1> GetOptionsAsync(Guid acceptanceId, Guid acceptanceLineId,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await records.RequireVisibleAsync(PurchasingRecordKindV1.UnorderedAcceptance, scope.Company, scope.Actor, acceptanceId, cancellationToken);
        var answer = await GetOptionsCoreAsync(scope, acceptanceId, acceptanceLineId, cancellationToken);
        await Fence(scope, cancellationToken);
        return answer;
    }

    private async Task<PurchaseUnorderedPhysicalReceiptOptionsV1> GetOptionsCoreAsync(Scope scope,
        Guid acceptanceId, Guid acceptanceLineId, CancellationToken cancellationToken)
    {
        CheckEntry();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var record = await owner.ReadOccurrenceAsync(scope.Company, acceptanceId, acceptanceLineId, cancellationToken);
            await Fence(scope, cancellationToken);
            EnsureSource(record);
            var existing = await owner.ReadExistingAsync(scope.Company, acceptanceId, acceptanceLineId, cancellationToken);
            await Fence(scope, cancellationToken);
            if (existing is not null)
            {
                if (System.Text.Json.JsonSerializer.Serialize(existing.Occurrence, PurchasingJson.Options)
                    != System.Text.Json.JsonSerializer.Serialize(record, PurchasingJson.Options)) throw Failure(503);
                await transaction.CommitAsync(cancellationToken);
                return new(record!, [], false, ExistingReceipt: existing);
            }
            var proof = await ReadBaseProof(record!, scope, cancellationToken);
            var candidates = await locationCandidates.SearchAsync(scope.Company, new(null, 100), cancellationToken);
            await Fence(scope, cancellationToken);
            var options = new PurchaseUnorderedPhysicalReceiptOptionsV1(record!, candidates.Items.Select(x =>
                new PurchaseReceiptLocationV1(x.LocationId, x.LocationCode, x.LocationName, x.SiteName)).ToArray(), candidates.SearchWindowFull, proof is null ? null
                : new(proof.UnitId, proof.UnitProfileId, proof.UnitProfileVersion, proof.QuantityScale));
            await transaction.CommitAsync(cancellationToken);
            return options;
        }
        catch (Exception error) when (error is not (OperationCanceledException or PurchasingServiceException)) { throw Failure(503); }
        finally { db.ChangeTracker.Clear(); }
    }

    public async Task<PurchaseUnorderedPhysicalReceiptWriteV1> RecordAsync(Guid acceptanceId, Guid acceptanceLineId,
        RecordPurchaseUnorderedPhysicalReceiptV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await records.RequireVisibleAsync(PurchasingRecordKindV1.UnorderedAcceptance, scope.Company, scope.Actor, acceptanceId, cancellationToken);
        var answer = await RecordCoreAsync(scope, acceptanceId, acceptanceLineId, request, metadata, cancellationToken);
        await Fence(scope, cancellationToken);
        return answer;
    }

    private async Task<PurchaseUnorderedPhysicalReceiptWriteV1> RecordCoreAsync(Scope scope,
        Guid acceptanceId, Guid acceptanceLineId, RecordPurchaseUnorderedPhysicalReceiptV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        if (acceptanceId == Guid.Empty || acceptanceLineId == Guid.Empty || !PurchaseUnorderedPhysicalReceiptContractV1.Valid(request)
            || metadata is null || string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Length > 128
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || metadata.CorrelationId.Length > 128) throw Failure(400);
        var envelope = new PurchasingWriteEnvelope(scope.Actor, PurchasingPermissionManifestV1.GoodsReceiptsRecord,
            scope.Roles, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey, correlation.SourceChannel,
            correlation.ClientIpAddress, correlation.UserAgent);
        CheckEntry();
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var committing = false;
        try
        {
            await using var inventory = await InventoryGoodsReceiptParticipant.EnlistAsync(db.Database.GetDbConnection(),
                transaction.GetDbTransaction(), scope.Company, settings, cancellationToken, clock);
            var original = await owner.ReadReplayAsync(scope.Company, acceptanceId, acceptanceLineId, request, envelope, cancellationToken);
            await Fence(scope, cancellationToken);
            if (original is not null)
            {
                // Original owner and Inventory receipts precede all mutable supplier/product/profile/location reads.
                var stock = await inventory.ReadUnorderedReplayAsync(request.ReceiptId, InventoryMetadata(envelope), cancellationToken);
                await Fence(scope, cancellationToken);
                if (stock is null || !SameStock(original.Record.Stock, stock.OriginalResult)
                    || !SamePhysical(request, stock.OriginalRequest)) throw Failure(503);
                committing = true;
                await transaction.CommitAsync(cancellationToken);
                return original;
            }
            var occurrence = await owner.ReadOccurrenceAsync(scope.Company, acceptanceId, acceptanceLineId, cancellationToken);
            await Fence(scope, cancellationToken);
            EnsureSource(occurrence);
            var source = occurrence!.Source;
            if (source.Version.ToString(CultureInfo.InvariantCulture) != request.ExpectedAcceptanceVersion) throw Failure(409);
            await prerequisites.ValidateOccurrenceAsync(scope.Company,
                new(PurchaseUnorderedAcceptanceOwnerContractV1.Request(occurrence), occurrence.Declaration!.BusinessDate, occurrence.Declaration.Reason),
                token => Fence(scope, token), cancellationToken);
            await Fence(scope, cancellationToken);
            var baseProof = request.BaseQuantity is null ? null : await ReadBaseProof(occurrence, scope, cancellationToken);
            if (request.BaseQuantity is not null && (baseProof is null || request.BaseQuantity != source.AcceptedQuantity)) throw Failure(422);
            var location = await locations.ReadAsync(scope.Company, request.LocationId, cancellationToken);
            await Fence(scope, cancellationToken);
            if (location is not { IsActive: true, IsExternal: false } || location.LocationId != request.LocationId) throw Failure(404);
            var physical = StockRequest(occurrence, request);
            var result = await inventory.StageAsync(physical, InventoryMetadata(envelope), cancellationToken);
            await Fence(scope, cancellationToken);
            if (result.IsReplay || !SamePhysical(request, physical)) throw Failure(409);
            if (baseProof is not null && await ReadBaseProof(occurrence, scope, cancellationToken) != baseProof) throw Failure(409);
            var answer = await owner.StageAsync(occurrence, request, StockResult(result), envelope,
                token => Fence(scope, token), cancellationToken);
            await Fence(scope, cancellationToken);
            committing = true;
            await transaction.CommitAsync(cancellationToken);
            return answer;
        }
        catch (InventoryGoodsReceiptException error) { throw Failure(error.Status); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 or 1205 }) { throw Failure(409); }
        catch (SqlException error) when (error.Number == 1205) { throw Failure(409); }
        // EF's non-retrying execution strategy wraps the same deadlock victim (statement start or save); it stays the lost race, not 503.
        catch (InvalidOperationException error) when (error is InvalidOperationException { InnerException: SqlException { Number: 1205 } }
            || error is InvalidOperationException { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } })
        { throw Failure(409); }
        catch (Exception error) when (error is not (OperationCanceledException or PurchasingServiceException)) { throw Failure(503); }
        finally
        {
            // A failed/unknown commit is never a signal to retry the mutation automatically. The original key is retained by the caller.
            if (!committing) { try { await transaction.RollbackAsync(CancellationToken.None); } catch (Exception) { /* SQL may already have rolled back a deadlock. */ } }
            db.ChangeTracker.Clear();
            auditWriter.DiscardPending();
        }
    }

    private static void EnsureSource(PurchaseUnorderedAcceptanceRecordV1? record)
    {
        if (record is null) throw Failure(404);
        if (!PurchaseUnorderedAcceptanceOwnerContractV1.Valid(record) || record.Source.Subject is not PurchaseUnorderedGoodsSubjectV1
            || record.Declaration is not { BusinessDate: var day } || day == default) throw Failure(422);
    }
    internal static InventoryUnorderedGoodsReceiptRequestV2 StockRequest(PurchaseUnorderedAcceptanceRecordV1 occurrence,
        RecordPurchaseUnorderedPhysicalReceiptV1 request)
    {
        PurchaseReceiptCostClassCarrier.RequireNone(request.CostClass);
        var source = occurrence.Source; var goods = (PurchaseUnorderedGoodsSubjectV1)source.Subject;
        var frozen = new InventoryUnorderedAcceptanceReceiptSourceV2(source.CompanyId, source.AcceptanceId, source.AcceptanceLineId,
            source.Version.ToString(CultureInfo.InvariantCulture), goods.ProductId, goods.ProductVersion, source.UnitId,
            occurrence.UnitProfile.ProfileId, occurrence.UnitProfile.Version, source.AcceptedQuantity, source.OccurredAtUtc,
            occurrence.Declaration!.BusinessDate);
        // Same accepted new-receipt policy as the native PO path. These are server facts, never caller-selectable bypasses.
        return new(request.ReceiptId, frozen, request.LotId, request.LabelId, request.LabelCode, request.HeatNumber, request.CoilNumber,
            [], StockPartyKind.Company, source.CompanyId, StockPartyKind.Company, source.CompanyId, request.LocationId,
            Enum.Parse<BlockState>(PurchaseGoodsReceiptApiV1.InitialBlock), request.MovementId, request.MeasuredQuantityKg, request.PieceCount,
            request.BaseQuantity is null ? null : decimal.Parse(request.BaseQuantity, CultureInfo.InvariantCulture));
    }
    internal static PurchaseUnorderedPhysicalStockResultV1 StockResult(InventoryUnorderedGoodsReceiptResultV2 result)
    {
        var source = result.Source;
        if ((result.QuantityKg is null) == (result.BaseQuantity is null)) throw Failure(503);
        return new(source.CompanyId, result.ReceiptId, source.AcceptanceId, source.AcceptanceLineId, source.ExpectedAcceptanceVersion,
            source.ProductId, source.ExpectedProductVersion, source.UnitId, source.UnitProfileId, source.UnitProfileVersion,
            source.AcceptedQuantity, source.BusinessDate, source.OccurredAtUtc, result.LotId, result.LabelId, result.LabelVersion,
            result.MovementId, result.QuantityKg, result.PieceCount, result.OriginalCorrelationId,
            result.BaseQuantity?.ToString("0.############################", CultureInfo.InvariantCulture));
    }
    private static bool SameStock(PurchaseUnorderedPhysicalStockResultV1 stored, InventoryUnorderedGoodsReceiptResultV2 current) =>
        stored == StockResult(current);
    private static bool SamePhysical(RecordPurchaseUnorderedPhysicalReceiptV1 request, InventoryUnorderedGoodsReceiptRequestV2 original) =>
        request.ReceiptId == original.ReceiptId && request.ExpectedAcceptanceVersion == original.Source.ExpectedAcceptanceVersion
        && request.LotId == original.LotId && request.LabelId == original.LabelId && request.LabelCode == original.LabelCode
        && request.HeatNumber == original.HeatNumber && request.CoilNumber == original.CoilNumber && request.LocationId == original.LocationId
        && request.MovementId == original.MovementId && request.MeasuredQuantityKg == original.QuantityKg && request.PieceCount == original.PieceCount
        && (request.BaseQuantity is null ? original.BaseQuantity is null
            : original.BaseQuantity == decimal.Parse(request.BaseQuantity, CultureInfo.InvariantCulture)) && original.OwnerKind == StockPartyKind.Company && original.OwnerId == original.Source.CompanyId
        && original.CustodianKind == StockPartyKind.Company && original.CustodianId == original.Source.CompanyId;

    private async Task<ProductStockSnapshotV2?> ReadBaseProof(PurchaseUnorderedAcceptanceRecordV1 occurrence, Scope scope, CancellationToken token)
    {
        if (productOwner is null) return null;
        var goods = (PurchaseUnorderedGoodsSubjectV1)occurrence.Source.Subject;
        ProductStockEligibilityV2 answer;
        try { answer = await productOwner.EvaluateBaseUnitAsync(new(goods.ProductId, goods.ProductVersion, occurrence.Declaration!.BusinessDate), token); }
        catch (ProductOperationException error) { await Fence(scope, token); throw Failure(error.StatusCode); }
        await Fence(scope, token);
        if (answer is null || answer.Errors is null) throw Failure(503);
        if (answer.Snapshot is null)
        {
            if (answer.Errors.Count == 1 && answer.Errors[0].Field == "productId" && answer.Errors[0].Code == "base_unit_family_unsupported") return null;
            throw Failure(503);
        }
        var proof = answer.Snapshot;
        if (answer.Errors.Count != 0 || proof.CompanyId != scope.Company || proof.ProductId != goods.ProductId || proof.ProductVersion != goods.ProductVersion
            || proof.Category != ProductStockCategoryV2.StockableNonSteelMaterial || proof.FamilyRuleSet != ProductFamilyRuleSetsV2.StockableNonSteel
            || proof.FamilyId == Guid.Empty || string.IsNullOrWhiteSpace(proof.FamilySourceRef) || proof.TemplateId == Guid.Empty || string.IsNullOrWhiteSpace(proof.TemplateVersion)
            || proof.UnitId != occurrence.Source.UnitId || proof.UnitProfileId != occurrence.UnitProfile.ProfileId
            || proof.UnitProfileVersion != occurrence.UnitProfile.Version || proof.QuantityScale is < 0 or > 28
            || proof.EffectiveOn != occurrence.Declaration!.BusinessDate) throw Failure(503);
        return proof;
    }

    private void CheckEntry()
    {
        if (!db.Database.IsRelational() || System.Transactions.Transaction.Current is not null || db.Database.CurrentTransaction is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Failure(503);
    }
    private async Task<Scope> RequireAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || string.IsNullOrWhiteSpace(user.UserId)) throw Failure(401);
        if (!company.IsResolved) throw Failure(403);
        var id = company.CompanyId; var actor = user.UserId;
        if (!SameContext(id, actor)) throw Failure(403);
        var grant = await authority.RevalidatePermissionScopeAsync(PurchasingPermissionManifestV1.GoodsReceiptsRecord, id, token);
        token.ThrowIfCancellationRequested();
        if (!grant.IsGranted || !grant.IsCompanyWide || !SameContext(id, actor)) throw Failure(403);
        return new(id, actor, grant.RoleCodes.Order(StringComparer.Ordinal).ToArray());
    }
    private async Task Fence(Scope scope, CancellationToken token)
    {
        var fresh = await RequireAsync(token);
        if (fresh.Company != scope.Company || fresh.Actor != scope.Actor) throw Failure(403);
    }
    private bool SameContext(Guid id, string actor) => id != Guid.Empty && company.IsResolved && company.CompanyId == id
        && user.IsAuthenticated && user.UserId == actor && user.CanAccessCompany(id);
    private sealed record Scope(Guid Company, string Actor, IReadOnlyCollection<string> Roles);
    private static InventoryCommandMetadata InventoryMetadata(PurchasingWriteEnvelope envelope) => new(envelope.ActorId,
        envelope.PermissionCode, envelope.RoleCodes, envelope.CorrelationId, envelope.CausationId, envelope.IdempotencyKey,
        envelope.SourceChannel, envelope.ClientIpAddress, envelope.UserAgent);
    private static PurchasingServiceException Failure(int status) => new(status is 400 or 401 or 403 or 404 or 409 or 422 ? status : 503,
        status == 400 || status == 422 ? "validation_failed" : status == 401 ? "unauthenticated" : status == 403 ? "forbidden"
        : status == 404 ? "not_found" : status == 409 ? PurchasingProblemCodesV1.ConcurrentChange : "service_unavailable");
}
