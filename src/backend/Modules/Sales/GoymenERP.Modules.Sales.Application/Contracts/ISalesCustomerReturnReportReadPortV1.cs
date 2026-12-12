namespace GoymenERP.Modules.Sales.Application.Contracts;

/// <summary>
/// KLN-D126 (#1189 7657376509 item 6): the Sales-owned read of the company's customer returns for the report centre's read-only
/// "Müşteri iadeleri" report. It answers the returns whose CUSTOMER document date is in [from, to], in every state, in a
/// deterministic order (customer document date, customer document number, id), each as the same summary the company-wide return
/// list answers (the line total is Sales' own exact text, never recomputed). The port carries no authority (the consumer measures
/// its own before and after asking: the return read and the price read, as the list does), reads only the context company's
/// returns and creates nothing.
/// </summary>
public interface ISalesCustomerReturnReportReadPortV1
{
    /// <summary>The technical page bound (not a business threshold): the report centre's largest export page.</summary>
    const int MaximumPageSize = 5000;

    /// <summary>The technical page-number bound (not a business threshold).</summary>
    const int MaximumPage = 100_000;

    /// <summary>
    /// One page (1-based) of the returns whose customer document date is in [<paramref name="from"/>, <paramref name="to"/>];
    /// <see cref="SalesCustomerReturnReportPageV1.HasMore"/> says a further page exists.
    /// </summary>
    Task<SalesCustomerReturnReportPageV1> ListByCustomerDocumentDateAsync(DateOnly from, DateOnly to, int page, int pageSize,
        CancellationToken cancellationToken = default);
}

public sealed record SalesCustomerReturnReportPageV1(
    Guid CompanyId,
    IReadOnlyList<SalesCustomerReturnSummaryView> Items,
    bool HasMore);
