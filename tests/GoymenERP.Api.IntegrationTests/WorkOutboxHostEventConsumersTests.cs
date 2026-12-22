using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-064 gate: every event the host's sources declare has a registered consumer. The dispatcher passes an event without one by for
/// good, so a consumer added later never sees it. An exception is written here with its name and reason, and turns red as soon as
/// the consumer exists. An outbox that has no registered source is not seen by this gate. No SQL, no dispatch.
/// </summary>
public sealed class WorkOutboxHostEventConsumersTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    /// <summary>Event to reason. Both must be gone before the dispatcher is enabled.</summary>
    private static readonly Dictionary<string, string> WithoutConsumer = new(StringComparer.Ordinal)
    {
        ["finance.outbox.v1|finance.expense-payment.rejection-reversed.v1|1"] = "Accounting consumer is in the #1441 chain; remove when that chain is merged.",
        ["sales|sales.return-invoice.finalized.v1|1"] = "Accounting consumer for the sales return voucher is being prepared; remove when it is merged.",
    };

    [Fact]
    public void Every_declared_event_has_a_registered_consumer_or_a_written_exception_that_is_still_needed()
    {
        var registry = factory.Services.GetRequiredService<WorkOutboxRegistry>();
        Assert.Empty(registry.Validate());
        var declared = registry.Sources.SelectMany(source => source.Publishes.Select(item => (Source: source.SourceName, item.EventType, item.Version))).ToArray();
        Assert.NotEmpty(declared);
        var asked = registry.Consumers.SelectMany(consumer => consumer.Subscriptions)
            .Select(item => (Source: item.SourceName, item.EventType, item.Version)).ToHashSet();
        var missing = declared.Where(item => !asked.Contains(item)).Select(item => $"{item.Source}|{item.EventType}|{item.Version}").ToArray();

        var unexplained = missing.Except(WithoutConsumer.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unexplained.Length == 0, "No consumer is registered for: " + string.Join(", ", unexplained));
        var stale = WithoutConsumer.Keys.Except(missing, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(stale.Length == 0, "Remove the exception, the event has a consumer (or is no longer published): " + string.Join(", ", stale));
        Assert.All(WithoutConsumer.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }
}
