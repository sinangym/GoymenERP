using GoymenERP.Api.AccountingRuntime;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// S9b / FNS-D227: Accounting's Finance rejection re-read hosted service is registered only where the Work outbox
/// dispatcher is enabled, only with a positive batch size and poll interval, and never during OpenAPI document
/// generation (the reviewed build-time shape in the architecture guard).
/// </summary>
public sealed class AccountingFinanceRejectionReplayHostTests
{
    [Fact]
    public void With_the_dispatcher_setting_off_nothing_is_registered()
    {
        var services = Register(enabled: null, batchSize: "10", poll: "00:00:05", documentGeneration: false);

        Assert.Empty(ReplayHostedServices(services));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(AccountingFinanceRejectionReplaySchedule));

        var explicitOff = Register(enabled: "false", batchSize: "10", poll: "00:00:05", documentGeneration: false);
        Assert.Empty(ReplayHostedServices(explicitOff));
        Assert.DoesNotContain(explicitOff, d => d.ServiceType == typeof(AccountingFinanceRejectionReplaySchedule));
    }

    [Fact]
    public void With_the_dispatcher_setting_on_exactly_one_hosted_service_and_schedule_are_registered()
    {
        var services = Register(enabled: "true", batchSize: "25", poll: "00:00:07", documentGeneration: false);

        Assert.Single(ReplayHostedServices(services));
        var schedule = Assert.Single(services, d => d.ServiceType == typeof(AccountingFinanceRejectionReplaySchedule));
        Assert.Equal(new AccountingFinanceRejectionReplaySchedule(25, TimeSpan.FromSeconds(7)), schedule.ImplementationInstance);

        // The public entry point passes the real generation signal, which is off under the test host.
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Work:OutboxDispatcher:Enabled"] = "true",
            ["Work:OutboxDispatcher:BatchSize"] = "25",
            ["Work:OutboxDispatcher:PollInterval"] = "00:00:07",
        }).Build();
        var viaPublic = new ServiceCollection();
        viaPublic.AddAccountingFinanceRejectionReplay(configuration);
        Assert.Single(ReplayHostedServices(viaPublic));
        Assert.Single(viaPublic, d => d.ServiceType == typeof(AccountingFinanceRejectionReplaySchedule));
    }

    [Fact]
    public void During_OpenApi_document_generation_nothing_is_registered_even_with_the_setting_on()
    {
        var services = Register(enabled: "true", batchSize: "25", poll: "00:00:07", documentGeneration: true);

        Assert.Empty(ReplayHostedServices(services));
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(AccountingFinanceRejectionReplaySchedule));
    }

    [Theory]
    [InlineData(null, "00:00:05")]
    [InlineData("0", "00:00:05")]
    [InlineData("10", null)]
    [InlineData("10", "00:00:00")]
    public void With_the_setting_on_a_missing_or_non_positive_batch_size_or_poll_interval_is_refused(
        string? batchSize, string? poll)
    {
        var exception = Assert.Throws<InvalidOperationException>(() =>
            Register(enabled: "true", batchSize: batchSize, poll: poll, documentGeneration: false));

        Assert.Contains("positive BatchSize and PollInterval", exception.Message, StringComparison.Ordinal);
    }

    private static ServiceCollection Register(string? enabled, string? batchSize, string? poll, bool documentGeneration)
    {
        var values = new Dictionary<string, string?>
        {
            ["Work:OutboxDispatcher:Enabled"] = enabled,
            ["Work:OutboxDispatcher:BatchSize"] = batchSize,
            ["Work:OutboxDispatcher:PollInterval"] = poll,
        };
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(values).Build();
        var services = new ServiceCollection();
        services.AddAccountingFinanceRejectionReplay(configuration, documentGeneration);
        return services;
    }

    private static IEnumerable<ServiceDescriptor> ReplayHostedServices(IServiceCollection services) =>
        services.Where(d => d.ServiceType == typeof(IHostedService)
            && d.ImplementationType == typeof(AccountingFinanceRejectionReplayHostedService));
}
