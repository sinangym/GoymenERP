namespace GoymenERP.Modules.Sales.Domain.Drafts;

/// <summary>
/// SAT-D538 (Soru 12): a credit ("vadeli") order converted to cash ("peşin") for its not yet shipped part. The domain half:
/// <list type="bullet">
/// <item><b>Reason required</b>, bounded like the other lifecycle reasons; a blank reason is refused, never defaulted.</item>
/// <item><b>No way back</b> ("geri dönüş yok"): recorded once; a second conversion is
/// <see cref="SalesRuleCodes.CashConversionAlreadyRecorded"/> and nothing undoes it.</item>
/// <item><b>Only a live, approved order</b> — or (SAT-D550) one whose later change was REJECTED, converted on its last approved
/// revision: a cancelled or closed order, a change being prepared or awaiting approval, a rejected order never approved and an
/// order with a pending remainder decision are a <see cref="SalesRuleCodes.StateConflict"/>.</item>
/// <item><b>"Araç yoldayken çevrilmez"</b> is the caller's reading of the Logistics owner (issued, not yet shipped loading
/// instructions), refused BEFORE this runs; the aggregate does not know vehicles.</item>
/// <item><b>Nothing else moves:</b> the lines, quantities, prices, revisions, approval facts and schedules stay; only the
/// conversion facts and one version step. The payment gate reads the conversion (the whole vehicle carrying such an order is
/// cash) and the risk remainder leaves its not yet shipped part out (it does not fill the credit limit).</item>
/// </list>
/// </summary>
public sealed partial class SalesOrderDraft
{
    /// <summary>The technical bound of a cash-conversion reason: the note's, as the cancellation reason's.</summary>
    public const int MaximumCashConversionReasonLength = MaximumNoteLength;

    /// <summary>SAT-D538: the recorded conversion to cash (who, when, why, at which revision); null while the order is not converted.</summary>
    public CashConversionFacts? CashConversion { get; private set; }

    /// <summary>Converts the order to cash: the preconditions (<see cref="RequireCashConvertible"/>), then one version step.</summary>
    public CashConversionFacts ConvertToCash(long expectedVersion, string actorId, string? reason, DateTimeOffset now)
    {
        var actor = RequireActor(actorId);
        var trimmedReason = RequireCashConvertible(expectedVersion, reason);
        // SAT-D550: a rejected change is converted on the last approved revision — the one shipments run on.
        var revision = ApprovalState == InternalApprovalState.Approved ? Revision : ArchivedRevisions[^1].Revision;
        var facts = new CashConversionFacts(revision, actor, now.ToUniversalTime(), trimmedReason);
        CashConversion = facts;
        Touch(now);
        return facts;
    }

    /// <summary>
    /// The conversion's own preconditions WITHOUT the transition — the expected version, the lifecycle, the approval state, no
    /// pending remainder decision, not converted yet and the reason — so the caller can refuse a stale or wrong-state command
    /// before it asks the Logistics owner about vehicles. Returns the trimmed reason.
    /// </summary>
    public string RequireCashConvertible(long expectedVersion, string? reason)
    {
        RequireVersion(expectedVersion);
        RequireNotCancelled("İptal edilmiş sipariş peşine çevrilmez.");
        if (CashConversion is not null)
        {
            throw new SalesRuleException(SalesRuleCodes.CashConversionAlreadyRecorded,
                "Sipariş zaten peşine çevrilmiş; geri dönüş ya da ikinci çevirme yoktur.");
        }

        // SAT-D550: an order whose CHANGE was rejected still has its
        // last approved revision — shipments run on it, the payment gate values it — so it may be converted on that revision, by
        // a command of its own (never applied by itself). A change being prepared or awaiting approval still refuses; a rejected
        // order that was never approved has nothing to convert.
        var rejectedChangeOfApproved = ApprovalState == InternalApprovalState.Rejected && ArchivedRevisions.Count > 0;
        if (ApprovalState != InternalApprovalState.Approved && !rejectedChangeOfApproved)
        {
            throw StateConflict("Yalnız onaylı sipariş (ya da değişikliği reddedilmiş onaylı sipariş) peşine çevrilir.");
        }

        if (PendingRemainderChange is not null)
        {
            throw StateConflict("Siparişte karar bekleyen bir kalan değişikliği var; önce o karara bağlanır.");
        }

        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmedReason is null)
        {
            throw new SalesRuleException(SalesRuleCodes.CashConversionReasonRequired, "Peşine çevirme gerekçesi zorunludur.");
        }

        if (trimmedReason.Length > MaximumCashConversionReasonLength)
        {
            throw new SalesRuleException(SalesRuleCodes.CashConversionReasonTooLong,
                $"Peşine çevirme gerekçesi en fazla {MaximumCashConversionReasonLength} karakterdir.");
        }

        return trimmedReason;
    }

    /// <summary>
    /// The store's rebuild of the recorded conversion, BEFORE the approval axis (whose version floor counts it as one step). It
    /// must name a revision not after the current one, an actor, a time and a reason within the bound; a stored conversion that
    /// does not fit is refused, not repaired.
    /// </summary>
    public void RestoreCashConversion(CashConversionFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        RequireApprovalNotRestored();
        if (CashConversion is not null || facts.Revision < 0 || facts.Revision > Revision
            || string.IsNullOrWhiteSpace(facts.ConvertedBy) || facts.ConvertedBy.Length > MaximumActorLength
            || string.IsNullOrWhiteSpace(facts.Reason) || facts.Reason.Length > MaximumCashConversionReasonLength)
        {
            throw new InvalidOperationException("Kayıtlı peşine çevirme olguları siparişle uyuşmuyor.");
        }

        CashConversion = facts;
    }

    /// <summary>
    /// inceleme (SAT-D550): the order lines whose F-017 locks the conversion takes — every line of the order (active and
    /// removed) together with every line of the last approved revision, without repeats and in a fixed order. A rejected
    /// change that replaced a line keeps the replacement in <see cref="AllLines"/>, while a shipment still locks the approved
    /// revision's line; taking both makes the conversion and that shipment see each other. (Today a rejection already brings the
    /// replaced line back to the active lines (SAT-D211), so the union guards the lock against a later change of that rule; it never
    /// takes fewer locks than the active lines.)
    /// </summary>
    public IReadOnlyList<Guid> CashConversionLockLineIds =>
        [.. AllLines.Select(line => line.Id)
            .Concat(archivedRevisions.Count == 0 ? [] : archivedRevisions[^1].Lines.Select(line => line.LineId))
            .Distinct()
            .Order()];
}

/// <summary>
/// SAT-D538: the recorded conversion of a credit order to cash — the commercial revision it was converted at, who converted it,
/// when and why. Recorded once and never undone ("geri dönüş yok"); a later commercial revision keeps it.
/// </summary>
public sealed record CashConversionFacts(int Revision, string ConvertedBy, DateTimeOffset ConvertedAtUtc, string Reason);
