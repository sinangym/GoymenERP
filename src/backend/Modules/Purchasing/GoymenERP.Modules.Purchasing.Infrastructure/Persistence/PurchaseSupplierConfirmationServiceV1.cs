using System.Data;
using System.Globalization;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Orders;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>ALS-D13 optional human evidence. It never approves an order or changes its economic state.</summary>
public sealed class PurchaseSupplierConfirmationServiceV1(PurchasingDbContext db, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, ICorrelationContext correlation,
    IPurchaseSupplierConfirmationProofV1 proof, IAuditEventCollector audit, IAuditTransactionWriterV1 auditWriter,
    TimeProvider clock) : IPurchaseSupplierConfirmationServiceV1
{
    /// <summary>AG-006: a confirmation is seen with its order; the composition root binds the same name as the order service.</summary>
    internal string? RecordsAllReadPermission { get; init; } = PurchasingServiceBindings.ProposedRecordsAllRead;

    public async Task<PurchaseSupplierConfirmationWriteV1> RecordAsync(Guid orderId,
        RecordPurchaseSupplierConfirmationV1 request, PurchasingCommandMetadata metadata, CancellationToken token = default)
    {
        if (request is null) throw Fail(400);
        var scope = await Require(request.Draft is not null, token);
        Validate(orderId, request.ExpectedOrderVersion, request.Document);
        await RequireVisibleOrder(scope, orderId, token);
        if (request.ConfirmationId == Guid.Empty || metadata is null || !Text(metadata.IdempotencyKey) || !Text(metadata.CorrelationId)) throw Fail(400);
        Clean();
        return await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(
            () => RecordCore(scope, orderId, request, metadata, token), t => Fence(scope, t), token);
    }
    private async Task<PurchaseSupplierConfirmationWriteV1> RecordCore(Scope scope, Guid orderId,
        RecordPurchaseSupplierConfirmationV1 request, PurchasingCommandMetadata metadata, CancellationToken token)
    {
        var key = Hash(metadata.IdempotencyKey);
        var requestHash = Hash(JsonSerializer.Serialize(new { orderId, request }, PurchasingJson.Options));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        var committing = false; var deadlock = false;
        try
        {
            var rows = db.Set<PurchaseSupplierConfirmationRow>();
            var previous = await rows.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == scope.Company && x.KeyHash == key, token);
            await Fence(scope, token);
            if (previous is not null)
            {
                if (previous.ActorId != scope.Actor || previous.OrderId != orderId || previous.Id != request.ConfirmationId || previous.RequestHash != requestHash) throw Fail(409);
                var retained = Restore(previous);
                committing = true; await tx.CommitAsync(token);
                return new PurchaseSupplierConfirmationWriteV1(retained, true, previous.CorrelationId);
            }
            var order = await Order(scope, orderId, request.ExpectedOrderVersion, token);
            var source = await Proof(scope, orderId, request.Document, request.Draft, token);
            var record = new PurchaseSupplierConfirmation(request.ConfirmationId, scope.Company, order.Id, order.Version,
                order.SupplierPartyId, source.DocumentId, source.VersionNo, source.Sha256, source.AnswerId, source.AnswerSha256,
                scope.Actor, clock.GetUtcNow());
            if (!record.IsValid()) throw Fail(503);
            var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
            rows.Add(new PurchaseSupplierConfirmationRow { CompanyId = scope.Company, Id = record.Id, OrderId = orderId, OrderVersion = order.Version,
                RecordJson = json, RecordHash = Hash(json), KeyHash = key, RequestHash = requestHash, ActorId = scope.Actor, CorrelationId = metadata.CorrelationId });
            await Fence(scope, token); await db.SaveChangesAsync(token); await Fence(scope, token);
            audit.Enqueue(new AuditEventDraft(scope.Company, PurchaseSupplierConfirmationV1.Command,
                "Purchasing.SupplierConfirmation", record.Id.ToString("D"), "Recorded", 0, 1,
                AuditActorTypes.User, scope.Actor, PurchaseSupplierConfirmationV1.Permission, scope.Roles, "{}", json,
                "Tedarikçi sipariş teyidi kaydedildi", null, AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress,
                correlation.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            await auditWriter.WritePendingAsync(tx.GetDbTransaction(), token); await Fence(scope, token);
            if (auditWriter.HasPendingDrafts) throw Fail(503);
            committing = true; await tx.CommitAsync(token);
            return new PurchaseSupplierConfirmationWriteV1(record, false, metadata.CorrelationId);
        }
        // A deadlock victim in any of its four shapes (EF's execution strategy may wrap it) is the lost race (module classifier).
        catch (Exception error) when (PurchasingStore.MixedDeadlock(error)) { deadlock = true; throw Fail(409); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { throw Fail(409); }
        finally
        {
            try { if (!committing && !(deadlock && tx.GetDbTransaction() is SqlTransaction { Connection: null })) await tx.RollbackAsync(CancellationToken.None); }
            finally { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); }
        }
    }
    public async Task<PurchaseSupplierConfirmationProofV1> PreviewAsync(Guid orderId, string expectedOrderVersion,
        PurchaseSupplierConfirmationDocumentV1 document, PurchaseSupplierConfirmationDraftV1? draft, CancellationToken token = default)
    {
        var scope = await Require(draft is not null, token); Validate(orderId, expectedOrderVersion, document);
        await RequireVisibleOrder(scope, orderId, token); Clean();
        return await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(async () =>
        {
            await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
            _ = await Order(scope, orderId, expectedOrderVersion, token);
            var result = await Proof(scope, orderId, document, draft, token);
            await tx.CommitAsync(token); return result;
        }, t => Fence(scope, t), token);
    }
    public async Task<PurchaseSupplierConfirmationPageV1> ReadAsync(Guid orderId, int page = 0, CancellationToken token = default)
    {
        var scope = await Require(false, token);
        if (orderId == Guid.Empty || page is < 0 or > int.MaxValue / 20) throw Fail(400);
        await RequireVisibleOrder(scope, orderId, token);
        Clean();
        var rows = await db.Set<PurchaseSupplierConfirmationRow>().AsNoTracking().Where(x => x.CompanyId == scope.Company && x.OrderId == orderId)
            .OrderBy(x => x.OrderVersion).ThenBy(x => x.Id).Skip(page * 20).Take(21).ToArrayAsync(token);
        var result = new PurchaseSupplierConfirmationPageV1(rows.Take(20).Select(Restore).ToArray(), rows.Length > 20);
        await Fence(scope, token); return result;
    }
    /// <summary>AG-006 / ROL-D60: a hidden order is answered like a missing one, before the key's stored answer is read.</summary>
    private async Task RequireVisibleOrder(Scope scope, Guid orderId, CancellationToken token)
    {
        var visibility = await RecordVisibilityV1.MeasureAsync(authority, RecordsAllReadPermission, scope.Company, scope.Actor, token);
        if (visibility.Kind != RecordVisibilityKindV1.All)
        {
            var seen = await db.Orders.AsNoTracking().VisibleTo(visibility).AnyAsync(x => x.CompanyId == scope.Company && x.Id == orderId, token);
            await Fence(scope, token);
            if (!seen) throw Fail(404);
        }
    }
    private async Task<PurchaseOrderRow> Order(Scope scope, Guid orderId, string version, CancellationToken token)
    {
        var order = await db.Orders.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == scope.Company && x.Id == orderId, token);
        await Fence(scope, token);
        if (order is null) throw Fail(404);
        if (order.Version.ToString(CultureInfo.InvariantCulture) != version) throw Fail(409);
        return order;
    }
    private async Task<PurchaseSupplierConfirmationProofV1> Proof(Scope scope, Guid orderId,
        PurchaseSupplierConfirmationDocumentV1 document, PurchaseSupplierConfirmationDraftV1? draft, CancellationToken token)
    {
        var source = await proof.ReadAsync(scope.Company, scope.Actor, orderId, document, draft, t => Fence(scope, t), token);
        await Fence(scope, token);
        if (source is null || source.CompanyId != scope.Company || source.OrderId != orderId || source.DocumentId != document.DocumentId
            || source.VersionNo != document.VersionNo || source.Sha256 != document.Sha256 || source.AnswerId != draft?.AnswerId
            || (draft is null ? source.AnswerSha256 is not null : !Digest(source.AnswerSha256))) throw Fail(409);
        return source;
    }
    internal static PurchaseSupplierConfirmation Restore(PurchaseSupplierConfirmationRow row)
    {
        if (row.RecordHash != Hash(row.RecordJson) || !Digest(row.KeyHash) || !Digest(row.RequestHash) || !Text(row.CorrelationId)) throw Fail(503);
        var record = JsonSerializer.Deserialize<PurchaseSupplierConfirmation>(row.RecordJson, PurchasingJson.Options) ?? throw Fail(503);
        if (!record.IsValid() || record.CompanyId != row.CompanyId || record.Id != row.Id || record.OrderId != row.OrderId
            || record.OrderVersion != row.OrderVersion || record.RecordedBy != row.ActorId) throw Fail(503);
        return record;
    }
    private void Clean()
    {
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Fail(503);
    }
    private async Task<Scope> Require(bool ai, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || !Text(user.UserId)) throw Fail(401);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw Fail(403);
        var id = company.CompanyId; var actor = user.UserId!;
        string[] permissions = ai ? [PurchaseSupplierConfirmationV1.Permission, ErpPermissions.DocumentsFilesRead,
            ErpPermissions.PurchasingOrdersRead, ErpPermissions.AiPanelUse, ErpPermissions.AiDocumentDraftsPrepare]
            : [PurchaseSupplierConfirmationV1.Permission, ErpPermissions.DocumentsFilesRead, ErpPermissions.PurchasingOrdersRead];
        var measured = await authority.RevalidatePermissionScopesAsync(permissions, id, token);
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || !company.IsResolved || company.CompanyId != id || user.UserId != actor || !user.CanAccessCompany(id)) throw Fail(403);
        if (measured is { IsDenied: true } && measured.CompanyId == id) throw Fail(403);
        if (measured is null || measured.IsDenied || measured.CompanyId != id || measured.ActorId != actor || measured.Snapshot is null
            || measured.Snapshot.PermissionScopes.Count != permissions.Length || permissions.Any(x => !measured.Snapshot.PermissionScopes.ContainsKey(x))) throw Fail(503);
        if (!measured.Snapshot.AllowedCompanyIds.Contains(id) || permissions.Any(x => measured.Snapshot.PermissionScopes[x] is not { IsGranted: true, IsCompanyWide: true })) throw Fail(403);
        return new Scope(id, actor, measured.Snapshot.PermissionScopes.Values.SelectMany(x => x.RoleCodes).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray(), ai);
    }
    private async Task Fence(Scope expected, CancellationToken token)
    { var current = await Require(expected.Ai, token); if (current.Company != expected.Company || current.Actor != expected.Actor) throw Fail(403); }
    private static void Validate(Guid id, string version, PurchaseSupplierConfirmationDocumentV1 document)
    {
        if (id == Guid.Empty || !long.TryParse(version, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) || parsed <= 0
            || parsed.ToString(CultureInfo.InvariantCulture) != version || document is null || document.DocumentId == Guid.Empty
            || document.VersionNo <= 0 || !Digest(document.Sha256)) throw Fail(400);
    }
    private static string Hash(string value) => PurchaseUnorderedPhysicalReceiptContractV1.Sha(value);
    private static bool Digest(string? value) => value is { Length: 64 } && value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');
    private static bool Text(string? value) => value is { Length: > 0 and <= 128 } && value == value.Trim() && !value.Any(char.IsControl);
    private sealed record Scope(Guid Company, string Actor, IReadOnlyList<string> Roles, bool Ai);
    private static PurchasingServiceException Fail(int status) => new PurchasingServiceException(status, status == 400 ? "validation_failed" : status == 401 ? "unauthorized"
        : status == 403 ? "forbidden" : status == 404 ? "not_found" : status == 409 ? "version_conflict" : "service_unavailable");
}
