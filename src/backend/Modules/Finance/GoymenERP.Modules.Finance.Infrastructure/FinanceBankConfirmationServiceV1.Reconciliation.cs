using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// S02 item 4: the intraday reconciliation lists of one bank account. "Eşleşmeyen": a confirmed number the parsed statement does
/// not show, or shows with another date, amount or direction. "Eksik": a parsed statement line with a reference that no recorded or
/// confirmed number names (the movement was not entered in the ERP). "Mükerrer": a number on more than one statement line or on more
/// than one standing record. "Teyit bekleyen" (S02 condition 4 report): a number of the range entered and not yet confirmed or
/// rejected, under its own heading. "Kontrol edilemedi": a line without a readable reference, listed and counted.
/// The bank number is compared as stored (the confirmation's own normalisation is applied to the line's
/// reference). Read only: it records, matches and changes nothing.
/// </summary>
public sealed partial class FinanceBankConfirmationServiceV1
{
    /// <summary>The widest range one read covers (a technical bound on the read, not a business rule).</summary>
    internal const int ReconciliationMaximumDays = 31;

    public async Task<FinanceBankConfirmationReadResultV1<FinanceBankReconciliationV1>> ReconcileAsync(FinanceContext context,
        Guid bankAccountId, DateOnly from, DateOnly to, CancellationToken cancellationToken)
    {
        if (!Same(context)) return new(ReadOutcome.Denied, null);
        if (bankAccountId == Guid.Empty || to < from || to.DayNumber - from.DayNumber >= ReconciliationMaximumDays)
            return new(ReadOutcome.NotFound, null);
        switch (await CheckAsync(context, FinanceAction.ReadBankStatements, cancellationToken))
        {
            case PermissionDecision.Unavailable: return new(ReadOutcome.Unavailable, null);
            case PermissionDecision.Denied: return new(ReadOutcome.Denied, null);
        }

        if (!await database.BankAccounts.AsNoTracking().AnyAsync(x => x.Id == bankAccountId, cancellationToken))
            return new(ReadOutcome.NotFound, null);
        var parsed = database.BankStatementImports.AsNoTracking()
            .Where(x => x.BankAccountId == bankAccountId && x.State == FinanceBankStatementImportStates.Parsed).Select(x => x.Id);
        var all = await database.BankStatementLines.AsNoTracking()
            .Where(x => x.BankAccountId == bankAccountId && x.TransactionOn >= from && x.TransactionOn <= to && parsed.Contains(x.ImportId))
            .OrderBy(x => x.TransactionOn).ThenBy(x => x.LineNumber).ThenBy(x => x.Id).ToListAsync(cancellationToken);
        // inceleme: the same statement loaded twice is one statement; a line is the bank's one movement (its fingerprint and its
        // occurrence on the account), so a second copy of it never makes a false "mükerrer".
        var lines = all.GroupBy(x => (x.Fingerprint, x.Occurrence)).Select(group => group.First()).ToList();
        var records = await database.BankConfirmations.AsNoTracking()
            .Where(x => x.BankAccountId == bankAccountId && x.Status != FinanceBankConfirmationStatuses.Rejected)
            .ToListAsync(cancellationToken);

        var judged = lines.Select(line => (Line: line, Reference: NormalizeReference(line.Reference))).ToList();
        var byReference = judged.Where(x => x.Reference is not null).ToLookup(x => x.Reference!, StringComparer.Ordinal);
        // inceleme: a line the number rules cannot read is listed and counted as "kontrol edilemedi", never silently left out.
        var uncheckable = judged.Where(x => x.Reference is null)
            .Select(x => new FinanceBankReconciliationUncheckedV1(x.Line.Id, x.Line.ImportId, x.Line.LineNumber, x.Line.TransactionOn,
                (FinanceBankDirectionV1)x.Line.Direction, x.Line.AmountText, x.Line.Reference,
                string.IsNullOrWhiteSpace(x.Line.Reference) ? FinanceBankReconciliationUncheckedReasonV1.NoReference
                    : FinanceBankReconciliationUncheckedReasonV1.InvalidReference)).ToList();
        var match = Match(records, judged.Where(x => x.Reference is not null).Select(x => (x.Line, x.Reference!)).ToList(), from, to);
        var (unmatched, missing, otherDay) = match;

        var standing = records.GroupBy(x => x.ReferenceNo, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.Count(), StringComparer.Ordinal);
        var duplicates = byReference.Select(group => group.Key).Concat(standing.Keys).Distinct(StringComparer.Ordinal)
            .Select(reference => new FinanceBankReconciliationDuplicateV1(reference, byReference[reference].Count(),
                standing.GetValueOrDefault(reference)))
            .Where(x => (x.StatementLineCount > 1 || x.ConfirmationCount > 1)
                && (x.StatementLineCount > 0 || records.Any(r => r.ReferenceNo == x.ReferenceNo && r.TransactionOn >= from && r.TransactionOn <= to)))
            .OrderBy(x => x.ReferenceNo, StringComparer.Ordinal).ToList();
        var pending = PendingRows(records, match, from, to);
        // proje kuralı (virman decision (b)): confirmed numbers of the range that no source has taken as its bank movement yet.
        var confirmedIds = records.Where(x => x.Status == FinanceBankConfirmationStatuses.Confirmed && x.TransactionOn >= from && x.TransactionOn <= to)
            .Select(x => x.Id).ToList();
        var used = (await database.BankTransactionClaims.AsNoTracking().Where(x => confirmedIds.Contains(x.EvidenceId))
            .Select(x => x.EvidenceId).ToListAsync(cancellationToken)).ToHashSet();
        var withoutRecord = new List<FinanceBankReconciliationWithoutRecordV1>();
        foreach (var x in records.Where(x => confirmedIds.Contains(x.Id) && !used.Contains(x.Id))
                     .OrderBy(x => x.TransactionOn).ThenBy(x => x.ReferenceNo, StringComparer.Ordinal).ThenBy(x => x.Id))
            withoutRecord.Add(new(x.Id, (FinanceBankSourceV1)x.SourceKind, x.SourceId, x.ReferenceNo, x.LineNo, x.TransactionOn, x.AmountText,
                (FinanceBankDirectionV1)x.Direction, x.DecidedBy!, await SourcePendingAsync(database, x, cancellationToken)));
        return new(ReadOutcome.Found, new(bankAccountId, from, to, unmatched, missing, duplicates, pending, uncheckable, uncheckable.Count,
            withoutRecord, otherDay));
    }

    /// <summary>
    /// inceleme (1:1): a statement line answers ONE standing record. Records take the lines of their number in a fixed order
    /// (confirmed records of the range first, by date, number, bulk line number and id; then records still waiting for confirmation);
    /// a statement line carries no bulk line number, so the two lines of one bulk receipt (TOPLU-9 L1 and L2, 100 TL each) need two
    /// statement lines. inceleme S02 P3-3: a record confirmed for ANOTHER day takes one line of its number with the same amount and
    /// direction, and the pair is listed under its own heading with both dates ("başka günün teyidi").
    /// S02 P3-c review: a line is never hidden. Every parsed line of a readable number is in exactly
    /// one place: matched, beside a waiting record (pending, its facts the same or different), beside a confirmed record of other facts
    /// (unmatched "facts differ", same day or another day), other day, or missing. A line left over goes, in order, to a confirmed record
    /// of the range left without a line, then to a waiting record left without one, then to an other-day record of other facts; the rest
    /// are missing. A confirmed record of the range left with no line is "not on the statement"; an other-day record left with no line is
    /// not listed (it is outside the range).
    /// </summary>
    internal static FinanceBankReconciliationMatch Match(
        IReadOnlyList<FinanceBankConfirmationRow> records, IReadOnlyList<(FinanceBankStatementLineRow Line, string Reference)> lines,
        DateOnly from, DateOnly to)
    {
        var free = lines.GroupBy(x => x.Reference, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.Select(y => y.Line).ToList(), StringComparer.Ordinal);
        FinanceBankStatementLineRow? Take(FinanceBankConfirmationRow row, Func<FinanceBankStatementLineRow, bool> fits)
        {
            if (!free.TryGetValue(row.ReferenceNo, out var left)) return null;
            var at = left.FindIndex(line => fits(line));
            if (at < 0) return null;
            var line = left[at];
            left.RemoveAt(at);
            return line;
        }
        static IOrderedEnumerable<FinanceBankConfirmationRow> Ordered(IEnumerable<FinanceBankConfirmationRow> rows) =>
            rows.OrderBy(x => x.TransactionOn).ThenBy(x => x.ReferenceNo, StringComparer.Ordinal).ThenBy(x => x.LineNo ?? 0).ThenBy(x => x.Id);

        var matched = new List<(Guid RecordId, Guid LineId)>();
        var waitingLines = new Dictionary<Guid, (FinanceBankStatementLineRow Line, bool FactsDiffer)>();
        var lost = new List<FinanceBankConfirmationRow>();
        foreach (var row in Ordered(records.Where(x => x.Status == FinanceBankConfirmationStatuses.Confirmed
                     && x.TransactionOn >= from && x.TransactionOn <= to)))
        {
            if (Take(row, line => SameLine(row, line)) is { } line) matched.Add((row.Id, line.Id));
            else lost.Add(row);
        }
        var waiting = new List<FinanceBankConfirmationRow>();
        foreach (var row in Ordered(records.Where(x => x.Status == FinanceBankConfirmationStatuses.Recorded)))
        {
            if (Take(row, line => SameLine(row, line)) is { } line) waitingLines[row.Id] = (line, false);
            else waiting.Add(row);
        }
        var otherDay = new List<FinanceBankReconciliationOtherDayV1>();
        var otherDayDiffer = new List<FinanceBankConfirmationRow>();
        foreach (var row in Ordered(records.Where(x => x.Status == FinanceBankConfirmationStatuses.Confirmed
                     && (x.TransactionOn < from || x.TransactionOn > to))))
        {
            if (!free.TryGetValue(row.ReferenceNo, out var left) || left.Count == 0) continue;
            // inceleme S02 P3-c: only a line of the same amount and direction (the account's own currency) is that record's line;
            // otherwise the record may explain a line left over below, as a difference.
            if (Take(row, line => line.Direction == row.Direction && SameAmount(line.AmountText, row.AmountText)) is { } line)
                otherDay.Add(new(line.Id, line.ImportId, line.LineNumber, line.TransactionOn, (FinanceBankDirectionV1)line.Direction,
                    line.AmountText, row.ReferenceNo, row.Id, row.TransactionOn, (FinanceBankDirectionV1)row.Direction, row.AmountText));
            else otherDayDiffer.Add(row);
        }
        otherDay = otherDay.OrderBy(x => x.TransactionOn).ThenBy(x => x.LineNumber).ThenBy(x => x.StatementLineId).ToList();

        var explainedBy = new Dictionary<Guid, FinanceBankStatementLineRow>();
        var missingLines = new List<(FinanceBankStatementLineRow Line, string Reference)>();
        var explaining = lost.Concat(waiting).Concat(otherDayDiffer).GroupBy(x => x.ReferenceNo, StringComparer.Ordinal)
            .ToDictionary(x => x.Key, x => x.ToList(), StringComparer.Ordinal);
        var waitingIds = waiting.Select(x => x.Id).ToHashSet();
        foreach (var (reference, group) in free)
        {
            var rows = explaining.GetValueOrDefault(reference) ?? [];
            for (var i = 0; i < group.Count; i++)
            {
                if (i >= rows.Count) missingLines.Add((group[i], reference));
                else if (waitingIds.Contains(rows[i].Id)) waitingLines[rows[i].Id] = (group[i], true);
                else explainedBy[rows[i].Id] = group[i];
            }
        }
        FinanceBankReconciliationUnmatchedV1 Unmatched(FinanceBankConfirmationRow row, FinanceBankStatementLineRow? line) =>
            new(row.Id, (FinanceBankSourceV1)row.SourceKind, row.SourceId, row.ReferenceNo, row.LineNo, row.TransactionOn, row.AmountText,
                (FinanceBankDirectionV1)row.Direction,
                line is null ? FinanceBankReconciliationReasonV1.NotOnStatement : FinanceBankReconciliationReasonV1.FactsDiffer, Shown(line));
        var unmatched = lost.Select(row => Unmatched(row, explainedBy.GetValueOrDefault(row.Id)))
            .Concat(otherDayDiffer.Where(row => explainedBy.ContainsKey(row.Id)).Select(row => Unmatched(row, explainedBy[row.Id])))
            .ToList();
        var missing = missingLines
            .OrderBy(x => x.Line.TransactionOn).ThenBy(x => x.Line.LineNumber).ThenBy(x => x.Line.Id)
            .Select(x => new FinanceBankReconciliationMissingV1(x.Line.Id, x.Line.ImportId, x.Line.LineNumber, x.Line.TransactionOn,
                (FinanceBankDirectionV1)x.Line.Direction, x.Line.AmountText, x.Reference)).ToList();
        return new(unmatched, missing, otherDay, waitingLines, matched);
    }

    /// <summary>
    /// S02 P3-c review: a waiting record is listed when it is of the range or holds a line of it (never hiding that line), with the
    /// line beside it and whether its facts differ.
    /// </summary>
    internal static List<FinanceBankReconciliationPendingV1> PendingRows(IReadOnlyList<FinanceBankConfirmationRow> records,
        FinanceBankReconciliationMatch match, DateOnly from, DateOnly to) =>
        records.Where(x => x.Status == FinanceBankConfirmationStatuses.Recorded
                && (x.TransactionOn >= from && x.TransactionOn <= to || match.Waiting.ContainsKey(x.Id)))
            .OrderBy(x => x.TransactionOn).ThenBy(x => x.ReferenceNo, StringComparer.Ordinal).ThenBy(x => x.Id)
            .Select(x => new FinanceBankReconciliationPendingV1(x.Id, (FinanceBankSourceV1)x.SourceKind, x.SourceId, x.ReferenceNo, x.LineNo,
                x.TransactionOn, x.AmountText, (FinanceBankDirectionV1)x.Direction, x.RecordedBy,
                match.Waiting.TryGetValue(x.Id, out var held) ? Shown(held.Line) : null, match.Waiting.TryGetValue(x.Id, out var seen) && seen.FactsDiffer))
            .ToList();

    internal static FinanceBankReconciliationStatementLineV1? Shown(FinanceBankStatementLineRow? line) => line is null ? null
        : new(line.Id, line.ImportId, line.LineNumber, line.TransactionOn, (FinanceBankDirectionV1)line.Direction, line.AmountText);

    private static bool SameLine(FinanceBankConfirmationRow row, FinanceBankStatementLineRow line) =>
        line.TransactionOn == row.TransactionOn && line.Direction == row.Direction && SameAmount(line.AmountText, row.AmountText);
}

/// <summary>The reconciliation's pairing of records and statement lines (S02 P3-c review); <c>Matched</c> and <c>Waiting</c> are internal.</summary>
internal sealed record FinanceBankReconciliationMatch(List<FinanceBankReconciliationUnmatchedV1> Unmatched,
    List<FinanceBankReconciliationMissingV1> Missing, List<FinanceBankReconciliationOtherDayV1> OtherDay,
    Dictionary<Guid, (FinanceBankStatementLineRow Line, bool FactsDiffer)> Waiting, List<(Guid RecordId, Guid LineId)> Matched)
{
    public void Deconstruct(out List<FinanceBankReconciliationUnmatchedV1> unmatched, out List<FinanceBankReconciliationMissingV1> missing,
        out List<FinanceBankReconciliationOtherDayV1> otherDay) => (unmatched, missing, otherDay) = (Unmatched, Missing, OtherDay);
}
