using GoymenERP.BuildingBlocks.Certificates;
using GoymenERP.Modules.Purchasing.Domain.GoodsReceipts;
using GoymenERP.Modules.Purchasing.Domain.Quantities;
using GoymenERP.Modules.Purchasing.Domain.Requests;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

public enum PurchaseOrderStatus
{
    Draft = 1,
    Approved = 2,

    /// <summary>
    /// A1-3 (plan API-10, No.161 §2): an approved order whose not-yet-accepted remainder was cancelled in full — on every line,
    /// even after a partial acceptance. Only the ALS-D92 receipt adjustment can revive it; ordinary acceptance and breakdown stay closed.
    /// </summary>
    Cancelled = 3,
}

/// <summary>
/// A purchase commitment towards one supplier Party for one company (#275 §7.2). An approved
/// order is FUTURE supply: it is not physical stock and it books nothing in Inventory. What this
/// record tracks is shares only — ordered, broken down into technical lines, accepted, remaining.
/// The physical receipt, its lot/label and the stock movement belong to Inventory (T09), and a
/// second allocation engine is deliberately not built here. A2a-1 (TEK-01, ALS-D5): the order carries one currency (its Settings
/// money profile, <see cref="Money"/>) and each general line an optional manual price with a discount; tax, exchange rate, payment
/// plan and totals are later A2a slices.
/// Approval here is a state transition only; which approvals a purchase needs is policy (§8)
/// and is not chosen by this type.
/// <para>
/// This aggregate is the single authority for every share bound; each refusal carries a
/// <see cref="PurchasingRuleCodes"/> code. Line units are Settings identities; the Application
/// layer's verifier checks them against the Settings profile before a line is added.
/// </para>
/// </summary>
public sealed partial class PurchaseOrder
{
    private readonly List<PurchaseOrderLine> lines = [];
    private readonly List<PurchaseAcceptanceShare> acceptances = [];

    private PurchaseOrder(Guid id, Guid companyId, Guid supplierPartyId, Guid? sourceRequestId, DateTimeOffset now,
        PurchaseOrderMoney? money = null, string? preparedBy = null)
    {
        Money = money;
        PreparedBy = preparedBy is null ? null : RequireActor(preparedBy, nameof(preparedBy));
        Id = Identity.Require(id, nameof(id));
        CompanyId = Identity.Require(companyId, nameof(companyId));
        SupplierPartyId = Identity.Require(supplierPartyId, nameof(supplierPartyId));
        if (sourceRequestId == Guid.Empty)
        {
            throw new ArgumentException("Kimlik boş olamaz.", nameof(sourceRequestId));
        }

        SourceRequestId = sourceRequestId;
        CreatedAtUtc = now.ToUniversalTime();
        UpdatedAtUtc = CreatedAtUtc;
    }

    public Guid Id { get; }
    public Guid CompanyId { get; }
    public Guid SupplierPartyId { get; private set; }
    public Guid? SourceRequestId { get; }
    public PurchaseOrderStatus Status { get; private set; } = PurchaseOrderStatus.Draft;

    /// <summary>
    /// A2a-1 (TEK-01): the order's currency as the Settings money profile verified at opening, or null for an order opened
    /// without one (every line then "fiyat bekliyor", ALS-D18). Set once: with the order, or for an order without one by the approved
    /// revision that gives its first price (ALS-D9). A currency is never exchanged for another.
    /// </summary>
    public PurchaseOrderMoney? Money { get; private set; }
    /// <summary>
    /// The order's version. KLN-D130: EVERY version step — each command, and each recorded step a rebuild replays — clears the
    /// rejection mark (<see cref="Rejection"/>): any change of a rejected order sends it back to the approval inbox. AG-031: it also voids the line decisions. Only
    /// <see cref="Reject"/> sets the mark, after its own step.
    /// </summary>
    public long Version
    {
        get;
        private set
        {
            field = value;
            Rejection = null;
            lineDecisions = [];
        }
    } = 1;

    /// <summary>
    /// A2a-5a (ALS-D3, Fable F-015): the actor who prepared (opened) the order — the maker. The approver must be a different actor
    /// (<see cref="Approve"/>); an order whose preparer is unknown is never approved (fail-closed,
    /// <see cref="PurchasingRuleCodes.OrderMakerUnknown"/>). The store rebuilds it from the stored creator.
    /// </summary>
    public string? PreparedBy { get; private set; }

    /// <summary>
    /// A2a-5a: who approved the order and when; null while Draft, and null for an order approved before A2a-5a (its approver was
    /// not recorded; it is not invented).
    /// </summary>
    public PurchaseOrderApproval? Approval { get; private set; }
    public long? ApprovalVersion { get; private set; }

    /// <summary>A1-3 (No.161 §2): who cancelled the unaccepted remainder, when and why; null until <see cref="Cancel"/>.</summary>
    public PurchaseOrderCancellation? Cancellation { get; private set; }

    /// <summary>
    /// ALC-SC33 (FNS-D79/D80/D83): the exchange rate written on a foreign-currency order as a number, or null (no currency, the
    /// functional currency, or no default could be resolved at opening). Changed while Draft; after approval only by a revision another person approves (ALS-D9).
    /// </summary>
    public PurchaseOrderExchangeRate? ExchangeRate { get; private set; }

    /// <summary>ALC-SC33 (FNS-D91): the last recorded rate assignment or change (old rate, new rate, who, when, why); null while none.</summary>
    public PurchaseOrderExchangeRateChange? LastExchangeRateChange { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>Read-only views; the lists behind them never leave this record.</summary>
    public IReadOnlyList<PurchaseOrderLine> Lines => lines.AsReadOnly();

    public IReadOnlyList<PurchaseAcceptanceShare> Acceptances => acceptances.AsReadOnly();

    public static PurchaseOrder Create(Guid id, Guid companyId, Guid supplierPartyId, DateTimeOffset now, string? preparedBy = null) =>
        new(id, companyId, supplierPartyId, null, now, preparedBy: preparedBy);

    /// <summary>A2a-1: an order opened in <paramref name="money"/>'s currency (null: no currency; no line may then be priced).</summary>
    public static PurchaseOrder Create(Guid id, Guid companyId, Guid supplierPartyId, PurchaseOrderMoney? money, DateTimeOffset now,
        string? preparedBy = null) =>
        new(id, companyId, supplierPartyId, null, now, money, preparedBy);

    /// <summary>
    /// PUR-4a: an order opened towards a supplier for ONE request (A1-1: an APPROVED one, read by the service), whose lines bind to that request's
    /// lines at the quantity this supplier takes (multi-sourcing, Sinan #66 5738113623 §1: a request line may
    /// split across several orders; the sum of the shares never exceeds the line's need — the store enforces the
    /// sum across orders at approval, this record enforces the binding shape).
    /// </summary>
    public static PurchaseOrder CreateForRequest(Guid id, Guid companyId, Guid supplierPartyId, Guid sourceRequestId, DateTimeOffset now,
        string? preparedBy = null) =>
        new(id, companyId, supplierPartyId, Identity.Require(sourceRequestId, nameof(sourceRequestId)), now, preparedBy: preparedBy);

    /// <summary>A2a-1: <see cref="CreateForRequest(Guid, Guid, Guid, Guid, DateTimeOffset)"/> in <paramref name="money"/>'s currency.</summary>
    public static PurchaseOrder CreateForRequest(Guid id, Guid companyId, Guid supplierPartyId, Guid sourceRequestId, PurchaseOrderMoney? money,
        DateTimeOffset now, string? preparedBy = null) =>
        new(id, companyId, supplierPartyId, Identity.Require(sourceRequestId, nameof(sourceRequestId)), now, money, preparedBy);

    /// <summary>
    /// Sources an order from an APPROVED request of the SAME company (A1-1, ALS-D2/ALS-D16: an order is opened only
    /// for an approved need), copying its lines as general lines with their units. The request stays what it is; the
    /// order is the commitment. Sourcing the same request again is not refused here (the Σ-shares rule is the store's,
    /// at approval).
    /// </summary>
    public static PurchaseOrder FromRequest(Guid id, PurchaseRequest request, Guid supplierPartyId,
        Func<Guid> lineIds, DateTimeOffset now, string? preparedBy = null)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(lineIds);
        if (request.Status != PurchaseRequestStatus.Approved)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.RequestNotApproved,
                "Yalnız onaylı talepten sipariş açılabilir.");
        }

        var order = new PurchaseOrder(id, request.CompanyId, supplierPartyId, request.Id, now, preparedBy: preparedBy);
        foreach (var requestLine in request.Lines)
        {
            // B2c-2: this copy makes goods lines only; a service measure (saat) needs the Product owner's service answer.
            RequireServiceUnit(false, requestLine.Quantity.Unit);
            order.lines.Add(new PurchaseOrderLine(Identity.Require(lineIds(), nameof(lineIds)), requestLine.ProductId,
                requestLine.UnitId, requestLine.Quantity, PurchaseOrderLineKind.General, null, requestLine.Id,
                certificateRequest: requestLine.CertificateRequest,
                certificateFromRequest: requestLine.CertificateRequest != MaterialCertificateRequestsV1.NotSpecified));
        }

        return order;
    }

    public PurchaseOrderLine AddLine(long expectedVersion, Guid lineId, Guid productId, Guid unitId, Quantity ordered, DateTimeOffset now) =>
        AddLine(expectedVersion, lineId, productId, unitId, ordered, sourceRequestLineId: null, now);

    /// <summary>
    /// PUR-4a: a general line, optionally bound to one line of the order's source request (the share this
    /// supplier takes of that need). A binding needs the order to have a source request; the same request line
    /// is bound at most once per order (<see cref="PurchasingRuleCodes.DuplicateSourceLine"/>).
    /// </summary>
    public PurchaseOrderLine AddLine(long expectedVersion, Guid lineId, Guid productId, Guid unitId, Quantity ordered, Guid? sourceRequestLineId,
        DateTimeOffset now) =>
        AddLine(expectedVersion, lineId, productId, unitId, ordered, sourceRequestLineId, price: null, now);

    /// <summary>
    /// A2a-1 (TEK-01, ALS-D5, ALS-D18): a general line with an optional manual price (see <see cref="RequirePrice"/>); without one
    /// the line is "fiyat bekliyor" and the order is still approvable and receivable (ALS-D18).
    /// </summary>
    public PurchaseOrderLine AddLine(long expectedVersion, Guid lineId, Guid productId, Guid unitId, Quantity ordered, Guid? sourceRequestLineId,
        PurchaseOrderLinePrice? price, DateTimeOffset now) =>
        AddLine(expectedVersion, lineId, productId, unitId, ordered, sourceRequestLineId, price, isService: false, now);

    /// <summary>
    /// B2c-2 (SINAN-CEVAP 2026-12-09 on Issue #1189, comment 7560369948 item 4): a general line that buys a service (HZM) card when
    /// <paramref name="isService"/>, in kg, saat, sefer or adet (SINAN-CEVAP 7568477609 "Hizmette de kg olsun"); a service measure
    /// (saat) only on such a line (<see cref="PurchasingRuleCodes.ServiceLineUnitInvalid"/>). Every other rule is the goods line's.
    /// </summary>
    public PurchaseOrderLine AddLine(long expectedVersion, Guid lineId, Guid productId, Guid unitId, Quantity ordered, Guid? sourceRequestLineId,
        PurchaseOrderLinePrice? price, bool isService, DateTimeOffset now, string certificateRequest = MaterialCertificateRequestsV1.NotSpecified,
        bool certificateFromRequest = false)
    {
        RequireVersion(expectedVersion);
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Yalnız taslak siparişe satır eklenebilir.");
        Identity.Require(lineId, nameof(lineId));
        Identity.Require(productId, nameof(productId));
        Identity.Require(unitId, nameof(unitId));
        PurchaseCertificateRequest.Require(certificateRequest, nameof(certificateRequest));
        if (certificateFromRequest && (sourceRequestLineId is null || certificateRequest == MaterialCertificateRequestsV1.NotSpecified))
        {
            throw new ArgumentException("Talepten gelen sertifika seçimi bir talep satırı ve bir seçim ister.", nameof(certificateFromRequest));
        }

        if (ordered.IsZero)
        {
            throw new ArgumentOutOfRangeException(nameof(ordered), "Sipariş miktarı sıfırdan büyük olmalıdır.");
        }

        if (sourceRequestLineId is { } sourceLine)
        {
            Identity.Require(sourceLine, nameof(sourceRequestLineId));
            if (SourceRequestId is null)
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.SourceLineWithoutRequest,
                    "Talep satırına bağlı satır yalnız bir talebe açılmış siparişe eklenir.");
            }

            if (lines.Any(line => line.SourceRequestLineId == sourceLine))
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.DuplicateSourceLine,
                    "Aynı talep satırı bir siparişe ikinci kez bağlanamaz; pay tek satırda verilir.");
            }
        }

        RequireNewLineId(lineId);
        RequireServiceUnit(isService, ordered.Unit);
        if (price is not null)
        {
            RequirePrice(price, unitId, ordered);
        }

        var line = new PurchaseOrderLine(lineId, productId, unitId, ordered, PurchaseOrderLineKind.General, null, sourceRequestLineId, price,
            isService, certificateRequest, certificateFromRequest);
        lines.Add(line);
        Touch(now);
        return line;
    }

    /// <summary>
    /// Approves a Draft order with lines. A2a-5a (ALS-D3, Fable F-015): the approver is never the preparer — compared ordinally,
    /// as the database's binary collation does (<see cref="PurchasingRuleCodes.OrderSameActor"/>); an order whose preparer is
    /// unknown is refused (<see cref="PurchasingRuleCodes.OrderMakerUnknown"/>, fail-closed). The approval threshold (API-96)
    /// is A2a-5's, not this rule's.
    /// </summary>
    public void Approve(long expectedVersion, string approvedBy, DateTimeOffset now)
    {
        RequireNoServiceApprovalParticipant();
        ApproveCore(expectedVersion, approvedBy, now);
    }

    private void ApproveCore(long expectedVersion, string approvedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(approvedBy, nameof(approvedBy));
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Yalnız taslak sipariş onaylanabilir.");
        RequireNotRejected();
        RequireSupplierRevisionPrices();
        if (lines.Count == 0)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderWithoutLines, "Satırsız sipariş onaylanamaz.");
        }

        if (PreparedBy is null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderMakerUnknown,
                "Siparişi hazırlayan bilinmiyor; görev ayrılığı doğrulanamadığından onay verilmez.");
        }

        if (PurchaseActor.Same(PreparedBy, actor))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderSameActor,
                "Siparişi hazırlayan kişi aynı siparişi onaylayamaz (görev ayrılığı).");
        }

        Approval = new PurchaseOrderApproval(actor, now.ToUniversalTime());
        ApprovalVersion = checked(Version + 1);
        Status = PurchaseOrderStatus.Approved;
        // AG-031: a recorded line rejection outlives the company's setting, so the one approval drops that line too.
        var rejected = RejectedLineIds;
        decisionsAtApproval = lineDecisions;
        Touch(now);
        DropLines(rejected);
    }

    /// <summary>
    /// ALC-SC33 (FNS-D80): approval of an order whose currency is not <paramref name="functionalCurrencyId"/> needs a recorded rate
    /// into the functional currency (<see cref="PurchasingRuleCodes.OrderExchangeRateRequired"/>); every other rule is
    /// <see cref="Approve(long, string, DateTimeOffset)"/>'s. The rate is locked from here on (<see cref="SetExchangeRate"/>).
    /// </summary>
    public void Approve(long expectedVersion, string approvedBy, DateTimeOffset now, Guid functionalCurrencyId)
    {
        RequireNoServiceApprovalParticipant();
        ApproveCore(expectedVersion, approvedBy, now, functionalCurrencyId);
    }

    private void ApproveCore(long expectedVersion, string approvedBy, DateTimeOffset now, Guid functionalCurrencyId)
    {
        RequireVersion(expectedVersion);
        // KLN-D130: a rejected order is refused before any approval prerequisite is measured.
        RequireNotRejected();
        var functional = Identity.Require(functionalCurrencyId, nameof(functionalCurrencyId));
        if (Status == PurchaseOrderStatus.Draft && Money is { } money && money.CurrencyId != functional
            && (ExchangeRate is null || ExchangeRate.TargetCurrencyId != functional))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderExchangeRateRequired,
                "Döviz cinsinden siparişin kuru yok; kur girilmeden sipariş onaylanamaz.");
        }

        ApproveCore(expectedVersion, approvedBy, now);
    }

    /// <summary>
    /// AK-3 (SAT-D437): approval of an order with piece-unit general lines. Each such line without a snapshot takes the theoretical
    /// kg per piece the Product owner answered (<paramref name="theoreticalKilograms"/>, by line id) and keeps it from then on; a
    /// line already carrying one (a re-approval) keeps its own. A piece line without an answer refuses the whole approval
    /// (<see cref="PurchasingRuleCodes.TheoreticalKilogramsMissing"/>, fail-closed); an answer for any other line is an internal
    /// inconsistency. Every other rule is <see cref="Approve(long, string, DateTimeOffset, Guid)"/>'s (the version and Draft checks come first).
    /// </summary>
    public void Approve(long expectedVersion, string approvedBy, DateTimeOffset now, Guid functionalCurrencyId,
        IReadOnlyDictionary<Guid, PurchaseOrderLineTheoreticalKilograms> theoreticalKilograms)
    {
        RequireNoServiceApprovalParticipant();
        ApproveCore(expectedVersion, approvedBy, now, functionalCurrencyId, theoreticalKilograms);
    }

    private void ApproveCore(long expectedVersion, string approvedBy, DateTimeOffset now, Guid functionalCurrencyId,
        IReadOnlyDictionary<Guid, PurchaseOrderLineTheoreticalKilograms> theoreticalKilograms)
    {
        ArgumentNullException.ThrowIfNull(theoreticalKilograms);
        RequireVersion(expectedVersion);
        RequireNotRejected();
        var pending = lines.Where(line => line.NeedsTheoreticalKilograms && line.TheoreticalKilograms is null).ToArray();
        if (theoreticalKilograms.Keys.Any(id => pending.All(line => line.Id != id)))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant,
                "İç tutarsızlık: teorik kg/adet yalnız kaydı olmayan adetli genel satıra verilir.");
        }

        if (Status == PurchaseOrderStatus.Draft && pending.Any(line => !theoreticalKilograms.ContainsKey(line.Id)))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.TheoreticalKilogramsMissing,
                "Adetli satırın teorik kg kaynağı yok; sipariş onaylanamaz.");
        }

        ApproveCore(expectedVersion, approvedBy, now, functionalCurrencyId);
        foreach (var line in pending) line.RecordTheoreticalKilograms(theoreticalKilograms[line.Id]);
    }

    /// <summary>AK-3: the stored snapshot of a piece general line, put back on rebuild (no state rule; it was checked when recorded).</summary>
    internal void RestoreTheoreticalKilograms(Guid lineId, PurchaseOrderLineTheoreticalKilograms snapshot) =>
        lines.Single(line => line.Id == lineId).RecordTheoreticalKilograms(snapshot);

    /// <summary>
    /// ALC-SC33 (FNS-D79): the automatic default rate an order is opened with — the Settings resolver's SAT-D54/D170 answer for the
    /// order's business day. Assigned once, on a Draft order with a foreign currency and no rate yet; it is part of the opening and
    /// does not move the version.
    /// </summary>
    public void AssignDefaultExchangeRate(PurchaseOrderExchangeRate rate, string recordedBy, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(rate);
        var actor = RequireActor(recordedBy, nameof(recordedBy));
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderExchangeRateLocked, "Onaylanmış siparişin kuru değişmez.");
        if (ExchangeRate is not null || rate.Source != PurchaseOrderExchangeRateSource.Automatic)
        {
            throw new InvalidOperationException("Siparişin otomatik kuru yalnız açılışta ve bir kez atanır.");
        }

        RequireRateApplies(rate);
        ExchangeRate = rate;
        LastExchangeRateChange = new PurchaseOrderExchangeRateChange(null, rate, actor, now.ToUniversalTime(), null);
    }

    /// <summary>
    /// ALC-SC33 (FNS-D79/D80/D91): the preparer's change of the rate before approval. The rate is locked once the order is approved
    /// or cancelled (<see cref="PurchasingRuleCodes.OrderExchangeRateLocked"/>; a revision with re-approval is not built). The
    /// optional reason is recorded with the old and the new rate.
    /// </summary>
    public void SetExchangeRate(long expectedVersion, PurchaseOrderExchangeRate rate, string changedBy, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        ArgumentNullException.ThrowIfNull(rate);
        var actor = RequireActor(changedBy, nameof(changedBy));
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderExchangeRateLocked,
            "Sipariş kuru onayda kilitlenir; onaydan sonra kur yalnız yeniden onaylı revizyonla değişir.");
        RequireRateApplies(rate);
        var trimmed = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmed is { Length: > MaximumReasonLength })
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderExchangeRateReasonTooLong,
                $"Kur değişikliği gerekçesi en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
        }

        var previous = ExchangeRate;
        ExchangeRate = rate;
        LastExchangeRateChange = new PurchaseOrderExchangeRateChange(previous, rate, actor, now.ToUniversalTime(), trimmed);
        Touch(now);
    }

    private void RequireRateApplies(PurchaseOrderExchangeRate rate)
    {
        if (Money is not { } money || money.CurrencyId == rate.TargetCurrencyId)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderExchangeRateNotApplicable,
                "Para birimi olmayan veya kur hedefiyle aynı para birimindeki siparişe kur yazılmaz.");
        }
    }

    /// <summary>
    /// Store create only: the stored order's preparer is the actor of the create envelope. A draft built without one takes it; one built
    /// with another actor is refused, so the row, the audit and the returned order never disagree on who prepared it.
    /// </summary>
    internal void StampPreparer(string actor)
    {
        var preparer = RequireActor(actor, nameof(actor));
        if (PreparedBy is null)
        {
            PreparedBy = preparer;
        }
        else if (!string.Equals(PreparedBy, preparer, StringComparison.Ordinal))
        {
            throw new ArgumentException("Siparişin hazırlayanı açılış isteğini yapan kullanıcı olmalıdır.", nameof(actor));
        }
    }

    /// <summary>
    /// Store rebuild only: an order stored as approved before A2a-5a carries no approver. Its approval is replayed without one
    /// (the fact is not invented and the rule is not applied retroactively); every other shape goes through <see cref="Approve"/>.
    /// </summary>
    internal void RestoreLegacyApproval(long expectedVersion, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Yalnız taslak sipariş onaylanabilir.");
        if (lines.Count == 0)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderWithoutLines, "Satırsız sipariş onaylanamaz.");
        }

        Status = PurchaseOrderStatus.Approved;
        Touch(now);
    }

    /// <summary>
    /// Carves a technical line out of a general line (§7.2, §13: 1.000 general → 925 general +
    /// 75 technical). Allowed while Draft and after approval — that is the §7.2 case, a general
    /// purchase whose technical breakdown becomes known later; the total commitment never changes
    /// and the technical line keeps the general line's unit, only its product may differ. The
    /// general remainder plus its technical slices never exceed the first commitment, an already
    /// accepted general share cannot be sliced again, and a technical line cannot be broken down
    /// further. Whether a breakdown after approval needs a re-approval is §8 policy, not chosen here.
    /// </summary>
    public PurchaseOrderLine BreakDown(long expectedVersion, Guid generalLineId, Guid technicalLineId,
        Guid technicalProductId, Quantity slice, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        // Breakdown is open in Draft and Approved (pinned by tests). A1-3 added the third status, Cancelled, and with it this
        // guard, its own code and its test (ORG #288 P3-1): a cancelled order is never reported as "not approved".
        RequireNotCancelled();
        var general = FindLine(generalLineId);
        if (general.IsService)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.ServiceLineNotBreakable,
                "Hizmet satırı teknik kırılıma ayrılmaz.");
        }

        if (general.Kind != PurchaseOrderLineKind.General)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.TechnicalLineNotBreakable,
                "Teknik satır yeniden kırılamaz; kırılım yalnız genel satırdan yapılır.");
        }

        Identity.Require(technicalLineId, nameof(technicalLineId));
        Identity.Require(technicalProductId, nameof(technicalProductId));
        RequireNewLineId(technicalLineId);
        if (slice.IsZero)
        {
            throw new ArgumentOutOfRangeException(nameof(slice), "Kırılım miktarı sıfırdan büyük olmalıdır.");
        }

        if (slice.IsGreaterThan(general.RemainingQuantity))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.SliceExceedsRemaining,
                "Kırılım genel satırın kabul edilmemiş kalanını aşamaz; aynı pay ikinci kez kırılamaz.");
        }

        var technical = new PurchaseOrderLine(technicalLineId, technicalProductId, general.UnitId, slice,
            PurchaseOrderLineKind.Technical, general.Id, general.SourceRequestLineId, certificateRequest: general.CertificateRequest,
            certificateFromRequest: general.CertificateFromRequest);
        general.AddTechnicalSlice(slice);
        lines.Add(technical);
        Touch(now);
        return technical;
    }

    /// <summary>
    /// Records an accepted SHARE against a line (§13: 100 ton ordered, 40 accepted → 40 accepted +
    /// 60 remaining; 140 never). Share only: no lot, label, location or stock movement is created
    /// here. A duplicate acceptance id is the same receipt twice and is refused.
    /// <para>
    /// AG-177 (ALS-D114): <paramref name="permittedExcess"/> is what the overdelivery rule (and, above the approval threshold, its own
    /// approval) let through above the remainder; without it the share never passes the remainder. A closed line takes no
    /// excess. <paramref name="sliceLink"/> names the delivery slice the share came for; an unknown or old one is refused.
    /// </para>
    /// </summary>
    public PurchaseAcceptanceShare RecordAcceptance(long expectedVersion, Guid acceptanceId, Guid lineId,
        Quantity accepted, DateTimeOffset now, Quantity? permittedExcess = null, GoodsReceiptSliceLink? sliceLink = null)
    {
        RequireVersion(expectedVersion);
        RequireNotCancelled();
        RequireStatus(PurchaseOrderStatus.Approved, PurchasingRuleCodes.OrderNotApproved, "Kabul payı yalnız onaylı siparişe kaydedilir.");
        Identity.Require(acceptanceId, nameof(acceptanceId));
        if (acceptances.Any(share => share.AcceptanceId == acceptanceId))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DuplicateAcceptanceId, "Aynı kabul kaydı ikinci kez işlenemez.");
        }

        if (accepted.IsZero)
        {
            throw new ArgumentOutOfRangeException(nameof(accepted), "Kabul miktarı sıfırdan büyük olmalıdır.");
        }

        var line = FindLine(lineId);
        if (line.IsService)
        {
            // B2c-2 (SINAN-CEVAP 2026-12-09, #1189 7560369948 item 4 "Mal kabul atlansın"): no goods receipt, no stock entry.
            throw new PurchasingRuleException(PurchasingRuleCodes.ServiceLineNotReceivable,
                "Hizmet satırına mal kabul yapılmaz; hizmet alışı faturayla kapanır.");
        }

        var excess = accepted.IsGreaterThan(line.RemainingQuantity)
            ? accepted.Subtract(line.RemainingQuantity) : Quantity.Zero(line.Quantity.Unit);
        if (!excess.IsZero && (permittedExcess is not { } permitted || excess.IsGreaterThan(permitted) || GeneralLineOf(line).IsClosed || line.IsClosed))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.AcceptanceExceedsRemaining,
                "Kabul payı satırın kalan taahhüdünü aşamaz.");
        }

        if (sliceLink is not null)
        {
            GoodsReceiptScheduleOf(line.Id).Require(sliceLink);
        }

        line.AddAcceptedShare(accepted, excess);
        var share = new PurchaseAcceptanceShare(acceptanceId, line.Id, accepted, now.ToUniversalTime()) { CertificateRequest = line.CertificateRequest, DeliverySliceId = sliceLink?.SliceId };
        acceptances.Add(share);
        Touch(now);
        return share;
    }

    /// <summary>
    /// A1-3 (plan API-10; No.161 §2, Sinan 2026-10-27): cancels the WHOLE not-yet-accepted remainder of an APPROVED order — every
    /// line's remaining (committed − accepted − cancelled) becomes its cancelled share, even after a partial acceptance; there is
    /// no line- or quantity-level partial cancel. The accepted shares, the lines and the source request binding stay as they are;
    /// nothing physical or financial happens here (the remainder only leaves the future supply and the order's remaining,
    /// master INV-006: Onaylı − İptal − KabulNet − KesinRed/İade). The reason is required, never defaulted or cut.
    /// <para>
    /// Refusals: a Draft or an already cancelled order is <see cref="PurchasingRuleCodes.OrderNotCancellable"/>; an order with
    /// nothing left to cancel (every line fully accepted) is <see cref="PurchasingRuleCodes.OrderNothingToCancel"/> (fail-closed:
    /// a cancellation that cancels nothing is not recorded). Who may cancel is the service's permission, not this record's.
    /// </para>
    /// </summary>
    public void Cancel(long expectedVersion, string cancelledBy, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(cancelledBy, nameof(cancelledBy));
        if (Status != PurchaseOrderStatus.Approved)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNotCancellable,
                "Yalnız onaylı siparişin kabul edilmemiş kalanı iptal edilir.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderCancellationReasonRequired, "Sipariş kalanının iptali gerekçe ister.");
        }

        if (reason.Length > MaximumReasonLength)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderCancellationReasonTooLong,
                $"İptal gerekçesi en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
        }

        // SINAN-CEVAP 7581557712: a service line's invoiced part is not a cancellable remainder.
        if (lines.All(line => line.UninvoicedRemainder.IsZero))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNothingToCancel,
                "Siparişin kabul edilmemiş kalanı yok; iptal edilecek miktar bulunmuyor.");
        }

        foreach (var line in lines)
        {
            line.CancelRemainder();
        }

        Cancellation = new PurchaseOrderCancellation(actor, now.ToUniversalTime(), reason);
        cancellationHistory.Add(new(checked(Version + 1), Cancellation));
        Status = PurchaseOrderStatus.Cancelled;
        Touch(now);
    }

    /// <summary>
    /// SINAN-CEVAP 7581557712 (#1189, "Evet, faturasız kalan kapansın"): the owner store gives, under the order's line locks and just
    /// before a remainder cancel or a line closure, the quantity incoming invoices already bound to each service (HZM) line. Those
    /// commands then move only the uninvoiced remainder (6 of 10 saat invoiced → 4 cancelled or closed); the invoiced part stays, the
    /// line ends complete at it, and nothing invoice- or accounting-side happens. Every call replaces the whole set: a service line
    /// not named is reset to zero. The rebuild calls it with each stored closure's or cancel's own quantities (never the current
    /// bindings) and resets it once the history is replayed.
    /// </summary>
    internal void BindInvoicedServiceQuantities(IReadOnlyDictionary<Guid, Quantity> invoiced)
    {
        foreach (var line in lines.Where(line => line.IsService && line.Kind == PurchaseOrderLineKind.General))
        {
            line.BindInvoicedServiceQuantity(Quantity.Zero(line.Quantity.Unit));
        }

        foreach (var (lineId, quantity) in invoiced)
        {
            var line = lines.SingleOrDefault(candidate => candidate.Id == lineId)
                ?? throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant, "İç tutarsızlık: faturalanan hizmet satırı siparişte yok.");
            line.BindInvoicedServiceQuantity(quantity);
        }
    }

    /// <summary>
    /// API-11 (ALIS_F017 v1 §3.6, ALS-D10/D12/D87; plan API-11 "iptalden ayrı eksen"): closes the not-yet-accepted remainder of one
    /// GENERAL line of an APPROVED order (eksik teslim kapanışı). The general line's remaining and every one of its technical slices'
    /// remaining become their closed share, so the line's future supply (and its allocatable amount, §2) is zero; the accepted
    /// shares, the cancelled shares, the delivery schedule and the source request binding stay as they are. Nothing physical or
    /// financial happens here. The reason is required, never defaulted or cut (ALS-D12; the ALS-D10 in-tolerance suggestion needs
    /// the tolerance band, which is not decided: OPEN-004 / API-95, so no closure is reason-optional).
    /// <para>
    /// Refusals: a cancelled order is <see cref="PurchasingRuleCodes.OrderCancelled"/>; a Draft order is
    /// <see cref="PurchasingRuleCodes.LineNotClosable"/>; a technical slice is <see cref="PurchasingRuleCodes.LineClosureOnTechnicalLine"/>
    /// (its general line is closed instead); an already closed line is <see cref="PurchasingRuleCodes.LineAlreadyClosed"/>; a line with
    /// nothing left (fully accepted) is <see cref="PurchasingRuleCodes.LineNothingToClose"/> (fail-closed: a closure that closes
    /// nothing is not recorded). Who may close is the service's permission, not this record's.
    /// </para>
    /// </summary>
    public void CloseLine(long expectedVersion, Guid lineId, string closedBy, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(closedBy, nameof(closedBy));
        var line = RequireClosureTarget(lineId, PurchasingRuleCodes.LineNotClosable, "Yalnız onaylı siparişin satırı kapatılır.");
        if (line.IsClosed)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.LineAlreadyClosed, "Satır zaten kapalı.");
        }

        RequireClosureReason(reason, PurchasingRuleCodes.LineClosureReasonRequired, "Satır kapanışı gerekçe ister.",
            PurchasingRuleCodes.LineClosureReasonTooLong, "Kapanış gerekçesi");
        var slices = TechnicalSlicesOf(line.Id);
        // SINAN-CEVAP 7581557712: a fully invoiced service line has nothing left to close.
        if (line.UninvoicedRemainder.IsZero && slices.All(slice => slice.RemainingQuantity.IsZero))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.LineNothingToClose,
                "Satırın kabul edilmemiş kalanı yok; kapatılacak miktar bulunmuyor.");
        }

        line.CloseRemainder(new PurchaseOrderLineClosure(actor, now.ToUniversalTime(), reason!));
        foreach (var slice in slices)
        {
            slice.CloseRemainder(null);
        }

        Touch(now);
    }

    /// <summary>
    /// API-11 reopening (ALS-D10; ALIS_F017 v1 §3.6): returns a closed GENERAL line's closed share — its own and its technical
    /// slices' — to the remainder, so the opened remainder is future supply (and allocatable) again. Future allocations released by
    /// the closure do not come back (author reading, closed direction; ALS-D93 is its revival counterpart). The reason is required,
    /// never defaulted or cut. Refusals mirror <see cref="CloseLine"/>; a line that is not closed is
    /// <see cref="PurchasingRuleCodes.LineNotClosed"/>.
    /// </summary>
    public void ReopenLine(long expectedVersion, Guid lineId, string reopenedBy, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(reopenedBy, nameof(reopenedBy));
        var line = RequireClosureTarget(lineId, PurchasingRuleCodes.LineNotClosable, "Yalnız onaylı siparişin satırı yeniden açılır.");
        if (!line.IsClosed)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.LineNotClosed, "Satır kapalı değil; yeniden açılacak kapanış yok.");
        }

        RequireClosureReason(reason, PurchasingRuleCodes.LineReopenReasonRequired, "Satırın yeniden açılması gerekçe ister.",
            PurchasingRuleCodes.LineReopenReasonTooLong, "Yeniden açma gerekçesi");
        line.Reopen(new PurchaseOrderLineClosureChange(false, actor, now.ToUniversalTime(), reason!));
        foreach (var slice in TechnicalSlicesOf(line.Id))
        {
            slice.Reopen(null);
        }

        Touch(now);
    }

    /// <summary>
    /// A3 API-30 (ALS-D33, ALS-D21, master §7.3 "Miktar bazlı birden fazla termin dilimi desteklenir"): replaces the delivery schedule
    /// (termin dilimleri) of one GENERAL line with a full new set of quantity slices, each with its expected delivery date — the
    /// "sıra"s of hubvogal's bağlantı (ALS-D21: the bağlantı is the order line). The slices are numbered 1..n in the given order
    /// (<see cref="PurchaseOrderDeliverySlice.SliceNo"/>) and together equal the line's ordered quantity exactly (never more, never
    /// less: <see cref="PurchasingRuleCodes.ScheduleTotalMismatch"/>). A schedule is a plan only: it books no stock, no acceptance
    /// and no money, and it changes no share (ordered, technical, accepted, cancelled, remaining stay as they are).
    /// <para>
    /// Open while Draft and Approved (the §8.2 flow "onay → termin/yolda"; the breakdown precedent), refused on a cancelled order
    /// (<see cref="PurchasingRuleCodes.OrderCancelled"/>). A technical line is not scheduled on its own
    /// (<see cref="PurchasingRuleCodes.ScheduleOnTechnicalLine"/>): its quantity is already counted in its general line, whose
    /// schedule covers it. After a partial acceptance the received part's slices are locked (<see cref="RequireReceivedPortionKept"/>,
    /// ALS-D81). Between 1 and <see cref="MaximumScheduleSlices"/> slices, each with a distinct non-empty id, a quantity
    /// above zero in the line's unit and a delivery date; nothing is rounded, merged or reordered. Delay flagging (API-32) and who
    /// may write a schedule are not this record's rules.
    /// </para>
    /// </summary>
    public IReadOnlyList<PurchaseOrderDeliverySlice> SetLineDeliverySchedule(long expectedVersion, Guid lineId,
        IReadOnlyList<PurchaseOrderDeliverySliceInput> slices, string recordedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        RequireActor(recordedBy, nameof(recordedBy));
        ArgumentNullException.ThrowIfNull(slices);
        RequireNotCancelled();
        if (Status is not (PurchaseOrderStatus.Draft or PurchaseOrderStatus.Approved))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.InternalInvariant, "İç tutarsızlık: termin dilimi yalnız taslak veya onaylı siparişte kaydedilir.");
        }

        var line = FindLine(lineId);
        if (line.Kind != PurchaseOrderLineKind.General)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleOnTechnicalLine,
                "Termin dilimi genel satıra kaydedilir; teknik satırın miktarı genel satırın termininde sayılır.");
        }

        if (slices.Count == 0)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleEmpty, "Termin en az bir dilim içerir.");
        }

        if (slices.Count > MaximumScheduleSlices)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleTooManySlices,
                $"Bir satırın termini en fazla {MaximumScheduleSlices} dilimdir.");
        }

        var ids = new HashSet<Guid>();
        var total = Quantity.Zero(line.Quantity.Unit);
        var recorded = new List<PurchaseOrderDeliverySlice>(slices.Count);
        foreach (var slice in slices)
        {
            ArgumentNullException.ThrowIfNull(slice, nameof(slices));
            Identity.Require(slice.SliceId, nameof(slices));
            if (!ids.Add(slice.SliceId))
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleDuplicateSliceId, "Aynı termin dilimi kimliği ikinci kez kullanılamaz.");
            }

            if (slice.DeliveryDate == default)
            {
                throw new ArgumentException("Termin diliminin teslim tarihi gereklidir.", nameof(slices));
            }

            if (slice.Quantity.Unit != line.Quantity.Unit)
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.UnitMismatch, "Termin dilimi satırın biriminde olmalıdır.");
            }

            if (slice.Quantity.IsZero)
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleSliceNotPositive, "Termin diliminin miktarı sıfırdan büyük olmalıdır.");
            }

            total = total.Add(slice.Quantity);
            recorded.Add(new PurchaseOrderDeliverySlice(slice.SliceId, recorded.Count + 1, slice.Quantity, slice.DeliveryDate));
        }

        if (total.Value != line.Quantity.Value)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleTotalMismatch,
                "Termin dilimlerinin toplamı satırın sipariş miktarına eşit olmalıdır.");
        }

        RequireReceivedPortionKept(line, recorded);
        line.ReplaceDeliverySchedule(recorded, checked(Version + 1));
        // AG-031: a plan of dates changes nothing an approver decided on, so the line decisions stay (see the type's remark).
        var decided = lineDecisions;
        Touch(now);
        lineDecisions = decided;
        return line.DeliverySchedule;
    }

    /// <summary>
    /// AG-177 (R18 decision 5): the current delivery schedule a receipt of this line may be linked to — its general line's — with what
    /// the linked receipts already took from each slice. An undone share is free again; a definitive supplier return stays
    /// fulfilled, as it does for the line. A receipt recorded without a link is in no slice's total.
    /// </summary>
    public GoodsReceiptSchedule GoodsReceiptScheduleOf(Guid lineId)
    {
        var general = GeneralLineOf(FindLine(lineId));
        var received = new Dictionary<Guid, Quantity>();
        foreach (var share in acceptances.Where(share => share.DeliverySliceId is not null))
        {
            var undone = receiptAdjustments.Where(item => item.AcceptanceId == share.AcceptanceId && !(item.IsSupplierReturn && !item.ReplacementExpected))
                .Aggregate(Quantity.Zero(share.Quantity.Unit), (sum, item) => sum.Add(item.UndoQuantity));
            var sliceId = share.DeliverySliceId!.Value;
            received[sliceId] = received.GetValueOrDefault(sliceId, Quantity.Zero(share.Quantity.Unit)).Add(share.Quantity.Subtract(undone));
        }

        return new(general.DeliveryScheduleVersion, general.DeliverySchedule, received);
    }

    private PurchaseOrderLine GeneralLineOf(PurchaseOrderLine line) =>
        line.Kind == PurchaseOrderLineKind.General ? line : FindLine(line.ParentLineId!.Value);

    /// <summary>
    /// A3 API-30, Sinan #66 6816723313 madde 3 (ALS-D81): after a partial goods acceptance the schedule changes only for the remaining
    /// (not yet received) quantity; the received part is locked. A receipt names no slice, so the line's accepted share is read as
    /// covering the current schedule's slices in slice order (implementation reading, reversible): every slice the share covers whole
    /// stays in the new schedule at the same place with the same id, quantity and date; the slice the share ends in keeps its place,
    /// id and date and at least the received part of its quantity (only its unreceived rest may move to other slices or dates).
    /// Anything else is refused fail-closed (<see cref="PurchasingRuleCodes.ScheduleReceivedPortionLocked"/>). With no acceptance, or
    /// with no earlier schedule (the received part has no termin to lock), nothing is locked.
    /// </summary>
    private void RequireReceivedPortionKept(PurchaseOrderLine line, IReadOnlyList<PurchaseOrderDeliverySlice> next)
    {
        // A definitive supplier return remains fulfilled commitment; it does not unlock received schedule portions.
        var received = line.AcceptedQuantity.Add(line.DefinitiveReturnQuantity).Value;
        var current = line.DeliverySchedule;
        // AG-177: a receipt that names its slice locks that slice; only the rest is read as covering the slices in slice order.
        var linked = GoodsReceiptScheduleOf(line.Id).ReceivedBySlice;
        decimal LinkedPart(PurchaseOrderDeliverySlice slice) =>
            linked.TryGetValue(slice.SliceId, out var taken) ? Math.Min(taken.Value, slice.Quantity.Value) : 0m;
        var unlinked = Math.Max(0m, received - current.Sum(LinkedPart));
        for (var index = 0; index < current.Count; index++)
        {
            var before = current[index];
            var named = LinkedPart(before);
            var inOrder = Math.Min(unlinked, before.Quantity.Value - named);
            unlinked -= inOrder;
            var locked = named + inOrder;
            if (locked == 0m)
            {
                continue;
            }

            // A slice the share passes over (received whole, with more received after it) is kept exactly; the slice the share
            // ends in keeps at least its received part — its unreceived rest may shrink or grow on the same date.
            var whole = locked == before.Quantity.Value && unlinked > 0m;
            var after = index < next.Count ? next[index] : null;
            if (after is null || after.SliceId != before.SliceId || after.DeliveryDate != before.DeliveryDate
                || (whole ? after.Quantity.Value != before.Quantity.Value : locked > after.Quantity.Value))
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.ScheduleReceivedPortionLocked,
                    "Teslim alınan miktarın termini kilitlidir; yalnız kalan miktarın termini değiştirilebilir.");
            }
        }
    }

    /// <summary>A3 API-30: the most slices one line's schedule holds (the Sales order-line slice bound, <c>MaximumSlicesPerLine</c>).</summary>
    public const int MaximumScheduleSlices = 500;

    /// <summary>A1-3: the bound of a cancellation reason (the request decisions' bound); a longer text is refused, never cut.</summary>
    public const int MaximumReasonLength = 4000;

    /// <summary>A1-3: the actor column's bound.</summary>
    public const int MaximumActorLength = 128;

    /// <summary>
    /// A2a-1: the price rules, all refused with a stable code and never repaired — the order has a currency
    /// (<see cref="PurchasingRuleCodes.PriceCurrencyRequired"/>); the unit price is zero or more — an explicit 0 is a price whose
    /// line amount is 0, kept apart from no price ("fiyat bekliyor", ALS-D18; Sinan #66 6704170096), and on a zero price a discount
    /// can only be a percent or a zero amount (any positive amount exceeds the price: fail-closed, never a negative net); the price unit is the line's entry unit, because no conversion is published yet (ALS-D51/D58/D60,
    /// <see cref="PurchasingRuleCodes.PriceUnitConversionUnavailable"/>); the unit price and a discount amount carry at most the
    /// snapshot's <see cref="PurchaseOrderMoney.PriceScale"/> (A2a-1c, ALS-D72: the profile's unit-price scale, 4 for TRY; without
    /// one the amount scale, Ö2; never rounded) and fit the columns; a discount is a percent (0..100) OR an amount
    /// (0..unit price); and both the net unit price and the line amount are computable exactly at write time (#944 review A P2:
    /// a read never meets a price it cannot compute). No minimum price, margin or discount ceiling is decided for
    /// purchasing (ALS-D5 "elle"), so none is invented.
    /// </summary>
    private void RequirePrice(PurchaseOrderLinePrice price, Guid unitId, Quantity ordered, PurchaseOrderMoney? revisedMoney = null)
    {
        if ((revisedMoney ?? Money) is not { } money)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.PriceCurrencyRequired, "Fiyatlı satır siparişin para birimini ister.");
        }

        Identity.Require(price.PriceUnitId, nameof(price));
        if (price.UnitPrice < 0m)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.PriceNegative,
                "Birim fiyat negatif olamaz; fiyatı bilinmeyen satır fiyatsız bırakılır, açık 0 fiyat ayrı bir değerdir.");
        }

        if (price.PriceUnitId != unitId)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.PriceUnitConversionUnavailable,
                "Fiyat birimi satırın giriş birimi olmalıdır; birim çevrimi henüz yayımlanmadı, tutar hesaplanamıyor.");
        }

        RequireMoneyText(price.UnitPrice, money.PriceScale);
        if (price.DiscountPercent is not null && price.DiscountAmount is not null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DiscountKindConflict, "İskonto ya yüzde ya tutar olarak verilir; ikisi birden verilmez.");
        }

        if (price.DiscountPercent is { } percent
            && (percent < 0m || percent > 100m || BuildingBlocks.Monetary.Money.SignificantDecimals(percent) > PurchaseOrderLinePrice.PercentScale))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DiscountPercentOutOfRange,
                $"İskonto yüzdesi 0 ile 100 arasında ve en fazla {PurchaseOrderLinePrice.PercentScale} ondalık olmalıdır.");
        }

        if (price.DiscountAmount is { } amount)
        {
            if (amount < 0m || amount > price.UnitPrice)
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.DiscountExceedsPrice, "İskonto tutarı negatif olamaz ve birim fiyatı aşamaz.");
            }

            RequireMoneyText(amount, money.PriceScale);
        }

        RequireDeferral(price, money);
        try
        {
            _ = price.NetUnitPrice;
            _ = price.LineAmount(ordered.Value, money);
        }
        catch (OverflowException)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.PriceOutOfRange, "Fiyat, miktar ve iskonto hesabı decimal sınırını aşıyor.");
        }
    }

    /// <summary>
    /// A2a-2 (ALS-D38, ALS-D75 "Satış'la aynı"): a maturity surcharge is a percent (0..100, at most six decimals — the Sales bound) of the
    /// discounted unit price OR an amount per unit (zero or more, at most the price scale), never both, and never on a 0 unit price
    /// (Sinan, EK13). A deferred price typed directly as the unit price carries none (ALS-D76).
    /// </summary>
    private static void RequireDeferral(PurchaseOrderLinePrice price, PurchaseOrderMoney money)
    {
        if (!price.HasDeferral)
        {
            return;
        }

        if (price.DeferralPercent is not null && price.DeferralAmount is not null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DeferralKindConflict, "Vade farkı ya yüzde ya tutar olarak verilir; ikisi birden verilmez.");
        }

        if (price.UnitPrice == 0m)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DeferralOnZeroPrice, "0 fiyatlı satıra vade farkı girilmez.");
        }

        if (price.DeferralPercent is { } percent
            && (percent < 0m || percent > 100m || BuildingBlocks.Monetary.Money.SignificantDecimals(percent) > PurchaseOrderLinePrice.PercentScale))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DeferralPercentOutOfRange,
                $"Vade farkı yüzdesi 0 ile 100 arasında ve en fazla {PurchaseOrderLinePrice.PercentScale} ondalık olmalıdır.");
        }

        if (price.DeferralAmount is { } amount)
        {
            if (amount < 0m)
            {
                throw new PurchasingRuleException(PurchasingRuleCodes.DeferralAmountNegative, "Vade farkı tutarı negatif olamaz.");
            }

            RequireMoneyText(amount, money.PriceScale);
        }
    }

    private static void RequireMoneyText(decimal value, int scale)
    {
        if (BuildingBlocks.Monetary.Money.SignificantDecimals(value) > scale)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.PriceScaleExceeded,
                $"Tutar en fazla {scale} ondalık taşıyabilir; fazlası yuvarlanmaz, reddedilir.");
        }

        if (decimal.Truncate(decimal.Abs(value)).ToString(System.Globalization.CultureInfo.InvariantCulture).Length > PurchaseOrderLinePrice.MaximumIntegerDigits)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.PriceOutOfRange, "Tutar saklanan alanın tam sayı basamağını aşıyor.");
        }
    }

    /// <summary>
    /// B2c-2: a service measure (<see cref="QuantityUnit.Measure"/>: saat) is used only on a service line. A service line may be in
    /// kilograms (SINAN-CEVAP 7568477609 on Issue #1189, "Hizmette de kg olsun": e.g. contract painting is entered in kg).
    /// </summary>
    private static void RequireServiceUnit(bool isService, QuantityUnit unit)
    {
        if (!isService && unit == QuantityUnit.Measure)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.ServiceLineUnitInvalid,
                "Saat yalnız hizmet satırında kullanılır.");
        }
    }

    /// <summary>What is still expected from the supplier in one unit: future supply, never stock. A service line is no supply (B2c-2).</summary>
    public Quantity RemainingCommitment(QuantityUnit unit) =>
        lines.Where(line => line.Quantity.Unit == unit && !line.IsService)
            .Aggregate(Quantity.Zero(unit), (sum, line) => sum.Add(line.RemainingQuantity));

    private PurchaseOrderLine RequireClosureTarget(Guid lineId, string notApprovedCode, string notApprovedMessage)
    {
        if (Status == PurchaseOrderStatus.Cancelled)
        {
            // Fail-closed (ALIS_F017 v1 §2: the Cancelled / API-11 closed intersection): a cancelled order's lines are neither closed
            // nor reopened here; reviving them is the API-44/API-60 slice's (§3.8, ALS-D92).
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderCancelled, "Kalanı iptal edilmiş siparişin satırı kapatılmaz veya açılmaz.");
        }

        RequireStatus(PurchaseOrderStatus.Approved, notApprovedCode, notApprovedMessage);
        var line = FindLine(lineId);
        if (line.Kind != PurchaseOrderLineKind.General)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.LineClosureOnTechnicalLine,
                "Teknik kırılım satırı ayrı kapatılmaz veya açılmaz; bağlı olduğu genel satır kullanılır.");
        }

        return line;
    }

    private static void RequireClosureReason(string? reason, string requiredCode, string requiredMessage, string tooLongCode, string label)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new PurchasingRuleException(requiredCode, requiredMessage);
        }

        if (reason.Length > MaximumReasonLength)
        {
            throw new PurchasingRuleException(tooLongCode, $"{label} en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
        }
    }

    private List<PurchaseOrderLine> TechnicalSlicesOf(Guid generalLineId) =>
        lines.Where(candidate => candidate.Kind == PurchaseOrderLineKind.Technical && candidate.ParentLineId == generalLineId).ToList();

    private PurchaseOrderLine FindLine(Guid lineId) =>
        lines.FirstOrDefault(line => line.Id == lineId)
        ?? throw new PurchasingRuleException(PurchasingRuleCodes.LineNotFound, "Sipariş satırı bulunamadı.");

    private void RequireNewLineId(Guid lineId)
    {
        if (lines.Any(line => line.Id == lineId))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.DuplicateLineId, "Aynı sipariş satırı kimliği ikinci kez eklenemez.");
        }
    }

    private static string RequireActor(string? actor, string parameterName) =>
        string.IsNullOrWhiteSpace(actor) || actor.Length > MaximumActorLength
        || !string.Equals(actor, actor.Trim(), StringComparison.Ordinal)
            ? throw new ArgumentException("Aktör kimliği boş, kenar boşluklu veya çok uzun olamaz.", parameterName)
            : actor;

    private void RequireNotCancelled()
    {
        if (Status == PurchaseOrderStatus.Cancelled)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderCancelled,
                "Kalanı iptal edilmiş siparişe kabul payı veya kırılım eklenmez.");
        }
    }

    private void RequireStatus(PurchaseOrderStatus required, string code, string message)
    {
        if (Status != required)
        {
            throw new PurchasingRuleException(code, message);
        }
    }

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion != Version)
        {
            throw new PurchasingVersionConflictException(expectedVersion, Version);
        }
    }

    private void Touch(DateTimeOffset now)
    {
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
    }
}

/// <summary>A2a-5a (ALS-D3): the recorded approval of an order — who approved it (never its preparer) and when.</summary>
public sealed record PurchaseOrderApproval(string ApprovedBy, DateTimeOffset ApprovedAtUtc);

/// <summary>A1-3 (No.161 §2): the recorded cancellation of an order's unaccepted remainder — who, when and why.</summary>
public sealed record PurchaseOrderCancellation(string CancelledBy, DateTimeOffset CancelledAtUtc, string Reason);

/// <summary>API-11 (ALS-D10/D12): the recorded closure of a general line's unaccepted remainder — who, when and why.</summary>
public sealed record PurchaseOrderLineClosure(string ClosedBy, DateTimeOffset ClosedAtUtc, string Reason);

/// <summary>API-11 (ALS-D10/D12): one recorded closure (<paramref name="Closed"/> true) or reopening (false) of a general line.</summary>
public sealed record PurchaseOrderLineClosureChange(bool Closed, string RecordedBy, DateTimeOffset RecordedAtUtc, string Reason);

/// <summary>One recorded acceptance share. Not a receipt document and not a stock movement.</summary>
public sealed record PurchaseAcceptanceShare(Guid AcceptanceId, Guid LineId, Quantity Quantity, DateTimeOffset RecordedAtUtc)
{
    /// <summary>
    /// AG-177: the delivery slice the receipt was explicitly linked to; null when it named none or was recorded before links existed.
    /// </summary>
    public Guid? DeliverySliceId { get; init; }

    /// <summary>kural: the material certificate the line asked for when these goods came; a later revision does not move it.</summary>
    public string CertificateRequest { get; init; } = MaterialCertificateRequestsV1.NotSpecified;
}

/// <summary>A3 API-30 (ALS-D33): one requested delivery slice — its client id, its quantity in the line's unit and its expected delivery date.</summary>
public sealed record PurchaseOrderDeliverySliceInput(Guid SliceId, Quantity Quantity, DateOnly DeliveryDate);

/// <summary>
/// A3 API-30 (ALS-D33, ALS-D21): one recorded delivery slice (termin dilimi, hubvogal's "sıra") of a general line — its id, its
/// position 1..n ("Sıra No"), its quantity and its expected delivery date ("Sıra Tarih"). A plan, never stock or an acceptance.
/// </summary>
public sealed record PurchaseOrderDeliverySlice(Guid SliceId, int SliceNo, Quantity Quantity, DateOnly DeliveryDate);
