namespace GoymenERP.Modules.Sales.Application.Contracts;

// ---- KT-16 / YOL-D153: an approved customer return Finance refused for good, closed in Sales -------------------------------
//
// Agreed with the Finance lane on 23 Dec 2026 (Finance 52702, Sales 52703): Finance records its refusals of a return's
// acceptance (finance.CustomerReturnRefusals) and answers the latest one through a read-only, company-filtered port. Sales
// declares its own port here (the host binds it to Finance's); until it is bound the command is closed (503) — never a guess.

/// <summary>Finance's state of a return document: no record, a refusal on record, or an accepted reverse credit (any version).</summary>
public enum SalesCustomerReturnFinanceStateV1
{
    None = 1,
    Refused = 2,
    Accepted = 3,
}

/// <summary>Finance's classification of a refusal code (Finance decides it, by code): permanent or temporary.</summary>
public enum SalesCustomerReturnFinanceRefusalPermanenceV1
{
    Permanent = 1,
    Temporary = 2,
}

/// <summary>The latest Finance refusal of the return: identity, Finance code, permanence, time and the Sales version it refused.</summary>
public sealed record SalesCustomerReturnFinanceRefusalFactV1(
    Guid RefusalId,
    string Code,
    SalesCustomerReturnFinanceRefusalPermanenceV1 Permanence,
    DateTimeOffset RefusedAtUtc,
    long SalesReturnVersion,
    string? Summary);

/// <summary>Finance's answer for one return; <see cref="LatestRefusal"/> is present exactly when <see cref="State"/> is Refused.</summary>
public sealed record SalesCustomerReturnFinanceRefusalReadV1(
    Guid CompanyId,
    Guid SalesCustomerReturnId,
    SalesCustomerReturnFinanceStateV1 State,
    SalesCustomerReturnFinanceRefusalFactV1? LatestRefusal);

/// <summary>
/// The Sales-owned port of Finance's refusal record. Null: Finance knows nothing of the return. An exception, another company's or
/// another return's answer is unreadable (503). Read-only; the caller measures its own permission around the call.
/// </summary>
public interface ISalesCustomerReturnFinanceRefusalSourceV1
{
    Task<SalesCustomerReturnFinanceRefusalReadV1?> ReadAsync(Guid companyId, Guid salesCustomerReturnId,
        CancellationToken cancellationToken = default);
}

/// <summary>Whether the returned goods physically arrived (the Logistics owner's word).</summary>
public enum SalesCustomerReturnPhysicalReceiptV1
{
    Received = 1,
    NotReceived = 2,
}

/// <summary>
/// The Sales-owned port of the physical arrival of a return's goods (Logistics). Not bound, failing or answering anything else is
/// "Bilinmiyor" on the screen — shown, never guessed, never a reason to block or allow the closure.
/// </summary>
public interface ISalesCustomerReturnPhysicalReceiptSourceV1
{
    Task<SalesCustomerReturnPhysicalReceiptV1> ReadAsync(Guid companyId, Guid salesCustomerReturnId, IReadOnlyList<Guid> shipmentIds,
        CancellationToken cancellationToken = default);
}

/// <summary>KT-16 problem codes.</summary>
public static class SalesCustomerReturnFinanceRefusalProblemCodesV1
{
    /// <summary>409: Finance holds no permanent refusal of this return version (none, temporary, accepted or another version). Not recorded.</summary>
    public const string RefusalNotPermanent = "sales_customer_return_finance_refusal_not_permanent";

    /// <summary>503: Finance's refusal record cannot be read (port not bound, failing or answering another record). Not recorded.</summary>
    public const string RefusalUnavailable = "sales_customer_return_finance_refusal_unavailable";
}

/// <summary>The recorded closure: who closed, when, why and the Finance refusal it answered.</summary>
public sealed record SalesCustomerReturnFinanceClosureV1(string ClosedBy, DateTimeOffset ClosedAtUtc, string Reason, Guid FinanceRefusalId,
    string FinanceRefusalCode);

/// <summary>
/// GET …/{id}/finance-refusal-closure: the recorded closure (or null), Finance's reading for the return as the closure would see it
/// (<c>RefusedPermanent</c>, <c>RefusedTemporary</c>, <c>RefusedOtherVersion</c>, <c>Accepted</c>, <c>None</c>, <c>Unavailable</c>)
/// with the refusal code, and whether the goods physically arrived (<c>Received</c>, <c>NotReceived</c>, <c>Unknown</c>).
/// </summary>
public sealed record SalesCustomerReturnFinanceClosureView(
    Guid CustomerReturnId,
    string State,
    string Version,
    SalesCustomerReturnFinanceClosureV1? Closure,
    string FinanceReading,
    string? FinanceRefusalCode,
    string PhysicalReceipt);
