using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Api.SettingsRuntime;

/// <summary>
/// kural + YOL-D152 host adapter: answers Finance's <see cref="IFinanceOpeningLateTransferDeadlineReadPortV1"/> from
/// Settings' late-transfer last day (<see cref="ISettingsFinanceOpeningLateTransferDeadlineProviderV1"/>). Found = Settings'
/// value (the decided default 15 January 2027 while nothing is recorded); a Settings refusal or failure is Unavailable +
/// source_unavailable (the exception stays closed); an answer for another company is Unavailable too.
/// </summary>
public sealed class SettingsFinanceOpeningLateTransferDeadlinePortV1(ISettingsFinanceOpeningLateTransferDeadlineProviderV1 settings)
    : IFinanceOpeningLateTransferDeadlineReadPortV1
{
    public async Task<FinanceOpeningLateTransferDeadlineAnswerV1> ReadAsync(Guid companyId, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (companyId == Guid.Empty)
        {
            throw new ArgumentException("A company is required.", nameof(companyId));
        }

        SettingsFinanceOpeningLateTransferDeadlineV1 answer;
        try
        {
            answer = await settings.GetOpeningLateTransferDeadlineAsync(companyId, cancellationToken);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            return Unavailable();
        }

        return answer is not null && answer.CompanyId == companyId && answer.Version >= 0
            ? new FinanceOpeningLateTransferDeadlineAnswerV1(FinanceOpeningLateTransferDeadlineStatusV1.Found, answer.LastDay, null, answer.Version)
            : Unavailable();
    }

    private static FinanceOpeningLateTransferDeadlineAnswerV1 Unavailable() =>
        new(FinanceOpeningLateTransferDeadlineStatusV1.Unavailable, null, FinanceOpeningCutoffDateUnavailableCodesV1.SourceUnavailable);
}
