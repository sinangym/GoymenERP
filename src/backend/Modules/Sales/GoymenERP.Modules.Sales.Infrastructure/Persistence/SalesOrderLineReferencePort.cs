using System.Text;
using System.Text.Json;
using System.Globalization;
using GoymenERP.BuildingBlocks.Multitenancy;
using GoymenERP.Modules.Sales.Application.Contracts;
using GoymenERP.Modules.Sales.Domain.Drafts;

namespace GoymenERP.Modules.Sales.Infrastructure.Persistence;

/// <summary>
/// SALES-A1: the Sales-owned implementation of <see cref="ISalesOrderLineReferencePortV1"/> over the
/// company-filtered draft store (Business #66 5737989917 = B). It reads under the caller's server
/// context — the consumer (INV-AL-1, LOG-4) measures its own authority before asking — and creates
/// nothing. An approved draft's line answers its stored identity facts; any other approval state is
/// <see cref="SalesOrderLineReferenceOutcomeV1.NotApproved"/> with the state's name; another
/// company's draft is invisible under the tenant filter and answers
/// <see cref="SalesOrderLineReferenceOutcomeV1.NotFound"/>, never 403.
/// SAT-D103 / SAT-D104 / SAT-D111 (EK13): while a newer revision waits for re-approval or after it was rejected, a line the
/// LAST APPROVED revision holds answers that revision (its number and approved quantity) with the shipping cap — see
/// <see cref="Stand"/>; the newer revision's values are never answered before its approval.
/// </summary>
public sealed class SalesOrderLineReferencePort(ISalesOrderDraftStore store, ICompanyContext companyContext) : ISalesOrderLineReferencePortV1
{
    public async Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineAsync(Guid orderId, Guid lineId,
        CancellationToken cancellationToken = default) =>
        await GetApprovedLineCoreAsync(orderId, lineId, null, cancellationToken);

    public async Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineForLoadingAsync(Guid orderId, Guid lineId, DateOnly effectiveOn,
        CancellationToken cancellationToken = default) =>
        await GetApprovedLineCoreAsync(orderId, lineId, effectiveOn, cancellationToken);

    private async Task<SalesOrderLineReferenceAnswerV1> GetApprovedLineCoreAsync(Guid orderId, Guid lineId, DateOnly? effectiveOn,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (orderId == Guid.Empty || lineId == Guid.Empty)
        {
            return NotFound;
        }

        var draft = await store.FindDraftAsync(orderId, cancellationToken);
        var line = draft is null ? null : ShippableLines(draft).SingleOrDefault(candidate => candidate.Id == lineId);
        if (draft is null || line is null)
        {
            return NotFound;
        }

        var standing = Stand(draft, line);
        if (standing.RefusedState is { } refused)
        {
            return new SalesOrderLineReferenceAnswerV1(SalesOrderLineReferenceOutcomeV1.NotApproved, null, refused);
        }

        return new SalesOrderLineReferenceAnswerV1(SalesOrderLineReferenceOutcomeV1.Approved, new SalesOrderLineReferenceV1(
            draft.CompanyId, draft.Id, line.Id, line.LineNo, draft.Header.PartyId, draft.Header.CompanyAccountId,
            line.Product.ProductId, line.Product.ProductVersion, line.OrderUnit.UnitId, standing.QuantityText!, standing.Revision, draft.Version,
            RemainderState(line.Remainder), effectiveOn is not { } on ? null : new SalesOrderLineLoadingLimitV1(
                draft.CompanyId, draft.Id, line.Id, line.OrderUnit.UnitId, draft.Version, standing.ShippingCapText!,
                standing.Basis == SalesOrderLineRevisionBasisV1.CurrentRevision
                    ? SalesOrderLineLoadingLimitSourcesV1.ApprovedOrderQuantity
                    : SalesOrderLineLoadingLimitSourcesV1.ReapprovalShippingCap,
                line.Id.ToString("D"), draft.Version.ToString(CultureInfo.InvariantCulture), on),
            standing.Basis!, standing.PendingApprovalState, standing.ShippingCapText, standing.CertificateRequest), null);
    }

    /// <summary>
    /// What a line answers to a physical-shipping consumer, or the state it is refused with (fail-closed).
    /// <list type="bullet">
    /// <item>DEC-SAL-005: a cancelled order keeps its approval facts (history), but its lines are no longer an approved demand —
    /// a consumer's NEW allocation or loading line for it is refused by that consumer (state "Cancelled"). No 30 / SAT-D12: a
    /// force-closed order likewise (state "Closed") — its remainder is closed, so no owner may create a new link to it; the
    /// delivered/shipped history stays the owners'.</item>
    /// <item>The current revision approved (and accepted by the customer when that is required): that revision, its quantity
    /// as the cap.</item>
    /// <item>SAT-D103 (EK13; AT-023 narrowed): a newer revision in <c>Preparing</c> / <c>PendingApproval</c> / <c>Rejected</c>
    /// after an approved one was archived — the LAST APPROVED revision (its number and quantity) for physical shipping. The cap
    /// (SAT-D104 / SAT-D111): an increase is never shipped before its approval (the cap stays the last approved quantity); a
    /// decrease waiting for approval caps at min(last approved, requested); after a rejection the cap is the last approved
    /// quantity again — until the rejected revision is changed again, when it caps like a pending decrease. A line the archived revision does not hold (added in the newer revision) or holds differently (product,
    /// unit, an unreadable quantity), and a last approved revision the customer did not accept while acceptance is required,
    /// are refused with the pending state — never repaired.</item>
    /// <item>Any other state (a draft never approved, withdrawn): refused with the approval state.</item>
    /// </list>
    /// </summary>
    internal static LineStanding Stand(SalesOrderDraft draft, SalesOrderDraftLine line)
    {
        if (draft.State is SalesDraftState.Cancelled or SalesDraftState.Closed)
        {
            return LineStanding.Refused(draft.State.ToString());
        }

        // SAT-D17 / SAT-D215: a line closed with a shortfall cannot ship again — refused as "Closed", like a closed order's line
        // (its cancelled remainder is no demand; the delivered/shipped history stays the owners').
        if (draft.IsLineClosed(line.Id))
        {
            return LineStanding.Refused(SalesDraftState.Closed.ToString());
        }

        // SAT-D115 (EK14): the customer rejected the last approved revision — shipping continues on the revision the customer last
        // accepted (its number and quantity as the cap), never on the rejected one; a fallback under another header ships nothing.
        var acceptedFallback = draft.CustomerAcceptedFallback;
        if (acceptedFallback is not null && SalesOrderDraft.HeaderDiffersFrom(draft.Header, acceptedFallback))
        {
            return LineStanding.Refused(HeaderRevisionPending);
        }

        if (draft.ApprovalState == InternalApprovalState.Approved)
        {
            if (draft.IsCustomerAccepted)
            {
                return new LineStanding(null, draft.Revision, line.QuantityText, line.QuantityText, SalesOrderLineRevisionBasisV1.CurrentRevision, null,
                    line.CertificateRequest);
            }

            return acceptedFallback is null
                ? LineStanding.Refused(CustomerAcceptancePending)
                : FromBasis(draft, line, acceptedFallback, CustomerRejected, capByCurrent: false);
        }

        if (draft.ApprovalState is not (InternalApprovalState.Preparing or InternalApprovalState.PendingApproval or InternalApprovalState.Rejected)
            || draft.ArchivedRevisions.Count == 0)
        {
            return LineStanding.Refused(draft.ApprovalState.ToString());
        }

        var lastApproved = draft.ArchivedRevisions[^1];
        // API-04 (fail-closed): SAT-D103 does not cover a currency change, and no decision lets a pending customer change ship
        // under the old customer — while the newer revision names another customer or currency, nothing is shipped.
        if (draft.CustomerOrCurrencyRevisionPending)
        {
            return LineStanding.Refused(HeaderRevisionPending);
        }

        if (draft.CustomerAcceptanceRequired && draft.CustomerAcceptance?.Revision != lastApproved.Revision)
        {
            if (acceptedFallback is null)
            {
                return LineStanding.Refused(CustomerAcceptancePending);
            }

            // SAT-D115: the last approved revision was rejected by the customer; the newer one is measured against the accepted one.
            lastApproved = acceptedFallback;
        }

        return FromBasis(draft, line, lastApproved, draft.ApprovalState.ToString(), capByCurrent: true);
    }

    /// <summary>
    /// A line answered from an archived <paramref name="lastApproved"/> revision (the last approved one, or SAT-D115 the last accepted
    /// one): refused when the basis does not hold the line the same way; the cap per SAT-D104 / SAT-D111 when
    /// <paramref name="capByCurrent"/> (a newer revision in preparation), else the basis quantity itself (a revision the customer
    /// rejected never moves the cap).
    /// </summary>
    private static LineStanding FromBasis(SalesOrderDraft draft, SalesOrderDraftLine line, ApprovedRevisionSnapshot lastApproved,
        string pendingState, bool capByCurrent)
    {
        var archived = lastApproved.Lines.FirstOrDefault(candidate => candidate.LineId == line.Id);
        if (archived is null || archived.ProductId != line.Product.ProductId
            || !string.Equals(archived.ProductVersion, line.Product.ProductVersion, StringComparison.Ordinal)
            || archived.OrderUnitId != line.OrderUnit.UnitId
            || !decimal.TryParse(archived.QuantityText, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var approvedQuantity)
            || approvedQuantity <= 0m)
        {
            return LineStanding.Refused(draft.ApprovalState.ToString());
        }

        // SAT-D111: a decrease waiting for approval stops shipping at the requested quantity; a rejection restores the last
        // approved one. SAT-D104: an increase never raises the cap before its approval. K3-REVIEW-B P1-1 (second path): a
        // rejected revision CHANGED after its rejection (any recorded change later than the decision) is a decrease being
        // prepared again, so it caps like a pending one (fail-closed); only the rejected revision as it was decided restores
        // the last approved quantity.
        var restoredByRejection = draft.ApprovalState == InternalApprovalState.Rejected
            && draft.Approval.DecidedAtUtc is { } decidedAt && draft.UpdatedAtUtc <= decidedAt;
        var cap = capByCurrent && !restoredByRejection && line.Quantity.Value < approvedQuantity
            ? line.QuantityText
            : archived.QuantityText;
        // SAT-D556: the certificate request of the revision the shipment runs on (a pending change is not shipped before its approval).
        return new LineStanding(null, lastApproved.Revision, archived.QuantityText, cap, SalesOrderLineRevisionBasisV1.LastApprovedRevision,
            pendingState, archived.CertificateRequest ?? GoymenERP.BuildingBlocks.Certificates.MaterialCertificateRequestsV1.NotSpecified);
    }

    /// <summary>
    /// The lines a physical-shipping consumer may be offered, in line order: the active lines — SAT-D211 (EK36): an internal
    /// rejection reverts the rejected revision's removals in the aggregate, so a reinstated line is active again — and, while the
    /// CUSTOMER has rejected the internally approved current revision (SAT-D115; the order goes on under the last accepted
    /// revision), the lines that revision removed: the aggregate reverts those removals only when the next revision opens (after
    /// archiving the rejected one as it was approved), and until then they ship under the accepted revision when it holds them.
    /// That state is stable — every change of an approved order opens the next revision. While a removal is being prepared or
    /// waits for a decision the removed line is not offered (NotFound; fail-closed); an approved (and accepted) removal is final.
    /// <para>
    /// Every physical consumer (loading/dispatch planning, allocation, the Inventory future demand, linked supply) reads these lines.
    /// B2c-2b (SINAN-CEVAP on Issue #1189 7567469098 (2), #1279 A P3-4): a service (HZM) line of a normal order needs no dispatch
    /// or waybill and moves no stock, so it is never offered here — it answers NotFound and is left out of the loading page. A
    /// subcontract service order (SAT-D175) keeps its own delivery flow unchanged (#1293 B P3-2: one summary).
    /// </para>
    /// </summary>
    internal static IEnumerable<SalesOrderDraftLine> ShippableLines(SalesOrderDraft draft)
    {
        var customerRejected = draft.ApprovalState == InternalApprovalState.Approved && !draft.IsCustomerAccepted
            && draft.CustomerAcceptedFallback is not null && draft.IsCustomerRejected(draft.Revision);
        var lines = customerRejected
            ? draft.AllLines.Where(line => !line.IsRemoved
                || (line.RemovedInRevision == draft.Revision && line.AddedInRevision != draft.Revision && Stand(draft, line).RefusedState is null))
            : draft.Lines.OrderBy(line => line.LineNo);
        return lines.Where(line => draft.IsSubcontractService || !line.IsServiceLine);
    }

    private const string CustomerAcceptancePending = "CustomerAcceptancePending";

    /// <summary>SAT-D115: the current approved revision was rejected by the customer; the line answers the last accepted revision.</summary>
    internal const string CustomerRejected = "CustomerRejected";

    /// <summary>API-04: a newer revision changes the customer or the currency and waits for (re-)approval; nothing ships meanwhile.</summary>
    internal const string HeaderRevisionPending = "HeaderRevisionPending";

    /// <summary>A line's standing for physical shipping: refused with a state, or the revision, quantity, cap and basis it answers.</summary>
    internal sealed record LineStanding(string? RefusedState, int Revision, string? QuantityText, string? ShippingCapText, string? Basis,
        string? PendingApprovalState, string CertificateRequest = GoymenERP.BuildingBlocks.Certificates.MaterialCertificateRequestsV1.NotSpecified)
    {
        public static LineStanding Refused(string state) => new(state, -1, null, null, null, null);
    }

    /// <summary>
    /// LOG-4b: the APPROVED drafts' lines (SAT-D103: and, during a re-approval, the last approved revision's lines) as a LINE page (FİNANS #358 P2): <paramref name="pageSize"/> caps the
    /// lines actually returned (1–<see cref="MaximumLinePageSize"/>), never the drafts read — so a page is
    /// bounded whatever the drafts' line counts. The drafts come newest first through the store's approval
    /// filter and its company-bound cursor; the page's own cursor is COMPOSITE (the store cursor that lists the
    /// draft where the page stopped first + that draft + the last line number answered), opaque and bound to the
    /// company, so a draft's lines are neither skipped nor repeated at a page boundary. A malformed cursor, another
    /// company's, or one whose draft is not listed under its own store cursor is <see cref="ArgumentException"/>
    /// (the consumer's 400). The last page answers a null cursor. Projected without any price, discount,
    /// currency or payment member (Sinan §4).
    /// </summary>
    public async Task<SalesApprovedLinePageV1> ListApprovedLinesAsync(int pageSize, string? cursor, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (pageSize is < 1 or > MaximumLinePageSize)
        {
            throw new ArgumentOutOfRangeException(nameof(pageSize), $"Satır sayfası 1–{MaximumLinePageSize} olmalıdır.");
        }

        var position = cursor is null ? null : LinePosition.Decode(cursor);
        if (position is not null && (!companyContext.IsResolved || position.CompanyId != companyContext.CompanyId))
        {
            // Deny-first (FİNANS #358 INFO-4): the composite cursor is bound to the company that read it and is refused for any
            // other context outright — because it is foreign, not because the caller's own data happens to answer nothing.
            throw new ArgumentException("Onaylı satır imleci bu şirketin imleci değil.", nameof(cursor));
        }

        var items = new List<SalesApprovedLineReferenceV1>(pageSize);
        var draftCursor = position?.DraftCursor;
        // The draft the cursor stopped in is skipped through its last answered line wherever it is listed (still first, moved,
        // or gone): nothing of it is repeated, nothing after it is skipped.
        var skipDraft = position?.DraftId;
        var skipThroughLineNo = position?.LastLineNo ?? 0;
        while (true)
        {
            SalesDraftPage page;
            try
            {
                // Drafts are read pageSize at a time: at least one line per draft, so one draft page always fills a line page.
                page = await store.ListShippableDraftsAsync(pageSize, draftCursor, cancellationToken);
            }
            catch (SalesDraftStoreException exception) when (exception.Code == SalesDraftStoreCodes.InvalidCursor)
            {
                throw new ArgumentException("Onaylı satır imleci geçersiz.", nameof(cursor), exception);
            }

            if (position is not null && page.Items.Any(candidate => candidate.CompanyId != position.CompanyId))
            {
                // The composite cursor is bound to the company that read it (the inner store cursor is too; this covers a
                // cursor whose inner cursor is the listing's start). Another company's cursor lists nothing of that company.
                throw new ArgumentException("Onaylı satır imleci bu şirketin imleci değil.", nameof(cursor));
            }

            var previousDraftCursor = draftCursor;
            SalesOrderDraft? previous = null;
            foreach (var draft in page.Items)
            {
                // DEC-SAL-005 / No 30: a cancelled or closed order is not offered (the store filters it too); each line answers its
                // own standing below (SAT-D103: the last approved revision during a re-approval).
                if (draft.State != SalesDraftState.Draft)
                {
                    previous = draft;
                    continue;
                }

                // The store cursor that lists THIS draft first: the page's own cursor for its first draft, else "after the previous".
                var listsThisFirst = previous is null ? previousDraftCursor : SalesStore.ListCursor.Encode(draft.CompanyId, previous.CreatedAtUtc, previous.Id);
                var skipThrough = skipDraft == draft.Id ? skipThroughLineNo : 0;
                foreach (var line in ShippableLines(draft))
                {
                    if (line.LineNo <= skipThrough)
                    {
                        continue;
                    }

                    // An approved cancellation keeps the delivered/loaded history, but there is no remaining demand to offer
                    // to a new loading instruction. The direct read still carries the state so an existing instruction can
                    // re-check it immediately before each load.
                    if (line.Remainder == LineRemainderState.Cancelled)
                    {
                        continue;
                    }

                    var standing = Stand(draft, line);
                    if (standing.RefusedState is not null)
                    {
                        continue;
                    }

                    if (items.Count == pageSize)
                    {
                        // The cap is reached with lines of this draft still unanswered: resume in this draft after the last answered line.
                        var last = items[^1];
                        var stoppedIn = last.OrderId == draft.Id ? draft : previous!;
                        var stoppedCursor = last.OrderId == draft.Id ? listsThisFirst : ListsFirst(previousDraftCursor, page, stoppedIn);
                        return new SalesApprovedLinePageV1(items, LinePosition.Encode(stoppedIn.CompanyId, stoppedCursor, stoppedIn.Id, last.LineNo));
                    }

                    items.Add(new SalesApprovedLineReferenceV1(draft.CompanyId, draft.Id, draft.DocumentNo, line.Id, line.LineNo,
                        draft.Header.PartyId, draft.Header.CompanyAccountId, line.Product.ProductId, line.Product.ProductVersion,
                        line.Product.Code, line.Product.Name, line.OrderUnit.UnitId, line.OrderUnit.UnitCode, standing.QuantityText!,
                        line.RequestedDeliveryDate, standing.Revision, RemainderState(line.Remainder), standing.Basis!,
                        standing.PendingApprovalState, standing.ShippingCapText, standing.CertificateRequest));
                }

                previous = draft;
            }

            if (page.NextCursor is null)
            {
                // Every approved line of the company is behind us: the last page.
                return new SalesApprovedLinePageV1(items, null);
            }

            if (items.Count == pageSize)
            {
                // The cap is reached exactly at a draft boundary: resume with the next store page, nothing to skip.
                var last = items[^1];
                var stoppedIn = page.Items.Single(candidate => candidate.Id == last.OrderId);
                return new SalesApprovedLinePageV1(items, LinePosition.Encode(stoppedIn.CompanyId, ListsFirst(previousDraftCursor, page, stoppedIn), stoppedIn.Id, last.LineNo));
            }

            draftCursor = page.NextCursor;
        }
    }

    /// <summary>The line page cap (the consumer's endpoint validates the same 1–100).</summary>
    public const int MaximumLinePageSize = 100;

    private static string RemainderState(LineRemainderState state) => state switch
    {
        LineRemainderState.Revised => SalesRemainderChangeNamesV1.Revised,
        LineRemainderState.Cancelled => SalesRemainderChangeNamesV1.Cancelled,
        _ => SalesRemainderChangeNamesV1.Open,
    };

    /// <summary>The store cursor under which <paramref name="draft"/> is the first draft listed: the page's own cursor, or "after its predecessor".</summary>
    private static string? ListsFirst(string? pageCursor, SalesDraftPage page, SalesOrderDraft draft)
    {
        var index = page.Items.ToList().FindIndex(candidate => candidate.Id == draft.Id);
        if (index <= 0)
        {
            return pageCursor;
        }

        var predecessor = page.Items[index - 1];
        return SalesStore.ListCursor.Encode(draft.CompanyId, predecessor.CreatedAtUtc, predecessor.Id);
    }

    /// <summary>
    /// The composite line cursor: the company, the store cursor that lists the draft first (null = the listing's start),
    /// the draft the page stopped in and the last line number answered. Opaque base64url JSON; the client never builds one.
    /// </summary>
    private sealed record LinePosition(Guid CompanyId, string? DraftCursor, Guid DraftId, int LastLineNo)
    {
        private const string Shape = "approved-lines-v1";
        private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

        public static string Encode(Guid companyId, string? draftCursor, Guid draftId, int lastLineNo) =>
            Convert.ToBase64String(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(
                new Payload(Shape, companyId, draftCursor, draftId, lastLineNo), Json))).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        public static LinePosition Decode(string cursor)
        {
            Payload? payload;
            try
            {
                var padded = cursor.Replace('-', '+').Replace('_', '/');
                padded = padded.PadRight(padded.Length + (4 - padded.Length % 4) % 4, '=');
                payload = JsonSerializer.Deserialize<Payload>(Encoding.UTF8.GetString(Convert.FromBase64String(padded)), Json);
            }
            catch (Exception exception) when (exception is FormatException or JsonException)
            {
                throw new ArgumentException("Onaylı satır imleci çözülemedi.", nameof(cursor), exception);
            }

            if (payload is null || !string.Equals(payload.Shape, Shape, StringComparison.Ordinal) || payload.CompanyId == Guid.Empty
                || payload.DraftId == Guid.Empty || payload.LastLineNo < 1 || payload.DraftCursor is { Length: 0 })
            {
                throw new ArgumentException("Onaylı satır imleci bu listelemenin imleci değil.", nameof(cursor));
            }

            return new LinePosition(payload.CompanyId, payload.DraftCursor, payload.DraftId, payload.LastLineNo);
        }

        private sealed record Payload(string Shape, Guid CompanyId, string? DraftCursor, Guid DraftId, int LastLineNo);
    }

    private static readonly SalesOrderLineReferenceAnswerV1 NotFound = new(SalesOrderLineReferenceOutcomeV1.NotFound, null, null);
}
