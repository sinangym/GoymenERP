using System.Data;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Purchasing.Application;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>A single native review of genuine Purchasing records. It does not mark the invoice matched,
/// reserve its receipt share, approve payment, create debt or write Inventory. Missing model composition fails closed.</summary>
public sealed class PurchaseUnorderedCommercialReviewServiceV1(PurchasingDbContext db, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, ICorrelationContext correlation,
    PurchaseUnorderedPhysicalReceiptStoreV1 physicalOwner, IAuditEventCollector audit,
    IAuditTransactionWriterV1 auditWriter, TimeProvider clock, IPurchasingRecordGateV1? records = null) : IPurchaseUnorderedCommercialReviewServiceV1
{
    public async Task<PurchaseUnorderedCommercialReviewWriteV1> RecordAsync(RecordPurchaseUnorderedCommercialReviewV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await RequireVisibleAsync(scope, request is null ? null : (request.InvoiceId, request.AcceptanceId), cancellationToken);
        return await ReleaseAfterTransactionAsync(() => RecordCoreAsync(scope, request!, metadata, cancellationToken),
            token => Fence(scope, token), cancellationToken);
    }

    // Every core owns its transaction, including asynchronous disposal and cleanup.
    // Only a current grant after its last await releases invoice facts. For writes,
    // ADR-011 keeps the exact retained receipt for an authorized same-key replay.
    internal static async Task<T> ReleaseAfterTransactionAsync<T>(
        Func<Task<T>> persist,
        Func<CancellationToken, Task> requireStillAuthorized, CancellationToken cancellationToken)
    {
        var retained = await persist();
        await requireStillAuthorized(cancellationToken);
        return retained;
    }

    /// <summary>ROL-D60: the invoice and the receipt without an order that a review names are both the person's, or the person sees all.</summary>
    private async Task RequireVisibleAsync(Scope scope, (Guid InvoiceId, Guid? AcceptanceId)? named, CancellationToken token)
    {
        if (named is not { } subject) return; // Refused as malformed below.
        await records.RequireVisibleAsync(PurchasingRecordKindV1.IncomingInvoice, scope.Company, scope.Actor, subject.InvoiceId, token);
        if (subject.AcceptanceId is { } acceptanceId)
            await records.RequireVisibleAsync(PurchasingRecordKindV1.UnorderedAcceptance, scope.Company, scope.Actor, acceptanceId, token);
    }

    private async Task<PurchaseUnorderedCommercialReviewWriteV1> RecordCoreAsync(Scope scope,
        RecordPurchaseUnorderedCommercialReviewV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        if (!PurchaseUnorderedCommercialReviewContractV1.Valid(request) || metadata is null
            || !Text(metadata.IdempotencyKey) || !Text(metadata.CorrelationId)) throw Failure(400);
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Failure(503);
        var keyHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(metadata.IdempotencyKey);
        var requestHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(request, PurchasingJson.Options));
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        var committing = false;
        var knownDeadlock = false;
        try
        {
            var rows = db.Set<PurchaseUnorderedCommercialReviewRow>();
            var previous = await rows.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == scope.Company && x.KeyHash == keyHash, cancellationToken);
            await Fence(scope, cancellationToken);
            if (previous is not null)
            {
                if (previous.ActorId != scope.Actor || previous.RequestHash != requestHash || previous.ReviewId != request.ReviewId) throw Failure(409);
                var retained = Restore(previous);
                committing = true; await tx.CommitAsync(cancellationToken);
                return new(retained, true, previous.CorrelationId);
            }
            var facts = await ReadFactsAsync(scope, PurchaseUnorderedCommercialReviewContractV1.Subject(request), cancellationToken);
            var record = PurchaseUnorderedCommercialReviewRulesV1.Decide(facts, request, scope.Actor, clock.GetUtcNow());
            if (await rows.AsNoTracking().AnyAsync(x => x.CompanyId == scope.Company && (x.ReviewId == request.ReviewId
                || x.InvoiceId == facts.InvoiceId && x.InvoiceLineId == request.InvoiceLineId && x.InvoiceVersion == facts.InvoiceVersion
                    && x.AcceptanceId == request.AcceptanceId && x.AcceptanceLineId == request.AcceptanceLineId), cancellationToken)) throw Failure(409);
            await Fence(scope, cancellationToken);
            var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
            rows.Add(new() { CompanyId = scope.Company, ReviewId = request.ReviewId, InvoiceId = facts.InvoiceId, InvoiceLineId = request.InvoiceLineId,
                InvoiceVersion = facts.InvoiceVersion, AcceptanceId = request.AcceptanceId, AcceptanceLineId = request.AcceptanceLineId,
                AcceptanceVersion = facts.PhysicalReceipt.Occurrence.Source.Version, KeyHash = keyHash, RequestHash = requestHash,
                RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json), ActorId = scope.Actor,
                CorrelationId = metadata.CorrelationId });
            await db.SaveChangesAsync(cancellationToken);
            await Fence(scope, cancellationToken);
            audit.Enqueue(new AuditEventDraft(scope.Company, PurchaseUnorderedCommercialReviewContractV1.Command,
                "Purchasing.UnorderedCommercialReview", request.ReviewId.ToString("D"), request.Decision.ToString(), 0, 1,
                AuditActorTypes.User, scope.Actor, PurchaseUnorderedCommercialReviewContractV1.Permission, scope.Roles, "{}", json,
                request.Reason, null, AuditAiInvolvement.None, null, correlation.SourceChannel, correlation.ClientIpAddress,
                correlation.UserAgent, metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            await auditWriter.WritePendingAsync(tx.GetDbTransaction(), cancellationToken);
            await Fence(scope, cancellationToken);
            if (auditWriter.HasPendingDrafts) throw Failure(503);
            committing = true; await tx.CommitAsync(cancellationToken);
            return new(record, false, metadata.CorrelationId);
        }
        // A deadlock victim in any of its four shapes (EF's execution strategy may wrap it) is the lost race, not 503 (module classifier).
        catch (Exception error) when (PurchasingStore.MixedDeadlock(error)) { knownDeadlock = true; throw Failure(409); }
        catch (DbUpdateException error) when (error.InnerException is SqlException { Number: 2601 or 2627 }) { throw Failure(409); }
        catch (Exception error) when (error is not (OperationCanceledException or PurchasingServiceException)) { throw Failure(503); }
        finally
        {
            try
            {
                if (!committing && !(knownDeadlock && tx.GetDbTransaction() is SqlTransaction { Connection: null }))
                    await tx.RollbackAsync(CancellationToken.None);
            }
            finally { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); }
        }
    }

    public async Task<PurchaseUnorderedCommercialCandidatesV1> ReadCandidatesAsync(PurchaseUnorderedCommercialCandidateRequestV1 request,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await RequireVisibleAsync(scope, request is null ? null : (request.InvoiceId, null), cancellationToken);
        return await ReleaseAfterTransactionAsync(() => records.ReadVisibleAsync(scope.Company, scope.Actor, visibility => ReadCandidatesCoreAsync(scope, request!, visibility, cancellationToken), cancellationToken),
            token => Fence(scope, token), cancellationToken);
    }

    private async Task<PurchaseUnorderedCommercialCandidatesV1> ReadCandidatesCoreAsync(Scope scope,
        PurchaseUnorderedCommercialCandidateRequestV1 request, RecordVisibilityV1 visibility, CancellationToken cancellationToken)
    {
        if (request is null) throw Failure(400);
        if (!PurchaseUnorderedCommercialReviewContractV1.Valid(request)) throw Failure(400);
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Failure(503);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var snapshot = await ReadSnapshotAsync(scope, request.InvoiceId, cancellationToken);
            var invoice = snapshot.Restore();
            if (invoice.Status != PurchaseIncomingInvoiceStatus.Recorded || invoice.Version.ToString(System.Globalization.CultureInfo.InvariantCulture) != request.ExpectedInvoiceVersion) throw Failure(409);
            var line = invoice.Lines.SingleOrDefault(x => x.Id == request.InvoiceLineId) ?? throw Failure(404);
            if (!PurchaseUnorderedCommercialReviewRulesV1.SupportsCandidateLine(invoice, line)) throw Failure(422);
            // Bounded scan of genuine native claims, never a general receipt list. Empty filtered pages retain HasNext.
            // ROL-D60: a receipt the person does not see is not offered.
            var visible = db.UnorderedAcceptanceAttempts.AsNoTracking().VisibleTo(visibility);
            var claims = await db.UnorderedPhysicalReceipts.AsNoTracking().Where(x => x.CompanyId == scope.Company
                    && visible.Any(own => own.CompanyId == x.CompanyId && own.AcceptanceId == x.AcceptanceId))
                .OrderBy(x => x.AcceptanceId).ThenBy(x => x.AcceptanceLineId).Skip(request.PageIndex * 20).Take(21).ToArrayAsync(cancellationToken);
            var items = new List<PurchaseUnorderedCommercialFactsV1>();
            foreach (var claim in claims.Take(20))
            {
                var receipt = await physicalOwner.ReadExistingAsync(scope.Company, claim.AcceptanceId, claim.AcceptanceLineId, cancellationToken) ?? throw Failure(503);
                await Fence(scope, cancellationToken);
                var source = receipt.Occurrence.Source;
                if (source.Subject is not PurchaseUnorderedGoodsSubjectV1 product || product.ProductId != line.ProductId
                    || source.SupplierPartyId != invoice.SupplierPartyId || source.CompanyAccountId != invoice.CompanyAccountId || source.UnitId != line.UnitId) continue;
                if (!PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(source.AcceptedQuantity, out var quantity)) throw Failure(503);
                if (request.MatchedQuantity is null) { if (quantity != line.Quantity) continue; }
                else if (!PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(request.MatchedQuantity, out var selected)
                    || selected > quantity || selected > line.Quantity) continue;
                if (await db.Set<PurchaseUnorderedCommercialReviewRow>().AsNoTracking().AnyAsync(x => x.CompanyId == scope.Company
                    && x.InvoiceId == invoice.Id && x.InvoiceLineId == line.Id && x.InvoiceVersion == invoice.Version
                    && x.AcceptanceId == source.AcceptanceId && x.AcceptanceLineId == source.AcceptanceLineId, cancellationToken)) continue;
                var subject = new PurchaseUnorderedCommercialReviewSubjectV1(invoice.Id, request.ExpectedInvoiceVersion, line.Id,
                    source.AcceptanceId, source.AcceptanceLineId, source.Version.ToString(System.Globalization.CultureInfo.InvariantCulture), request.MatchedQuantity);
                items.Add(PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(snapshot, receipt, subject));
            }
            var fresh = await ReadSnapshotAsync(scope, invoice.Id, cancellationToken);
            if (JsonSerializer.Serialize(fresh, PurchasingJson.Options) != JsonSerializer.Serialize(snapshot, PurchasingJson.Options)) throw Failure(409);
            if (request.PageIndex == 10000 && claims.Length > 20) throw Failure(503);
            await Fence(scope, cancellationToken); await tx.CommitAsync(cancellationToken); await Fence(scope, cancellationToken);
            return new(scope.Company, invoice.Id, line.Id, request.ExpectedInvoiceVersion, request.PageIndex, claims.Length > 20, items.AsReadOnly());
        }
        catch (Exception error) when (error is not (OperationCanceledException or PurchasingServiceException)) { throw Failure(503); }
        finally { db.ChangeTracker.Clear(); }
    }

    public async Task<PurchaseUnorderedCommercialFactsV1> ReadPreviewAsync(PurchaseUnorderedCommercialReviewSubjectV1 subject,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await RequireVisibleAsync(scope, subject is null ? null : (subject.InvoiceId, subject.AcceptanceId), cancellationToken);
        return await ReleaseAfterTransactionAsync(() => ReadPreviewCoreAsync(scope, subject!, cancellationToken),
            token => Fence(scope, token), cancellationToken);
    }

    private async Task<PurchaseUnorderedCommercialFactsV1> ReadPreviewCoreAsync(Scope scope,
        PurchaseUnorderedCommercialReviewSubjectV1 subject, CancellationToken cancellationToken)
    {
        if (!PurchaseUnorderedCommercialReviewContractV1.Valid(subject)) throw Failure(400);
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Failure(503);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var facts = await ReadFactsAsync(scope, subject, cancellationToken);
            await tx.CommitAsync(cancellationToken);
            await Fence(scope, cancellationToken);
            return facts;
        }
        catch (Exception error) when (error is not (OperationCanceledException or PurchasingServiceException)) { throw Failure(503); }
        finally { db.ChangeTracker.Clear(); }
    }

    private async Task<PurchaseUnorderedCommercialFactsV1> ReadFactsAsync(Scope scope,
        PurchaseUnorderedCommercialReviewSubjectV1 subject, CancellationToken token)
    {
        var invoice = await ReadSnapshotAsync(scope, subject.InvoiceId, token);
        var physical = await physicalOwner.ReadExistingAsync(scope.Company, subject.AcceptanceId, subject.AcceptanceLineId, token);
        await Fence(scope, token);
        if (physical is null) throw Failure(422);
        return PurchaseUnorderedCommercialReviewRulesV1.ReadFacts(invoice, physical, subject);
    }

    private async Task<PurchaseIncomingInvoiceSnapshot> ReadSnapshotAsync(Scope scope, Guid invoiceId, CancellationToken token)
    {
        var revision = await db.IncomingInvoiceRevisions.AsNoTracking().Where(x => x.CompanyId == scope.Company && x.InvoiceId == invoiceId)
            .OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        await Fence(scope, token);
        if (revision is null) throw Failure(404);
        var snapshot = JsonSerializer.Deserialize<PurchaseIncomingInvoiceSnapshot>(revision.SnapshotJson, PurchasingJson.Options) ?? throw Failure(503);
        if (snapshot.CompanyId != scope.Company || snapshot.Id != invoiceId || snapshot.Version != revision.Version
            || (int)snapshot.Status != revision.Status) throw Failure(503);
        _ = snapshot.Restore();
        return snapshot;
    }

    internal static PurchaseUnorderedCommercialReviewRecordV1 Restore(PurchaseUnorderedCommercialReviewRow row)
    {
        if (row.RecordHash != PurchaseUnorderedPhysicalReceiptContractV1.Sha(row.RecordJson)) throw Failure(503);
        var record = JsonSerializer.Deserialize<PurchaseUnorderedCommercialReviewRecordV1>(row.RecordJson, PurchaseUnorderedAcceptanceStoreV1.Json) ?? throw Failure(503);
        PurchaseUnorderedCommercialReviewRulesV1.Validate(record);
        var request = record.Request; var facts = record.Facts;
        if (facts.CompanyId != row.CompanyId || request.ReviewId != row.ReviewId || facts.InvoiceId != row.InvoiceId
            || facts.InvoiceLineId != row.InvoiceLineId || facts.InvoiceVersion != row.InvoiceVersion
            || request.AcceptanceId != row.AcceptanceId || request.AcceptanceLineId != row.AcceptanceLineId
            || facts.PhysicalReceipt.Occurrence.Source.Version != row.AcceptanceVersion || record.ReviewedBy != row.ActorId
            || row.RequestHash != PurchaseUnorderedPhysicalReceiptContractV1.Sha(JsonSerializer.Serialize(request, PurchasingJson.Options))
            || !Text(row.CorrelationId)) throw Failure(503);
        return record;
    }
    private async Task<Scope> RequireAsync(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!user.IsAuthenticated || !Text(user.UserId)) throw Failure(401);
        if (!company.IsResolved || company.CompanyId == Guid.Empty || !user.CanAccessCompany(company.CompanyId)) throw Failure(403);
        var id = company.CompanyId; var actor = user.UserId!;
        var grant = await authority.RevalidatePermissionScopeAsync(PurchaseUnorderedCommercialReviewContractV1.Permission, id, token);
        token.ThrowIfCancellationRequested();
        if (grant is null || !grant.IsGranted || !grant.IsCompanyWide || !user.IsAuthenticated || !company.IsResolved
            || company.CompanyId != id || user.UserId != actor || !user.CanAccessCompany(id)) throw Failure(403);
        return new(id, actor, grant.RoleCodes.Order(StringComparer.Ordinal).ToArray());
    }
    private async Task Fence(Scope expected, CancellationToken token)
    {
        var live = await RequireAsync(token);
        if (live.Company != expected.Company || live.Actor != expected.Actor) throw Failure(403);
    }
    private sealed record Scope(Guid Company, string Actor, IReadOnlyList<string> Roles);
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= 128;
    private static PurchasingServiceException Failure(int status) => new(status, status == 400 ? "validation_failed"
        : status == 401 ? "unauthorized" : status == 403 ? "forbidden" : status == 409 ? "version_conflict"
        : status == 404 ? "not_found" : "purchasing_unordered_commercial_source_unavailable");
}
