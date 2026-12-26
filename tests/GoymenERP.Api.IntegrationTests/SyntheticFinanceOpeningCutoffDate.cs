using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// YOL-D259 test composition only (SENTETIK): production answers the opening cut-off Unavailable until the opening lane's
/// adapter is registered, which would stop every invoice admission. The SQL test host and the suites that build the
/// admission service themselves use a fixed, early cut-off instead, so their invoices stay after it.
/// </summary>
internal static class SyntheticFinanceOpeningCutoffDate
{
    /// <summary>The SENTETIK cut-off every SQL test host answers unless a test states its own.</summary>
    internal static readonly DateOnly DefaultCutoff = new(2000, 1, 1);

    /// <summary>The SENTETIK document date given to a test invoice that states none (after <see cref="DefaultCutoff"/>).</summary>
    internal static readonly DateOnly DocumentDate = new(2026, 6, 1);

    internal static IFinanceOpeningCutoffDateReadPortV1 Default { get; } = Answer(FinanceOpeningCutoffDateStatusV1.Found, DefaultCutoff);

    internal static IFinanceOpeningCutoffDateReadPortV1 Found(DateOnly cutoff) => Answer(FinanceOpeningCutoffDateStatusV1.Found, cutoff);

    internal static IFinanceOpeningCutoffDateReadPortV1 Answer(FinanceOpeningCutoffDateStatusV1 status, DateOnly? cutoff = null,
        string? unavailableCode = null) => new Fixed(new FinanceOpeningCutoffDateAnswerV1(status, cutoff, unavailableCode));

    /// <summary>The admission port with <see cref="DocumentDate"/> filled in for a test invoice that states no document date.</summary>
    internal static IFinanceInvoiceOpenItemAdmissionPortV1 Dated(IFinanceInvoiceOpenItemAdmissionPortV1 inner) => new DatedAdmission(inner);

    private sealed class Fixed(FinanceOpeningCutoffDateAnswerV1 answer) : IFinanceOpeningCutoffDateReadPortV1
    {
        public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken ct = default) => Task.FromResult(answer);
    }

    private sealed class DatedAdmission(IFinanceInvoiceOpenItemAdmissionPortV1 inner) : IFinanceInvoiceOpenItemAdmissionPortV1
    {
        public Task<FinanceOpenItemAdmissionResult> AdmitAsync(FinanceContext context, CommandMetadata metadata,
            FinanceInvoiceOpenItemAdmissionV1 invoice, CancellationToken cancellationToken) =>
            inner.AdmitAsync(context, metadata, invoice.DocumentDate is null ? invoice with { DocumentDate = DocumentDate } : invoice,
                cancellationToken);
    }
}
