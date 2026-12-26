using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// YOL-D259: the opening cut-off date comes from the opening lane's host adapter. Until it is registered Finance answers
/// Unavailable (<see cref="FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered"/>): no date is assumed, so an invoice
/// admission answers unavailable and an opening batch with invoice lines is refused as unavailable.
/// </summary>
internal sealed class UnavailableFinanceOpeningCutoffDateReadPort : IFinanceOpeningCutoffDateReadPortV1
{
    internal static readonly FinanceOpeningCutoffDateAnswerV1 Unavailable = new(FinanceOpeningCutoffDateStatusV1.Unavailable,
        null, FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered);

    public Task<FinanceOpeningCutoffDateAnswerV1> ReadAsync(Guid companyId, CancellationToken ct = default)
    {
        if (companyId == Guid.Empty) throw new ArgumentException("A company id is required.", nameof(companyId));
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Unavailable);
    }
}
