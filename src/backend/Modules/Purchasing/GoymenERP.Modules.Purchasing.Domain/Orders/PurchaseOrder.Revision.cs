using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>One line whose price the revision changes. <paramref name="PreviousPrice"/> null: the line was approved without a price (ALS-D18).</summary>
public sealed record PurchaseOrderRevisionPrice(Guid LineId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseOrderLinePrice? PreviousPrice, PurchaseOrderLinePrice Price);

/// <summary>kural: one line asks for another material certificate. Goods received before keep the request they came under.</summary>
public sealed record PurchaseOrderRevisionCertificate(Guid LineId, string Previous, bool PreviousFromRequest, string Current);

/// <summary>The order's exchange rate, replaced. <paramref name="Previous"/> null: the order had none.</summary>
public sealed record PurchaseOrderRevisionRate(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseOrderExchangeRate? Previous, PurchaseOrderExchangeRate Current);

/// <summary>The money snapshot in a shape that can be read back; <see cref="PurchaseOrderMoney"/> itself is made only by its checks.</summary>
public sealed record PurchaseOrderRevisionMoney(Guid CurrencyId, string CurrencyCode, Guid ProfileId, long ProfileVersion, int Scale, int? UnitPriceScale)
{
    public static PurchaseOrderRevisionMoney Of(PurchaseOrderMoney money) =>
        new(money.CurrencyId, money.CurrencyCode, money.ProfileId, money.ProfileVersion, money.Scale, money.UnitPriceScale);

    public PurchaseOrderMoney ToMoney() => PurchaseOrderMoney.Of(CurrencyId, CurrencyCode, ProfileId, ProfileVersion, Scale, UnitPriceScale);
}

/// <summary>
/// What a revision changes, each with the value it replaces. New kinds of change are added as further optional members, so a stored plan
/// stays readable. <paramref name="Money"/>: the currency of an order opened without one; a price has no meaning before it.
/// </summary>
public sealed record PurchaseOrderRevisionPlan(IReadOnlyList<PurchaseOrderRevisionPrice> Prices,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseOrderRevisionMoney? Money = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseOrderRevisionCertificate>? Certificates = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseOrderRevisionRate? Rate = null)
{
    [JsonIgnore]
    public bool IsEmpty => Prices.Count == 0 && Certificates is not { Count: > 0 } && Rate is null;

    /// <summary>
    /// The revision in force when the proposal was made. Any later one lapses it, also when the figures look the same: 28 agreed with one
    /// supplier is not the 28 of the supplier the order went to, so a "make it 30" asked of the first does not reach the second (ALS-D115).
    /// </summary>
    public required int OrderRevisionNo { get; init; }
}

/// <summary>One approved revision at the order version it produced. Append-only; the store replays it on rebuild.</summary>
public sealed record PurchaseOrderAppliedRevision(Guid RevisionId, int RevisionNo, long OrderVersionAfter, PurchaseOrderRevisionPlan Plan, string Reason,
    string RequestedBy, DateTimeOffset RequestedAtUtc, string ApprovedBy, DateTimeOffset ApprovedAtUtc);

/// <summary>
/// ALS-D9 with ALS-D18 and kural: an approved order is revised by a proposal and another person's approval. Until then the approved
/// revision stays in force, so goods keep coming in: 20 t approved without a price, 20 t received, the invoice waits; the price of 30 is
/// approved and the invoice matches. A refusal leaves the order as it was. The order's own approval is not taken back.
/// </summary>
public sealed partial class PurchaseOrder
{
    public const string RevisionNothingChanged = "purchasing_order_revision_nothing_changed";
    public const string RevisionLineNotOpen = "purchasing_order_revision_line_not_open";
    public const string RevisionLineInvoiced = "purchasing_order_revision_line_invoiced";
    public const string RevisionPending = "purchasing_order_revision_pending";
    public const string RevisionNotPending = "purchasing_order_revision_not_pending";
    public const string RevisionOrderChanged = "purchasing_order_revision_order_changed";
    public const string RevisionSamePerson = "purchasing_order_revision_same_person";
    public const string RevisionNeedsLineApproval = "purchasing_order_revision_needs_line_approval";
    public const string RevisionCurrencyRequired = "purchasing_order_revision_currency_required";
    public const string RevisionRateInvoiced = "purchasing_order_revision_rate_invoiced";
    public const string RevisionRateRequired = "purchasing_order_revision_rate_required";
    public const int RevisionReasonMaximumLength = 1000;
    private readonly List<PurchaseOrderAppliedRevision> orderRevisions = [];

    [JsonIgnore]
    public IReadOnlyList<PurchaseOrderAppliedRevision> OrderRevisions => orderRevisions.AsReadOnly();

    /// <summary>The revision in force: 1 is the order as first approved; every later approval of a changed content is one more.</summary>
    [JsonIgnore]
    public int RevisionNo => checked(1 + SupplierRevision + servicePriceRevisions.Count + orderRevisions.Count);

    /// <summary>
    /// Whether the order is still the one something was asked on. Everything that waits for another person's approval on an order (a revision, a joint
    /// closure) keeps <see cref="RevisionNo"/> and asks here: any approved revision since, also to another supplier at the same figures, lapses it.
    /// </summary>
    public bool IsStillRevision(int askedOnRevisionNo) => askedOnRevisionNo == RevisionNo;

    /// <summary>
    /// The proposal checked against the order as it stands. <paramref name="invoicedLineIds"/>: the general lines a matched invoice already
    /// prices; an invoice that is only recorded is not one of them, it is the reason the price is entered. Its members may be the lines of
    /// a bound service document too: the order has one rate, so any matched invoice of it holds the rate.
    /// </summary>
    public PurchaseOrderRevisionPlan PlanRevision(IReadOnlyList<(Guid LineId, PurchaseOrderLinePrice Price)> prices, PurchaseOrderMoney? money,
        IReadOnlySet<Guid> invoicedLineIds, IReadOnlyList<(Guid LineId, string Certificate)>? certificates = null, PurchaseOrderExchangeRate? rate = null)
    {
        ArgumentNullException.ThrowIfNull(prices);
        if (prices.Select(item => item.LineId).Distinct().Count() != prices.Count
            || certificates is not null && certificates.Select(item => item.LineId).Distinct().Count() != certificates.Count)
            throw new PurchasingRuleException(RevisionNothingChanged, "Bir satır iki kez seçildi.");
        if (prices.Count > 0 && Money is null && money is null)
            throw new PurchasingRuleException(RevisionCurrencyRequired, "Siparişin para birimi yok; fiyatla birlikte seçilmelidir.");
        if (Money is not null && money is not null)
            throw new ArgumentException("Siparişin para birimi revizyonla değişmez.", nameof(money));
        var plan = new PurchaseOrderRevisionPlan([.. prices.Select(item => new PurchaseOrderRevisionPrice(item.LineId,
            lines.SingleOrDefault(line => line.Id == item.LineId)?.Price, item.Price))], money is null ? null : PurchaseOrderRevisionMoney.Of(money),
            certificates is not { Count: > 0 } ? null : [.. certificates.Select(item => (item, Line: lines.SingleOrDefault(line => line.Id == item.LineId)
                ?? throw new PurchasingRuleException(PurchasingRuleCodes.LineNotFound, "Sipariş satırı bulunamadı."))).Select(entry =>
                new PurchaseOrderRevisionCertificate(entry.item.LineId, entry.Line.CertificateRequest, entry.Line.CertificateFromRequest, entry.item.Certificate))],
            rate is null ? null : new(ExchangeRate, rate)) { OrderRevisionNo = RevisionNo };
        RequireRevisable(plan, invoicedLineIds);
        return plan;
    }

    /// <summary>Whether what the proposal replaces is still what the order says; a delivery changes none of it.</summary>
    public bool StillRevises(PurchaseOrderRevisionPlan plan, IReadOnlySet<Guid> invoicedLineIds)
    {
        try { RequireRevisable(plan, invoicedLineIds); return true; }
        catch (PurchasingRuleException) { return false; }
    }

    /// <summary>
    /// The general lines a price revision may touch: of an approved order, or of one whose remainder was cancelled after goods came. A line
    /// that was refused, or cancelled before anything came, is not bought.
    /// </summary>
    public bool IsRevisable(PurchaseOrderLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return line is { Kind: PurchaseOrderLineKind.General, IsDropped: false }
            && (Status == PurchaseOrderStatus.Approved || Status == PurchaseOrderStatus.Cancelled && !line.AcceptedQuantity.IsZero);
    }

    /// <summary>Whether receipts of the line, or of the general line it was carved from, may have come under different certificate requests.</summary>
    public bool CertificateWasRevised(Guid lineId)
    {
        var general = lines.SingleOrDefault(line => line.Id == lineId)?.ParentLineId ?? lineId;
        return orderRevisions.Any(item => item.Plan.Certificates?.Any(entry => entry.LineId == general) == true);
    }

    /// <summary>A material's certificate is asked for goods that are still to come: not on a cancelled order, not for a service, not when all came.</summary>
    public bool IsCertificateRevisable(PurchaseOrderLine line) => IsRevisable(line) && Status == PurchaseOrderStatus.Approved && !line.IsService
        && lines.Any(item => (item.Id == line.Id || item.ParentLineId == line.Id) && !item.RemainingQuantity.IsZero);

    /// <summary>
    /// Whether the order's rate turns the amount of an expense line into lira: one of its own, or one of a service document bound to it. The
    /// documents must be bound (<see cref="BindServiceOrderLines"/>); an order read without them does not answer "no".
    /// </summary>
    public bool RateMovesExpenseLine()
    {
        RequireServiceOrdersBound();
        return lines.Any(line => line.IsService && IsRevisable(line)) || ApprovalLines().Any(line => line is { Service: not null, IsDropped: false });
    }

    /// <summary>Puts the approved proposal in force. Nobody who prepared the order, entered a price of the line or proposed this one approves it.</summary>
    public void ApplyRevision(long expectedVersion, Guid revisionId, PurchaseOrderRevisionPlan plan, string reason, string requestedBy,
        DateTimeOffset requestedAt, IReadOnlySet<Guid> invoicedLineIds, string approvedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(approvedBy, nameof(approvedBy));
        ArgumentNullException.ThrowIfNull(plan);
        if (!IndependentPersonV1.MayDecide(actor, RevisionWorkers(plan, requestedBy)))
            throw new PurchasingRuleException(RevisionSamePerson, "Siparişi hazırlayan ya da fiyatı giren kişi revizyonu onaylayamaz.");
        if (!StillRevises(plan, invoicedLineIds))
            throw new PurchasingRuleException(RevisionOrderChanged, "İstekten sonra sipariş değişti ya da satırı faturalandı.");
        RecordRevision(new(revisionId, checked(RevisionNo + 1), checked(Version + 1), plan, RequireRevisionReason(reason), requestedBy,
            requestedAt.ToUniversalTime(), actor, now.ToUniversalTime()));
    }

    /// <summary>Everybody whose work the approver of <paramref name="plan"/> would be checking.</summary>
    public IReadOnlyList<string> RevisionWorkers(PurchaseOrderRevisionPlan plan, string requestedBy)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var own = ApprovalLines().Where(line => line.Service is null && (plan.Prices.Any(item => item.LineId == line.Id)
            || plan.Certificates?.Any(item => item.LineId == line.Id) == true));
        IEnumerable<string?> people = [.. own.SelectMany(AuthorsOf), PreparedBy, requestedBy];
        if (plan.Rate is not null) people = people.Append(LastExchangeRateChange?.ChangedBy).Concat(orderRevisions.Where(item => item.Plan.Rate is not null).Select(item => item.RequestedBy));
        return [.. people.OfType<string>().Distinct(StringComparer.Ordinal)];
    }

    /// <summary>Applies one recorded revision; the store's rebuild calls it alone. Who might approve then is not judged again.</summary>
    internal void RecordRevision(PurchaseOrderAppliedRevision revision)
    {
        if (revision.OrderVersionAfter != Version + 1 || revision.RevisionNo != RevisionNo + 1
            || orderRevisions.Any(item => item.RevisionId == revision.RevisionId))
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant, "İç tutarsızlık: sipariş revizyonu sürümü izlemiyor.");
        RequireRevisable(revision.Plan, new HashSet<Guid>());
        Money ??= revision.Plan.Money?.ToMoney();
        foreach (var item in revision.Plan.Prices) lines.Single(line => line.Id == item.LineId).ReplaceSupplierRevisionPrice(item.Price);
        // A technical line carries its general line's request.
        foreach (var item in revision.Plan.Certificates ?? [])
            foreach (var line in lines.Where(line => line.Id == item.LineId || line.ParentLineId == item.LineId)) line.ReviseCertificate(item.Current);
        if (revision.Plan.Rate is { } rate)
        {
            ExchangeRate = rate.Current;
            LastExchangeRateChange = new(rate.Previous, rate.Current, revision.RequestedBy, revision.ApprovedAtUtc, revision.Reason);
        }
        orderRevisions.Add(revision);
        Touch(revision.ApprovedAtUtc);
    }

    public static string RequireRevisionReason(string? reason) => !string.IsNullOrWhiteSpace(reason) && reason.Trim().Length <= RevisionReasonMaximumLength
        ? reason.Trim() : throw new ArgumentException("Gerekçe zorunludur.", nameof(reason));

    private void RequireRevisable(PurchaseOrderRevisionPlan plan, IReadOnlySet<Guid> invoicedLineIds)
    {
        ArgumentNullException.ThrowIfNull(plan); ArgumentNullException.ThrowIfNull(invoicedLineIds);
        if (Status is not (PurchaseOrderStatus.Approved or PurchaseOrderStatus.Cancelled))
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNotApproved, "Yalnız onaylı sipariş revize edilir.");
        if (plan.IsEmpty) throw new PurchasingRuleException(RevisionNothingChanged, "Değişen bir şey seçilmedi.");
        if (!IsStillRevision(plan.OrderRevisionNo))
            throw new PurchasingRuleException(RevisionOrderChanged, "Sipariş istekten sonra revize edildi.");
        var money = Money ?? plan.Money?.ToMoney();
        foreach (var item in plan.Certificates ?? [])
        {
            var line = lines.SingleOrDefault(candidate => candidate.Id == item.LineId)
                ?? throw new PurchasingRuleException(PurchasingRuleCodes.LineNotFound, "Sipariş satırı bulunamadı.");
            if (!IsCertificateRevisable(line)) throw new PurchasingRuleException(RevisionLineNotOpen, "Bu satırın sertifika talebi revize edilemez.");
            PurchaseCertificateRequest.Require(item.Current, nameof(plan));
            if (line.CertificateRequest != item.Previous || line.CertificateFromRequest != item.PreviousFromRequest)
                throw new PurchasingRuleException(RevisionOrderChanged, "Satırın sertifika talebi istekten sonra değişti.");
            if (item.Current == item.Previous) throw new PurchasingRuleException(RevisionNothingChanged, "Satırın sertifika talebi değişmedi.");
        }

        if (plan.Rate is { } rate)
        {
            if (!lines.Any(IsRevisable)) throw new PurchasingRuleException(RevisionLineNotOpen, "Bu siparişin kuru revize edilemez.");
            if (invoicedLineIds.Count > 0) throw new PurchasingRuleException(RevisionRateInvoiced, "Sipariş bir faturayla eşleşmiş; kuru artık değişmez.");
            if (money is null || money.CurrencyId == rate.Current.TargetCurrencyId)
                throw new PurchasingRuleException(PurchasingRuleCodes.OrderExchangeRateNotApplicable, "Dövizli olmayan siparişe kur yazılmaz.");
            if (ExchangeRate != rate.Previous) throw new PurchasingRuleException(RevisionOrderChanged, "Siparişin kuru istekten sonra değişti.");
            // Who typed it is not a change: the same rate of the same day written by hand is still the same rate.
            if (rate.Previous is { } old && (old.Rate, old.TargetCurrencyId, old.Kind, old.RateDay) == (rate.Current.Rate, rate.Current.TargetCurrencyId, rate.Current.Kind, rate.Current.RateDay))
                throw new PurchasingRuleException(RevisionNothingChanged, "Siparişin kuru değişmedi.");
        }

        if (plan.Prices.Count > 0 && money is null) throw new PurchasingRuleException(RevisionCurrencyRequired, "Siparişin para birimi yok.");
        foreach (var item in plan.Prices)
        {
            var line = lines.SingleOrDefault(candidate => candidate.Id == item.LineId)
                ?? throw new PurchasingRuleException(PurchasingRuleCodes.LineNotFound, "Sipariş satırı bulunamadı.");
            if (!IsRevisable(line)) throw new PurchasingRuleException(RevisionLineNotOpen, "Bu satırın fiyatı revize edilemez.");
            if (invoicedLineIds.Contains(line.Id))
                throw new PurchasingRuleException(RevisionLineInvoiced, "Satır bir faturayla eşleşmiş; fiyatı artık değişmez.");
            if (line.Price != item.PreviousPrice)
                throw new PurchasingRuleException(RevisionOrderChanged, "Satırın fiyatı istekten sonra değişti.");
            if (line.Price == item.Price) throw new PurchasingRuleException(RevisionNothingChanged, "Satırın fiyatı değişmedi.");
            RequirePrice(item.Price, line.UnitId, line.Quantity, money!);
        }
    }
}
