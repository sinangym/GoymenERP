using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// kural + YOL-D152: the default until a Settings host adapter answers the late-transfer last day. It never assumes a
/// day: Unavailable + <see cref="FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered"/> (the exception stays closed).
/// </summary>
internal sealed class UnregisteredFinanceOpeningLateTransferDeadlineReadPortV1 : IFinanceOpeningLateTransferDeadlineReadPortV1
{
    public Task<FinanceOpeningLateTransferDeadlineAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("A company is required.", nameof(companyId));
        }

        return Task.FromResult(new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable,
            null, FinanceOpeningCutoffDateUnavailableCodesV1.NotRegistered));
    }
}
