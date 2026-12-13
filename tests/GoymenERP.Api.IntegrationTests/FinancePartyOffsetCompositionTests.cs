using GoymenERP.Modules.Finance.Contracts;
using GoymenERP.Modules.Finance.Infrastructure;
using GoymenERP.Modules.Settings.Application.Contracts.V1;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>FX-F review A P1: the API host composes the party offset service with the Settings TCMB rate source.</summary>
public sealed class FinancePartyOffsetCompositionTests
{
    [Fact]
    public async Task The_host_composes_the_party_offset_service_with_the_settings_lira_rate_source()
    {
        await using var factory = new GoymenErpApiFactory();
        using var scope = factory.Services.CreateScope();

        var service = Assert.IsType<FinancePartyOffsetServiceV1>(
            scope.ServiceProvider.GetRequiredService<IFinancePartyOffsetServiceV1>());

        var rates = Assert.IsType<SettingsFinanceTryRateSourceV1>(service.RateSource);
        Assert.Equal(SettingsCurrencyIdentitiesV1.TurkishLira, rates.TryCurrencyId);
    }
}
