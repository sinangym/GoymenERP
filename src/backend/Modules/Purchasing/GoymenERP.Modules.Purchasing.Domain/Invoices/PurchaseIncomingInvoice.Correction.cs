using System.Text.Json.Serialization;
using GoymenERP.BuildingBlocks.Security;

namespace GoymenERP.Modules.Purchasing.Domain.Invoices;

/// <summary>One document named as the corrected invoice. A later link replaces an earlier one; all of them stay on the record.</summary>
public sealed record PurchaseInvoiceCorrectionLink(Guid CorrectedInvoiceId, string OfficialNumber, string LinkedBy, DateTimeOffset LinkedAtUtc);

public sealed record PurchaseInvoiceCorrectionSettlement(string SettledBy, string Reason, DateTimeOffset SettledAtUtc);

public sealed record PurchaseInvoiceCorrection(IReadOnlyList<PurchaseInvoiceCorrectionLink> Links,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PurchaseInvoiceCorrectionSettlement? Settlement = null)
{
    [JsonIgnore] public PurchaseInvoiceCorrectionLink Current => Links[^1];
}

public sealed partial class PurchaseIncomingInvoice
{
    /// <summary>ALS-D168: the named document cannot be the corrected one of this invoice (another supplier, account, currency, goods, or an older one).</summary>
    public const string CorrectionMismatch = "purchasing_invoice_correction_mismatch";

    /// <summary>ALS-D168: the document already corrects another invoice that is not of the same chain.</summary>
    public const string CorrectionAlreadyUsed = "purchasing_invoice_correction_already_used";

    /// <summary>ALS-D168: no corrected document is linked yet, or it is not finalised.</summary>
    public const string CorrectionNotReady = "purchasing_invoice_correction_not_ready";

    /// <summary>ALS-D168: the corrected document bills less than the goods this invoice billed and that stayed.</summary>
    public const string CorrectionIncomplete = "purchasing_invoice_correction_incomplete";

    /// <summary>ALS-D168: names the document that came instead of this one. It changes no stock, debt or advance: this invoice stays open.</summary>
    public void LinkCorrection(long expectedVersion, PurchaseIncomingInvoice corrected, string linkedBy, DateTimeOffset now)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseIncomingInvoiceStatus.AwaitingCorrection);
        ArgumentNullException.ThrowIfNull(corrected);
        RequireCorrects(corrected);
        if (Closure!.Correction?.Current.CorrectedInvoiceId == corrected.Id)
            throw new PurchasingRuleException(StateConflict, "Bu belge zaten bağlı.");
        AddLink(new(corrected.Id, corrected.Source.OfficialNumber, Actor(linkedBy), now.ToUniversalTime()));
    }

    /// <summary>
    /// ALS-D168: another person checked the linked document and this invoice is over. The debt is the corrected document's alone, so it
    /// must be finalised and bill at least the goods of this invoice that stayed. <paramref name="remaining"/>: what is still here, per receipt.
    /// Not an official cancellation and nothing is written to an outside system.
    /// </summary>
    public void SettleCorrection(long expectedVersion, PurchaseIncomingInvoice? corrected, IReadOnlyDictionary<Guid, decimal> remaining,
        string settledBy, string reason, DateTimeOffset now)
    {
        RequireVersion(expectedVersion); RequireStatus(PurchaseIncomingInvoiceStatus.AwaitingCorrection);
        ArgumentNullException.ThrowIfNull(remaining);
        var actor = Actor(settledBy);
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 2000) throw new ArgumentException("Sonuçlandırma gerekçesi zorunludur.");
        if (Closure!.Correction?.Current is not { } link || corrected is null || corrected.Id != link.CorrectedInvoiceId
            || !PurchaseInvoiceRealizationRule.CountsTowardRealization(corrected.Status))
            throw new PurchasingRuleException(CorrectionNotReady, "Düzeltilmiş fatura bağlanıp kesinleşmeden eski fatura sonuçlandırılamaz.");
        RequireCorrects(corrected);
        // Everyone who worked on either document, those whose link was replaced later included.
        if (!IndependentPersonV1.MayDecide(actor, [RecordedBy, corrected.RecordedBy, corrected.MatchedBy, .. LinkedBy(Closure.Correction!)]))
            throw new PurchasingRuleException(MakerChecker, "Belgeleri kaydeden, eşleştiren ya da bağlayan kişi sonuçlandıramaz.");
        foreach (var goods in Closure.Returns.GroupBy(item => (item.ProductId, item.UnitId)))
        {
            var receipts = goods.Select(item => item.AcceptanceId).ToHashSet();
            if (receipts.Any(receipt => !remaining.ContainsKey(receipt))) throw new InvalidOperationException("Kabulün kalan miktarı okunamadı.");
            var stayed = Lines.Where(line => IsGoods(line) && (line.ProductId, line.UnitId) == goods.Key).Sum(line => line.Quantity) - goods.Sum(item => item.Quantity);
            var billed = corrected.Matches.Where(match => receipts.Contains(match.AcceptanceId)).Sum(match => match.Quantity);
            if (billed < Math.Min(stayed, receipts.Sum(receipt => remaining[receipt])))
                throw new PurchasingRuleException(CorrectionIncomplete, "Düzeltilmiş fatura, kalan malın tamamını içermiyor.");
        }

        Conclude(new(actor, reason.Trim(), now.ToUniversalTime()));
    }

    /// <summary>Whether the document can be the corrected one: the same supplier account and currency, recorded later, matched to the same receipt.</summary>
    public bool IsCorrectedBy(PurchaseIncomingInvoice corrected) => Closure is not null && corrected.Id != Id && corrected.CompanyId == CompanyId
        && corrected.SupplierPartyId == SupplierPartyId && corrected.CompanyAccountId == CompanyAccountId && corrected.CurrencyId == CurrencyId
        && corrected.RecordedAtUtc >= RecordedAtUtc
        && corrected.Matches.Any(match => Closure.Returns.Any(item => item.AcceptanceId == match.AcceptanceId));

    internal void RestoreCorrection(PurchaseInvoiceCorrection correction)
    {
        if (Status != PurchaseIncomingInvoiceStatus.AwaitingCorrection || correction.Links is not { Count: > 0 }
            || correction.Links.Any(link => link is null || link.CorrectedInvoiceId == Guid.Empty || link.CorrectedInvoiceId == Id
                || string.IsNullOrWhiteSpace(link.OfficialNumber) || string.IsNullOrWhiteSpace(link.LinkedBy)))
            throw new InvalidOperationException("Düzeltilmiş fatura bağı okunamadı.");
        foreach (var link in correction.Links) AddLink(link);
        if (correction.Settlement is not { } settlement) return;
        if (string.IsNullOrWhiteSpace(settlement.Reason)
            || !IndependentPersonV1.MayDecide(settlement.SettledBy, [RecordedBy, .. LinkedBy(correction)]))
            throw new InvalidOperationException("Eski faturanın sonuçlandırması okunamadı.");
        Conclude(settlement);
    }

    private static IEnumerable<string> LinkedBy(PurchaseInvoiceCorrection correction) => correction.Links.Select(link => link.LinkedBy);

    private void RequireCorrects(PurchaseIncomingInvoice corrected)
    {
        if (!IsCorrectedBy(corrected)) throw new PurchasingRuleException(CorrectionMismatch, "Seçilen belge bu faturanın düzeltilmişi olamaz.");
    }

    private void AddLink(PurchaseInvoiceCorrectionLink link)
    {
        Closure = Closure! with { Correction = new(Array.AsReadOnly([.. Closure.Correction?.Links ?? [], link])) };
        Version = checked(Version + 1);
    }

    private void Conclude(PurchaseInvoiceCorrectionSettlement settlement)
    {
        Closure = Closure! with { Correction = Closure.Correction! with { Settlement = settlement } };
        Status = PurchaseIncomingInvoiceStatus.Closed; Version = checked(Version + 1);
    }
}
