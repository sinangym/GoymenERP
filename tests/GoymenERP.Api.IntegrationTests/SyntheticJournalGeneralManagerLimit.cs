using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S26c test fixture for real-SQL facts that are not about the FNS-D136 General Manager rule: the company's journal limit is
/// far above every synthetic amount, so a TRY journal keeps today's one-step manager approval (S26.2: at or below the limit
/// the manager alone posts). The rule itself (no limit, non-TRY, above the limit) is covered by the S26b/S26c facts.
/// </summary>
internal static class SyntheticJournalGeneralManagerLimit
{
    public const decimal Limit = 9_999_999_999m;

    /// <summary>The far-above limit, for a store a fact builds itself.</summary>
    public static ISettingsAccountingJournalGmApprovalLimitProviderV1 Limits() => new FixedLimit();

    /// <summary>
    /// The company's one TRY candidate for a store a fact builds itself: <paramref name="liraId"/> (default the Settings TRY
    /// identity). A fact whose synthetic journal currency is not that identity names its own currency here.
    /// </summary>
    public static ISettingsMoneyCandidateReader Currencies(Guid? liraId = null) => new LiraCandidates(liraId ?? SettingsCurrencyIdentitiesV1.TurkishLira);

    public static void Register(IServiceCollection services) =>
        services.AddScoped<ISettingsAccountingJournalGmApprovalLimitProviderV1>(_ => new FixedLimit());

    public static Action<IServiceCollection> With(Action<IServiceCollection>? configureServices) => services =>
    {
        Register(services);
        configureServices?.Invoke(services);
    };

    private sealed class FixedLimit : ISettingsAccountingJournalGmApprovalLimitProviderV1
    {
        public Task<SettingsAccountingJournalGmApprovalLimitV1> GetJournalGmApprovalLimitAsync(Guid companyId,
            CancellationToken cancellationToken = default) =>
            Task.FromResult(new SettingsAccountingJournalGmApprovalLimitV1(companyId, Limit, 1));
    }

    private sealed class LiraCandidates(Guid liraId) : ISettingsMoneyCandidateReader
    {
        public Task<IReadOnlyList<MoneyCurrencyCandidateV1>> GetMoneyCurrencyCandidatesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<MoneyCurrencyCandidateV1>>([new(liraId, "TRY", "SENTETIK TL")]);
    }
}
