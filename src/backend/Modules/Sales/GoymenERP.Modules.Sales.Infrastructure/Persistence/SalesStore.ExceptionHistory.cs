using System.Text.Json;
using GoymenERP.BuildingBlocks.Security;
using GoymenERP.Modules.Audit.Application.Contracts;
using GoymenERP.Modules.Audit.Domain.Events;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// SAT-D562: who may not approve the discount and price-floor exceptions of which line, DERIVED in the approval
/// command from the order's immutable history — every successful command (attempt) with its own before/after audit picture. Nothing is
/// stored on the line for it, so clearing a price, rewriting it or removing the line forgets nobody.
/// <para>
/// ONE principle: whoever contributed to a line's quantity, price or list does not approve that line's exceptions. A price or list
/// contribution stays for good; a quantity contribution — raising the line, adding it (priced or not), an
/// approved increase of its remainder — stays until a decision really approves THIS line's own exceptions. A decision about other
/// lines, or one taken while this line shows no exception (its price cleared, say), releases nobody.
/// </para>
/// <para>
/// It is fail-closed: a price or line command binds its actor to exactly the lines it touched (price, unit, list and version,
/// discount, surcharge). Its actor leaves the ORDER-wide exclusion only while EVERY such command of theirs is proven this way; one
/// command without exactly one intact audit event, with an unreadable picture or with no explained touch excludes them on every line.
/// A raise made in a revision that is withdrawn goes with it. A line added
/// later inherits the people of the earlier lines of the same product, and of the line it replaced: removing and adding again, or
/// splitting, frees nobody.
/// </para>
/// </summary>
public sealed partial class SalesStore
{
    private const string CommercialRevisedEvent = "sales.order-draft.commercial-revised.v1";
    private const string QuantityRevisedEvent = "sales.order-draft.quantity-revised.v1";
    private const string LinesRevisedEvent = "sales.order-draft.lines-revised.v1";
    private const string RevisionWithdrawnEvent = "sales.order-draft.revision-withdrawn.v1";
    private const string DiscountApprovedEvent = "sales.order-draft.discount-exceptions-approved.v1";
    private const string FloorApprovedEvent = "sales.order-draft.price-floor-exceptions-approved.v1";

    private static readonly Dictionary<string, string> ExceptionHistoryEvents = new(StringComparer.Ordinal)
    {
        [SalesDraftCommands.ReviseCommercialV1] = CommercialRevisedEvent,
        [SalesDraftCommands.ReviseQuantityV1] = QuantityRevisedEvent,
        [SalesDraftCommands.ReviseLinesV1] = LinesRevisedEvent,
        [SalesDraftCommands.WithdrawRevisionV1] = RevisionWithdrawnEvent,
        [SalesDraftCommands.ApproveDiscountExceptionsV1] = DiscountApprovedEvent,
        [SalesDraftCommands.ApprovePriceFloorExceptionsV1] = FloorApprovedEvent,
    };

    /// <summary>One successful command of the order; the pictures are null when its audit proof is missing, repeated or altered.</summary>
    internal sealed record ExceptionHistoryStep(string EventType, string Actor, long Version, string? Before, string? After);

    /// <summary>One line as the history names it (its number never changes and is never used again).</summary>
    internal sealed record ExceptionHistoryLine(Guid Id, int LineNo, Guid ProductId, Guid? ReplacedByLineId,
        IReadOnlyList<string>? RemainderRaisers = null);

    /// <summary>The people excluded on every line, and on each line.</summary>
    internal sealed record ExceptionHistory(IReadOnlyList<string> OrderWide, IReadOnlyDictionary<Guid, IReadOnlyList<string>> ByLine);

    private async Task<ExceptionHistory> ReadExceptionHistoryAsync(DraftRow row, SalesOrderDraft draft, CancellationToken cancellationToken)
    {
        var names = ExceptionHistoryEvents.Keys.ToArray();
        var attempts = await dbContext.DraftAttempts.AsNoTracking()
            .Where(attempt => attempt.DraftId == row.Id && attempt.Outcome == AttemptOutcomeRecorded && names.Contains(attempt.CommandName))
            .Select(attempt => new { attempt.CommandName, attempt.ActorId, attempt.IdempotencyKeyHash }).ToListAsync(cancellationToken);
        var entity = row.Id.ToString("D");
        var types = ExceptionHistoryEvents.Values.ToArray();
        var events = (await dbContext.Set<AuditEvent>().AsNoTracking()
                .Where(audit => audit.CompanyId == row.CompanyId && audit.EntityType == DraftEntityType && audit.EntityId == entity
                    && types.Contains(audit.EventType)).ToListAsync(cancellationToken))
            .ToLookup(audit => (audit.EventType, audit.IdempotencyKeyHash));
        var steps = attempts.Select(attempt =>
        {
            var type = ExceptionHistoryEvents[attempt.CommandName];
            var found = events[(type, attempt.IdempotencyKeyHash)].ToArray();
            return found is [{ EntityVersionBefore: { } before, EntityVersionAfter: { } after } audit] && after == before + 1
                && audit.ActorId == attempt.ActorId && audit.Outcome == AuditOutcomes.Succeeded
                && audit.IntegrityHash == AuditEventIntegrity.Compute(audit.ToIntegrityEnvelope())
                    ? new ExceptionHistoryStep(type, attempt.ActorId, after, audit.BeforeJson, audit.AfterJson)
                    : new ExceptionHistoryStep(type, attempt.ActorId, 0, null, null);
        }).ToArray();
        return ReplayExceptionHistory(steps,
            [.. draft.AllLines.Select(line => new ExceptionHistoryLine(line.Id, line.LineNo, line.Product.ProductId, line.ReplacedByLineId,
                // Who asked for and who approved an increase of the line's remainder: the order's own facts, kept for good.
                [.. draft.RemainderChanges.Where(change => change.Request.LineId == line.Id && change.Decision is { Outcome: RemainderChangeState.Approved, ResultQuantity: { } result }
                        && SalesLinePriceCalculator.TryParseExact(change.Request.OrderedQuantityText, out var ordered) && result > ordered)
                    .SelectMany(change => new[] { change.Request.RequestedBy, change.Decision!.DecidedBy })]))]);
    }

    internal static ExceptionHistory ReplayExceptionHistory(IReadOnlyCollection<ExceptionHistoryStep> steps,
        IReadOnlyCollection<ExceptionHistoryLine> lines)
    {
        var orderWide = new List<string>();
        var priced = new List<(int LineNo, string Person, long Version)>();
        var raised = new List<(int LineNo, string Person, long Version, int Revision)>();
        var settled = new Dictionary<int, long>();
        var added = new Dictionary<int, long>();
        foreach (var step in steps.OrderBy(step => step.Version))
        {
            if (step is not { Before: { } before, After: { } after })
            {
                // An approval or withdrawal without its proof releases nobody; any other command binds its actor to the whole order.
                if (step.EventType is CommercialRevisedEvent or QuantityRevisedEvent or LinesRevisedEvent) orderWide.Add(step.Actor);
                continue;
            }

            try
            {
                switch (step.EventType)
                {
                    case CommercialRevisedEvent:
                        if (TouchedPrices(before, after) is not { } touched) orderWide.Add(step.Actor);
                        else priced.AddRange(touched.Select(line => (line, step.Actor, step.Version)));
                        break;
                    case QuantityRevisedEvent:
                        raised.AddRange(RaisedLines(before, after).Select(line => (line, step.Actor, step.Version, RevisionOf(after))));
                        break;
                    case LinesRevisedEvent:
                        foreach (var (line, hasPrice) in AddedLines(before, after))
                        {
                            added[line] = step.Version;
                            // Whoever adds a line owns its quantity, priced or not; a price of their own stays for good.
                            raised.Add((line, step.Actor, step.Version, RevisionOf(after)));
                            if (hasPrice) priced.Add((line, step.Actor, step.Version));
                        }

                        break;
                    case RevisionWithdrawnEvent:
                        // The withdrawn revision's quantities are gone with it; an earlier contribution is not.
                        var withdrawn = Number(before, "withdrawnRevision");
                        raised.RemoveAll(touch => touch.Revision == withdrawn);
                        break;
                    default:
                        foreach (var line in SettledLines(before, after)) settled[line] = step.Version;
                        break;
                }
            }
            catch (Exception exception) when (exception is JsonException or InvalidOperationException or KeyNotFoundException or FormatException or OverflowException)
            {
                if (step.EventType is CommercialRevisedEvent or QuantityRevisedEvent or LinesRevisedEvent) orderWide.Add(step.Actor);
            }
        }

        var byNumber = lines.OrderBy(line => line.LineNo).ToArray();
        var people = new Dictionary<int, List<(string Person, long Version, bool Raise)>>();
        foreach (var line in byNumber)
        {
            List<(string Person, long Version, bool Raise)> own =
            [
                .. priced.Where(touch => touch.LineNo == line.LineNo).Select(touch => (touch.Person, touch.Version, false)),
                .. raised.Where(touch => touch.LineNo == line.LineNo).Select(touch => (touch.Person, touch.Version, true)),
                .. (line.RemainderRaisers ?? []).Select(person => (person, 0L, false)),
            ];
            if (added.TryGetValue(line.LineNo, out var since))
            {
                own.AddRange(byNumber.Where(earlier => earlier.LineNo < line.LineNo
                        && (earlier.ProductId == line.ProductId || earlier.ReplacedByLineId == line.Id))
                    .SelectMany(earlier => people[earlier.LineNo]).Where(touch => touch.Version < since));
            }

            var free = settled.GetValueOrDefault(line.LineNo);
            people[line.LineNo] = [.. own.Where(touch => !touch.Raise || touch.Version > free)];
        }

        return new ExceptionHistory([.. orderWide.Distinct(StringComparer.Ordinal)],
            byNumber.ToDictionary(line => line.Id, line => (IReadOnlyList<string>)[.. people[line.LineNo].Select(touch => touch.Person).Distinct(StringComparer.Ordinal)]));
    }

    /// <summary>
    /// The lines whose written price a commercial revision changed: everything the line carries except the check and the exception the
    /// system makes. Null (not proven) for an unreadable picture, another set of lines, or a revision that changed neither a price nor a tax.
    /// </summary>
    private static IReadOnlyList<int>? TouchedPrices(string beforeJson, string afterJson)
    {
        if (FloorAudit(beforeJson) is not { } before || FloorAudit(afterJson) is not { } after
            || !before.Lines.Select(line => line.LineNo).Order().SequenceEqual(after.Lines.Select(line => line.LineNo).Order())
            || before.Lines.Select(line => line.LineNo).Distinct().Count() != before.Lines.Length)
        {
            return null;
        }

        static CommercialDraftFields Written(FloorAuditLine line) => line.Commercial() with { DiscountCheck = null, FloorException = null };
        var pairs = after.Lines.Select(line => (Was: before.Lines.Single(old => old.LineNo == line.LineNo), Now: line)).ToArray();
        int[] touched = [.. pairs.Where(pair => Written(pair.Was) != Written(pair.Now)).Select(pair => pair.Now.LineNo)];
        return touched.Length > 0 || pairs.Any(pair => !FloorJsonEquals(pair.Was.Tax.GetRawText(), pair.Now.Tax.GetRawText())) ? touched : null;
    }

    private static IEnumerable<int> RaisedLines(string beforeJson, string afterJson)
    {
        var before = Quantities(beforeJson);
        return [.. Quantities(afterJson).Where(line => line.Value > before[line.Key]).Select(line => line.Key)];

        static Dictionary<int, decimal> Quantities(string json)
        {
            using var picture = JsonDocument.Parse(json);
            return picture.RootElement.GetProperty("lines").EnumerateArray().ToDictionary(line => line.GetProperty("lineNo").GetInt32(),
                line => decimal.Parse(line.GetProperty("quantity").GetString()!, System.Globalization.NumberStyles.Number,
                    System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    private static IEnumerable<(int LineNo, bool HasPrice)> AddedLines(string beforeJson, string afterJson)
    {
        using var before = JsonDocument.Parse(beforeJson);
        using var after = JsonDocument.Parse(afterJson);
        var known = before.RootElement.GetProperty("lines").EnumerateArray().Select(line => line.GetProperty("lineNo").GetInt32()).ToHashSet();
        return [.. after.RootElement.GetProperty("lines").EnumerateArray()
            .Select(line => (LineNo: line.GetProperty("lineNo").GetInt32(), HasPrice: line.GetProperty("unitPrice").ValueKind != JsonValueKind.Null))
            .Where(line => !known.Contains(line.LineNo))];
    }

    /// <summary>
    /// The lines whose own exceptions this decision completed: it approved one of them on the line and none waits on it now. A line
    /// without an exception at that moment is not settled — nobody decided about it.
    /// </summary>
    private static IEnumerable<int> SettledLines(string beforeJson, string afterJson)
    {
        var before = FloorAudit(beforeJson)?.Lines ?? [];
        return [.. (FloorAudit(afterJson)?.Lines ?? []).Where(line => line.Commercial() is var now
                && before.SingleOrDefault(old => old.LineNo == line.LineNo)?.Commercial() is { } was
                && (Approved(now.DiscountCheck) && !Approved(was.DiscountCheck) || now.FloorException is { IsApproved: true } && was.FloorException is not { IsApproved: true })
                && (!SalesOrderDraft.NeedsDiscountExceptionApproval(now) || Approved(now.DiscountCheck))
                && (!SalesOrderDraft.IsBelowPriceFloor(now) || now.FloorException is { IsApproved: true }))
            .Select(line => line.LineNo)];

        static bool Approved(DiscountLimitCheckSnapshot? check) => check is { IsApproved: true };
    }

    private static int RevisionOf(string json) => Number(json, "revision");

    private static int Number(string json, string name)
    {
        using var picture = JsonDocument.Parse(json);
        return picture.RootElement.GetProperty(name).GetInt32();
    }
}
