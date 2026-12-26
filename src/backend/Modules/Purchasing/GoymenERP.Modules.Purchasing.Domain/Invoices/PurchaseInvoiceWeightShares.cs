using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>ALS-D162: where the kilograms of an invoice's share of a piece receipt come from.</summary>
public enum PurchaseInvoiceWeightBasis
{
    /// <summary>The invoice bills the whole receipt: the weighed kilograms, no question.</summary>
    WholeReceipt = 1,

    /// <summary>The pieces were declared equal in weight: the share follows the piece count.</summary>
    EqualWeight = 2,

    /// <summary>The pieces differ: the documented kilograms another person approved. The piece ratio is not used.</summary>
    DocumentedWeight = 3,

    /// <summary>The invoice bills everything that was left: what the returns and the earlier invoices did not take, no question.</summary>
    RemainingWeight = 4,

    /// <summary>Nobody has answered or approved yet. No figure may be derived.</summary>
    Waiting = 5,
}

public enum PurchaseInvoiceWeightSource { Document = 1, Scale = 2, Label = 3 }
public enum PurchaseInvoiceWeightStepKind { Answer = 1, Approve = 2, Reject = 3 }
public enum PurchaseInvoiceWeightState { NotAsked = 1, AnswerMissing = 2, WeightMissing = 3, ApprovalPending = 4, Decided = 5 }

/// <summary>
/// The decision in force. <see cref="ShareKg"/> is the resolved figure of this share when the reader resolved it. <see cref="AgreedKg"/> is the
/// kilograms an "equal" answer was given with and nobody accepted as different: it holds only while the equal share is that figure.
/// </summary>
public sealed record PurchaseInvoiceWeightDecision(PurchaseInvoiceWeightBasis Basis, decimal? DocumentedKg, int DecisionNo, ExactRatio? ShareKg = null,
    decimal? AgreedKg = null);

/// <summary>What the person who matched the invoice declares. The three figures are of the invoiced part; each may be absent.</summary>
public sealed record PurchaseInvoiceWeightAnswer(bool SameWeight, decimal? DocumentKg = null, decimal? ScaleKg = null, decimal? LabelKg = null,
    PurchaseInvoiceWeightSource? Source = null, string? Reason = null)
{
    public IReadOnlyList<decimal> Figures => [.. new[] { DocumentKg, ScaleKg, LabelKg }.OfType<decimal>()];

    public decimal? ChosenKg => Source switch
    {
        PurchaseInvoiceWeightSource.Document => DocumentKg,
        PurchaseInvoiceWeightSource.Scale => ScaleKg,
        PurchaseInvoiceWeightSource.Label => LabelKg,
        _ => null,
    };
}

/// <summary>One appended step; steps are never changed or deleted.</summary>
public sealed record PurchaseInvoiceWeightStep(int StepNo, int DecisionNo, PurchaseInvoiceWeightStepKind Kind, PurchaseInvoiceWeightAnswer? Answer,
    bool NeedsApproval, bool HasDifference, string? Reason, string ActorId, DateTimeOffset RecordedAtUtc);

/// <summary>
/// ALS-D162 (ASSUMPTION-ALSD162-1): the history of one invoice share's weight. An answer of "equal" without a contradicting figure is
/// in force at once; documented kilograms, figures that contradict or cannot be compared yet, and every change of a decision already in use,
/// of an approved weight or of an entry that waits need another person's approval. Until then the previous decision, if any, stays in force.
/// </summary>
public sealed class PurchaseInvoiceWeightLedger
{
    public const int WeightScale = 3;
    public const int ReasonMaximumLength = 2000;
    public const string NotAsked = "purchasing_invoice_weight_not_asked";
    public const string ApprovalNotPending = "purchasing_invoice_weight_approval_not_pending";
    public const string ExceedsReceipt = "purchasing_invoice_weight_exceeds_receipt";
    public const string UsedByReturnInvoice = "purchasing_invoice_weight_used_by_return_invoice";

    /// <summary>The same for a return invoice that is final: it has no cancellation yet, so the correction waits.</summary>
    public const string UsedByFinalReturnInvoice = "purchasing_invoice_weight_used_by_final_return_invoice";

    /// <summary>The equal share is not known yet, so nobody can see whether the entered kilograms contradict it.</summary>
    public const string EqualShareUnknown = "purchasing_invoice_weight_equal_share_unknown";

    /// <summary>The equal share became known, or moved, after the answer and is not the entered kilograms: the answer is given again.</summary>
    public const string ContradictsEqualShare = "purchasing_invoice_weight_contradicts_equal_share";

    private readonly List<PurchaseInvoiceWeightStep> steps = [];

    private PurchaseInvoiceWeightLedger() { }

    public IReadOnlyList<PurchaseInvoiceWeightStep> Steps => steps;
    public int Version => steps.Count;

    /// <summary>The decision in force; null while there is none.</summary>
    public PurchaseInvoiceWeightDecision? Decision { get; private set; }

    /// <summary>The latest answer, whatever became of it.</summary>
    public PurchaseInvoiceWeightStep? Latest { get; private set; }

    public PurchaseInvoiceWeightState State { get; private set; } = PurchaseInvoiceWeightState.AnswerMissing;

    public static PurchaseInvoiceWeightLedger Of(IEnumerable<PurchaseInvoiceWeightStep> history)
    {
        var ledger = new PurchaseInvoiceWeightLedger();
        foreach (var step in history.OrderBy(step => step.StepNo))
        {
            if (step.StepNo != ledger.Version + 1) throw Invalid();
            ledger.Append(step);
        }

        return ledger;
    }

    /// <param name="equalShareKg">What the piece ratio gives for this share; null when it cannot be known.</param>
    /// <param name="inUse">The invoice is final, so a decision in force may already be in the stock cost.</param>
    public PurchaseInvoiceWeightStep Answer(int expectedVersion, PurchaseInvoiceWeightAnswer answer, decimal? equalShareKg, bool inUse,
        string actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(answer);
        RequireVersion(expectedVersion);
        var person = Actor(actor); var reason = Reason(answer.Reason); var figures = answer.Figures;
        if (figures.Any(value => value <= 0m || value > PurchaseIncomingInvoice.MaximumStoredQuantity / 1000m || decimal.Round(value, WeightScale) != value))
            throw new ArgumentException("Kilo sıfırdan büyük ve en çok üç hanelidir.");
        if (answer.Source is { } source && !Enum.IsDefined(source)) throw new ArgumentException("Kilo kaynağı tanımsız.");
        // Equal pieces choose no figure; different pieces either name the figure that counts or give none and wait for it.
        if (answer.SameWeight ? answer.Source is not null : figures.Count > 0 && answer.ChosenKg is null || figures.Count == 0 && answer.Source is not null)
            throw new ArgumentException("Geçerli kilonun kaynağı seçilmelidir.");
        var difference = figures.Distinct().Count() > 1 || answer.SameWeight && equalShareKg is { } equal && figures.Any(value => value != equal);
        // Kilograms nobody can compare yet, an entry that waits and a weight two people settled are not put aside by one person.
        var needsApproval = answer.SameWeight ? difference || figures.Count > 0 && equalShareKg is null || inUse && Decision is not null || EntryWaits
            || Decision is { Basis: PurchaseInvoiceWeightBasis.DocumentedWeight } || Contradicts(Decision, equalShareKg) : figures.Count > 0;
        if (reason is null && (needsApproval || Version > 0)) throw new ArgumentException("Gerekçe zorunludur.");
        return Append(new(Version + 1, (Decision?.DecisionNo ?? 0) + 1, PurchaseInvoiceWeightStepKind.Answer, answer with { Reason = null },
            needsApproval, difference, reason, person, now.ToUniversalTime()));
    }

    /// <summary>ALS-D159: the documented weight of only the goods that went back. It is always a figure with its source and always waits for another person.</summary>
    public PurchaseInvoiceWeightStep AnswerReturn(int expectedVersion, PurchaseInvoiceWeightAnswer answer, string actor, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(answer);
        return answer is { SameWeight: false, Figures.Count: > 0 } ? Answer(expectedVersion, answer, null, true, actor, now)
            : throw new ArgumentException("İade edilen malın belgeli kilosu yazılmalıdır.");
    }

    /// <summary>Whether an entry that needed another person has not been decided, even when a later answer hid it.</summary>
    private bool EntryWaits => Enumerable.Reverse(steps).TakeWhile(step => step.Kind == PurchaseInvoiceWeightStepKind.Answer).Any(step => step.NeedsApproval);

    public static bool Contradicts(PurchaseInvoiceWeightDecision? decision, decimal? equalShareKg) =>
        decision?.AgreedKg is { } agreed && equalShareKg is { } equal && agreed != equal;

    /// <summary>Why the waiting "equal" entry cannot be approved: the approver must see the equal share its kilograms were compared with.</summary>
    public string? ApprovalStop(decimal? equalShareKg) =>
        State != PurchaseInvoiceWeightState.ApprovalPending || Latest!.Answer is not { SameWeight: true, Figures.Count: > 0 } ? null
        : equalShareKg is null ? EqualShareUnknown : Contradicts(Effect(Latest), equalShareKg) ? ContradictsEqualShare : null;

    /// <param name="equalShareKg">What the piece ratio gives for this share now; null when it cannot be known.</param>
    public PurchaseInvoiceWeightStep Decide(int expectedVersion, bool approve, string? note, decimal? equalShareKg, string actor, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var person = Actor(actor); var reason = Reason(note);
        if (State != PurchaseInvoiceWeightState.ApprovalPending)
            throw new PurchasingRuleException(ApprovalNotPending, "Onay bekleyen kilo yok.");
        if (Latest!.ActorId == person) throw new PurchasingRuleException(PurchaseIncomingInvoice.MakerChecker, "Kiloyu giren kişi onaylayamaz.");
        if (!approve && reason is null) throw new ArgumentException("Ret gerekçesi zorunludur.");
        if (approve && ApprovalStop(equalShareKg) is { } stop) throw new PurchasingRuleException(stop, "Kilo eşit payla karşılaştırılamıyor ya da uyuşmuyor.");
        return Append(new(Version + 1, Latest.DecisionNo, approve ? PurchaseInvoiceWeightStepKind.Approve : PurchaseInvoiceWeightStepKind.Reject,
            null, false, false, reason, person, now.ToUniversalTime()));
    }

    private PurchaseInvoiceWeightStep Append(PurchaseInvoiceWeightStep step)
    {
        if (step.Kind == PurchaseInvoiceWeightStepKind.Answer)
        {
            if (step.Answer is not { } answer || step.DecisionNo != (Decision?.DecisionNo ?? 0) + 1) throw Invalid();
            Latest = step;
            if (step.NeedsApproval) State = PurchaseInvoiceWeightState.ApprovalPending;
            else if (answer.SameWeight) InForce(step);
            else State = PurchaseInvoiceWeightState.WeightMissing;
        }
        else
        {
            if (State != PurchaseInvoiceWeightState.ApprovalPending || Latest is not { } pending || step.DecisionNo != pending.DecisionNo
                || step.ActorId == pending.ActorId) throw Invalid();
            if (step.Kind == PurchaseInvoiceWeightStepKind.Approve) InForce(pending);
            else State = Decision is null ? PurchaseInvoiceWeightState.AnswerMissing : PurchaseInvoiceWeightState.Decided;
        }

        steps.Add(step);
        return step;
    }

    private void InForce(PurchaseInvoiceWeightStep answer)
    {
        Decision = Effect(answer);
        State = PurchaseInvoiceWeightState.Decided;
    }

    /// <summary>A recorded difference was seen by the approver; without one the entered kilograms are one figure that must stay the equal share.</summary>
    public static PurchaseInvoiceWeightDecision Effect(PurchaseInvoiceWeightStep answer) => answer.Answer!.SameWeight
        ? new(PurchaseInvoiceWeightBasis.EqualWeight, null, answer.DecisionNo, AgreedKg: answer.HasDifference || answer.Answer.Figures.Count == 0 ? null : answer.Answer.Figures[0])
        : new(PurchaseInvoiceWeightBasis.DocumentedWeight, answer.Answer.ChosenKg ?? throw Invalid(), answer.DecisionNo);

    private void RequireVersion(int expected)
    {
        if (expected != Version) throw new PurchasingVersionConflictException(expected, Version);
    }

    private static string Actor(string value) => string.IsNullOrWhiteSpace(value) ? throw new ArgumentException("Kullanıcı zorunludur.") : value.Trim();
    private static string? Reason(string? value) => string.IsNullOrWhiteSpace(value) ? null
        : value.Trim() is { Length: <= ReasonMaximumLength } text ? text : throw new ArgumentException("Gerekçe çok uzun.");
    private static InvalidOperationException Invalid() => new("Fatura kilo payının geçmişi okunamadı.");
}

/// <summary>One invoice line's share of one weighed receipt, with an order or without one.</summary>
public sealed record PurchaseInvoiceWeighedShare(Guid InvoiceId, DateTimeOffset? FinalizedAtUtc, Guid InvoiceLineId, int LineNo, Guid GoodsAcceptanceId,
    Guid? GoodsAcceptanceLineId, decimal Quantity, decimal AcceptedQuantity, decimal ReceiptKg,
    IReadOnlyList<PurchaseInvoiceReceiptAdjustment> Adjustments, PurchaseInvoiceWeightDecision? Weight);

/// <summary>
/// A share with the kilograms it takes; null kilograms are not known, never zero. <see cref="Contradicted"/>: the "equal" answer in force was given
/// with kilograms that are not the equal share now, so the share waits for a new answer.
/// </summary>
public sealed record PurchaseInvoiceResolvedWeight(PurchaseInvoiceWeightBasis Basis, ExactRatio? Kilograms, ExactRatio? EqualKilograms, bool Impossible,
    bool Contradicted = false);

/// <summary>
/// The kilograms one invoice took of one receipt, after the invoices finalised before it, each with the returns its own match deducted.
/// The one place of the rule for the return invoice, the figures on screen and the stock cost's read port (ALS-D121 to ALS-D124, ALS-D162).
/// </summary>
public static class PurchaseInvoiceReceiptWeight
{
    /// <summary>Whether the share is of a receipt weighed as a whole. Kilogram lines, services and goods never weighed have no question.</summary>
    public static bool Applies(PurchaseInvoiceReceiptMatch match) =>
        match is { ServiceTypeId: null, Kilograms: { UnitIsKilogram: false, AcceptanceMeasuredKg: > 0m }, AcceptedQuantity: > 0m };

    public static PurchaseInvoiceWeighedShare Share(PurchaseIncomingInvoiceSnapshot invoice, PurchaseInvoiceReceiptMatch match) => Applies(match)
        ? new(invoice.Id, invoice.FinalizedAtUtc, match.InvoiceLineId, invoice.Lines.Single(line => line.Id == match.InvoiceLineId).LineNo, match.AcceptanceId, null,
            match.Quantity, match.AcceptedQuantity!.Value, match.Kilograms!.AcceptanceMeasuredKg!.Value, match.ReceiptAdjustments ?? [], match.Weight)
        : throw new ArgumentException("Kilo payı yalnız birlikte tartılan kabulde aranır.", nameof(match));

    public static PurchaseInvoiceResolvedWeight Resolve(PurchaseIncomingInvoiceSnapshot invoice, PurchaseInvoiceReceiptMatch match,
        IEnumerable<PurchaseIncomingInvoiceSnapshot> related) => Resolve(Share(invoice, match), Shares(related, match.AcceptanceId));

    public static IEnumerable<PurchaseInvoiceWeighedShare> Shares(IEnumerable<PurchaseIncomingInvoiceSnapshot> invoices, Guid acceptance) =>
        invoices.SelectMany(invoice => invoice.Matches.Where(match => match.AcceptanceId == acceptance && Applies(match)).Select(match => Share(invoice, match)));

    /// <param name="sameReceipt">Every share of the receipt, in any order; an invoice that is not final counts for itself only.</param>
    public static PurchaseInvoiceResolvedWeight Resolve(PurchaseInvoiceWeighedShare share, IEnumerable<PurchaseInvoiceWeighedShare> sameReceipt)
    {
        ExactRatio measured = share.ReceiptKg;
        var earlier = sameReceipt.Where(other => other.InvoiceId == share.InvoiceId ? other.LineNo < share.LineNo : other.FinalizedAtUtc is { } at
                && (share.FinalizedAtUtc is not { } own || at < own || at == own && other.InvoiceId.CompareTo(share.InvoiceId) < 0))
            .OrderBy(other => other.InvoiceId == share.InvoiceId).ThenBy(other => other.FinalizedAtUtc).ThenBy(other => other.InvoiceId).ThenBy(other => other.LineNo);
        ExactRatio? taken = 0m;
        PurchaseInvoiceResolvedWeight result = null!;
        var quantity = 0m; var documented = false;
        foreach (var bill in earlier.Append(share))
        {
            var undone = bill.Adjustments;
            var left = share.AcceptedQuantity - undone.Sum(step => step.UndoQuantity) - quantity;
            var kilograms = undone.Any(step => step.ReturnedKg is null) ? null : measured - taken - undone.Sum(step => step.ReturnedKg!.Value);
            var basis = bill.Quantity == left ? quantity == 0m && undone.Count == 0 ? PurchaseInvoiceWeightBasis.WholeReceipt : PurchaseInvoiceWeightBasis.RemainingWeight
                : bill.Weight?.Basis ?? PurchaseInvoiceWeightBasis.Waiting;
            // An unweighed return or an unanswered earlier invoice hides what is left, but not a figure two people documented.
            var known = bill.Quantity <= left && kilograms is { } rest && rest > 0m;
            var equal = !known ? (ExactRatio?)null
                : undone.Count == 0 && !documented ? (measured * bill.Quantity / share.AcceptedQuantity).Round(PurchaseInvoiceWeightLedger.WeightScale)
                : (kilograms!.Value * bill.Quantity / left).Round(PurchaseInvoiceWeightLedger.WeightScale);
            var contradicted = basis == PurchaseInvoiceWeightBasis.EqualWeight
                && PurchaseInvoiceWeightLedger.Contradicts(bill.Weight, equal?.Round(PurchaseInvoiceWeightLedger.WeightScale));
            if (contradicted) basis = PurchaseInvoiceWeightBasis.Waiting;
            var resolved = basis switch
            {
                PurchaseInvoiceWeightBasis.WholeReceipt or PurchaseInvoiceWeightBasis.RemainingWeight => known ? kilograms : null,
                PurchaseInvoiceWeightBasis.EqualWeight => equal,
                PurchaseInvoiceWeightBasis.DocumentedWeight when bill.Weight!.DocumentedKg is { } kg && !(kilograms is { } most && (ExactRatio)kg >= most) => kg,
                _ => null,
            };
            var impossible = basis == PurchaseInvoiceWeightBasis.DocumentedWeight && resolved is null;
            // Documented kilograms that no longer fit, because an earlier invoice or return moved, wait for a new entry.
            result = new(impossible ? PurchaseInvoiceWeightBasis.Waiting : basis, resolved, equal, impossible || kilograms is { } nothing && nothing <= 0m,
                contradicted);
            documented |= basis == PurchaseInvoiceWeightBasis.DocumentedWeight;
            (taken, quantity) = (taken + resolved, quantity + bill.Quantity);
        }

        return result;
    }
}
