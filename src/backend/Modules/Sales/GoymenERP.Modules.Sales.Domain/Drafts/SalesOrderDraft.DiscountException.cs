namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// SAT-D2 (Sinan, 2026-10-25): "Satış iskontosu limiti — Rol bazlı yüzde limiti, Ayarlar'dan; limiti aşan iskonto Müdür
/// onayına gider. Limiti tanımlı olmayan rol için her iskonto onaya düşer (fail-closed)." As applied by SAT-D34…D37
/// (<c>SINAN_KARARLARI_2026-10-27_SATIS_EK4.md</c>) and SAT-D42/D43. API-12 of the Sales plan: the price-floor exception's
/// maker-checker shape (AT-021), for the discount.
/// <list type="bullet">
/// <item><b>Which line (SAT-D35/D42/D43):</b> with a list-price reference, a line whose discounted unit price BEFORE the
/// maturity surcharge is below the list price — a manual price below list counts even with zero discount fields, and a
/// surcharge never hides a discount; without a reference, EVERY priced line, whatever its discount fields
/// (<see cref="SalesLinePriceCalculator.NeedsDiscountCheck"/>).</item>
/// <item><b>Check:</b> made at the create and at every commercial revision for the actor who set the price. With a
/// reference the discount is (list − discounted) / list, compared exactly with the limit the caller read from the Settings
/// owner (SAT-D34: the highest limit of the actor's groups); exactly AT the limit is within it. No limit defined (SAT-D36),
/// or no list reference (SAT-D43): approval required. The check is kept with the line
/// (<see cref="DiscountLimitCheckSnapshot"/>) and bound to its exact price, discount, discounted price and list reference.</item>
/// <item><b>Approval (SAT-D37, SAT-D45):</b> every current line needing it is approved at once with a reason, under the caller's
/// dedicated permission (Müdür's persona, a grant). On a line with a list price, whoever set the discount never approves it
/// (SAT-D37); a line without a list price may be approved by its own price writer (SAT-D45). Nothing is changed or
/// recomputed.</item>
/// <item><b>Gate:</b> a draft is not submitted or approved while such a line is unchecked or needs an approval it does not
/// have. Any commercial revision replaces the check (and with it any approval).</item>
/// </list>
/// </summary>
public sealed partial class SalesOrderDraft
{
    /// <summary>
    /// SAT-D2 / SAT-D35 / SAT-D43: the line's commercial fields with the discount-limit check for <paramref name="actorId"/>
    /// under <paramref name="limit"/> — a check when the line needs one, none otherwise. Used by the create (whose lines are
    /// added with their checks) and by the commercial revision; the fields are the line's validated texts. A text the
    /// calculator cannot read is left unchecked: the line's own rules refuse it before anything is stored.
    /// </summary>
    public static CommercialDraftFields WithDiscountLimitCheck(CommercialDraftFields commercial, SalesDiscountLimit limit,
        string actorId, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(commercial);
        ArgumentNullException.ThrowIfNull(limit);
        var actor = RequireActor(actorId);
        RequireLimitShape(limit);
        if (!IsCheckable(commercial) || commercial.UnitPrice is not { } unitPrice || !SalesLinePriceCalculator.NeedsDiscountCheck(commercial))
        {
            return commercial with { DiscountCheck = null };
        }

        var reference = commercial.Reference;
        var requiresApproval = reference is null || limit.MaximumPercent is not { } maximum
            || SalesLinePriceCalculator.DiscountExceedsListPercent(commercial, maximum);
        return commercial with
        {
            DiscountCheck = new DiscountLimitCheckSnapshot(actor, now.ToUniversalTime(), unitPrice, commercial.DiscountPercent,
                commercial.DiscountAmount, SalesLinePriceCalculator.DiscountedUnitPriceText(commercial)!, reference?.PriceListId,
                reference?.VersionNo, reference?.UnitPrice,
                limit.MaximumPercent is { } percent ? SalesLinePriceCalculator.Format(percent) : null,
                limit.ProfileId, limit.ProfileVersion, requiresApproval),
        };
    }

    /// <summary>
    /// API-12: approves every current over-limit discount line NOT YET APPROVED as one keyed mutation (proje kuralı,
    /// finding: an approved line whose price and discount did not change is not asked again — a revision that adds an
    /// over-limit line X beside an approved A names X alone; a line whose price or discount changed carries a new, unapproved
    /// check and is named again). Naming only approved lines answers "already approved". The approver must differ from every
    /// actor who set those discounts; reasons are required and bounded by the Sales approval-reason limit. No price or
    /// discount is changed or recomputed here; only the lines' checks gain the approval facts.
    /// </summary>
    public void ApproveDiscountExceptions(long expectedVersion, IReadOnlyList<LineDiscountExceptionApprovalInput> inputs,
        string actorId, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(actorId);
        ArgumentNullException.ThrowIfNull(inputs);
        RequireNotCancelled("İptal edilmiş siparişin iskonto istisnası onaylanmaz.");
        if (!LinesAreOpen)
        {
            throw StateConflict("İskonto istisnası yalnız hazırlanan veya reddedilmiş taslakta onaylanır.");
        }

        // SAT-D195: a subcontract service line's price is approved by the order's internal approval, never as a discount exception.
        var overLimit = lines.Where(line => !IsSubcontractService && NeedsDiscountExceptionApproval(line)).ToArray();
        var pending = overLimit.Where(line => line.Commercial.DiscountCheck?.IsApproved != true).ToArray();
        var wellFormed = inputs.Count > 0 && inputs.All(input => input is not null)
            && inputs.Select(input => input.LineId).Distinct().Count() == inputs.Count;
        if (pending.Length == 0 && wellFormed && inputs.All(input => overLimit.Any(line => line.Id == input.LineId)))
        {
            throw new SalesRuleException(SalesRuleCodes.RevisionNoChange, "İskonto istisnası zaten onaylı.", inputs[0].LineId);
        }

        if (pending.Length == 0 || !wellFormed || inputs.Count != pending.Length
            || inputs.Any(input => pending.All(line => line.Id != input.LineId)))
        {
            throw new SalesRuleException(SalesRuleCodes.DiscountExceptionLinesMismatch,
                "İskonto istisnası onayı limiti aşan ve henüz onaylanmamış her güncel satırı tam bir kez adlandırır.");
        }

        var approvals = new List<(SalesOrderDraftLine Line, DiscountLimitCheckSnapshot Check, string Reason)>(overLimit.Length);
        foreach (var input in inputs)
        {
            var line = pending.Single(candidate => candidate.Id == input.LineId);
            var check = line.Commercial.DiscountCheck
                ?? throw new SalesRuleException(SalesRuleCodes.DiscountExceptionPending,
                    "Satırın iskontosu limit kontrolünden geçmemiş; önce fiyat revizyonu ile yeniden verilir.", line.Id);

            if (!MayApproveDiscount(actor, line))
            {
                throw new SalesRuleException(SalesRuleCodes.DiscountExceptionSameActor, SameActorRefusal, line.Id);
            }

            var reason = string.IsNullOrWhiteSpace(input.Reason) ? null : input.Reason.Trim();
            if (reason is null)
            {
                throw new SalesRuleException(SalesRuleCodes.DiscountExceptionReasonRequired, "İskonto istisnası onay gerekçesi zorunludur.", line.Id);
            }

            if (reason.Length > MaximumRejectionReasonLength)
            {
                throw new SalesRuleException(SalesRuleCodes.ApprovalReasonTooLong,
                    $"İskonto istisnası onay gerekçesi en fazla {MaximumRejectionReasonLength} karakterdir.", line.Id);
            }

            approvals.Add((line, check, reason));
        }

        foreach (var (line, check, reason) in approvals)
        {
            line.ReplaceCommercial(line.Commercial with
            {
                DiscountCheck = check with
                {
                    ApprovedBy = actor, ApprovedAtUtc = now.ToUniversalTime(), Reason = reason,
                    // SAT-D553: bound to the quantity and the revision it was approved on.
                    ApprovedQuantityText = line.QuantityText, ApprovedRevision = Revision,
                },
            });
        }

        Touch(now);
    }

    /// <summary>
    /// SAT-D553 + SAT-D555 — the ONE place of the discount approver rule: the approver is another PERSON than
    /// everyone who prepared the order or wrote this line's price or discount, in any revision (the current check and every
    /// archived one of the line), whatever duty they act under (<see cref="GoymenERP.BuildingBlocks.Security.IndependentPersonV1"/>).
    /// SAT-D555 removed the SAT-D45 self-approval of a line without a list price: it is no exception any more. SAT-D562: nor whoever
    /// raised this line's quantity since its last approval; whoever worked only on OTHER lines is not excluded.
    /// </summary>
    public bool MayApproveDiscount(string actor, SalesOrderDraftLine line) =>
        GoymenERP.BuildingBlocks.Security.IndependentPersonV1.MayDecide(actor, DiscountWorkers(line));

    /// <summary>SAT-D553 / ASSUMPTION-SATD553-1: the refusal says why, in the user's words.</summary>
    public const string SameActorRefusal = "Bu siparişi hazırladığınız, bu satırın (ya da aynı ürünün önceki satırının) fiyatını veya iskontosunu girdiğiniz ya da miktarını artırdığınız için onaylayamazsınız. Başka bir yetkili onaylamalı.";

    /// <summary>
    /// SAT-D562: the people excluded on EVERY line — whoever prepared the order (and, for an order converted from a quote, who wrote or
    /// revised that quote) and whoever has a price or line command that cannot be bound to the lines it touched. Read by the store
    /// from the immutable history in the approval command itself (<see cref="UseOrderWriters"/>). An aggregate without it (built in
    /// memory) knows only its own facts below.
    /// </summary>
    public IReadOnlyList<string> OrderWriters { get; private set; } = [];

    /// <summary>SAT-D562: per line, who wrote its price in any revision and who raised it since its exceptions were last approved.</summary>
    private IReadOnlyDictionary<Guid, IReadOnlyList<string>> lineWorkers = new Dictionary<Guid, IReadOnlyList<string>>();

    /// <summary>Gives the order's writers and each line's workers once, before an approval; never cleared.</summary>
    public void UseOrderWriters(IEnumerable<string> writers, IReadOnlyDictionary<Guid, IReadOnlyList<string>>? byLine = null)
    {
        ArgumentNullException.ThrowIfNull(writers);
        if (OrderWriters.Count > 0)
        {
            throw new InvalidOperationException("Siparişin yazar listesi bir kez verilir.");
        }

        OrderWriters = [.. writers.Where(writer => !string.IsNullOrWhiteSpace(writer)).Select(writer => writer.Trim()).Distinct(StringComparer.Ordinal)];
        lineWorkers = byLine ?? lineWorkers;
    }

    /// <summary>
    /// SAT-D562: a price revision names every line. On a line whose written price (list and version included) it left alone, the check
    /// and the exception request are made again but stay in the name of whoever wrote that price.
    /// </summary>
    private static CommercialDraftFields KeepsPriceWriter(SalesOrderDraftLine line, CommercialDraftFields fields)
    {
        var was = line.Commercial;
        return was with { DiscountCheck = null, FloorException = null } != fields with { DiscountCheck = null, FloorException = null }
            ? fields
            : fields with
            {
                DiscountCheck = fields.DiscountCheck is { } check && was.DiscountCheck is { } earlier ? check with { CheckedBy = earlier.CheckedBy } : fields.DiscountCheck,
                FloorException = fields.FloorException is { } floor && was.FloorException is { } asked ? floor with { RequestedBy = asked.RequestedBy } : fields.FloorException,
            };
    }

    /// <summary>
    /// SAT-D553 / SAT-D562: everyone who prepared the order, wrote THIS line's price or discount (every revision, not only the last one)
    /// or raised it since its last approval. The ONE person list both the discount and the price-floor approvals read.
    /// </summary>
    public IReadOnlyList<string> DiscountWorkers(SalesOrderDraftLine line)
    {
        ArgumentNullException.ThrowIfNull(line);
        List<string> workers = [.. OrderWriters, .. lineWorkers.GetValueOrDefault(line.Id) ?? []];
        if (!string.IsNullOrWhiteSpace(CreatedBy)) workers.Add(CreatedBy);
        if (line.Commercial.DiscountCheck is { } current) workers.Add(current.CheckedBy);
        foreach (var archived in archivedRevisions)
        {
            if (archived.Lines.FirstOrDefault(candidate => candidate.LineId == line.Id)?.Commercial.DiscountCheck is { } earlier)
            {
                workers.Add(earlier.CheckedBy);
            }
        }

        return workers.AsReadOnly();
    }

    /// <summary>
    /// SAT-D45 (SAT-D555): a line WITHOUT a list price has no measurable discount; its only approval reason is SAT-D43,
    /// and a holder of the approval permission may approve the whole line themselves, discount fields included. The SAT-D37
    /// ban (whoever set the discount cannot approve it) applies to lines WITH a list price, measured below it.
    /// </summary>
    private static bool IsSelfApprovable(CommercialDraftFields commercial) => commercial.Reference is null;

    /// <summary>Whether a line that needs the check still waits for an approval: unchecked, or its check requires one.</summary>
    private static bool NeedsDiscountApproval(CommercialDraftFields commercial) =>
        SalesLinePriceCalculator.NeedsDiscountCheck(commercial)
        && (commercial.DiscountCheck is not { } check || check.RequiresApproval);

    /// <summary>SAT-D553: approved, and (when the approval names one) for at least the line's quantity now.</summary>
    private static bool IsApprovedForQuantity(SalesOrderDraftLine line) =>
        line.Commercial.DiscountCheck is { IsApproved: true } check
        && (check.ApprovedQuantityText is not { } approved
            || SalesLinePriceCalculator.TryParseExact(approved, out var quantity) && line.Quantity.Value <= quantity);

    /// <summary>
    /// SAT-D553 — the ONE measure of "the new quantity leaves the scope of the line's exception approvals": an
    /// increase of a line whose over-limit discount or below-floor price is approved. Every path that sets a quantity reads it: the
    /// quantity revision drops the approvals (<see cref="WithoutExceptionApprovals"/>); a remainder change, which has no revision to
    /// ask them again on, is refused and points to the quantity revision.
    /// </summary>
    private bool LeavesExceptionScope(SalesOrderDraftLine line, decimal newQuantity) =>
        !IsSubcontractService && newQuantity > line.Quantity.Value
        && (NeedsDiscountExceptionApproval(line) && line.Commercial.DiscountCheck is { IsApproved: true }
            || IsBelowPriceFloor(line) && line.Commercial.FloorException is { IsApproved: true });

    /// <summary>The commercial fields with both exception approvals taken away; prices, checks and requesters stay.</summary>
    public static CommercialDraftFields WithoutExceptionApprovals(CommercialDraftFields commercial)
    {
        ArgumentNullException.ThrowIfNull(commercial);
        return commercial with
        {
            DiscountCheck = commercial.DiscountCheck?.WithoutApproval(),
            FloorException = commercial.FloorException is { } floor
                ? floor with { ApprovedBy = null, ApprovedAtUtc = null, Reason = null } : null,
        };
    }

    private void RequireWithinExceptionScope(SalesOrderDraftLine line, decimal newQuantity)
    {
        if (LeavesExceptionScope(line, newQuantity))
        {
            throw new SalesRuleException(SalesRuleCodes.RemainderExceedsExceptionScope,
                "Bu satırın iskonto ya da taban fiyat onayı mevcut miktar içindir. Artış için miktar revizyonu açın; onay yeni miktar için yeniden istenir.",
                line.Id);
        }
    }

    private void RequireDiscountExceptionsApproved()
    {
        // SAT-D195: no discount-limit gate on a subcontract service order (no list to measure against; its internal approval decides).
        if (!IsSubcontractService
            && lines.Any(line => NeedsDiscountExceptionApproval(line) && !IsApprovedForQuantity(line)))
        {
            throw new SalesRuleException(SalesRuleCodes.DiscountExceptionPending,
                "Limiti aşan (ya da limiti tanımlı olmayan) her iskonto farklı yetkili tarafından gerekçeli onaylanmalıdır.");
        }
    }

    /// <summary>
    /// The line's check, when present, is bound to its exact unit price, discount fields, discounted price and list reference
    /// and agrees with the limit it records — a stored or supplied check that says otherwise is an internal invariant, never
    /// repaired. A line that needs no check carries none; a line that needs one without one is accepted here (stored before
    /// SAT-D2) and blocks the submission until a commercial revision checks it.
    /// </summary>
    private static void ValidateDiscountCheck(CommercialDraftFields commercial, Guid lineId)
    {
        if (commercial.DiscountCheck is not { } check)
        {
            return;
        }

        if (commercial.UnitPrice is null || !SalesLinePriceCalculator.NeedsDiscountCheck(commercial))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "İskonto kontrolü gerektirmeyen satır iskonto limit kontrolü taşıyamaz.", lineId);
        }

        var reference = commercial.Reference;
        var referenceBound = reference is null
            ? check.PriceListId is null && check.PriceListVersionNo is null && check.ListUnitPrice is null
            : check.PriceListId == reference.PriceListId && check.PriceListVersionNo == reference.VersionNo
                && string.Equals(check.ListUnitPrice, reference.UnitPrice, StringComparison.Ordinal);

        var limitShaped = check.LimitPercent is null
            ? check.LimitProfileId is null && check.LimitProfileVersion is null
            : check.LimitProfileId is { } profile && profile != Guid.Empty && check.LimitProfileVersion is >= 1
                && SalesLinePriceCalculator.TryParseExact(check.LimitPercent, out _) && IsPercent(check.LimitPercent);
        // SAT-D553: the approved quantity and revision exist only on an approval (older approvals carry neither and stay valid).
        var approvalShaped = check.ApprovedBy is null
            ? check.ApprovedAtUtc is null && check.Reason is null && check.ApprovedQuantityText is null && check.ApprovedRevision is null
            : check.ApprovedAtUtc is not null && !string.IsNullOrWhiteSpace(check.ApprovedBy)
                && (check.ApprovedQuantityText is null || SalesLinePriceCalculator.TryParseExact(check.ApprovedQuantityText, out _))
                && check.ApprovedRevision is null or >= 0
                && !string.IsNullOrWhiteSpace(check.Reason) && check.Reason.Length <= MaximumRejectionReasonLength
                && check.RequiresApproval
                && (IsSelfApprovable(commercial) || !string.Equals(check.CheckedBy, check.ApprovedBy, StringComparison.Ordinal));
        if (string.IsNullOrWhiteSpace(check.CheckedBy) || !limitShaped || !approvalShaped
            || !string.Equals(check.UnitPrice, commercial.UnitPrice, StringComparison.Ordinal)
            || !string.Equals(check.DiscountPercent, commercial.DiscountPercent, StringComparison.Ordinal)
            || !string.Equals(check.DiscountAmount, commercial.DiscountAmount, StringComparison.Ordinal)
            || !string.Equals(check.DiscountedUnitPrice, SalesLinePriceCalculator.DiscountedUnitPriceText(commercial), StringComparison.Ordinal)
            || !referenceBound
            || check.RequiresApproval != (reference is null || check.LimitPercent is not { } limit
                || SalesLinePriceCalculator.DiscountExceedsListPercent(commercial, SalesLinePriceCalculator.Parse(limit))))
        {
            throw new SalesRuleException(SalesRuleCodes.InternalInvariant, "İskonto limit kontrolü bağlı olduğu ticari değerlerle uyuşmuyor.", lineId);
        }
    }

    private static void RequireLimitShape(SalesDiscountLimit limit)
    {
        var consistent = limit.MaximumPercent is { } maximum
            ? maximum >= 0m && maximum <= 100m && limit.ProfileId is { } profile && profile != Guid.Empty && limit.ProfileVersion is >= 1
            : limit.ProfileId is null && limit.ProfileVersion is null;
        if (!consistent)
        {
            throw new ArgumentException("İskonto limiti kendiyle çelişiyor.", nameof(limit));
        }
    }

    private static bool IsReadable(string? text) => text is null || SalesLinePriceCalculator.TryParseExact(text, out _);

    /// <summary>Every text the measurement reads is exact (the line's own rules refuse it otherwise) and the net is calculable.</summary>
    private static bool IsCheckable(CommercialDraftFields commercial)
    {
        if (!IsReadable(commercial.UnitPrice) || !IsReadable(commercial.DiscountPercent) || !IsReadable(commercial.DiscountAmount)
            || !IsReadable(commercial.SurchargePercent) || !IsReadable(commercial.SurchargeAmount)
            || (commercial.Reference is { } reference && !IsReadable(reference.UnitPrice)))
        {
            return false;
        }

        try
        {
            _ = SalesLinePriceCalculator.NetUnitPrice(commercial);
            return true;
        }
        catch (OverflowException)
        {
            return false;
        }
    }

    /// <summary>
    /// SAT-D2 / SAT-D35 / SAT-D42: whether a line's discounted price is below its list-price reference — the only case where
    /// the actor's limit decides. The caller reads the limit from the Settings owner only then; any unreadable text answers false.
    /// </summary>
    public static bool IsMeasurablyDiscounted(CommercialDraftFields commercial)
    {
        ArgumentNullException.ThrowIfNull(commercial);
        return commercial.Reference is not null && commercial.UnitPrice is not null && IsCheckable(commercial)
            && SalesLinePriceCalculator.NeedsDiscountCheck(commercial);
    }
}
