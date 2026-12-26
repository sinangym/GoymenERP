using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Domain.ShipmentRequests;

/// <summary>How one shipment request revision came about (AG-109, K-04).</summary>
public enum SalesShipmentRequestChange
{
    /// <summary>The first revision: Sales asks the line's delivery with a quantity, a date and an optional address.</summary>
    Requested = 1,

    /// <summary>A later revision of the same request (quantity, date or address); only the quantity difference is counted.</summary>
    Revised = 2,

    /// <summary>The not-yet-shipped remainder was withdrawn; the request keeps only what was already shipped against it.</summary>
    RemainderWithdrawn = 3,
}

/// <summary>
/// One revision of one shipment request. The request id never changes; every change appends the next revision; only the LAST
/// revision counts. <see cref="Quantity"/> is the request's total after this revision (shipped part included); <see cref="Delta"/>
/// is exactly what this revision moved on the line's requested total. <see cref="ShippedBefore"/> is the line's definitely shipped
/// total (line unit) when the request was FIRST recorded; every later revision carries it unchanged. Since the S29 recorded link
/// it is a record only: a request is served by the shipments linked to it, not by time.
/// </summary>
public sealed record SalesShipmentRequestRevision(
    Guid RequestId,
    int Revision,
    decimal Quantity,
    decimal Delta,
    DateOnly RequestedDate,
    string? DeliveryAddress,
    SalesShipmentRequestChange Change,
    string RecordedBy,
    DateTimeOffset RecordedAtUtc,
    string? Reason,
    decimal ShippedBefore = 0m);

/// <summary>One request's current state with the shipped quantity linked to it (S29 recorded link) and its open part.</summary>
public sealed record SalesShipmentRequestStatus(SalesShipmentRequestRevision Current, decimal Shipped, decimal Open);

/// <summary>
/// AG-109 — the shipment requests of ONE Sales order line (DEC-SAL-003 line delivery; K-04). Sales asks for the delivery of a share
/// of a product line (quantity, requested date, address); planning turns that share into a Logistics loading instruction. A
/// request <b>never moves stock</b>: physical stock leaves only with the definite shipment (K-04), recorded by Logistics.
/// <list type="bullet">
/// <item><b>Versioned:</b> a request keeps its id; every change appends a revision; only the last one counts; only the quantity
/// difference moves the line's requested total.</item>
/// <item><b>No double use:</b> the last revisions of the line's requests never add up to more than the line's quantity (the same
/// quantity is never requested twice). Every change moves <see cref="Version"/> by one, so two concurrent requests of the same line
/// are serialized by the optimistic token.</item>
/// <item><b>Shipped / open:</b> a request is served by the definite shipments of the instruction lines opened for it (S29 recorded
/// link); a request's open quantity = its quantity − its linked shipped part, never below 0 (8 t requested, 5 t shipped for it → 3 t
/// open).</item>
/// <item><b>Withdraw the remainder:</b> the request goes down to its shipped part; the line's right re-opens by the difference.</item>
/// </list>
/// </summary>
public sealed class SalesShipmentRequestLedger
{
    public const int MaximumQuantityScale = 3;

    /// <summary>Technical bound (payload size), not a business policy.</summary>
    public const int MaximumRevisions = 1000;

    public const int MaximumAddressLength = 1000;

    public const int MaximumReasonLength = SalesOrderDraft.MaximumNoteLength;

    public const int MaximumActorLength = SalesOrderDraft.MaximumActorLength;

    private readonly List<SalesShipmentRequestRevision> revisions = [];
    private int restoredCount;

    private SalesShipmentRequestLedger(Guid companyId, Guid orderId, Guid orderLineId, Guid unitId, DateTimeOffset now)
    {
        CompanyId = Identity.Require(companyId, nameof(companyId));
        OrderId = Identity.Require(orderId, nameof(orderId));
        OrderLineId = Identity.Require(orderLineId, nameof(orderLineId));
        UnitId = Identity.Require(unitId, nameof(unitId));
        CreatedAtUtc = now.ToUniversalTime();
        UpdatedAtUtc = CreatedAtUtc;
    }

    public Guid CompanyId { get; }

    public Guid OrderId { get; }

    public Guid OrderLineId { get; }

    /// <summary>The line's order unit; every quantity is in it (never converted).</summary>
    public Guid UnitId { get; }

    /// <summary>The sum of the LAST revision of every request of the line.</summary>
    public decimal RequestedQuantity { get; private set; }

    public DateTimeOffset CreatedAtUtc { get; }

    public DateTimeOffset UpdatedAtUtc { get; private set; }

    /// <summary>Optimistic concurrency: 0 for a line with no request yet (nothing stored), +1 on every change.</summary>
    public long Version { get; private set; }

    public IReadOnlyList<SalesShipmentRequestRevision> Revisions => revisions.AsReadOnly();

    public IReadOnlyList<SalesShipmentRequestRevision> PendingRevisions => revisions.Skip(restoredCount).ToArray();

    /// <summary>The last revision of every request, in the order the requests were first recorded.</summary>
    public IReadOnlyList<SalesShipmentRequestRevision> Requests =>
        [.. revisions.GroupBy(item => item.RequestId).Select(group => group.Last())];

    public SalesShipmentRequestRevision? Current(Guid requestId) => revisions.LastOrDefault(item => item.RequestId == requestId);

    /// <summary>A line's empty ledger (version 0): the first request stores it.</summary>
    public static SalesShipmentRequestLedger Empty(Guid companyId, Guid orderId, Guid orderLineId, Guid unitId, DateTimeOffset now) =>
        new(companyId, orderId, orderLineId, unitId, now);

    /// <summary>
    /// S29 recorded link: each request is served ONLY by what was shipped on instruction lines linked to
    /// it, never more than its quantity (a linked excess counts as independent); a shipment never serves two requests (an instruction
    /// line names one). Shipped without a link — declared independent, older than the link, or for another request — serves no
    /// request and counts in <see cref="Floor"/> as shipped. Cancelled shipments are already out of the owner's totals.
    /// </summary>
    public IReadOnlyList<SalesShipmentRequestStatus> Statuses(SalesLineShipped shippedOnLine)
    {
        var result = new List<SalesShipmentRequestStatus>();
        foreach (var request in Requests)
        {
            var served = Math.Min(request.Quantity, shippedOnLine.LinkedTo(request.RequestId));
            result.Add(new SalesShipmentRequestStatus(request, served, request.Quantity - served));
        }

        return result;
    }

    /// <summary>The line's open requested quantity: Σ request open parts.</summary>
    public decimal OpenQuantity(SalesLineShipped shippedOnLine) => Statuses(shippedOnLine).Sum(item => item.Open);

    /// <summary>
    /// S29 = a with the recorded link: the least the line (and its bound bağlantı share) may keep = what is
    /// definitely shipped + every request's not-yet-shipped part. THE single measure of the share decrease and withdrawal, the
    /// remainder and revision re-checks and R6's cap. 8 t shipped, then a 10 t request → 18; an 18 t request with 8 t shipped for it
    /// → 18; a 10 t request with 8 t shipped for it → 10; a 10 t request and 8 t shipped for another request or independent → 18; a
    /// 10 t request with 10 t shipped for it → 10.
    /// </summary>
    public decimal Floor(SalesLineShipped shippedOnLine) => Math.Max(0m, shippedOnLine.Total) + OpenQuantity(shippedOnLine);

    /// <summary>The floor of a line that may have no ledger yet (no request: just the shipped quantity).</summary>
    public static decimal FloorOf(SalesShipmentRequestLedger? ledger, SalesLineShipped shippedOnLine) =>
        ledger?.Floor(shippedOnLine) ?? Math.Max(0m, shippedOnLine.Total);

    /// <summary>
    /// A new request on the line: the line must be open (<paramref name="line"/>), the quantity positive and within the line's scale,
    /// and the requests of the line never above its quantity. A refusal changes nothing.
    /// </summary>
    public SalesShipmentRequestRevision Request(long expectedVersion, Guid requestId, SalesShipmentRequestLine line, decimal quantity,
        DateOnly requestedDate, string? deliveryAddress, SalesLineShipped shippedOnLine, string actorId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        ArgumentNullException.ThrowIfNull(line);
        Identity.Require(requestId, nameof(requestId));
        RequireLine(line);
        if (revisions.Any(item => item.RequestId == requestId))
        {
            throw new SalesRuleException(SalesRuleCodes.DuplicateLineId, "Bu sevk talebi kimliği zaten var; değişiklik yeni sürümdür.");
        }

        var amount = RequireQuantity(quantity, line.QuantityScale);
        var shippedBefore = RequireShipped(shippedOnLine);
        return Append(new SalesShipmentRequestRevision(requestId, 1, amount, amount, requestedDate, RequireAddress(deliveryAddress),
            SalesShipmentRequestChange.Requested, RequireActor(actorId), now.ToUniversalTime(), null, shippedBefore.Total), line,
            shippedBefore, now);
    }

    /// <summary>
    /// A new revision of the same request: the new total quantity is positive and never below what was already shipped against it
    /// (<paramref name="shippedOnLine"/> attributed as in <see cref="Statuses"/>); only the difference is counted against the line.
    /// </summary>
    public SalesShipmentRequestRevision Revise(long expectedVersion, Guid requestId, SalesShipmentRequestLine line, decimal quantity,
        DateOnly requestedDate, string? deliveryAddress, SalesLineShipped shippedOnLine, string actorId, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        ArgumentNullException.ThrowIfNull(line);
        RequireLine(line);
        var current = Current(requestId) ?? throw new SalesRuleException(SalesRuleCodes.ShipmentRequestNotFound,
            "Sevk talebi bu satırda bulunamadı.");
        var amount = RequireQuantity(quantity, line.QuantityScale);
        var shipped = Statuses(shippedOnLine).First(item => item.Current.RequestId == requestId).Shipped;
        if (amount < shipped)
        {
            throw new SalesRuleException(SalesRuleCodes.ShipmentRequestQuantityInvalid,
                "Sevk talebi, ona karşı sevk edilmiş miktarın altına inemez.");
        }

        var address = RequireAddress(deliveryAddress);
        if (amount == current.Quantity && requestedDate == current.RequestedDate
            && string.Equals(address, current.DeliveryAddress, StringComparison.Ordinal))
        {
            throw new SalesRuleException(SalesRuleCodes.ContractAllocationUnchanged, "Yeni sürüm hiçbir şeyi değiştirmiyor.");
        }

        return Append(current with
        {
            Revision = current.Revision + 1,
            Quantity = amount,
            Delta = amount - current.Quantity,
            RequestedDate = requestedDate,
            DeliveryAddress = address,
            Change = SalesShipmentRequestChange.Revised,
            RecordedBy = RequireActor(actorId),
            RecordedAtUtc = now.ToUniversalTime(),
            Reason = RequireReason(reason, required: false),
        }, line, RequireShipped(shippedOnLine), now);
    }

    /// <summary>
    /// Withdraws the not-yet-shipped remainder (reason required): the request keeps only its shipped part; the line's right re-opens.
    /// Allowed on a closed line too (it only lowers).
    /// </summary>
    public SalesShipmentRequestRevision WithdrawRemainder(long expectedVersion, Guid requestId, SalesLineShipped shippedOnLine, string actorId,
        string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var current = Current(requestId) ?? throw new SalesRuleException(SalesRuleCodes.ShipmentRequestNotFound,
            "Sevk talebi bu satırda bulunamadı.");
        var text = RequireReason(reason, required: true);
        var shipped = Statuses(shippedOnLine).First(item => item.Current.RequestId == requestId).Shipped;
        if (shipped >= current.Quantity)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict, "Sevk talebinin geri çekilecek açık kalanı yok.");
        }

        var revision = current with
        {
            Revision = current.Revision + 1,
            Quantity = shipped,
            Delta = shipped - current.Quantity,
            Change = SalesShipmentRequestChange.RemainderWithdrawn,
            RecordedBy = RequireActor(actorId),
            RecordedAtUtc = now.ToUniversalTime(),
            Reason = text,
        };
        revisions.Add(revision);
        RequestedQuantity += revision.Delta;
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
        return revision;
    }

    /// <summary>Rebuilds a stored ledger (persistence only) by replaying its revisions under the same arithmetic; a corrupt row is refused.</summary>
    public static SalesShipmentRequestLedger Restore(Guid companyId, Guid orderId, Guid orderLineId, Guid unitId,
        decimal storedRequested, DateTimeOffset createdAtUtc, long storedVersion, DateTimeOffset updatedAtUtc,
        IReadOnlyList<SalesShipmentRequestRevision> stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        try
        {
            var ledger = new SalesShipmentRequestLedger(companyId, orderId, orderLineId, unitId, createdAtUtc);
            var requested = 0m;
            foreach (var revision in stored)
            {
                var previous = ledger.Current(revision.RequestId);
                if (revision.Revision != (previous is null ? 1 : previous.Revision + 1) || revision.Quantity < 0m
                    || revision.Delta != revision.Quantity - (previous?.Quantity ?? 0m)
                    || (previous is null) != (revision.Change == SalesShipmentRequestChange.Requested)
                    || !Enum.IsDefined(revision.Change) || string.IsNullOrWhiteSpace(revision.RecordedBy)
                    || revision.ShippedBefore < 0m || (previous is not null && revision.ShippedBefore != previous.ShippedBefore))
                {
                    throw new InvalidOperationException("Kayıtlı sevk talebi sürümleri tutarsız.");
                }

                ledger.revisions.Add(revision);
                requested += revision.Delta;
            }

            if (requested != storedRequested || requested < 0m || storedVersion < 1)
            {
                throw new InvalidOperationException("Kayıtlı sevk talebi toplamı ya da sürümü sürümlerle uyuşmuyor.");
            }

            ledger.RequestedQuantity = requested;
            ledger.Version = storedVersion;
            ledger.UpdatedAtUtc = updatedAtUtc.ToUniversalTime();
            ledger.restoredCount = ledger.revisions.Count;
            return ledger;
        }
        catch (ArgumentException exception)
        {
            throw new InvalidOperationException("Kayıtlı sevk talebi olguları kuralları karşılamıyor.", exception);
        }
    }

    private SalesShipmentRequestRevision Append(SalesShipmentRequestRevision revision, SalesShipmentRequestLine line, SalesLineShipped shippedOnLine,
        DateTimeOffset now)
    {
        if (revisions.Count >= MaximumRevisions)
        {
            throw new SalesRuleException(SalesRuleCodes.TooManyLines, $"Bir satır en fazla {MaximumRevisions} sevk talebi sürümü taşır.");
        }

        if (RequestedQuantity + revision.Delta > line.LineQuantity)
        {
            throw new SalesRuleException(SalesRuleCodes.ShipmentRequestExceedsLine,
                "Satırın sevk talepleri satır miktarını aşamaz; aynı miktar iki talepte kullanılamaz. Açık hak: "
                + (line.LineQuantity - RequestedQuantity).ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        revisions.Add(revision);
        // R6 with S29 (e): the determined share must still cover shipped + every open request after this change.
        if (revision.Delta > 0m && line.DeterminedQuantity is { } determined && Floor(shippedOnLine) > determined)
        {
            revisions.RemoveAt(revisions.Count - 1);
            throw new SalesRuleException(SalesRuleCodes.ShipmentRequestAboveDetermination,
                "Talep, satır için belirlenmiş ürün miktarını aşıyor (sevk edilen + açık talepler); ek miktar önce ürün belirleme "
                + "revizyonuyla onaylanmalı. Belirlenmiş: " + determined.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }

        RequestedQuantity += revision.Delta;
        UpdatedAtUtc = now.ToUniversalTime();
        Version = checked(Version + 1);
        return revision;
    }

    private void RequireLine(SalesShipmentRequestLine line)
    {
        if (line.CompanyId != CompanyId || line.OrderId != OrderId || line.OrderLineId != OrderLineId)
        {
            throw new SalesRuleException(SalesRuleCodes.ShipmentRequestNotFound, "Sevk talebi başka bir sipariş satırına aittir.");
        }

        if (line.UnitId != UnitId)
        {
            throw new SalesRuleException(SalesRuleCodes.UnitMismatch, "Satırın birimi değişmiş; birim çevrilmez.");
        }

        if (!line.IsOpen)
        {
            throw new SalesRuleException(SalesRuleCodes.StateConflict, line.Hold switch
            {
                SalesShipmentRequestHold.LineRevisionPending =>
                    "Bu satır bekleyen revizyonda değişti; sevk talebi revizyon karara bağlanınca verilir (AG-110).",
                SalesShipmentRequestHold.CommonTermsRevisionPending =>
                    "Bekleyen revizyon ortak koşulu (müşteri, para birimi, vade, alıcı vergi durumu) değiştiriyor; bütün satırlar bekler (AG-110).",
                _ => "Onaylı, açık bir sipariş satırı için sevk talebi verilir (iptal, kapalı, kaldırılmış ya da onaysız satır olmaz).",
            });
        }
    }

    private static SalesLineShipped RequireShipped(SalesLineShipped shippedOnLine) => shippedOnLine.Total >= 0m
        ? shippedOnLine
        : throw new ArgumentOutOfRangeException(nameof(shippedOnLine), "Sevk edilen miktar eksi olamaz.");

    private static decimal RequireQuantity(decimal quantity, int lineScale)
    {
        var scale = Math.Min(lineScale, MaximumQuantityScale);
        if (quantity <= 0m || GoymenERP.BuildingBlocks.Monetary.Money.SignificantDecimals(quantity) > scale)
        {
            throw new SalesRuleException(SalesRuleCodes.ShipmentRequestQuantityInvalid,
                $"Sevk talebi miktarı pozitif olmalı ve en fazla {scale} ondalık taşımalıdır; yuvarlanmaz.");
        }

        return quantity;
    }

    private static string? RequireAddress(string? address)
    {
        if (string.IsNullOrWhiteSpace(address))
        {
            return null;
        }

        var text = address.Trim();
        return text.Length <= MaximumAddressLength
            ? text
            : throw new SalesRuleException(SalesRuleCodes.ShipmentRequestAddressTooLong,
                $"Teslim adresi en fazla {MaximumAddressLength} karakterdir; fazlası kesilmez, reddedilir.");
    }

    private static string? RequireReason(string? reason, bool required)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            if (required)
            {
                throw new SalesRuleException(SalesRuleCodes.ContractReasonRequired, "Geri çekme gerekçe ister.");
            }

            return null;
        }

        var text = reason.Trim();
        return text.Length <= MaximumReasonLength
            ? text
            : throw new SalesRuleException(SalesRuleCodes.ContractReasonTooLong,
                $"Gerekçe en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
    }

    private void RequireVersion(long expectedVersion)
    {
        if (expectedVersion != Version)
        {
            throw new SalesVersionConflictException(expectedVersion, Version);
        }
    }

    private static string RequireActor(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ArgumentException("Değer boş olamaz.", nameof(value));
        }

        var text = value.Trim();
        return text.Length <= MaximumActorLength
            ? text
            : throw new ArgumentException($"Değer en fazla {MaximumActorLength} karakterdir.", nameof(value));
    }
}

/// <summary>
/// Why a line takes no new shipment request now (AG-110); <see cref="None"/> = the line is open.
/// </summary>
public enum SalesShipmentRequestHold
{
    None = 0,

    /// <summary>The order was never approved (or is cancelled/closed), or the line is removed or closed.</summary>
    NotOpen = 1,

    /// <summary>A revision is pending and THIS line changed (or is new): its requests wait for the decision.</summary>
    LineRevisionPending = 2,

    /// <summary>A revision is pending and a common term (customer, currency, due terms, header) changed: every line waits.</summary>
    CommonTermsRevisionPending = 3,
}

/// <summary>
/// The order line facts a shipment request needs, read by the caller from the Sales order. AG-110 Option 3:
/// while a revision of an approved order is pending, the approved order stays in force — a line the pending revision did NOT
/// change keeps taking requests at its approved quantity; a changed (or added) line waits, and when a common term (customer,
/// currency, due terms) changed every line waits. <see cref="Hold"/> says why a line waits (the screen shows it).
/// </summary>
public sealed record SalesShipmentRequestLine(Guid CompanyId, Guid OrderId, Guid OrderLineId, Guid UnitId, decimal LineQuantity,
    int QuantityScale, bool IsOpen, SalesShipmentRequestHold Hold = SalesShipmentRequestHold.None)
{
    /// <summary>
    /// R6: when the line is bound to a bağlantı, the product quantity determined for it (its allocation's last revision); the line's
    /// requests never exceed it. Null = the line is not bound (only the line quantity caps).
    /// </summary>
    public decimal? DeterminedQuantity { get; init; }

    public static SalesShipmentRequestLine? Of(SalesOrderDraft draft, Guid lineId)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var line = draft.AllLines.FirstOrDefault(item => item.Id == lineId);
        if (line is null)
        {
            return null;
        }

        var hold = HoldOf(draft, line);
        return new SalesShipmentRequestLine(draft.CompanyId, draft.Id, line.Id, line.OrderUnit.UnitId, InForceQuantity(draft, line),
            SalesOrderDraft.AppliedScale(line.OrderUnit), hold == SalesShipmentRequestHold.None, hold);
    }

    /// <summary>
    /// The quantity of <paramref name="line"/> in the revision in force: the line's own while it is the approved content, the approved
    /// archive's after a rejection (A7 / C8: the old line stands); for any other state the current quantity (the hold decides).
    /// </summary>
    public static decimal InForceQuantity(SalesOrderDraft draft, SalesOrderDraftLine line)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(line);
        if (draft.ApprovalState == InternalApprovalState.Rejected && RevisionInForce(draft).Archive is { } approved
            && approved.Lines.FirstOrDefault(item => item.LineId == line.Id) is { } before
            && decimal.TryParse(before.QuantityText, System.Globalization.NumberStyles.AllowDecimalPoint,
                System.Globalization.CultureInfo.InvariantCulture, out var quantity))
        {
            return quantity;
        }

        return line.Quantity.Value;
    }

    /// <summary>
    /// R11 (finding 1): the order revision IN FORCE — the last one the order may ship under. Without a required customer acceptance it
    /// is the internally approved revision (the current one when approved, else the last archived one). With a required customer
    /// acceptance an approved revision counts only once the customer accepted it (SAT-D103/D104): before that the last
    /// customer-accepted revision (an archive) is in force, and an order the customer never accepted has none.
    /// <see cref="InForceRevision.Archive"/> is null when the current revision itself is in force.
    /// </summary>
    public static InForceRevision RevisionInForce(SalesOrderDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        if (draft.ApprovalState == InternalApprovalState.Approved && draft.IsCustomerAccepted)
        {
            return new InForceRevision(draft.Revision, draft.Approval, null);
        }

        var archive = draft.CustomerAcceptanceRequired
            ? draft.CustomerAcceptance is { } acceptance
                ? draft.ArchivedRevisions.LastOrDefault(item => item.Revision == acceptance.Revision)
                : null
            : draft.ArchivedRevisions.LastOrDefault();
        return archive is null
            ? new InForceRevision(null, ApprovalFacts.None, null)
            : new InForceRevision(archive.Revision, archive.Approval, archive);
    }

    /// <summary>The AG-110 Option 3 reading of one line (no stored state is changed).</summary>
    public static SalesShipmentRequestHold HoldOf(SalesOrderDraft draft, SalesOrderDraftLine line)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(line);
        if (draft.State != SalesDraftState.Draft || line.IsRemoved || draft.IsLineClosed(line.Id))
        {
            return SalesShipmentRequestHold.NotOpen;
        }

        var inForce = RevisionInForce(draft);
        if (inForce.Revision is null)
        {
            return SalesShipmentRequestHold.NotOpen;
        }

        if (inForce.Archive is not { } approved)
        {
            return SalesShipmentRequestHold.None;
        }

        // A7 / AG-110 C8: a rejected revision holds nothing — the approved
        // line in force stands as it was (its quantity: InForceQuantity). Only a line of that approved revision with the same product
        // and unit is open; a line the rejected revision added, or whose product/unit it changed, stays out (the ledger never converts).
        if (draft.ApprovalState == InternalApprovalState.Rejected)
        {
            return approved.Lines.Any(item => item.LineId == line.Id && item.ProductId == line.Product.ProductId
                    && item.OrderUnitId == line.OrderUnit.UnitId)
                ? SalesShipmentRequestHold.None
                : SalesShipmentRequestHold.LineRevisionPending;
        }

        // A8 / AG-110 C4: every header term whose change opens a revision (SalesOrderDraft.ReviseHeader's commercialChange):
        // customer, currency, due terms and the buyer tax BASIS. Delivery address, contact and sales owner are edited without
        // re-approval, so they never make a revision pending and never hold a line.
        if (approved.Header is not { } header
            || header.PartyId != draft.Header.PartyId || header.CompanyAccountId != draft.Header.CompanyAccountId
            || header.CurrencyId != draft.Header.CurrencyId || !Equals(header.DueTerms, draft.Header.DueTerms)
            || approved.MoneyProfileId != draft.Money.ProfileId
            || (header.BuyerTax is { } approvedTax && draft.Header.BuyerTax is { } currentTax
                ? !SalesOrderDraft.SameBuyerTaxBasis(approvedTax, currentTax)
                : header.BuyerTax != draft.Header.BuyerTax))
        {
            return SalesShipmentRequestHold.CommonTermsRevisionPending;
        }

        var before = approved.Lines.FirstOrDefault(item => item.LineId == line.Id);
        var unchanged = before is not null
            && before.ProductId == line.Product.ProductId
            && before.OrderUnitId == line.OrderUnit.UnitId
            && string.Equals(before.QuantityText, line.QuantityText, StringComparison.Ordinal)
            && Equals(before.Commercial, line.Commercial)
            && Equals(before.Tax, line.Tax);
        return unchanged ? SalesShipmentRequestHold.None : SalesShipmentRequestHold.LineRevisionPending;
    }
}

/// <summary>R11: the order revision in force (null revision = none); <paramref name="Archive"/> is null when it is the current one.</summary>
public sealed record InForceRevision(int? Revision, ApprovalFacts Approval, ApprovedRevisionSnapshot? Archive);
