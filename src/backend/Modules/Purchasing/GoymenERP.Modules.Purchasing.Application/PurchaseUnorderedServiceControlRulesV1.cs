using System.Globalization;
using GoymenERP.BuildingBlocks.Work;
using GoymenERP.Modules.Purchasing.Application.Contracts;
using GoymenERP.Modules.Purchasing.Domain.Services;

namespace GoymenERP.Modules.Purchasing.Application;

/// <summary>One delivery/need control for the genuine service acceptance, reusable by native partial invoice claims.
/// It is neither another per-invoice approval nor a payment, price-tolerance or tax-policy decision.</summary>
public static class PurchaseUnorderedServiceControlRulesV1
{
    public static PurchaseUnorderedServiceControlRecordV1 Decide(PurchaseUnorderedServiceControlFactsV1 facts,
        RecordPurchaseUnorderedServiceControlV1 request, string actor, DateTimeOffset at)
    {
        var record = new PurchaseUnorderedServiceControlRecordV1(1, request, facts, actor, at);
        Validate(record); return record;
    }

    public static void Validate(PurchaseUnorderedServiceControlRecordV1 record)
    {
        if (record is null || record.Version != 1 || !PurchaseUnorderedServiceControlContractV1.Valid(record.Request)
            || !Text(record.ControlledBy) || record.ControlledAtUtc == default || record.ControlledAtUtc.Offset != TimeSpan.Zero)
            throw Failure(503);
        ValidateFacts(record.Facts, record.Request.Subject);
        if (WorkInboxRulesV1.SameUser(record.ControlledBy, record.Facts.Occurrence.RecordedBy)) throw Failure(403);
    }

    public static void ValidateFacts(PurchaseUnorderedServiceControlFactsV1 facts, PurchaseUnorderedServiceControlSubjectV1 subject)
    {
        if (!PurchaseUnorderedServiceControlContractV1.Valid(subject)) throw Failure(400);
        if (facts is null || facts.Occurrence is null || facts.UnitProfile is null
            || !PurchaseUnorderedAcceptanceOwnerContractV1.Valid(facts.Occurrence)) throw Failure(503);
        var source = facts.Occurrence.Source; var unit = facts.UnitProfile;
        if (subject.Kind != PurchaseServiceOrderKind.ServicePurchase || source.Subject is not PurchaseUnorderedServiceSubjectV1
            || source.AcceptanceId != subject.AcceptanceId || source.AcceptanceLineId != subject.AcceptanceLineId
            || source.Version.ToString(CultureInfo.InvariantCulture) != subject.ExpectedAcceptanceVersion
            || !PurchaseInvoiceAcceptanceSelectionContractV1.TryQuantity(source.AcceptedQuantity, false, out var accepted)
            || facts.Quantity != accepted || unit.CompanyId != source.CompanyId || unit.UnitId != source.UnitId
            || unit.Profile != facts.Occurrence.UnitProfile || unit.Scale is < 0 or > 6 || !unit.IsActive || string.IsNullOrWhiteSpace(unit.UnitCode)
            || decimal.Round(accepted, unit.IsKilogram ? Math.Min(3, unit.Scale) : unit.Scale) != accepted) throw Failure(422);
        var day = source.Declaration?.BusinessDate ?? throw Failure(503);
        if (unit.EffectiveFrom > day || unit.EffectiveThrough is { } through && through < day) throw Failure(422);
    }
    private static bool Text(string? value) => !string.IsNullOrWhiteSpace(value) && value == value.Trim() && value.Length <= 128;
    private static PurchasingServiceException Failure(int status) => new(status, status == 400 ? "validation_failed"
        : status == 403 ? "purchasing_invoice_maker_checker" : "purchasing_unordered_service_source_unavailable");
}
