using System.Globalization;
using System.Text.Json;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Finance.Contracts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Accounting.Infrastructure.Persistence;

/// <summary>
/// FNS-D248: "virmanı kaydeden, onun muhasebe fişini onaylayamaz". The person who recorded a
/// cash transfer in Finance approves its virman journal (<see cref="FinanceNormalJournalRulePlanV1.CashTransferPurpose"/>) at
/// neither the Accounting Manager step nor the General Manager step. The recorder is the stored, received Finance fact
/// (<c>FinanceJournalSources</c>, kind <see cref="NormalJournalSourceKindsV1.RecordedCashTransfer"/>, its
/// <c>Source.RecordedBy</c>); no new column. inceleme: a virman draft can be prepared without any received row (an approved
/// package names it), so with no received row the recorder is read from Finance's own record
/// (<see cref="FinanceCashTransferRecorderReadV1"/>), without a Finance permission of the caller. The received row wins; when both name a person they must be the same one. A virman draft with
/// neither, a received source whose recorder cannot be read, several sources naming different recorders, or a Finance read
/// naming another person than the received row, is unavailable (fail closed, never a guessed or missing person): both decisions
/// refuse with 503 and nothing is posted, and the Onaylarım item and decision read are unavailable.
/// </summary>
public sealed partial class AccountingStore
{
    private static readonly JsonSerializerOptions FinanceSourceJson = FinanceJson.CreateOptions();

    /// <summary>
    /// The virman recorder of one draft: <c>Available</c> false when the stored facts are missing or disagree; a null recorder
    /// only for a draft that is not a virman (<see cref="None"/>).
    /// </summary>
    internal readonly record struct CashTransferRecorderV1(bool Available, Guid? RecordedBy)
    {
        internal static CashTransferRecorderV1 None => new(true, null);
    }

    /// <summary>True for the virman journal draft (the Finance cash-transfer posting purpose).</summary>
    internal static bool IsCashTransferDraft(NormalJournalDraftRow row) =>
        string.Equals(row.PostingPurpose, FinanceNormalJournalRulePlanV1.CashTransferPurpose, StringComparison.Ordinal);

    /// <summary>The recorders of the virman drafts among <paramref name="drafts"/>, by draft id, in one read.</summary>
    internal static async Task<IReadOnlyDictionary<Guid, CashTransferRecorderV1>> CashTransferRecordersAsync(AccountingDbContext db,
        Guid companyId, IEnumerable<NormalJournalDraftRow> drafts, CancellationToken cancellationToken,
        FinanceCashTransferRecorderReadV1? finance = null)
    {
        var virman = drafts.Where(IsCashTransferDraft).ToArray();
        if (virman.Length == 0) return new Dictionary<Guid, CashTransferRecorderV1>();
        var sourceIds = virman.Select(row => row.SourceId).Distinct().ToArray();
        var rows = await db.FinanceJournalSources.AsNoTracking()
            .Where(row => row.CompanyId == companyId && row.SourceKind == NormalJournalSourceKindsV1.RecordedCashTransfer
                && sourceIds.Contains(row.SourceId))
            .ToListAsync(cancellationToken);
        var bySource = new Dictionary<Guid, CashTransferRecorderV1>(sourceIds.Length);
        foreach (var sourceId in sourceIds)
        {
            var received = rows.Where(row => row.SourceId == sourceId).ToArray();
            var stored = received.Length == 0 ? (CashTransferRecorderV1?)null : CashTransferRecorder(sourceId, received);
            if (stored is { Available: false })
            {
                bySource[sourceId] = stored.Value;
                continue;
            }

            // inceleme: the same Finance read the draft's source provider uses; the received row wins and must agree.
            var read = finance is null ? null : await finance.RecordedByAsync(companyId, sourceId, cancellationToken);
            bySource[sourceId] = CashTransferRecorder(stored?.RecordedBy, read);
        }

        return virman.ToDictionary(draft => draft.Id, draft => bySource[draft.SourceId]);
    }

    /// <summary>
    /// inceleme precedence: the received recorder wins; a Finance read naming another person makes it unavailable; with no
    /// received row the Finance read's recorder is the recorder; with neither the recorder is unavailable.
    /// </summary>
    internal static CashTransferRecorderV1 CashTransferRecorder(Guid? received, Guid? financeRead) =>
        received is { } stored
            ? financeRead is { } read && read != stored ? new(false, null) : new(true, stored)
            : financeRead is { } person ? new(true, person) : new(false, null);

    /// <summary>The recorder of one draft (<see cref="CashTransferRecorderV1.None"/> for any other draft).</summary>
    internal static async Task<CashTransferRecorderV1> CashTransferRecorderAsync(AccountingDbContext db, NormalJournalDraftRow draft,
        CancellationToken cancellationToken, FinanceCashTransferRecorderReadV1? finance = null) =>
        (await CashTransferRecordersAsync(db, draft.CompanyId, [draft], cancellationToken, finance)).GetValueOrDefault(draft.Id,
            CashTransferRecorderV1.None);

    /// <summary>
    /// The decision-time check of both steps: the recorder reads <c>excluded_actor:recorder</c> (the command's coded 422);
    /// unreadable recorder facts refuse fail-closed (503, nothing saved).
    /// </summary>
    private async Task RefuseCashTransferRecorderAsync(NormalJournalDraftRow row, Guid decider, CancellationToken cancellationToken)
    {
        if (!IsCashTransferDraft(row)) return;
        var recorder = await CashTransferRecorderAsync(dbContext, row, cancellationToken, cashTransferRecorders);
        if (!recorder.Available)
            throw Refused(NormalJournalDraftStoreCodesV1.GeneralManagerRuleUnavailable,
                "Virmanı kaydeden kişi okunamadı; hiçbir şey kaydedilmedi.");
        if (recorder.RecordedBy == decider)
            throw new NormalJournalDraftExcludedActorException(
                AccountingJournalReversalDecisionEligibilityV1.ExcludedActorPrefix + AccountingJournalReversalDecisionEligibilityV1.Recorder);
    }

    /// <summary>The General Manager step's excluded people with the virman recorder (FNS-D136 + FNS-D248).</summary>
    internal static AccountingJournalReversalDecidersV1 NormalDraftDeciders(Guid preparedBy, Guid managerApprovedBy,
        CashTransferRecorderV1 recorder) =>
        NormalDraftDeciders(preparedBy, managerApprovedBy) with { RecordedBy = recorder.RecordedBy ?? Guid.Empty };

    internal static CashTransferRecorderV1 CashTransferRecorder(Guid sourceId, IEnumerable<FinanceJournalSourceRow> sources)
    {
        Guid? recorder = null;
        foreach (var row in sources)
        {
            if (row.SourceId != sourceId || row.SourceKind != NormalJournalSourceKindsV1.RecordedCashTransfer
                || row.SourceHash != AccountingInventoryCostSourceValidationV1.Sha256(row.SourceJson)
                || ReadRecorder(row.SourceJson, sourceId) is not { } person
                || recorder is { } other && other != person)
                return new(false, null);
            recorder = person;
        }

        // proje kuralı (S26c): a virman draft whose recorder source was never received does not pass silently.
        return recorder is { } found ? new(true, found) : new(false, null);
    }

    private static Guid? ReadRecorder(string json, Guid sourceId)
    {
        try
        {
            return JsonSerializer.Deserialize<FinanceCashTransferRecordedV1>(json, FinanceSourceJson) is { Source: { } source }
                && source.Id == sourceId && Guid.TryParse(source.RecordedBy, CultureInfo.InvariantCulture, out var person)
                && person != Guid.Empty
                    ? person
                    : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
