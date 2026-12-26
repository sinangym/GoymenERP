using GoymenERP.Modules.Finance.Contracts;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>İP-15 3b-2: the real host composes the advance ledger with its treasury, period and numbering owners.</summary>
public sealed class FinanceEmployeeAdvanceHostCompositionTests
{
    [Fact]
    public async Task The_real_host_resolves_the_employee_advance_service_with_its_owners()
    {
        await using var factory = new GoymenErpApiFactory();
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/health/live");
        health.EnsureSuccessStatusCode();
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<IFinanceEmployeeAdvanceServiceV1>();
        // The document number owner is composed in (a cash record without it would always fail closed).
        var numbers = typeof(GoymenERP.Modules.Finance.Infrastructure.FinanceEmployeeAdvanceServiceV1)
            .GetField("documentNumbers", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)
            ?? typeof(GoymenERP.Modules.Finance.Infrastructure.FinanceEmployeeAdvanceServiceV1)
                .GetField("<documentNumbers>P", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        Assert.NotNull(numbers);
        Assert.NotNull(numbers!.GetValue(service));
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IFinanceTreasuryBalanceGuard>());
        Assert.NotNull(scope.ServiceProvider.GetRequiredService<IFinanceRecordPeriodRule>());
    }
}
