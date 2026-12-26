using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using GoymenERP.Modules.Purchasing.Domain.Invoices;
using GoymenERP.Modules.Purchasing.Domain.Returns;

namespace GoymenERP.Modules.Purchasing.Application.Contracts;

/// <summary>AG-080: names only; no role or user receives one here. Reading uses <c>purchasing.invoices.read</c>. The domain still
/// refuses an approver who prepared the document, whoever holds both names.</summary>
public static class PurchaseSupplierReturnInvoicePermissionNamesV1
{
    /// <summary>Open a draft from recorded physical returns, calculate it again, cancel it.</summary>
    public const string Prepare = "purchasing.supplier-return-invoices.prepare";
    public const string Approve = "purchasing.supplier-return-invoices.approve";

    /// <summary>Record the official document (or its difference), finalise and hand over to Finance.</summary>
    public const string Finalize = "purchasing.supplier-return-invoices.finalize";
}

/// <summary><see cref="QuantityReason"/> is required when the candidate has no recorded quantity and refused when it has one.</summary>
public sealed record PurchaseSupplierReturnInvoiceShareInputV1(Guid SupplierReturnId, Guid SupplierReturnLineId, string Quantity, string QuantityKg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuantityReason = null);
public sealed record PurchaseSupplierReturnInvoiceLineInputV1(Guid OriginalInvoiceLineId, IReadOnlyList<PurchaseSupplierReturnInvoiceShareInputV1> Shares);
public sealed record PurchaseSupplierReturnInvoiceCreateRequestV1(Guid OriginalInvoiceId, IReadOnlyList<PurchaseSupplierReturnInvoiceLineInputV1> Lines);
public sealed record PurchaseSupplierReturnInvoiceVersionRequestV1(string ExpectedVersion);
public sealed record PurchaseSupplierReturnInvoiceCancelRequestV1(string ExpectedVersion, string Reason);

/// <summary>One line as printed on the official document. It is compared with the calculated line; it never replaces it.</summary>
public sealed record PurchaseSupplierReturnInvoiceOfficialLineInputV1(Guid LineId, string Quantity, string Net, string Vat, string Withholding);
public sealed record PurchaseSupplierReturnInvoiceOfficialInputV1(string DocumentNo, DateOnly DocumentDate, Guid? Ettn,
    IReadOnlyList<PurchaseSupplierReturnInvoiceOfficialLineInputV1> Lines);

/// <summary>An installment the user chose for the part that lowers the open debt; Finance decides and may refuse it.</summary>
public sealed record PurchaseSupplierReturnInvoiceAllocationV1(Guid OpenItemId, string Amount);
public sealed record PurchaseSupplierReturnInvoiceFinalizeRequestV1(string ExpectedVersion, PurchaseSupplierReturnInvoiceOfficialInputV1 Official,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>? Allocations = null);
public sealed record PurchaseSupplierReturnInvoiceDifferenceRequestV1(string ExpectedVersion, PurchaseSupplierReturnInvoiceOfficialInputV1 Official, string Reason);
/// <summary>The choice was stored with the finalised document: leave <see cref="Allocations"/> out to send it again. A different one is
/// refused, unless Finance refused the stored one; then it is stored first.</summary>
public sealed record PurchaseSupplierReturnInvoiceFinanceRequestV1(string ExpectedVersion,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>? Allocations = null);

/// <summary><see cref="Vat"/> is the calculated tax; <see cref="VatToCorrect"/> its not withheld part, the only part that is corrected.</summary>
public sealed record PurchaseSupplierReturnInvoiceAmountsViewV1(string Net, string Vat, string Withholding, string VatToCorrect, string Payable);
public sealed record PurchaseSupplierReturnInvoiceSourceViewV1(Guid SupplierReturnId, Guid SupplierReturnLineId, Guid GoodsAcceptanceId,
    Guid PurchaseOrderId, Guid PurchaseOrderLineId, string Quantity, string QuantityKg,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? QuantityReason = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PayableBeforeEntry = null);
public sealed record PurchaseSupplierReturnInvoiceLineViewV1(Guid Id, int LineNo, Guid OriginalInvoiceLineId, Guid ProductId, Guid UnitId,
    string Quantity, string VatPercent, PurchaseSupplierReturnInvoiceAmountsViewV1? Amounts, PurchaseSupplierReturnInvoiceAmountsViewV1? FunctionalAmounts,
    IReadOnlyList<PurchaseSupplierReturnInvoiceSourceViewV1> Sources);
public sealed record PurchaseSupplierReturnInvoiceReviewViewV1(Guid LineId, string Reason, string Component, string Original, string Returned, string Calculated);
public sealed record PurchaseSupplierReturnInvoiceOfficialViewV1(string DocumentNo, DateOnly DocumentDate, Guid? Ettn);
public sealed record PurchaseSupplierReturnInvoiceOfficialLineViewV1(Guid LineId, string Quantity, string Net, string Vat, string Withholding);
public sealed record PurchaseSupplierReturnInvoiceDifferenceViewV1(PurchaseSupplierReturnInvoiceOfficialViewV1 Official,
    IReadOnlyList<PurchaseSupplierReturnInvoiceOfficialLineViewV1> Lines, string Reason, string RecordedBy, DateTimeOffset RecordedAtUtc);
public sealed record PurchaseSupplierReturnInvoiceViewV1(Guid Id, Guid CompanyId, string Version, string Status, Guid OriginalInvoiceId,
    DateOnly OriginalInvoiceDate, Guid SupplierPartyId, Guid CompanyAccountId, Guid CurrencyId, Guid FunctionalCurrencyId, string? OfficialRate,
    PurchaseSupplierReturnInvoiceAmountsViewV1? Amounts, PurchaseSupplierReturnInvoiceAmountsViewV1? FunctionalAmounts,
    IReadOnlyList<PurchaseSupplierReturnInvoiceLineViewV1> Lines, IReadOnlyList<PurchaseSupplierReturnInvoiceReviewViewV1> Review,
    IReadOnlyList<PurchaseSupplierReturnInvoiceDifferenceViewV1> Differences, PurchaseSupplierReturnInvoiceOfficialViewV1? Official,
    string PreparedBy, DateTimeOffset PreparedAtUtc, string? ApprovedBy, DateTimeOffset? ApprovedAtUtc, string? FinalizedBy,
    DateTimeOffset? FinalizedAtUtc, string? CancellationReason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>? Allocations = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? AllocationsRefusedReason = null);
public sealed record PurchaseSupplierReturnInvoicePageV1(int PageIndex, bool HasNext, IReadOnlyList<PurchaseSupplierReturnInvoiceViewV1> Items);

/// <summary>Returned goods an invoice billed and no living return invoice covers. <see cref="Quantity"/> is null when the return
/// recorded no purchase quantity: the preparer then enters it with a reason.</summary>
public sealed record PurchaseSupplierReturnInvoiceCandidateV1(Guid OriginalInvoiceLineId, Guid SupplierReturnId, Guid SupplierReturnLineId,
    Guid GoodsAcceptanceId, Guid PurchaseOrderId, Guid PurchaseOrderLineId, string? Quantity, string QuantityKg);
public sealed record PurchaseSupplierReturnInvoiceCandidatesV1(Guid OriginalInvoiceId, IReadOnlyList<PurchaseSupplierReturnInvoiceCandidateV1> Items);

/// <summary>
/// ALS-D157: returned goods whose invoice is still to come. <see cref="Awaits"/>: ReturnInvoice — an invoice billed them and no return
/// invoice covers them; PurchaseInvoice — they left before any invoice, and the supplier's (corrected) invoice has not settled them.
/// <see cref="Quantity"/> is null when the return recorded none. No amount is shown.
/// </summary>
public sealed record PurchaseSupplierReturnAwaitingInvoiceV1(string Awaits, Guid SupplierReturnId, Guid SupplierReturnLineId, Guid SupplierPartyId,
    Guid PurchaseOrderId, string? PurchaseOrderNumber, Guid PurchaseOrderLineId, Guid GoodsAcceptanceId, Guid ProductId, Guid UnitId, string? Quantity,
    string QuantityKg, DateTimeOffset ReturnedAtUtc);
public sealed record PurchaseSupplierReturnAwaitingInvoicePageV1(int PageIndex, bool HasNext, IReadOnlyList<PurchaseSupplierReturnAwaitingInvoiceV1> Items);

/// <summary><see cref="FinanceOutcome"/>: admitted, refused, key_conflict, retry or unavailable; null when Finance was not asked.</summary>
public sealed record PurchaseSupplierReturnInvoiceCommandResponseV1(PurchaseSupplierReturnInvoiceViewV1 Invoice, bool IsReplay,
    string OriginalCorrelationId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FinanceOutcome = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? FinanceReason = null);

public sealed record PurchaseSupplierReturnInvoiceInstallmentV1(Guid OpenItemId, DateOnly DueOn, string OriginalAmount, string OutstandingAmount, string PrefillAmount);

/// <summary>What the return would do in Finance. <see cref="DueFromSupplierAmount"/> is what stays as our receivable.</summary>
public sealed record PurchaseSupplierReturnInvoiceInstallmentsV1(bool SelectionAllowed, string AppliedAmount, string DueFromSupplierAmount,
    IReadOnlyList<PurchaseSupplierReturnInvoiceInstallmentV1> Installments);

/// <summary>
/// The frozen document as Purchasing offers it to Finance. <see cref="ReturnInvoiceId"/> is the acceptance identity;
/// <see cref="OriginalInvoiceVersion"/> is the version of the purchase invoice Finance admitted.
/// </summary>
public sealed record PurchaseSupplierReturnFinanceOfferV1(Guid CompanyId, string ActorId, string CorrelationId, string? CausationId,
    string IdempotencyKey, Guid ReturnInvoiceId, string DocumentVersion, Guid OriginalInvoiceId, string OriginalInvoiceVersion, Guid SupplierPartyId,
    Guid CompanyAccountId, Guid CurrencyId, string Amount, string? FunctionalAmount, DateOnly BusinessDate,
    IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>? Allocations)
{
    /// <summary>Always asks with a stored choice, the current one or <paramref name="earlierChoice"/>: Finance knows a repeated offer only
    /// when it is the same offer.</summary>
    public static PurchaseSupplierReturnFinanceOfferV1 From(PurchaseSupplierReturnInvoice invoice, string actorId, string correlationId,
        string? causationId, int? earlierChoice = null)
    {
        ArgumentNullException.ThrowIfNull(invoice);
        var allocations = PurchaseSupplierReturnInvoiceWireV1.Allocations(invoice,
            earlierChoice is { } index ? invoice.InstallmentChoices[index] : invoice.InstallmentChoices.LastOrDefault());
        if (invoice.FinalizedVersion is not { } version || invoice.Official is not { } official || invoice.Amounts is not { } amounts)
            throw new InvalidOperationException("Kesinleşmemiş iade faturası Finans'a verilmez.");
        // Finance keeps the answer of a key: another actor or another installment choice is another key, while the acceptance
        // identity stays the document's own id and is accepted once.
        var choice = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { actorId, allocations }))));
        return new(invoice.CompanyId, actorId, correlationId, causationId, $"supplier-return-invoice:{invoice.Id:N}:{choice}", invoice.Id,
            version.ToString(CultureInfo.InvariantCulture), invoice.Original.InvoiceId,
            invoice.Original.Version.ToString(CultureInfo.InvariantCulture), invoice.Original.SupplierPartyId, invoice.Original.CompanyAccountId,
            invoice.Original.CurrencyId, PurchaseSupplierReturnInvoiceWireV1.Money(amounts.Payable, invoice.Original.MoneyScale),
            invoice.FunctionalAmounts is { } functional ? PurchaseSupplierReturnInvoiceWireV1.Money(functional.Payable, invoice.Original.FunctionalScale) : null,
            official.DocumentDate, allocations);
    }
}

/// <summary><see cref="Reason"/> of a refusal is Finance's own first issue code.</summary>
public sealed record PurchaseSupplierReturnFinanceAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1 Outcome, string Reason)
{
    /// <summary>The one place these Finance codes are named here; a contract test holds them to Finance's own constants.</summary>
    public const string InstallmentRefusalPrefix = "finance_customer_return_allocation_";

    /// <summary>Finance already accepted this document with other content; nothing new can be accepted for it.</summary>
    public const string AcceptedWithOtherContent = "finance_customer_return_identity_conflict";

    /// <summary>Reported, never silent: Finance had accepted an earlier installment choice of the document, not the latest one.</summary>
    public const string EarlierInstallmentsAccepted = "purchasing_supplier_return_invoice_earlier_installments_accepted";

    /// <summary>Finance's judgements of the installment plan. It looks for an earlier acceptance of the document before it judges the
    /// plan, so each of these also proves that the document was not accepted. Its shape refusal (<c>…allocation_invalid</c>) comes
    /// before that look and proves nothing; a stored choice has already passed the same shape rules. No other refusal opens the choice.</summary>
    private static readonly string[] InstallmentPlanRefusals = [.. new[] { "required", "not_applicable", "item_unknown", "exceeds_open_amount", "total_mismatch" }
        .Select(code => InstallmentRefusalPrefix + code)];

    [JsonIgnore]
    public bool RefusesInstallments => Outcome == PurchaseInvoiceFinanceAdmissionOutcomeV1.Refused
        && InstallmentPlanRefusals.Contains(Reason, StringComparer.Ordinal);

    public static PurchaseSupplierReturnFinanceAnswerV1 Unavailable { get; } =
        new(PurchaseInvoiceFinanceAdmissionOutcomeV1.Unavailable, "finance_admission_unavailable");
}

public sealed record PurchaseSupplierReturnInstallmentQueryV1(Guid CompanyId, string ActorId, string CorrelationId, string? CausationId,
    Guid ReturnInvoiceId, Guid OriginalInvoiceId, string OriginalInvoiceVersion, string Amount);
public sealed record PurchaseSupplierReturnInstallmentAnswerV1(PurchaseInvoiceFinanceAdmissionOutcomeV1 Outcome, string Reason,
    PurchaseSupplierReturnInvoiceInstallmentsV1? Installments);

/// <summary>
/// Purchasing's consumer port on Finance's invoice acceptance (kind SupplierReturn); the host adapts it. Until the host binds it a
/// finalised document waits as FinancePending: a missing answer is never an acceptance.
/// </summary>
public interface IPurchaseSupplierReturnFinancePortV1
{
    Task<PurchaseSupplierReturnFinanceAnswerV1> OfferAsync(PurchaseSupplierReturnFinanceOfferV1 offer, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInstallmentAnswerV1> ReadInstallmentsAsync(PurchaseSupplierReturnInstallmentQueryV1 query, CancellationToken cancellationToken = default);
}

public interface IPurchaseSupplierReturnInvoiceServiceV1
{
    Task<PurchaseSupplierReturnInvoicePageV1> ListAsync(Guid? originalInvoiceId, string? status, int pageIndex, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceViewV1> ReadAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCandidatesV1> CandidatesAsync(Guid originalInvoiceId, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnAwaitingInvoicePageV1> AwaitingAsync(int pageIndex, CancellationToken cancellationToken = default) =>
        throw new PurchasingServiceException(503, "service_unavailable");
    Task<PurchaseSupplierReturnInvoiceInstallmentsV1> InstallmentsAsync(Guid returnInvoiceId, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> CreateAsync(PurchaseSupplierReturnInvoiceCreateRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RepriceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceVersionRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> ApproveAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceVersionRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RecordDifferenceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceDifferenceRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> FinalizeAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceFinalizeRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> RetryFinanceAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceFinanceRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
    Task<PurchaseSupplierReturnInvoiceCommandResponseV1> CancelAsync(Guid returnInvoiceId, PurchaseSupplierReturnInvoiceCancelRequestV1 request, PurchasingCommandMetadata metadata, CancellationToken cancellationToken = default);
}

public static class PurchaseSupplierReturnInvoiceWireV1
{
    public const string Path = "/api/v1/purchasing/supplier-return-invoices";

    public static T Read<T>(string json) where T : class =>
        JsonSerializer.Deserialize<T>(json, PurchasingJson.Options) ?? throw new JsonException("Request is required.");

    public static PurchaseSupplierReturnInvoiceViewV1 View(PurchaseSupplierReturnInvoiceSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var invoice = PurchaseSupplierReturnInvoice.Restore(snapshot);
        var original = invoice.Original;
        return new(invoice.Id, invoice.CompanyId, Text(invoice.Version), invoice.Status.ToString(), original.InvoiceId, original.InvoiceDate,
            original.SupplierPartyId, original.CompanyAccountId, original.CurrencyId, original.FunctionalCurrencyId,
            original.OfficialRate is { } rate ? Text(rate) : null, Amounts(invoice.Amounts, original.MoneyScale),
            Amounts(invoice.FunctionalAmounts, original.FunctionalScale),
            invoice.Lines.Select(line =>
            {
                var priced = invoice.LineAmounts?.Single(item => item.LineId == line.Id);
                return new PurchaseSupplierReturnInvoiceLineViewV1(line.Id, line.LineNo, line.OriginalInvoiceLineId, line.ProductId, line.UnitId,
                    Text(line.Quantity), Text(line.VatPercent), Amounts(priced?.Amounts, original.MoneyScale),
                    Amounts(priced?.FunctionalAmounts, original.FunctionalScale), line.Sources.Select(source => new PurchaseSupplierReturnInvoiceSourceViewV1(
                        source.SupplierReturnId, source.SupplierReturnLineId, source.GoodsAcceptanceId, source.OrderId, source.OrderLineId,
                        Text(source.Quantity), Text(source.QuantityKg), source.QuantityReason,
                        source.PayableBeforeEntry is { } before ? Money(before, original.MoneyScale) : null)).ToArray());
            }).ToArray(),
            (invoice.Review ?? []).Select(item => new PurchaseSupplierReturnInvoiceReviewViewV1(item.LineId, item.Reason, item.Component,
                Text(item.Original), Text(item.Prior), Text(item.Calculated))).ToArray(),
            invoice.Differences.Select(item => new PurchaseSupplierReturnInvoiceDifferenceViewV1(Official(item.Official),
                item.Lines.Select(line => new PurchaseSupplierReturnInvoiceOfficialLineViewV1(line.LineId, Text(line.Quantity),
                    Money(line.Amounts.Net, original.MoneyScale), Money(line.Amounts.Vat, original.MoneyScale),
                    Money(line.Amounts.Withholding, original.MoneyScale))).ToArray(), item.Reason, item.RecordedBy, item.RecordedAtUtc)).ToArray(),
            invoice.Official is { } official ? Official(official) : null, invoice.PreparedBy, invoice.PreparedAtUtc, invoice.ApprovedBy,
            invoice.ApprovedAtUtc, invoice.FinalizedBy, invoice.FinalizedAtUtc, invoice.CancellationReason,
            Allocations(invoice, invoice.EffectiveInstallmentChoice),
            // Two requests may ask with one choice: a refusal written before the acceptance stays in the stored history, not on the accepted document.
            invoice.Status == PurchaseSupplierReturnInvoiceStatus.FinanceAccepted ? null : invoice.InstallmentChoices.LastOrDefault()?.RefusalReason);
    }

    /// <summary>One installment choice of the document in one fixed order and text; null when none was chosen.</summary>
    public static IReadOnlyList<PurchaseSupplierReturnInvoiceAllocationV1>? Allocations(PurchaseSupplierReturnInvoice invoice,
        PurchaseSupplierReturnInvoiceInstallmentChoice? choice) =>
        choice?.Installments?.Select(item =>
            new PurchaseSupplierReturnInvoiceAllocationV1(item.OpenItemId, Money(item.Amount, invoice.Original.MoneyScale))).ToArray();

    public static string Text(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
    public static string Money(decimal value, int scale) => value.ToString("F" + scale.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);

    private static PurchaseSupplierReturnInvoiceOfficialViewV1 Official(PurchaseSupplierReturnInvoiceOfficialIdentity official) =>
        new(official.DocumentNo, official.DocumentDate, official.Ettn);

    private static PurchaseSupplierReturnInvoiceAmountsViewV1? Amounts(PurchaseInvoiceAmounts? amounts, int scale) => amounts is null ? null
        : new(Money(amounts.Net, scale), Money(amounts.Vat, scale), Money(amounts.Withholding, scale),
            Money(amounts.Vat - amounts.Withholding, scale), Money(amounts.Payable, scale));
}
