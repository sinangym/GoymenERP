namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// YOL-D143 / S-22 (SINAN_KARARLARI_2026-12-14_EKRAN_DEGERLENDIRMESI; H-8 / E-31): the Sales-owned read behind the report centre's
/// read-only "Sevkiyat raporu" — per open order line the ordered (accepted) quantity, the shipped quantity and the remainder. It is
/// the API-41 open-order report's OWN computation (<see cref="ISalesReportService.GetOpenOrderReportAsync"/>: the acceptance basis,
/// the Logistics owner's definite shipped total, the SAT-D5 / SAT-D130 tolerance judgement, closed history left out), run over the
/// whole company without a date or customer filter; nothing is computed a second time. The port carries no authority (the report
/// centre measures its own names before and after asking): it is a company-scoped system read of the server-resolved company, reads
/// only that company's orders (the store's tenant filter, checked again on every restored order) and creates nothing.
/// </summary>
public interface ISalesShipmentReportReadPortV1
{
    /// <summary>
    /// Every open order line of <paramref name="companyId"/> (which must be the server-resolved company, else
    /// <see cref="SalesShipmentReportOutcomeV1.Denied"/>), grouped as API-41 groups them (customer account, party, product, unit).
    /// More lines than <see cref="SalesShipmentReportRulesV1.MaximumLines"/>, or a group API-41 answers too large to measure, is
    /// refused as a whole (never a cut list).
    /// </summary>
    Task<SalesShipmentReportAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default);
}

/// <summary>The technical bounds of one shipment report read (not business thresholds).</summary>
public static class SalesShipmentReportRulesV1
{
    /// <summary>
    /// ASSUMPTION-SAL-SHIPMENT-REPORT-LINES (technical, reversible): the open order lines (listed and unmeasured) one report run may
    /// read. More lines are refused (<see cref="SalesShipmentReportOutcomeV1.TooManyLines"/>), never cut.
    /// </summary>
    public const int MaximumLines = 2000;
}

public enum SalesShipmentReportOutcomeV1
{
    /// <summary>An owner (store, Logistics, Settings) failed or answered malformed: no partial list.</summary>
    Unavailable = 0,

    /// <summary>The asked company is not the server-resolved company, or it changed while reading.</summary>
    Denied = 1,

    Found = 2,

    /// <summary>More open lines than <see cref="SalesShipmentReportRulesV1.MaximumLines"/>: refused, never cut.</summary>
    TooManyLines = 3,

    /// <summary>A group holds more orders than API-41 measures (<see cref="SalesReportApiV1.MaximumOrdersPerGroup"/>): refused.</summary>
    TooManyOrders = 4,
}

/// <summary>
/// One API-41 group: one customer account, one product, one order unit (the line quantities are exact texts in that unit, never
/// converted). <paramref name="Lines"/> are API-41's own line views; <paramref name="Unmeasured"/> are the open lines API-41 could
/// not measure, with the reason (never shown as zero or as complete).
/// </summary>
public sealed record SalesShipmentReportGroupV1(
    Guid CompanyAccountId,
    Guid PartyId,
    Guid ProductId,
    string ProductCode,
    string ProductName,
    Guid UnitId,
    string UnitCode,
    IReadOnlyList<SalesOpenOrderLineView> Lines,
    IReadOnlyList<SalesOpenOrderUnmeasuredLineView> Unmeasured);

/// <summary>The whole answer: the groups in API-41's key order (only with <see cref="SalesShipmentReportOutcomeV1.Found"/>).</summary>
public sealed record SalesShipmentReportAnswerV1(
    SalesShipmentReportOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<SalesShipmentReportGroupV1> Groups);
