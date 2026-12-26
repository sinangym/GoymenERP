using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>ALS-D140: who decides a line follows from what the line buys.</summary>
public enum PurchaseOrderLineApprovalKind
{
    /// <summary>Stock or raw material: every goods line (a steel or scrap card).</summary>
    Stock = 1,

    /// <summary>Consumable, maintenance, warehouse or other expense line of one department.</summary>
    Department = 2,

    /// <summary>Investment or out-of-budget line.</summary>
    Investment = 3,
}

/// <summary>ALS-D136/ALS-D140: one approval a line needs. Every step of a line is a different person's.</summary>
public enum PurchaseOrderLineApprovalStep
{
    /// <summary>The purchasing manager (stock) or the responsible person of the line's department.</summary>
    Owner = 1,

    /// <summary>The general manager: every investment line, and a department line above the company's limit.</summary>
    GeneralManager = 2,

    /// <summary>The second manager: an investment line above the company's upper limit.</summary>
    SecondManager = 3,
}

/// <summary>What the whole order became with one recorded line decision.</summary>
public enum PurchaseOrderLineDecisionOutcome
{
    /// <summary>Another line, or another step of this line, still waits.</summary>
    Waiting = 1,

    /// <summary>Every line is decided and at least one is approved: the order is approved, its rejected lines are dropped.</summary>
    OrderApproved = 2,

    /// <summary>Every line is rejected: the order returned to its preparer (KLN-D130).</summary>
    OrderRejected = 3,
}

/// <summary>ALS-D136: the company's limits in the functional currency, entered in Settings; never defaulted here. An amount equal to a
/// limit is not above it. What is measured against them is <see cref="PurchaseOrder.LineApprovalAmount"/>'s rule alone.</summary>
public sealed record PurchaseOrderLineApprovalLimits
{
    public PurchaseOrderLineApprovalLimits(decimal departmentLimit, decimal investmentUpperLimit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(departmentLimit);
        ArgumentOutOfRangeException.ThrowIfNegative(investmentUpperLimit);
        DepartmentLimit = departmentLimit;
        InvestmentUpperLimit = investmentUpperLimit;
    }

    public decimal DepartmentLimit { get; }
    public decimal InvestmentUpperLimit { get; }
}

/// <summary>One recorded line decision at the order version it produced. Append-only; the store replays it on rebuild.</summary>
public sealed record PurchaseOrderLineDecision(long OrderVersionAfter, Guid LineId, PurchaseOrderLineApprovalKind Kind, Guid? DepartmentId,
    PurchaseOrderLineApprovalStep Step, bool Approved, string DecidedBy, DateTimeOffset DecidedAtUtc, string? Reason,
    PurchaseOrderLineDecisionOutcome Outcome, PurchaseOrderServiceLineRef? Service = null);

/// <summary>Where a decided or classified line of a member service order is, and the version of that order the approver saw. A refusal with
/// <see cref="WholeDocument"/> drops every line of the service order.
/// <see cref="PreparedBy"/> is who prepared that version; it is never the person who decides its line.</summary>
public sealed record PurchaseOrderServiceLineRef(Guid ServiceOrderId, long ServiceOrderVersion, bool WholeDocument = false, string PreparedBy = "");

/// <summary>One line that needs a decision: a general line of the order, or a line of a service order bound to it.</summary>
public sealed record PurchaseOrderApprovalLine(Guid Id, bool IsService, PurchaseOrderLineApprovalKind? Kind, Guid? DepartmentId, bool IsDropped,
    PurchaseOrderServiceLineRef? Service);

/// <summary>One recorded choice of a service or expense line's kind, at the order version it produced. Append-only, replayed on rebuild.</summary>
public sealed record PurchaseOrderLineClassification(long OrderVersionAfter, Guid LineId, PurchaseOrderLineApprovalKind Kind, Guid? DepartmentId,
    string ClassifiedBy, DateTimeOffset ClassifiedAtUtc, PurchaseOrderServiceLineRef? Service = null);

/// <summary>
/// AG-031 (ALS-D140, ALS-D141, ALS-D136, YOL-D72): the lines of a Draft order are decided one by one, each by its own approver. The order
/// moves only when EVERY general line is decided: then it is approved in the same step and the rejected lines are dropped (their whole
/// remainder is cancelled, the line stays in history), or, with no approved line, it returns to its preparer as KLN-D130's rejection.
/// Decisions belong to what was seen: a changed line, kind, supplier or rate voids the ones made so far; they stay in <see cref="LineDecisionHistory"/>.
/// ALS-D165: a changed price voids the decisions of its own line alone.
/// A delivery schedule changes neither quantity nor money and voids none, as it never took back the order's one approval. Whether a company uses line decisions at all, and who may take a step, is not this record's rule.
/// </summary>
public sealed partial class PurchaseOrder
{
    private readonly List<PurchaseOrderLineDecision> lineDecisionHistory = [];
    private readonly List<PurchaseOrderLineClassification> lineClassifications = [];
    private PurchaseOrderLineDecision[] lineDecisions = [];
    private PurchaseOrderLineDecision[] decisionsAtApproval = [];

    /// <summary>The decisions that still count at the current version.</summary>
    [JsonIgnore]
    public IReadOnlyList<PurchaseOrderLineDecision> LineDecisions => lineDecisions;

    /// <summary>Every recorded decision in version order, the voided ones included.</summary>
    [JsonIgnore]
    public IReadOnlyList<PurchaseOrderLineDecision> LineDecisionHistory => lineDecisionHistory.AsReadOnly();

    /// <summary>Every recorded choice of a line's kind in version order.</summary>
    [JsonIgnore]
    public IReadOnlyList<PurchaseOrderLineClassification> LineClassifications => lineClassifications.AsReadOnly();

    /// <summary>
    /// ALS-D141: the preparer, and no one else, says what a service or expense line is; a department line names its department, no other line does. A goods
    /// line is always stock and is not classified. Voids the decisions made so far, as every change does.
    /// </summary>
    public void ClassifyLine(long expectedVersion, Guid lineId, PurchaseOrderLineApprovalKind kind, Guid? departmentId, string classifiedBy,
        DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireServiceOrdersBound();
        var actor = RequireActor(classifiedBy, nameof(classifiedBy));
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Satır türü yalnız taslak siparişte seçilir.");
        if (PreparedBy is null)
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderMakerUnknown, "Siparişi hazırlayan bilinmiyor; satır türü seçilemez.");
        if (!PurchaseActor.Same(actor, PreparedBy))
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNotPreparer, "Satır türünü yalnız siparişi hazırlayan seçer.");
        var line = RequireApprovalLine(lineId);
        if (!line.IsService || kind is not (PurchaseOrderLineApprovalKind.Department or PurchaseOrderLineApprovalKind.Investment)
            || (kind == PurchaseOrderLineApprovalKind.Department) != departmentId.HasValue || departmentId == Guid.Empty)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalKindInvalid,
                "Satır türü yalnız hizmet/gider satırında seçilir; bölüm satırı bölümünü belirtir, yatırım satırı bölüm taşımaz.");
        }

        RecordClassification(new(checked(Version + 1), lineId, kind, departmentId, actor, now.ToUniversalTime(), line.Service));
    }

    /// <summary>Applies one recorded choice; the store's rebuild of a service line's choice calls it without the service order.</summary>
    internal void RecordClassification(PurchaseOrderLineClassification choice)
    {
        if (choice.OrderVersionAfter != Version + 1)
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant, "İç tutarsızlık: satır türü sipariş sürümünü izlemiyor.");
        if (choice.Service is null) lines.Single(item => item.Id == choice.LineId).Classify(choice.Kind, choice.DepartmentId);
        Touch(choice.ClassifiedAtUtc);
        lineClassifications.Add(choice);
    }

    /// <summary>
    /// The step <paramref name="lineId"/> waits for, or null when the line is decided. A line whose kind is not chosen, or whose amount
    /// or limit is not known, is refused by name: a missing limit never means "no limit".
    /// </summary>
    public PurchaseOrderLineApprovalStep? NextLineApprovalStep(Guid lineId, PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId)
    {
        var line = RequireApprovalLine(lineId);
        // A line dropped by an earlier approval stays dropped when the order is reopened by a supplier revision.
        if (line.IsDropped) return null;
        return NextStep(line, limits, functionalCurrencyId, rejecting: null);
    }

    private PurchaseOrderLineApprovalStep? NextStep(PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId,
        PurchaseOrderApprovalLine? rejecting)
    {
        if (IsLineRejected(line)) return null;
        var decided = DecisionsOn(line);
        var first = FirstStep(line);
        if (decided.Length == 0) return first;
        return decided.Length == 1 && NeedsFurtherStep(line, limits, functionalCurrencyId, rejecting) ? first + 1 : null;
    }

    /// <summary>
    /// Records one decision on one line. Never by the preparer; a line's second step never by the person who took its first; a rejection
    /// needs a reason and decides the line at once. The last decision also approves or returns the order, under every rule of
    /// <see cref="Approve(long, string, DateTimeOffset, Guid, IReadOnlyDictionary{Guid, PurchaseOrderLineTheoreticalKilograms})"/>.
    /// </summary>
    public PurchaseOrderLineDecisionOutcome DecideLine(long expectedVersion, Guid lineId, PurchaseOrderLineApprovalStep step, bool approved,
        string decidedBy, string? reason, DateTimeOffset now, PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId,
        IReadOnlyDictionary<Guid, PurchaseOrderLineTheoreticalKilograms> theoreticalKilograms)
    {
        RequireVersion(expectedVersion);
        RequireServiceOrdersBound();
        var actor = RequireActor(decidedBy, nameof(decidedBy));
        Identity.Require(functionalCurrencyId, nameof(functionalCurrencyId));
        ArgumentNullException.ThrowIfNull(theoreticalKilograms);
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Yalnız taslak siparişin satırına karar verilir.");
        RequireNotRejected();
        RequireSupplierRevisionPrices();
        RequireChecker(actor);
        var line = RequireApprovalLine(lineId);
        RequireNotAuthor(line, actor);
        if (NextLineApprovalStep(lineId, limits, functionalCurrencyId) is not { } next)
            throw new PurchasingRuleException(PurchasingRuleCodes.LineAlreadyDecided, "Satır zaten karara bağlandı.");
        if (step != next)
            throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalStepMismatch, "Satır bu onay adımını beklemiyor.");
        if (DecisionsOn(line).Any(item => PurchaseActor.Same(item.DecidedBy, actor)))
            throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalSameActor, "Aynı satırın iki onayını aynı kişi veremez.");
        if (!approved) { RequireLineRejectionReason(reason); RequireRejectable(line); }
        else if (reason is not null)
            throw new ArgumentException("Onay kararı gerekçe taşımaz.", nameof(reason));

        // The limit is read before the first approval is recorded, so an unknown one stops the line at its start, not half way.
        var lineDone = !approved || !NeedsFurtherStep(line, limits, functionalCurrencyId, rejecting: null) || step != FirstStep(line);
        var outcome = PurchaseOrderLineDecisionOutcome.Waiting;
        var rejecting = approved ? null : line;
        if (lineDone && ApprovalLines().Where(item => item.Id != lineId).All(item => IsDecided(item, limits, functionalCurrencyId, rejecting)))
        {
            // With service orders in it the order is approved by its own command, which checks their sources and writes them in one save.
            outcome = approved || ApprovalLines().Any(item => item.Id != lineId && !item.IsDropped && !IsLineRejected(item) && !SharesFate(item, rejecting))
                ? serviceMemberships.Count > 0 ? PurchaseOrderLineDecisionOutcome.Waiting : PurchaseOrderLineDecisionOutcome.OrderApproved
                : PurchaseOrderLineDecisionOutcome.OrderRejected;
        }

        RecordLineDecision(new(checked(Version + 1), lineId, KindOf(line), line.DepartmentId, step, approved, actor, now.ToUniversalTime(),
            reason, outcome, approved || line.Service is null ? line.Service : line.Service with { WholeDocument = IsSubcontract(line.Service.ServiceOrderId) }),
            functionalCurrencyId, theoreticalKilograms);
        return outcome;
    }

    /// <summary>
    /// Applies one decided step. The store's rebuild calls it with the recorded outcome and without kilograms (they come back from the
    /// lines), so a limit changed later never rewrites history.
    /// </summary>
    internal void RecordLineDecision(PurchaseOrderLineDecision decision, Guid functionalCurrencyId = default,
        IReadOnlyDictionary<Guid, PurchaseOrderLineTheoreticalKilograms>? theoreticalKilograms = null)
    {
        if (decision.OrderVersionAfter != Version + 1)
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant, "İç tutarsızlık: satır kararı sipariş sürümünü izlemiyor.");
        PurchaseOrderLineDecision[] current = [.. lineDecisions, decision];
        switch (decision.Outcome)
        {
            case PurchaseOrderLineDecisionOutcome.Waiting:
                Touch(decision.DecidedAtUtc);
                break;
            case PurchaseOrderLineDecisionOutcome.OrderApproved:
                // The order's approver is the person of the last approval; a closing rejection approves nothing.
                var approver = current.Last(item => item.Approved).DecidedBy;
                if (theoreticalKilograms is null) ApproveCore(Version, approver, decision.DecidedAtUtc);
                else ApproveCore(Version, approver, decision.DecidedAtUtc, functionalCurrencyId, theoreticalKilograms);
                if (!decision.Approved) DropLines([decision.LineId]); // the earlier rejections were dropped by the approval itself
                break;
            case PurchaseOrderLineDecisionOutcome.OrderRejected:
                Reject(Version, decision.DecidedBy, decision.Reason, decision.DecidedAtUtc);
                break;
            default:
                throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant, "İç tutarsızlık: satır kararının sonucu bilinmiyor.");
        }

        // After the version step: the step itself voids the current decisions (see Version).
        lineDecisions = current;
        lineDecisionHistory.Add(decision);
    }

    /// <summary>The lines an approval of the order drops: their rejection still counts at the current version.</summary>
    [JsonIgnore]
    public IReadOnlyList<Guid> RejectedLineIds => [.. lineDecisions.Where(item => !item.Approved).Select(item => item.LineId)];

    private void DropLines(IReadOnlyList<Guid> lineIds)
    {
        // A refused service line is dropped in its own service order.
        foreach (var lineId in lineIds.Where(id => lines.Any(item => item.Id == id)))
        {
            lines.Single(item => item.Id == lineId).Drop();
            foreach (var slice in TechnicalSlicesOf(lineId)) slice.CancelRemainder();
        }
    }

    private bool IsDecided(PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId,
        PurchaseOrderApprovalLine? rejecting) =>
        // An undecided line waits whatever its kind is; its missing kind is that line's own refusal, not this one's.
        line.IsDropped || IsLineRejected(line) || SharesFate(line, rejecting)
            || (DecisionsOn(line).Length > 0 && NextStep(line, limits, functionalCurrencyId, rejecting) is null);

    private PurchaseOrderApprovalLine RequireApprovalLine(Guid lineId) => FindApprovalLine(lineId)
        ?? throw (lines.Any(item => item.Id == lineId)
            ? new PurchasingRuleException(PurchasingRuleCodes.LineApprovalKindInvalid, "Karar genel satıra verilir; teknik satır ona bağlıdır.")
            : new PurchasingRuleException(PurchasingRuleCodes.LineNotFound, "Sipariş satırı bulunamadı."));

    private static PurchaseOrderLineApprovalKind KindOf(PurchaseOrderApprovalLine line) => line.IsService
        ? line.Kind ?? throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalKindRequired,
            "Hizmet/gider satırının türü seçilmemiş; hazırlayan bölüm ya da yatırım seçmelidir.")
        : PurchaseOrderLineApprovalKind.Stock;

    private static PurchaseOrderLineApprovalStep FirstStep(PurchaseOrderApprovalLine line) => KindOf(line) == PurchaseOrderLineApprovalKind.Investment
        ? PurchaseOrderLineApprovalStep.GeneralManager
        : PurchaseOrderLineApprovalStep.Owner;

    /// <summary>Whether the line, once its first approval is given, waits for a second one at these limits.</summary>
    public bool NeedsSecondLineApproval(Guid lineId, PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId) =>
        NeedsFurtherStep(RequireApprovalLine(lineId), limits, functionalCurrencyId, rejecting: null);

    /// <summary>ALS-D136's limits are the expense and investment lines'; a stock line has one approval.</summary>
    private bool NeedsFurtherStep(PurchaseOrderApprovalLine line, PurchaseOrderLineApprovalLimits? limits, Guid functionalCurrencyId,
        PurchaseOrderApprovalLine? rejecting)
    {
        var kind = KindOf(line);
        if (kind == PurchaseOrderLineApprovalKind.Stock) return false;
        if (limits is null)
            throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalLimitMissing, "Satır onayı limitleri Ayarlar'da tanımlı değil.");
        return LineApprovalAmount(kind, functionalCurrencyId, rejecting)
            > (kind == PurchaseOrderLineApprovalKind.Department ? limits.DepartmentLimit : limits.InvestmentUpperLimit);
    }

    /// <summary>
    /// The ONE place that says which amount an approval limit is compared with. ALS-D153: the TOTAL, over all departments, of the
    /// order's lines of the same approval kind, those of its bound service orders included, so an amount is not taken below the limit by splitting it into lines; excluding VAT,
    /// as every order price is; in the functional currency at the order's rate. A rejected or dropped line, or one that
    /// the decision being taken refuses, is not bought and is not counted. A line whose kind is not chosen yet is in no total: choosing
    /// it voids the decisions made so far. One missing price or rate makes the total unknown and stops the approval.
    /// </summary>
    public decimal LineApprovalAmount(PurchaseOrderLineApprovalKind kind, Guid functionalCurrencyId) =>
        LineApprovalAmount(kind, functionalCurrencyId, null);

    private decimal LineApprovalAmount(PurchaseOrderLineApprovalKind kind, Guid functionalCurrencyId, PurchaseOrderApprovalLine? rejecting) =>
        NetAmount(ApprovalLines().Where(item => item is { IsService: true, IsDropped: false } && item.Kind == kind
            && !SharesFate(item, rejecting) && !IsLineRejected(item)), functionalCurrencyId);

    /// <summary>One line's own amount on the same basis, for the approver to read; no limit is compared with it.</summary>
    public decimal LineNetAmount(Guid lineId, Guid functionalCurrencyId) => NetAmount([RequireApprovalLine(lineId)], functionalCurrencyId);

    private decimal NetAmount(IEnumerable<PurchaseOrderApprovalLine> counted, Guid functionalCurrencyId)
    {
        var rate = Money?.CurrencyId == functionalCurrencyId ? 1m
            : ExchangeRate is { } recorded && recorded.TargetCurrencyId == functionalCurrencyId ? recorded.Rate : (decimal?)null;
        // Compared exactly; only each line amount itself is rounded, once, by the shared calculator.
        var amounts = counted.Select(LineAmountOf).ToArray();
        return rate is not null && amounts.All(amount => amount is not null)
            ? amounts.Sum(amount => amount!.Value) * rate.Value
            : throw new PurchasingRuleException(PurchasingRuleCodes.LineApprovalAmountUnknown,
                "Aynı onay türündeki satırlardan birinin fiyatı veya siparişin kuru yok; toplam limitle karşılaştırılamaz.");
    }

    private static void RequireLineRejectionReason(string? reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderRejectionReasonRequired, "Satırın reddi gerekçe ister.");
        if (reason.Length > MaximumReasonLength)
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderRejectionReasonTooLong,
                $"Ret gerekçesi en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
    }
}
