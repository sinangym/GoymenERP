using GoymenERP.Modules.Counterparty.Application.Contracts;
using GoymenERP.Modules.Counterparty.Infrastructure.Persistence;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Modules.Counterparty.Infrastructure;

/// <summary>AG-046 registration, kept beside <see cref="CounterpartyModuleExtensions"/> while that file is changed elsewhere.</summary>
public static class CounterpartyAccountResponsibleExtensions
{
    public static IServiceCollection AddCounterpartyAccountResponsible(this IServiceCollection services) =>
        services.AddScoped<ICounterpartyAccountResponsibleService>(provider =>
            provider.GetRequiredService<CounterpartyCommandService>());
}
