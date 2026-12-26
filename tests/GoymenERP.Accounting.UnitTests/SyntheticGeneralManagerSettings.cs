using GoymenERP.Modules.Settings.Application.Contracts.V1;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// S26c test fixture: the Settings ports of the FNS-D136 General Manager rule for stores whose tests are not about it. The
/// company's limit is far above every synthetic amount and <see cref="Lira"/> is its one TRY candidate, so a TRY journal
/// keeps today's one-step approval (S26.2: at or below the limit the manager alone posts).
/// </summary>
internal static class SyntheticGeneralManagerSettings
{
    public static readonly Guid Lira = SettingsCurrencyIdentitiesV1.TurkishLira;

    public static ISettingsAccountingJournalGmApprovalLimitProviderV1 Limits(decimal? limit = 999_999_999_999m) => new FixedLimits(limit);

    public static ISettingsMoneyCandidateReader Currencies() => new FixedCurrencies();

    private sealed class FixedLimits(decimal? limit) : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, limit, limit is null ? 0 : 1));
    }

    private sealed class FixedCurrencies : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>(
                [new(Lira, "TRY", "SENTETIK TL"), new(Guid.Parse("7e000000-0000-4000-8000-0000000000e1"), "EUR", "SENTETIK EUR")]);
    }
}
