namespace GoymenERP.Modules.Logistics.Application.Contracts;

/// <summary>
/// YOL-D143 / S-22 ("İrsaliye satış/alış/fark: dönem bazında KG/Adet/Metre özet matrisi"): how the dispatch owner answered one
/// period read. Only <see cref="Found"/> carries lines; the consumer reads anything else as fail-closed (never as an empty list).
/// </summary>
public enum LogisticsDispatchPeriodQuantityOutcomeV1
{
    /// <summary>The owner cannot answer (a stored record breaks its own shape): fail-closed.</summary>
    Unavailable = 0,

    /// <summary>No resolved company context, or another company than the resolved one was asked: nothing was read.</summary>
    Denied = 1,

    /// <summary>The company's lines of the period (an empty list is a recorded "nothing").</summary>
    Found = 2,

    /// <summary>More lines than one read may return (<see cref="LogisticsDispatchPeriodQuantityRulesV1.MaximumLines"/>): refused, never cut.</summary>
    TooManyLines = 3,
}

/// <summary>Technical bounds of the period read (not business thresholds).</summary>
public static class LogisticsDispatchPeriodQuantityRulesV1
{
    /// <summary>
    /// ASSUMPTION-LOG-DISPATCH-PERIOD-LINES (uygulama ayrıntısı, geri alınabilir): the most dispatch-note lines one period read
    /// returns. A period with more lines is refused as a whole (<see cref="LogisticsDispatchPeriodQuantityOutcomeV1.TooManyLines"/>).
    /// </summary>
    public const int MaximumLines = 20000;

    /// <summary>
    /// ASSUMPTION-LOG-DISPATCH-PERIOD-SPAN (technical): the longest instant window one read accepts — a 366-day business period
    /// plus a day for the business time zone's offset on both ends.
    /// </summary>
    public static readonly TimeSpan MaximumWindow = TimeSpan.FromDays(368);
}

/// <summary>
/// YOL-D143 / S-22: the company's SALES dispatch-note (irsaliye) lines issued in an instant window — the lines of APPROVED, not
/// cancelled notes of a sale instruction (a cancelled note's released lines are never counted; a draft is not issued; a subcontract
/// delivery's note — fason teslim, LOJ-D1, the counterparty's own goods — is not a sale and is never returned) whose approval (the
/// moment the note got its system number) falls in [<c>fromInclusiveUtc</c>, <c>toExclusiveUtc</c>). Each line carries its recorded
/// quantity in the instruction line's unit and, on a piece line, the recorded physical kilograms of its shipment (null on a
/// kilogram line and on earlier rows). Nothing is converted, priced or summed here.
/// <para>
/// A company-scoped system read for the report centre: it carries NO authority of its own (the consumer measures its own names
/// before and after asking), creates nothing and reads only Logistics' own company-filtered tables. The asked company must be the
/// server-resolved company (else <see cref="LogisticsDispatchPeriodQuantityOutcomeV1.Denied"/> before any read).
/// </para>
/// </summary>
public interface ILogisticsDispatchPeriodQuantityReadPortV1
{
    Task<LogisticsDispatchPeriodQuantityAnswerV1> ReadAsync(Guid companyId, DateTimeOffset fromInclusiveUtc, DateTimeOffset toExclusiveUtc,
        CancellationToken cancellationToken = default);

    /// <summary>
    /// YOL-D143 (#1189 7874171352: returns enter the report in their own columns): the company's APPROVED physical customer returns
    /// (API-10 / SAT-D8; the same approved returns the sales order's "Müşteri iadeleri" deducts) whose approval time falls in
    /// [<c>fromInclusiveUtc</c>, <c>toExclusiveUtc</c>), each with its recorded quantity in its own unit. A pending or rejected
    /// request is never a fact, nor is a return of a contract-processing (fason) delivery (not a sale). The same company rules, bounds and outcomes as <see cref="ReadAsync"/>; nothing is converted or summed.
    /// </summary>
    Task<LogisticsCustomerReturnPeriodQuantityAnswerV1> ReadApprovedCustomerReturnsAsync(Guid companyId, DateTimeOffset fromInclusiveUtc,
        DateTimeOffset toExclusiveUtc, CancellationToken cancellationToken = default);
}

/// <summary>The owner's answer for the approved customer returns of a window (approval time, return id order).</summary>
public sealed record LogisticsCustomerReturnPeriodQuantityAnswerV1(
    LogisticsDispatchPeriodQuantityOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<LogisticsCustomerReturnPeriodQuantityLineV1> Lines);

/// <summary>
/// One approved customer return: its id, its approval time, the sales order line it takes back from, the unit and the exact
/// returned quantity in that unit (always positive).
/// </summary>
public sealed record LogisticsCustomerReturnPeriodQuantityLineV1(
    Guid CustomerReturnId,
    DateTimeOffset ApprovedAtUtc,
    Guid SourceOrderId,
    Guid SourceOrderLineId,
    Guid UnitId,
    decimal Quantity);

/// <summary>The owner's answer: its outcome, the company it read under and the lines (approval time, note, line number order).</summary>
public sealed record LogisticsDispatchPeriodQuantityAnswerV1(
    LogisticsDispatchPeriodQuantityOutcomeV1 Outcome,
    Guid CompanyId,
    IReadOnlyList<LogisticsDispatchPeriodQuantityLineV1> Lines);

/// <summary>
/// One issued dispatch-note line: the note, its system number and approval time, the line number, the product, the unit and the
/// exact shipped quantity in that unit, and the recorded kilograms of a piece line's shipment (null when none is recorded).
/// </summary>
public sealed record LogisticsDispatchPeriodQuantityLineV1(
    Guid DispatchNoteId,
    string SystemNumber,
    DateTimeOffset ApprovedAtUtc,
    int LineNo,
    Guid ProductId,
    Guid UnitId,
    decimal Quantity,
    decimal? QuantityKg);
