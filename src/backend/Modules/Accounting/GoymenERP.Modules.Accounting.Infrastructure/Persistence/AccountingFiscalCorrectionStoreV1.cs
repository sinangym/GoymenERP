using System.Data;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Contracts;
using GoymenERP.Modules.Accounting.Domain.Journals;
using GoymenERP.Modules.Accounting.Domain.Posting;
using GoymenERP.Modules.Audit.Application.Contracts;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;
/// <summary>Native Accounting transaction/command/journal composition. No stock, tax, payable or external-export mutation.</summary>
public sealed partial class AccountingFiscalCorrectionStoreV1(AccountingDbContext db, ICompanyContext company,
    IAccountingFiscalClassificationSourceReaderV1 sources, IAccountingPostingAccountMappingResolverV1 mappings,
    AccountingAmountScaleVerifier money, AccountingStore postings, IAuditEventCollector audit,
    IAuditTransactionWriterV1 auditWriter, TimeProvider clock) : IAccountingFiscalCorrectionStoreV1
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private Guid Company() => company.IsResolved && company.CompanyId != Guid.Empty ? company.CompanyId : throw Conflict();
    private static AccountingStoreException Conflict() => new(AccountingStoreCodes.ConcurrentChange, "Correction source, mapping, quantity or version changed or is unsupported.");
    // EF's non-retrying strategy may wrap native query/audit/save 1205. Keep the reviewed
    // shapes explicit: cancellation, unrelated failures and arbitrary wrapper depth are not concurrency.
    internal static bool IsFiscalCorrectionDeadlock(Exception error) => error is SqlException { Number: 1205 }
        || error is DbUpdateException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException { InnerException: SqlException { Number: 1205 } }
        || error is InvalidOperationException
            { InnerException: DbUpdateException { InnerException: SqlException { Number: 1205 } } };
    private static string Hash(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    public Task<AccountingFiscalCorrectionSourceV1> PreviewAsync(AccountingFiscalCorrectionSelectionV1 selection,
        Func<CancellationToken, Task> fence, CancellationToken token = default) => Run(fence, async () => {
            var first = await Source(selection, token); await fence(token);
            var second = await Source(selection, token); if (first != second) throw Conflict(); return first;
        }, token);
    public Task<AccountingFiscalCorrectionViewV1?> ReadAsync(Guid id, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(fence, async () => { var row = await db.FiscalCorrections.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, token); return row is null ? null : Restore(row); }, token);
    public Task<AccountingFiscalCorrectionPageV1> PendingAsync(int offset, Func<CancellationToken, Task> fence, CancellationToken token = default) =>
        Run(fence, async () => {
            if (offset is < 0 or > 10000) throw Conflict();
            // Native pending decisions and approved corrections awaiting verified external reconciliation. No external success is inferred.
            var rows = await db.FiscalCorrections.AsNoTracking().Where(x => x.Status == 1 || x.Status == 2).OrderBy(x => x.Id).Skip(offset).Take(21).ToListAsync(token);
            return new AccountingFiscalCorrectionPageV1(rows.Take(20).Select(Restore).ToArray(), rows.Count > 20 ? offset + 20 : null);
        }, token);
    public Task<AccountingFiscalCorrectionWriteV1> ProposeAsync(ProposeAccountingFiscalCorrectionV1 request,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => Run(fence, async () => {
            if (request is null || request.ProposalId == Guid.Empty || request.PeriodId == Guid.Empty || request.AccountingDate == DateOnly.MinValue
                || string.IsNullOrWhiteSpace(request.Reason) || request.Reason.Length > 500 || request.Reason.Any(char.IsControl)
                || metadata.PermissionCode != AccountingFiscalCorrectionRulesV1.PreparePermission) throw Conflict();
            RequireMetadata(metadata);
            var replay = await Replay(AccountingFiscalCorrectionRulesV1.ProposeCommand, request, metadata, token); if (replay is not null) return replay;
            var source = await Source(request.Selection, token); await fence(token);
            if (source.PreparationVersion != request.ExpectedPreparationVersion || await db.FiscalCorrections.AnyAsync(x => x.Id == request.ProposalId, token)) throw Conflict();
            // Period identity/date is a real explicit human choice. Native posting checks approved/open state again at approval.
            if (!await db.Periods.AnyAsync(x => x.Id == request.PeriodId && x.StartsOn <= request.AccountingDate && x.EndsOn >= request.AccountingDate, token)) throw Conflict();
            var view = new AccountingFiscalCorrectionViewV1(request.ProposalId, 1, "Pending", source, request.PeriodId, request.AccountingDate,
                request.Reason.Trim(), metadata.ActorId, clock.GetUtcNow(), null, null, null, null,
                AccountingFiscalCorrectionRulesV1.ExternalPending, metadata.CorrelationId);
            var json = JsonSerializer.Serialize(view, Json);
            db.FiscalCorrections.Add(new() { CompanyId = source.CompanyId, Id = request.ProposalId, SourceJournalId = source.JournalId,
                SourceLineId = source.SourceLineId, PreparedBy = Guid.Parse(metadata.ActorId), SnapshotJson = json, SnapshotHash = Hash(json), Version = 1, Status = 1 });
            await fence(token); if (await Source(request.Selection, token) != source) throw Conflict();
            await Retain(AccountingFiscalCorrectionRulesV1.ProposeCommand, request, view, metadata, null, token);
            return new(view, false, metadata.CorrelationId);
        }, token);
    public Task<AccountingFiscalCorrectionWriteV1> DecideAsync(Guid id, DecideAccountingFiscalCorrectionV1 request,
        AccountingCommandMetadata metadata, Func<CancellationToken, Task> fence, CancellationToken token = default) => Run(fence, async () => {
            if (id == Guid.Empty || request is null || request.ExpectedVersion != 1 || string.IsNullOrWhiteSpace(request.Reason)
                || request.Reason.Length > 500 || request.Reason.Any(char.IsControl) || metadata.PermissionCode != AccountingFiscalCorrectionRulesV1.ApprovePermission) throw Conflict();
            RequireMetadata(metadata);
            var payload = new { proposalId = id, decision = request };
            var replay = await Replay(AccountingFiscalCorrectionRulesV1.DecideCommand, payload, metadata, token); if (replay is not null) return replay;
            var row = await db.FiscalCorrections.SingleOrDefaultAsync(x => x.Id == id, token) ?? throw Conflict();
            var before = Restore(row);
            if (row.Status != 1 || row.Version != request.ExpectedVersion || !Guid.TryParse(metadata.ActorId, out var actor)
                || actor == Guid.Empty || actor == row.PreparedBy) throw Conflict();
            Guid? correction = null;
            if (request.Approve)
            {
                var source = before.Source;
                var selection = new AccountingFiscalCorrectionSelectionV1(source.SourceId, source.SourceLineId, source.SourceVersion, source.SelectedQuantity, source.TargetPurpose, source.Origin?.Selection);
                AccountingFiscalCorrectionSourceV1 current;
                try { current = await Source(selection, token, id); }
                catch (ArgumentException) { throw Conflict(); } // A once-valid frozen proposal lost its current source budget; this is not a new malformed request.
                await fence(token);
                if (current != source) throw Conflict();
                correction = Guid.NewGuid();
                var result = await postings.CorrectAsync(AccountingFiscalCorrectionRulesV1.DecideCommand, id.ToString("D"), id,
                    source.JournalId, correction.Value, "fiscal-classification-correction.v1",
                    new PostingDates(source.SourceDate, before.AccountingDate, null, clock.GetUtcNow()),
                    [new JournalLine(new(source.CompanyId, source.TargetAccountId), source.SelectedValue, 0),
                     new JournalLine(new(source.CompanyId, source.CurrentAccountId), 0, source.SelectedValue)], before.PeriodId, metadata, token);
                if (result.Kind != PostingOutcomeKind.Posted || result.Journal?.Id != correction || result.Journal.LinkedJournalId != source.JournalId) throw Conflict();
                await fence(token);
            }
            row.Status = request.Approve ? 2 : 3; row.Version = 2; row.DecidedBy = actor;
            row.DecidedAtUtc = clock.GetUtcNow(); row.DecisionReason = request.Reason.Trim(); row.CorrectionJournalId = correction;
            var view = Restore(row);
            await Retain(AccountingFiscalCorrectionRulesV1.DecideCommand, payload, view, metadata, before, token);
            return new(view, false, metadata.CorrelationId);
        }, token);
    private async Task<T> Run<T>(Func<CancellationToken, Task> fence, Func<Task<T>> action, CancellationToken token)
    {
        var captured = Company();
        if (!db.Database.IsRelational() || db.Database.CurrentTransaction is not null || System.Transactions.Transaction.Current is not null
            || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Conflict();
        await fence(token);
        // The awaited fence may introduce caller work. Refuse before ownership without cleaning it.
        if (Company() != captured || !db.Database.IsRelational() || db.Database.CurrentTransaction is not null
            || System.Transactions.Transaction.Current is not null || db.ChangeTracker.HasChanges() || auditWriter.HasPendingDrafts) throw Conflict();
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, token);
        try {
            var result = await action(); await fence(token); if (Company() != captured) throw Conflict();
            await db.SaveChangesAsync(token); await auditWriter.WritePendingAsync(tx.GetDbTransaction(), token);
            if (auditWriter.HasPendingDrafts) throw Conflict(); await fence(token); if (Company() != captured) throw Conflict();
            await tx.CommitAsync(token); db.ChangeTracker.Clear(); return result;
        }
        catch (Exception error) {
            var deadlock = IsFiscalCorrectionDeadlock(error);
            try { if (!(deadlock && tx.GetDbTransaction().Connection is null)) await tx.RollbackAsync(CancellationToken.None); }
            finally { db.ChangeTracker.Clear(); auditWriter.DiscardPending(); }
            if (deadlock || error is DbUpdateConcurrencyException || error is DbUpdateException { InnerException: Microsoft.Data.SqlClient.SqlException { Number: 2601 or 2627 } }) throw Conflict();
            throw;
        }
    }
    private static void RequireMetadata(AccountingCommandMetadata metadata)
    {
        if (!Guid.TryParse(metadata.ActorId, out var actor) || actor == Guid.Empty || string.IsNullOrWhiteSpace(metadata.IdempotencyKey)
            || metadata.IdempotencyKey.Length > 128 || metadata.IdempotencyKey != metadata.IdempotencyKey.Trim() || metadata.IdempotencyKey.Any(char.IsControl)
            || string.IsNullOrWhiteSpace(metadata.CorrelationId) || metadata.CorrelationId.Length > 128 || metadata.CorrelationId.Any(char.IsControl)) throw Conflict();
    }
    private async Task<AccountingFiscalCorrectionWriteV1?> Replay(string command, object request, AccountingCommandMetadata metadata, CancellationToken token)
    {
        var row = await db.Commands.AsNoTracking().SingleOrDefaultAsync(x => x.CommandName == command && x.IdempotencyKeyHash == Hash(metadata.IdempotencyKey), token);
        if (row is null) return null;
        if (row.PayloadHash != Hash(JsonSerializer.Serialize(request, Json)) || row.ActorId != metadata.ActorId) throw Conflict();
        var retained = JsonSerializer.Deserialize<AccountingFiscalCorrectionViewV1>(row.ResultJson, Json) ?? throw Conflict();
        var actual = await db.FiscalCorrections.AsNoTracking().SingleOrDefaultAsync(x => x.Id == retained.ProposalId, token) ?? throw Conflict();
        var frozen = Restore(actual);
        if (retained.Source != frozen.Source || retained.PreparedBy != frozen.PreparedBy || retained.OriginalCorrelationId != frozen.OriginalCorrelationId
            || retained.Version > frozen.Version || (retained.Version == 1 ? actual.SnapshotJson != row.ResultJson : JsonSerializer.Serialize(frozen, Json) != row.ResultJson)) throw Conflict();
        return new(retained, true, row.CorrelationId);
    }
    private Task Retain(string command, object request, AccountingFiscalCorrectionViewV1 view, AccountingCommandMetadata metadata,
        AccountingFiscalCorrectionViewV1? before, CancellationToken token)
    {
        db.Commands.Add(new() { CompanyId = Company(), CommandName = command, IdempotencyKeyHash = Hash(metadata.IdempotencyKey), ActorId = metadata.ActorId,
            PayloadHash = Hash(JsonSerializer.Serialize(request, Json)), ResultJson = JsonSerializer.Serialize(view, Json), CorrelationId = metadata.CorrelationId, RecordedAtUtc = clock.GetUtcNow() });
        audit.Enqueue(new AuditEventDraft(Company(), command, "Accounting.FiscalCorrection", view.ProposalId.ToString("D"), before is null ? "Propose" : "Decide",
            before?.Version, view.Version, AuditActorTypes.User, metadata.ActorId, metadata.PermissionCode, metadata.RoleCodes,
            before is null ? "{}" : JsonSerializer.Serialize(before, Json), JsonSerializer.Serialize(view, Json), view.DecisionReason ?? view.Reason,
            null, AuditAiInvolvement.None, null, metadata.SourceChannel, metadata.ClientIpAddress, metadata.UserAgent,
            metadata.CorrelationId, metadata.CausationId, metadata.IdempotencyKey));
        return Task.CompletedTask;
    }
    internal static AccountingFiscalCorrectionViewV1 Restore(AccountingFiscalCorrectionRow row)
    {
        if (Hash(row.SnapshotJson) != row.SnapshotHash) throw Conflict();
        var frozen = JsonSerializer.Deserialize<AccountingFiscalCorrectionViewV1>(row.SnapshotJson, Json) ?? throw Conflict();
        if (frozen.ProposalId != row.Id || frozen.Source.CompanyId != row.CompanyId || frozen.Source.JournalId != row.SourceJournalId
            || frozen.Source.SourceLineId != row.SourceLineId || frozen.Version != 1 || frozen.Status != "Pending"
            || !Guid.TryParse(frozen.PreparedBy, out var maker) || maker != row.PreparedBy || maker == Guid.Empty
            || frozen.Source.SourceQuantity <= 0 || frozen.Source.SourceNet <= 0 || frozen.Source.SelectedQuantity <= 0 || frozen.Source.SelectedValue <= 0
            || frozen.Source.SelectedQuantity + frozen.Source.PreviouslyCorrectedQuantity > frozen.Source.SourceQuantity
            || frozen.Source.SelectedValue + frozen.Source.PreviouslyCorrectedValue > frozen.Source.SourceNet
            || frozen.Source.PreviouslyCorrectedQuantity < 0 || frozen.Source.PreviouslyCorrectedValue < 0
            || frozen.Source.Origin is { } origin && (!AccountingFiscalCorrectionRulesV1.ValidOrigin(origin.Selection)
                || origin.Selection.Purpose != frozen.Source.CurrentPurpose || origin.Quantity <= 0 || origin.Net <= 0
                || origin.Quantity > frozen.Source.SourceQuantity || origin.Net > frozen.Source.SourceNet
                || origin.PreviouslyCorrectedQuantity < 0 || origin.PreviouslyCorrectedValue < 0
                || frozen.Source.SelectedQuantity + origin.PreviouslyCorrectedQuantity > origin.Quantity
                || frozen.Source.SelectedValue + origin.PreviouslyCorrectedValue > origin.Net)
            || frozen.Source.PreparationVersion is not { Length: 64 } || frozen.Source.UnitId == Guid.Empty
            || frozen.Source.UnitProfileId == Guid.Empty || frozen.Source.UnitProfileVersion < 1 || frozen.Source.CurrencyId == Guid.Empty
            || frozen.Source.SourceDocumentId == Guid.Empty || frozen.Source.FinalizedVersion < 1 || frozen.Source.SourceLineNumber < 1
            || frozen.Source.TargetMappingVersion < 1 || frozen.Source.MoneyProfileId == Guid.Empty || frozen.Source.MoneyProfileVersion < 1 || frozen.Source.CurrentAccountId == frozen.Source.TargetAccountId || frozen.Source.CurrentAccountId == Guid.Empty || frozen.Source.TargetAccountId == Guid.Empty
            || frozen.ExternalReconciliationState != AccountingFiscalCorrectionRulesV1.ExternalPending
            || (row.Status == 1 ? row.Version != 1 || row.DecidedBy is not null || row.CorrectionJournalId is not null
                : row.Version != 2 || row.Status is not (2 or 3) || row.DecidedBy is null || row.DecidedBy == maker || row.DecidedAtUtc is null
                    || (row.Status == 2) != row.CorrectionJournalId.HasValue)) throw Conflict();
        return frozen with { Version = row.Version, Status = row.Status == 1 ? "Pending" : row.Status == 2 ? "Approved" : "Rejected",
            DecidedBy = row.DecidedBy?.ToString("D"), DecidedAtUtc = row.DecidedAtUtc, DecisionReason = row.DecisionReason, CorrectionJournalId = row.CorrectionJournalId };
    }
}
