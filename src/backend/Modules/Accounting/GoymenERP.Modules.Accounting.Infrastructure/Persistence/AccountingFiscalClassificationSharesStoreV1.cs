using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>Append-only classification revisions; existing Accounting.Commands retains the original command receipt.
/// The admission row is the shared Serializable lock with native voucher creation. No posting or physical effect.</summary>
public sealed partial class AccountingFiscalClassificationSharesStoreV1(AccountingDbContext db, ICompanyContext company,
    IAccountingFiscalClassificationSourceReaderV1 sources, IAuditEventCollector audit,
    IAuditTransactionWriterV1 auditWriter, TimeProvider clock,
    IAccountingPostingAccountMappingResolverV1? fiscalMappings = null, ISettingsMoneyCandidateReader? fiscalCurrencies = null,
    AccountingAmountScaleVerifier? fiscalMoney = null) : IAccountingFiscalClassificationSharesStoreV1
{
    public const string Command = "accounting.fiscal-classifications.record.v1";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public async Task<AccountingFiscalClassificationRevisionV1?> ReadAsync(Guid sourceDocumentId, Guid sourceLineId, CancellationToken token = default)
    {
        var captured = Company();
        var row = await db.FiscalClassificationRevisions.AsNoTracking().Where(x => x.SourceDocumentId == sourceDocumentId
            && x.SourceLineId == sourceLineId).OrderByDescending(x => x.Version).FirstOrDefaultAsync(token);
        if (Company() != captured) throw Conflict();
        return row is null ? null : Restore(row);
    }
    public async Task<AccountingFiscalClassificationWriteV1> RecordAsync(RecordAccountingFiscalClassificationSharesV1 request,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> freshAuthorityFence, CancellationToken token = default)
    {
        var captured = Company();
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Conflict();
        if (!AccountingFiscalClassificationContractV1.Valid(request) || metadata.PermissionCode != AccountingFiscalClassificationPermissionNamesV1.Manage
            || !Guid.TryParse(metadata.ActorId, out var actor) || actor == Guid.Empty
            || string.IsNullOrWhiteSpace(metadata.IdempotencyKey) || metadata.IdempotencyKey.Length > 128
            || metadata.IdempotencyKey != metadata.IdempotencyKey.Trim() || metadata.IdempotencyKey.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || metadata.CorrelationId.Length > 128
            || request.SourceId == Guid.Empty || request.SourceLineId == Guid.Empty || request.ExpectedAdmissionVersion < 1
            || request.ExpectedClassificationVersion < 0 || request.Shares is not { Count: > 0 and <= 2 }) throw Conflict();
        var frozen = request with { Shares = Array.AsReadOnly(request.Shares.OrderBy(x => x.Purpose, StringComparer.Ordinal).ToArray()) };
        var hash = Hash(JsonSerializer.Serialize(frozen, Json)); var key = Hash(metadata.IdempotencyKey);
        await freshAuthorityFence(token);
        // The awaited fence may introduce caller work. Refuse before ownership without cleaning it.
        if (Company() != captured || !db.Database.IsRelational() || db.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Conflict();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try
        {
            async Task Fence() { await freshAuthorityFence(token); if (Company() != captured) throw Conflict(); }
            await Fence();
            var previous = await db.Commands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == Command && x.IdempotencyKeyHash == key, token);
            if (previous is not null)
            {
                if (previous.ActorId != metadata.ActorId || previous.PayloadHash != hash) throw Conflict();
                var retained = JsonSerializer.Deserialize<AccountingFiscalClassificationRevisionV1>(previous.ResultJson, Json) ?? throw Conflict();
                var exact = await db.FiscalClassificationRevisions.AsNoTracking().SingleOrDefaultAsync(x => x.SourceDocumentId == retained.Source.SourceDocumentId
                    && x.SourceLineId == retained.Source.SourceLineId && x.Version == retained.Version, token) ?? throw Conflict();
                if (JsonSerializer.Serialize(Restore(exact), Json) != previous.ResultJson || retained.RecordedBy != metadata.ActorId
                    || retained.OriginalCorrelationId != previous.CorrelationId) throw Conflict();
                await Fence(); await tx.CommitAsync(token);
                return new(retained, true, retained.OriginalCorrelationId);
            }
            var source = await sources.ReadAsync(captured, frozen.SourceId, frozen.SourceLineId, token);
            await Fence();
            if (source is null || source.CompanyId != captured || source.SourceVersion != frozen.ExpectedSourceVersion
                || source.SourceDocumentId is not { } documentId || source.FinalizedVersion is not > 0
                || source.PostingState is not { } state || state.State is not ("AdmissionWaiting" or "AwaitingPosting") || state.AdmissionVersion != frozen.ExpectedAdmissionVersion
                || source.QuantityProof is not { } proof || !proof.IsValid() || proof.SourceLineId != frozen.SourceLineId
                || proof.Quantity != source.SourceQuantity || proof.UnitId != source.UnitId || proof.UnitProfileId != source.UnitProfileId
                || proof.UnitProfileVersion != source.UnitProfileVersion || proof.QuantityScale != source.QuantityScale) throw Conflict();
            // Same native source/admission key range is locked by actual admission WriteCoreAsync before its version check.
            var admission = await db.SourceDocumentAdmissions.AsNoTracking().SingleOrDefaultAsync(x => x.SourceDocumentId == documentId, token);
            if (admission is null || admission.CompanyId != captured || admission.InvoiceId != frozen.SourceId
                || admission.FinalizedVersion != source.FinalizedVersion || admission.DocumentKind != AccountingSourceDocumentKindsV1.PurchaseInvoice
                || admission.Version != frozen.ExpectedAdmissionVersion
                || (state.State == "AdmissionWaiting" ? admission.Status != 1 || admission.VoucherDraftId is not null || frozen.ExpectedVoucherVersion is not null
                    : admission.Status != 2 || admission.VoucherDraftId != state.VoucherId)
                || await db.SourceInvoiceCancellations.AnyAsync(x => x.SourceDocumentId == documentId, token)
                || await db.Journals.AnyAsync(x => x.SourceId == documentId, token)) throw Conflict();
            var prior = await ReadAsync(documentId, frozen.SourceLineId, token);
            if ((prior?.Version ?? 0) != frozen.ExpectedClassificationVersion || !ValidShares(source, frozen.Shares)) throw Conflict();
            var effective = state.State == "AwaitingPosting" ? await PrepareEffectiveNetAsync(source, frozen, token) : null;
            var record = new AccountingFiscalClassificationRevisionV1(source, checked(frozen.ExpectedClassificationVersion + 1),
                frozen.Shares, metadata.ActorId, clock.GetUtcNow(), metadata.CorrelationId, effective);
            var json = JsonSerializer.Serialize(record, Json);
            db.FiscalClassificationRevisions.Add(new() { CompanyId = captured, SourceDocumentId = documentId,
                SourceLineId = frozen.SourceLineId, Version = record.Version, RecordJson = json, RecordHash = Hash(json) });
            db.Commands.Add(new() { CompanyId = captured, CommandName = Command, IdempotencyKeyHash = key, ActorId = metadata.ActorId,
                PayloadHash = hash, ResultJson = json, CorrelationId = metadata.CorrelationId, RecordedAtUtc = record.RecordedAtUtc });
            audit.Enqueue(new AuditEventDraft(captured, Command, "Accounting.FiscalClassification", documentId.ToString("D"), "Record",
                prior?.Version, record.Version, AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
                prior is null ? "{}" : JsonSerializer.Serialize(prior, Json), json, "Kesin fiş oluşturmadan kaynak miktarın mali kullanım payları kaydedildi.",
                null, AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
                metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
            var currentSource = await sources.ReadAsync(captured, frozen.SourceId, frozen.SourceLineId, token);
            if (currentSource is null || JsonSerializer.Serialize(currentSource, Json) != JsonSerializer.Serialize(source, Json)) throw Conflict();
            await Fence(); await db.SaveChangesAsync(token);
            await auditWriter.WritePendingAsync(tx.GetDbTransaction(), token);
            if (auditWriter.HasPendingDrafts) throw Conflict();
            await Fence(); await tx.CommitAsync(token);
            db.ChangeTracker.Clear(); return new(record, false, record.OriginalCorrelationId);
        }
        catch (Exception error)
        {
            // SQL Server already rolls back a deadlock victim. Preserve that original
            // error instead of replacing it with a rollback on the completed transaction.
            var deadlock = error is Microsoft.Data.SqlClient.SqlException { Number: 1205 }
                || error is DbUpdateException { InnerException: Microsoft.Data.SqlClient.SqlException { Number: 1205 } };
            try
            {
                if (!(deadlock && tx.GetDbTransaction().Connection is null))
                    await tx.RollbackAsync(CancellationToken.None);
            }
            finally { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); }
            throw;
        }
    }
    internal static bool ValidShares(AccountingFiscalClassificationSourceV1 source, IReadOnlyList<AccountingFiscalPurposeQuantityV1> shares)
    {
        if (shares.Count is < 1 or > 2 || source.QuantityScale is < 0 or > UnitProfileInputLimitsV1.MaximumScale || shares.Any(x => x is null || x.Quantity <= 0
            || decimal.Round(x.Quantity, source.QuantityScale) != x.Quantity
            || x.Purpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale))
            || shares.Select(x => x.Purpose).Distinct(StringComparer.Ordinal).Count() != shares.Count
            || !shares.Select(x => x.Purpose).SequenceEqual(shares.OrderBy(x => x.Purpose, StringComparer.Ordinal).Select(x => x.Purpose))) return false;
        try { return shares.Sum(x => x.Quantity) == source.SourceQuantity; } catch (OverflowException) { return false; }
    }
    internal static AccountingFiscalClassificationRevisionV1 Restore(AccountingFiscalClassificationRevisionRow row)
    {
        if (Hash(row.RecordJson) != row.RecordHash) throw Conflict();
        var record = JsonSerializer.Deserialize<AccountingFiscalClassificationRevisionV1>(row.RecordJson, Json) ?? throw Conflict();
        if (record.Source.CompanyId != row.CompanyId || record.Source.SourceDocumentId != row.SourceDocumentId
            || record.Source.SourceLineId != row.SourceLineId || record.Version != row.Version || record.Version < 1
            || record.Source.QuantityProof is not { } proof || !proof.IsValid() || proof.Quantity != record.Source.SourceQuantity
            || proof.SourceLineId != record.Source.SourceLineId || proof.UnitId != record.Source.UnitId
            || proof.UnitProfileId != record.Source.UnitProfileId || proof.UnitProfileVersion != record.Source.UnitProfileVersion
            || proof.QuantityScale != record.Source.QuantityScale
            || record.Source.PostingState is not { } state || state.State is not ("AdmissionWaiting" or "AwaitingPosting") || state.CompanyId != row.CompanyId
            || state.SourceDocumentId != row.SourceDocumentId || state.InvoiceId != record.Source.SourceId
            || state.FinalizedVersion != record.Source.FinalizedVersion || state.JournalId is not null
            || record.Source.CurrentPurpose is not (AccountingPurchaseLinePurposesV1.ProductionInput or AccountingPurchaseLinePurposesV1.Resale)
            || (state.State == "AwaitingPosting" ? !ValidEffective(record) : record.EffectiveNet is not null)
            || !ValidShares(record.Source, record.Shares) || string.IsNullOrWhiteSpace(record.RecordedBy)
            || record.RecordedAtUtc == default || record.RecordedAtUtc.Offset != TimeSpan.Zero || string.IsNullOrWhiteSpace(record.OriginalCorrelationId)) throw Conflict();
        return record with { Shares = Array.AsReadOnly(record.Shares.ToArray()) };
    }
    private Guid Company() => company.IsResolved && company.CompanyId != Guid.Empty ? company.CompanyId : throw Conflict();
    private static string Hash(string value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(value))).ToLowerInvariant();
    private static AccountingStoreException Conflict() => new(AccountingStoreCodes.ConcurrentChange, "Classification source or version is unavailable or changed.");
}
