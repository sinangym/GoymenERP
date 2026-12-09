using System.Globalization;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using GoymenERP.Modules.Finance.Contracts;

namespace GoymenERP.Modules.Finance.Infrastructure;

/// <summary>
/// FX-A (FNS-D160, FNS-D163): the informational TL total's rates from the Settings rate record — the TCMB indicative
/// forex selling rate (DEC-FIN-010, the only admitted source) of exactly the asked rate day, through the record's one
/// calculator (<see cref="ISettingsExchangeRateResolverV1"/>, which applies the rate-day rule). Only a resolved TCMB answer
/// for the asked day and currency pair with a positive rate is used; anything else, or any owner failure, is
/// <c>Unavailable</c>. Nothing is substituted from another day here. The rate type's fitness for the official year-end
/// valuation awaits the accountant's confirmation (EK2 limits); it is the Settings source, not a value pinned here.
/// </summary>
public sealed class SettingsFinanceTryRateSourceV1(ISettingsExchangeRateResolverV1 owner) : IFinanceTryRateSourceV1
{
    public Guid TryCurrencyId => SettingsCurrencyIdentitiesV1.TurkishLira;

    public async Task<FinanceTryRateAnswerV1> ReadAsync(DateOnly rateDay, Guid currencyId,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (currencyId == Guid.Empty || currencyId == TryCurrencyId)
        {
            return FinanceTryRateAnswerV1.None;
        }

        ExchangeRateResolutionV1? answer;
        try
        {
            answer = await owner.ResolveAsync(rateDay, currencyId, TryCurrencyId, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception)
        {
            return FinanceTryRateAnswerV1.None;
        }

        if (answer is null || answer.State != ExchangeRateResolutionStatesV1.Resolved
            || answer.Source != ExchangeRateSourcesV1.Tcmb || answer.RateDay != rateDay
            || answer.SourceCurrencyId != currencyId || answer.TargetCurrencyId != TryCurrencyId
            || !decimal.TryParse(answer.SellingRate, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture,
                out var rate)
            || rate <= 0m)
        {
            return FinanceTryRateAnswerV1.None;
        }

        return new FinanceTryRateAnswerV1(FinanceTryRateOutcomeV1.Resolved, rate);
    }
}
