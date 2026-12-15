using System.Text.Json.Serialization;

namespace GoymenERP.Modules.Purchasing.Domain.Orders;

/// <summary>KLN-D130: the order's current rejection mark — the LAST rejection only: who rejected it, when and why.</summary>
public sealed record PurchaseOrderRejection(string RejectedBy, DateTimeOffset RejectedAtUtc, string Reason);

/// <summary>KLN-D130: what one recorded approval-return step did — the approver rejected, or the preparer resubmitted unchanged.</summary>
public enum PurchaseOrderApprovalReturnKind
{
    Rejected = 1,
    Resubmitted = 2,
}

/// <summary>
/// KLN-D130: one recorded rejection or unchanged resubmission at the order version it produced. The history only lets the store
/// replay every version step on rebuild; the mark itself is <see cref="PurchaseOrder.Rejection"/>. A resubmission has no reason.
/// </summary>
public sealed record PurchaseOrderApprovalReturn(long OrderVersionAfter, PurchaseOrderApprovalReturnKind Kind, string RecordedBy,
    DateTimeOffset RecordedAtUtc, string? Reason);

/// <summary>
/// KLN-D130 (SINAN_KARARLARI_2026-12-09_ACILIS_HAZIRLIK_EK3.md; Sinan #1189 7698644929): the approver's rejection of a Draft order in
/// "Onaylarım" with a required reason. The order stays a Draft and goes back to its preparer: no stock, posting or accounting effect.
/// While the mark is on, the order is not approvable (<see cref="PurchasingRuleCodes.OrderRejected"/>) and is not in the approval
/// inbox. Any later change of the order clears the mark (every version step does: see <see cref="Version"/>), and so does the
/// preparer's unchanged resubmission (<see cref="Resubmit"/>).
/// </summary>
public sealed partial class PurchaseOrder
{
    private readonly List<PurchaseOrderApprovalReturn> approvalReturns = [];

    /// <summary>KLN-D130: the current rejection mark, or null. Only a Draft order carries one.</summary>
    [JsonIgnore]
    public PurchaseOrderRejection? Rejection { get; private set; }

    /// <summary>KLN-D130: every recorded rejection and resubmission, in version order (server-only; replayed on rebuild).</summary>
    [JsonIgnore]
    public IReadOnlyList<PurchaseOrderApprovalReturn> ApprovalReturns => approvalReturns.AsReadOnly();

    /// <summary>
    /// KLN-D130: rejects a Draft order at the expected version with a required reason (the request rejection's bound and blank rule,
    /// never cut). The rejecter is never the preparer, exactly as for <see cref="Approve(long, string, DateTimeOffset)"/> (ordinal;
    /// an unknown preparer is refused, fail-closed). An order already carrying a mark is refused
    /// (<see cref="PurchasingRuleCodes.OrderRejected"/>): it is not in the inbox until the preparer changes or resubmits it.
    /// </summary>
    public void Reject(long expectedVersion, string rejectedBy, string? reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(rejectedBy, nameof(rejectedBy));
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Yalnız taslak sipariş reddedilebilir.");
        RequireNotRejected();
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderRejectionReasonRequired, "Siparişin reddi gerekçe ister.");
        }

        if (reason.Length > MaximumReasonLength)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderRejectionReasonTooLong,
                $"Ret gerekçesi en fazla {MaximumReasonLength} karakterdir; fazlası kesilmez, reddedilir.");
        }

        RequireChecker(actor);
        var at = now.ToUniversalTime();
        Touch(now);
        // After the version step: the step itself clears any mark (see Version).
        Rejection = new PurchaseOrderRejection(actor, at, reason);
        approvalReturns.Add(new(Version, PurchaseOrderApprovalReturnKind.Rejected, actor, at, reason));
    }

    /// <summary>
    /// KLN-D130: the preparer sends a rejected Draft back to the approval inbox without changing it. Only while the mark is on
    /// (<see cref="PurchasingRuleCodes.OrderNotRejected"/>), and only by the recorded preparer (the request withdrawal's maker rule:
    /// an unknown preparer is <see cref="PurchasingRuleCodes.OrderMakerUnknown"/>, anyone else
    /// <see cref="PurchasingRuleCodes.OrderNotPreparer"/>).
    /// </summary>
    public void Resubmit(long expectedVersion, string resubmittedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion);
        var actor = RequireActor(resubmittedBy, nameof(resubmittedBy));
        RequireStatus(PurchaseOrderStatus.Draft, PurchasingRuleCodes.OrderNotDraft, "Yalnız taslak sipariş yeniden onaya gönderilir.");
        if (Rejection is null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNotRejected,
                "Sipariş reddedilmiş değil; yeniden onaya gönderilecek bir ret yok.");
        }

        if (PreparedBy is null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderMakerUnknown,
                "Siparişi hazırlayan bilinmiyor; sipariş yeniden onaya gönderilemez.");
        }

        if (!string.Equals(actor, PreparedBy, StringComparison.Ordinal))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderNotPreparer,
                "Reddedilen siparişi yalnız hazırlayan kişi yeniden onaya gönderebilir.");
        }

        var at = now.ToUniversalTime();
        Touch(now);
        approvalReturns.Add(new(Version, PurchaseOrderApprovalReturnKind.Resubmitted, actor, at, null));
    }

    /// <summary>KLN-D130: a marked order is not decided again until its preparer changes or resubmits it.</summary>
    private void RequireNotRejected()
    {
        if (Rejection is not null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderRejected,
                "Sipariş reddedildi ve hazırlayana döndü; hazırlayan değiştirene ya da yeniden onaya gönderene kadar karar verilemez.");
        }
    }

    /// <summary>Hazırlayan ≠ karar veren (ALS-D3): the approve rule, for the rejection.</summary>
    private void RequireChecker(string actor)
    {
        if (PreparedBy is null)
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderMakerUnknown,
                "Siparişi hazırlayan bilinmiyor; görev ayrılığı doğrulanamadığından karar verilmez.");
        }

        if (string.Equals(PreparedBy, actor, StringComparison.Ordinal))
        {
            throw new PurchasingRuleException(PurchasingRuleCodes.OrderSameActor,
                "Siparişi hazırlayan kişi aynı siparişi reddedemez (görev ayrılığı).");
        }
    }
}
