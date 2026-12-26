using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Logistics.Application.Contracts;
using GoymenERP.Modules.Logistics.Domain.Loading;
using GoymenERP.Modules.Logistics.Domain.WeighingDifferences;
using GoymenERP.Modules.Logistics.Infrastructure.Persistence;

namespace GoymenERP.Modules.Logistics.Infrastructure.WorkInbox;

/// <summary>
/// W1-A (AI-D31, AI-D32, YOL-D18): the sales weighing-difference records (STK-S24, SAT-D319..D344) waiting for approval, as
/// Logistics lists them for the Work inbox. A record waits while its status is PendingApproval — the state
/// <c>ApproveLogisticsWeighingDifferenceV1</c> accepts — and is decided on the instruction detail screen (the dispatch note's
/// kilogram panel) by a holder of <c>logistics.weighing-differences.approve</c> who entered neither the weighing nor a shipment
/// (the inbox decides nothing). Every pending record of the company is returned, the recorder's own included: Work hides a
/// maker's own item. WP6 (D4): the owner's "may not approve" set (<c>WeighingDifferenceRecord.Approve</c>) is everyone who
/// entered the weighing or a shipment; they are the item's <c>ExcludedDeciders</c> beside the recorder (ROL-D14), read from the
/// record's own entered-by rows. A record with more such actors than the contract carries is unavailable (never truncated).
/// <para>
/// The rule results are the record's stored evaluation (the single calculator's result written once at recording): the
/// approval rate Settings gave and the excess ratio (<see cref="WeighingDifferenceCalculator.ExcessRatioPercent"/>), the note
/// and scale kilograms with their signed difference, and the excess not covered by free stock. A record evaluated while the
/// rate was unreadable waits fail-closed and says so instead of a rate. The bands are record-and-report only (SAT-D324) and
/// never the reason for an approval, so they are not listed.
/// </para>
/// </summary>
internal sealed partial class LogisticsWeighingDifferenceWorkInboxSourceV1 : IWorkApprovalDecisionSourceV1
{
    public const string ModuleName = "logistics";
    public const string KindName = "logistics.weighing-difference.v1";
    internal const string DecisionScreenPath = "/onaylarim/logistics.weighing-difference.v1/:approvalId";
    private static string DecisionLink(Guid id) => "/onaylarim/logistics.weighing-difference.v1/" + id.ToString("D");

    /// <summary>The uncovered excess is at or above the approval rate: threshold = the rate, actual = the excess ratio (%).</summary>
    public const string ExcessRateRule = "logistics.weighing-excess-rate";

    /// <summary>The approval rate was unreadable at recording, so the record waits (fail-closed); no numbers.</summary>
    public const string ExcessRateUnreadableRule = "logistics.weighing-excess-rate-unreadable";

    /// <summary>Note (theoretical) kg against scale kg: threshold = note kg, actual = scale kg, deviation = signed difference (kg).</summary>
    public const string ScaleDifferenceRule = "logistics.weighing-scale-difference";

    /// <summary>The kilograms above the note that free physical stock does not cover: actual = the excess (kg).</summary>
    public const string UncoveredExcessRule = "logistics.weighing-uncovered-excess";

    /// <summary>Who entered the weighing or a shipment is not fully known: approval is refused (SAT-D321 (2)).</summary>
    public const string EnteredByUnknownRule = "logistics.weighing-entered-by-unknown";

    private const string PercentUnit = "%";
    private const string KilogramUnit = "kg";

    private readonly LogisticsWorkInboxRows rows;
    private readonly LogisticsWorkInboxFence fence;

    public LogisticsWeighingDifferenceWorkInboxSourceV1(LogisticsDbContext dbContext, LogisticsWorkInboxFence fence)
        : this(new LogisticsWorkInboxDbRows(dbContext), fence)
    {
    }

    internal LogisticsWeighingDifferenceWorkInboxSourceV1(LogisticsWorkInboxRows rows, LogisticsWorkInboxFence fence)
    {
        this.rows = rows;
        this.fence = fence;
    }

    public string Module => ModuleName;

    public string Kind => KindName;

    public string ApproverPermission => LogisticsPermissionManifestV1.WeighingDifferencesApprove;


    public async Task<WorkInboxSourceResultV1> ListPendingAsync(
        WorkInboxSourceContextV1 context,
        int maxCount,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxCount);
        cancellationToken.ThrowIfCancellationRequested();
        if (await fence.CheckAsync(context, ApproverPermission, cancellationToken) is { } refused)
        {
            return refused;
        }

        if (await fence.RecordVisibilityAsync(context, cancellationToken) is not { } visibility)
        {
            return WorkInboxSourceResultV1.Unavailable();
        }

        var companyId = context.CompanyId;
        const int pendingApproval = (int)WeighingDifferenceRecordStatus.PendingApproval;
        List<Pending> pending;
        try
        {
            var read = await rows.ListAsync(
                (from record in rows.WeighingDifferences
                 join note in rows.DispatchNotes
                     on new { record.CompanyId, record.InstructionId, record.DispatchNoteId }
                     equals new { note.CompanyId, note.InstructionId, note.DispatchNoteId }
                 where record.CompanyId == companyId && note.CompanyId == companyId && record.Status == pendingApproval
                 orderby record.RecordedAtUtc, record.RecordId
                 select new
                 {
                     record.RecordId,
                     record.InstructionId,
                     record.DispatchNoteId,
                     record.TheoreticalKg,
                     record.ScaleKg,
                     record.DifferenceKg,
                     record.TotalExcessKg,
                     EnteredKg = rows.WeighingDifferenceProducts
                         .Where(product => product.CompanyId == companyId && product.RecordId == record.RecordId)
                         .Sum(product => product.EnteredKg),
                     record.ApprovalRatePercent,
                     record.EnteredByComplete,
                     record.RecordedBy,
                     record.RecordedAtUtc,
                     note.SeriesCode,
                     note.SequenceNo,
                 })
                .Take(LogisticsWorkInboxFence.ReadLimit(visibility, maxCount)),
                cancellationToken);
            pending = [.. read.Select(row => new Pending(row.RecordId, row.InstructionId, row.DispatchNoteId, row.TheoreticalKg,
                row.ScaleKg, row.DifferenceKg, row.TotalExcessKg, row.ApprovalRatePercent, row.EnteredByComplete, row.RecordedBy,
                row.RecordedAtUtc, row.SeriesCode, row.SequenceNo, row.EnteredKg))];
            pending = await fence.VisibleAsync(visibility, pending, row => row.InstructionId, maxCount, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            return await fence.UnavailableAsync(context, ApproverPermission, cancellationToken);
        }

        if (await fence.CheckAsync(context, ApproverPermission, cancellationToken) is { } afterRead)
        {
            return afterRead;
        }

        if (await fence.RecordVisibilityAsync(context, cancellationToken) != visibility)
        {
            // Read under a scope that changed meanwhile: never released.
            return WorkInboxSourceResultV1.Unavailable();
        }

        var shown = pending.Take(maxCount).ToList();
        ILookup<Guid, string> enteredBy = Array.Empty<(Guid, string)>().ToLookup(entry => entry.Item1, entry => entry.Item2);
        if (shown.Count > 0)
        {
            try
            {
                var recordIds = shown.Select(row => row.RecordId).ToArray();
                var actors = await rows.ListAsync(
                    rows.WeighingDifferenceEnteredBy
                        .Where(entry => entry.CompanyId == companyId && recordIds.Contains(entry.RecordId))
                        .Select(entry => new { entry.RecordId, entry.ActorId }),
                    cancellationToken);
                enteredBy = actors.ToLookup(entry => entry.RecordId, entry => entry.ActorId);
            }
            catch (Exception) when (!cancellationToken.IsCancellationRequested)
            {
                return await fence.UnavailableAsync(context, ApproverPermission, cancellationToken);
            }

            if (await fence.CheckAsync(context, ApproverPermission, cancellationToken) is { } afterActors)
            {
                return afterActors;
            }
        }

        var items = new List<WorkInboxItemV1>(Math.Min(pending.Count, maxCount));
        foreach (var row in shown)
        {
            if (!TryItem(row, enteredBy[row.RecordId], out var item))
            {
                // A record Logistics cannot read as its own invariants say: unavailable, never a partial list.
                return WorkInboxSourceResultV1.Unavailable();
            }

            items.Add(item);
        }

        return WorkInboxSourceResultV1.Found(companyId, items, pending.Count > maxCount);
    }

    private static bool TryItem(Pending row, IEnumerable<string> enteredBy, out WorkInboxItemV1 item)
    {
        item = null!;
        var excluded = new List<string>();
        foreach (var actor in enteredBy)
        {
            if (string.IsNullOrWhiteSpace(actor))
            {
                return false;
            }

            var trimmed = actor.Trim();
            if (!WorkInboxRulesV1.SameUser(trimmed, row.RecordedBy)
                && !excluded.Any(known => WorkInboxRulesV1.SameUser(known, trimmed)))
            {
                excluded.Add(trimmed);
            }
        }

        if (excluded.Count > WorkInboxRulesV1.MaxExcludedDecidersPerItem)
        {
            return false;
        }

        if (row.RecordId == Guid.Empty || row.InstructionId == Guid.Empty || row.DispatchNoteId == Guid.Empty
            || string.IsNullOrWhiteSpace(row.RecordedBy) || row.TheoreticalKg < 0m || row.ScaleKg < 0m || row.TotalExcessKg < 0m
            || (row.SeriesCode is null) != (row.SequenceNo is null))
        {
            return false;
        }

        // The note's printed number once it is approved, else its identity (a draft has no number yet).
        string noteLabel;
        try
        {
            noteLabel = row.SeriesCode is { } series && row.SequenceNo is { } sequence
                ? DispatchNoteNumber.Of(series, sequence).Text
                : LogisticsWorkInboxFence.Id(row.DispatchNoteId);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var rules = new List<WorkApprovalRuleResultV1>(4);
        if (row.ApprovalRatePercent is { } rate)
        {
            var ratio = WeighingDifferenceCalculator.ExcessRatioPercent(row.TotalExcessKg, row.TheoreticalKg, row.EnteredKg);
            rules.Add(new(ExcessRateRule, WorkInboxRulesV1.Decimal(rate),
                ratio is { } actual ? WorkInboxRulesV1.Decimal(actual) : null, null, PercentUnit));
        }
        else
        {
            rules.Add(new(ExcessRateUnreadableRule, null, null, null, null));
        }

        rules.Add(new(ScaleDifferenceRule, WorkInboxRulesV1.Decimal(row.TheoreticalKg), WorkInboxRulesV1.Decimal(row.ScaleKg),
            WorkInboxRulesV1.Decimal(row.DifferenceKg), KilogramUnit));
        rules.Add(new(UncoveredExcessRule, null, WorkInboxRulesV1.Decimal(row.TotalExcessKg), null, KilogramUnit));
        if (!row.EnteredByComplete)
        {
            rules.Add(new(EnteredByUnknownRule, null, null, null, null));
        }

        var link = LogisticsWorkInboxFence.InstructionLink(row.InstructionId);
        item = new WorkInboxItemV1(ModuleName, KindName, row.RecordId, noteLabel, row.RecordedAtUtc.ToUniversalTime(), DecisionLink(row.RecordId),
            row.RecordedBy, rules,
            [
                new WorkApprovalReferenceV1("dispatch-note", noteLabel, row.DispatchNoteId, link),
                LogisticsWorkInboxFence.InstructionReference(row.InstructionId),
            ],
            excluded.Count == 0 ? null : excluded);
        return true;
    }

    private sealed record Pending(Guid RecordId, Guid InstructionId, Guid DispatchNoteId, decimal TheoreticalKg, decimal ScaleKg,
        decimal DifferenceKg, decimal TotalExcessKg, decimal? ApprovalRatePercent, bool EnteredByComplete, string RecordedBy,
        DateTimeOffset RecordedAtUtc, string? SeriesCode, long? SequenceNo, decimal EnteredKg);
}
