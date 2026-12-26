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
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Purchasing.Infrastructure.Persistence;

/// <summary>A single native review of genuine Purchasing records. It does not mark the invoice matched,
/// reserve its receipt share, approve payment, create debt or write Inventory. Missing model composition fails closed.</summary>
public sealed class PurchaseUnorderedServiceControlServiceV1(PurchasingDbContext db, ICompanyContext company,
    ICurrentUser user, IErpAuthorityRevalidationService authority, ICorrelationContext correlation,
    ISettingsPrerequisiteProvider profiles, IAuditEventCollector audit,
    IAuditTransactionWriterV1 auditWriter, TimeProvider clock, IPurchasingRecordGateV1? records = null) : IPurchaseUnorderedServiceControlV1
{
    public async Task<PurchaseUnorderedServiceControlWriteV1> RecordAsync(RecordPurchaseUnorderedServiceControlV1 request,
        PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await RequireVisibleAsync(scope, request?.Subject.AcceptanceId, cancellationToken);
        return await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(
            () => RecordCoreAsync(scope, request!, metadata, cancellationToken), token => Fence(scope, token), cancellationToken);
    }

    /// <summary>ROL-D60: a control belongs to a receipt without an order; whoever does not see the receipt does not see that it is there.</summary>
    private async Task RequireVisibleAsync(Scope scope, Guid? acceptanceId, CancellationToken token)
    {
        if (acceptanceId is { } id) await records.RequireVisibleAsync(PurchasingRecordKindV1.UnorderedAcceptance, scope.Company, scope.Actor, id, token);
    }

    private async Task<PurchaseUnorderedServiceControlWriteV1> RecordCoreAsync(Scope scope,
        RecordPurchaseUnorderedServiceControlV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken)
    {
        if (!PurchaseUnorderedServiceControlContractV1.Valid(request) || metadata is null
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
            var rows = db.Set<PurchaseUnorderedServiceControlRow>();
            var previous = await rows.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == scope.Company && x.KeyHash == keyHash, cancellationToken);
            await Fence(scope, cancellationToken);
            if (previous is not null)
            {
                if (previous.ActorId != scope.Actor || previous.RequestHash != requestHash || previous.ControlId != request.ControlId) throw Failure(409);
                var retained = Restore(previous);
                committing = true; await tx.CommitAsync(cancellationToken);
                return new(retained, true, previous.CorrelationId);
            }
            var facts = await ReadFactsAsync(scope, request.Subject, cancellationToken);
            var record = PurchaseUnorderedServiceControlRulesV1.Decide(facts, request, scope.Actor, clock.GetUtcNow());
            if (await rows.AsNoTracking().AnyAsync(x => x.CompanyId == scope.Company && (x.ControlId == request.ControlId
                || x.AcceptanceVersion == facts.Occurrence.Source.Version && x.AcceptanceId == request.Subject.AcceptanceId && x.AcceptanceLineId == request.Subject.AcceptanceLineId), cancellationToken)) throw Failure(409);
            await Fence(scope, cancellationToken);
            var json = JsonSerializer.Serialize(record, PurchasingJson.Options);
            rows.Add(new() { CompanyId = scope.Company, ControlId = request.ControlId, AcceptanceId = request.Subject.AcceptanceId, AcceptanceLineId = request.Subject.AcceptanceLineId,
                AcceptanceVersion = facts.Occurrence.Source.Version, KeyHash = keyHash, RequestHash = requestHash,
                RecordJson = json, RecordHash = PurchaseUnorderedPhysicalReceiptContractV1.Sha(json), ActorId = scope.Actor,
                CorrelationId = metadata.CorrelationId });
            await db.SaveChangesAsync(cancellationToken);
            await Fence(scope, cancellationToken);
            audit.Enqueue(new AuditEventDraft(scope.Company, PurchaseUnorderedServiceControlContractV1.Command,
                "Purchasing.UnorderedServiceControl", request.ControlId.ToString("D"), request.Decision.ToString(), 0, 1,
                AuditActorTypes.User, scope.Actor, scope.Permission, scope.Roles, "{}", json,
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

    public async Task<PurchaseUnorderedServiceControlRecordV1?> ReadRecordedAsync(Guid acceptanceId, Guid acceptanceLineId,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await RequireVisibleAsync(scope, acceptanceId, cancellationToken);
        return await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(
            () => ReadRecordedCoreAsync(scope, acceptanceId, acceptanceLineId, cancellationToken), token => Fence(scope, token), cancellationToken);
    }

    private async Task<PurchaseUnorderedServiceControlRecordV1?> ReadRecordedCoreAsync(Scope scope,
        Guid acceptanceId, Guid acceptanceLineId, CancellationToken cancellationToken)
    {
        if (acceptanceId == Guid.Empty || acceptanceLineId == Guid.Empty) throw Failure(400);
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Failure(503);
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, cancellationToken);
        try
        {
            var row = await db.Set<PurchaseUnorderedServiceControlRow>().AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == scope.Company
                && x.AcceptanceId == acceptanceId && x.AcceptanceLineId == acceptanceLineId, cancellationToken);
            await Fence(scope, cancellationToken);
            var retained = row is null ? null : Restore(row);
            if (retained is not null)
            {
                var actual = await ReadFactsAsync(scope, retained.Request.Subject, cancellationToken);
                if (JsonSerializer.Serialize(actual, PurchasingJson.Options) != JsonSerializer.Serialize(retained.Facts, PurchasingJson.Options)) throw Failure(409);
            }
            await tx.CommitAsync(cancellationToken); await Fence(scope, cancellationToken); return retained;
        }
        catch (Exception error) when (error is not (OperationCanceledException or PurchasingServiceException)) { throw Failure(503); }
        finally { db.ChangeTracker.Clear(); }
    }

    public async Task<PurchaseUnorderedServiceControlFactsV1> ReadPreviewAsync(PurchaseUnorderedServiceControlSubjectV1 subject,
        CancellationToken cancellationToken = default)
    {
        var scope = await RequireAsync(cancellationToken);
        await RequireVisibleAsync(scope, subject?.AcceptanceId, cancellationToken);
        return await PurchaseUnorderedCommercialReviewServiceV1.ReleaseAfterTransactionAsync(
            () => ReadPreviewCoreAsync(scope, subject!, cancellationToken), token => Fence(scope, token), cancellationToken);
    }

    private async Task<PurchaseUnorderedServiceControlFactsV1> ReadPreviewCoreAsync(Scope scope,
        PurchaseUnorderedServiceControlSubjectV1 subject, CancellationToken cancellationToken)
    {
        if (!PurchaseUnorderedServiceControlContractV1.Valid(subject)) throw Failure(400);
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

    private async Task<PurchaseUnorderedServiceControlFactsV1> ReadFactsAsync(Scope scope,
        PurchaseUnorderedServiceControlSubjectV1 subject, CancellationToken token)
    {
        if (!PurchaseUnorderedServiceControlContractV1.Valid(subject)) throw Failure(400);
        var row = await db.UnorderedAcceptances.AsNoTracking().SingleOrDefaultAsync(x => x.CompanyId == scope.Company
            && x.AcceptanceId == subject.AcceptanceId && x.AcceptanceLineId == subject.AcceptanceLineId, token);
        await Fence(scope, token);
        if (row is null) throw Failure(404);
        var occurrence = PurchaseUnorderedAcceptanceStoreV1.Restore(row);
        var source = occurrence.Source;
        var day = source.Declaration?.BusinessDate ?? throw Failure(503);
        var unit = await profiles.GetUnitProfileAsync(source.UnitId, day, token);
        await Fence(scope, token);
        if (!PurchaseUnorderedCommercialReviewContractV1.TryCandidateQuantity(source.AcceptedQuantity, out var quantity)) throw Failure(400);
        var facts = new PurchaseUnorderedServiceControlFactsV1(occurrence, unit, quantity);
        PurchaseUnorderedServiceControlRulesV1.ValidateFacts(facts, subject);
        return facts;
    }

    internal static PurchaseUnorderedServiceControlRecordV1 Restore(PurchaseUnorderedServiceControlRow row)
    {
        if (row.RecordHash != PurchaseUnorderedPhysicalReceiptContractV1.Sha(row.RecordJson)) throw Failure(503);
        var record = JsonSerializer.Deserialize<PurchaseUnorderedServiceControlRecordV1>(row.RecordJson, PurchaseUnorderedAcceptanceStoreV1.Json) ?? throw Failure(503);
        PurchaseUnorderedServiceControlRulesV1.Validate(record);
        var request = record.Request; var facts = record.Facts;
        if (facts.Occurrence.Source.CompanyId != row.CompanyId || request.ControlId != row.ControlId
            || request.Subject.AcceptanceId != row.AcceptanceId || request.Subject.AcceptanceLineId != row.AcceptanceLineId
            || facts.Occurrence.Source.Version != row.AcceptanceVersion || record.ControlledBy != row.ActorId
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
        var grant = await authority.RevalidatePermissionScopeAsync(PurchaseUnorderedServiceControlContractV1.Permission, id, token);
        token.ThrowIfCancellationRequested();
        if (grant is null || !grant.IsGranted || !grant.IsCompanyWide || !user.IsAuthenticated || !company.IsResolved
            || company.CompanyId != id || user.UserId != actor || !user.CanAccessCompany(id)) throw Failure(403);
        return new(id, actor, PurchaseUnorderedServiceControlContractV1.Permission, grant.RoleCodes.Order(StringComparer.Ordinal).ToArray());
    }
    private async Task Fence(Scope expected, CancellationToken token)
    {
        var live = await RequireAsync(token);
        if (live.Company != expected.Company || live.Actor != expected.Actor) throw Failure(403);
    }
    private sealed record Scope(Guid Company, string Actor, string Permission, IReadOnlyList<string> Roles);
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= 128;
    private static PurchasingServiceException Failure(int status) => new(status, status == 400 ? "validation_failed"
        : status == 401 ? "unauthorized" : status == 403 ? "forbidden" : status == 409 ? "version_conflict"
        : status == 404 ? "not_found" : "purchasing_unordered_commercial_source_unavailable");
}
