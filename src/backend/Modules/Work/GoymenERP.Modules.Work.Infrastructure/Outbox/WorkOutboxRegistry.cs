using GoymenERP.BuildingBlocks.Messaging;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace GoymenERP.Modules.Work.Infrastructure.Outbox;

internal sealed record WorkOutboxSourceRegistration(
    string SourceName,
    Type ImplementationType,
    IReadOnlyList<WorkOutboxEventTypeV1> Publishes);

internal sealed record WorkInboxConsumerRegistration(
    string ConsumerName,
    Type ImplementationType,
    IReadOnlyList<WorkInboxSubscriptionV1> Subscriptions);

/// <summary>
/// Registration contract v1 (F-021): which source names and consumer names exist and what they publish/subscribe.
/// One instance lives in the service collection. Local rules (name shape, duplicates, empty lists) are refused at
/// registration; cross references (a subscription names a registered source and an event that source declares) are
/// checked at host start, so owners can register in any order.
/// </summary>
internal sealed class WorkOutboxRegistry
{
    private readonly Dictionary<string, WorkOutboxSourceRegistration> sources = new(StringComparer.Ordinal);
    private readonly Dictionary<string, WorkInboxConsumerRegistration> consumers = new(StringComparer.Ordinal);
    private readonly Dictionary<WorkInboxSubscriptionV1, string> withoutConsumer = [];

    public IReadOnlyCollection<WorkOutboxSourceRegistration> Sources => sources.Values;

    public IReadOnlyCollection<WorkInboxConsumerRegistration> Consumers => consumers.Values;

    /// <summary>The written list of events that pass without a consumer on purpose, with the reason of each.</summary>
    public IReadOnlyDictionary<WorkInboxSubscriptionV1, string> WithoutConsumer => withoutConsumer;

    public static WorkOutboxRegistry GetOrAdd(IServiceCollection services)
    {
        var existing = services.LastOrDefault(d => d.ServiceType == typeof(WorkOutboxRegistry))?.ImplementationInstance;
        if (existing is WorkOutboxRegistry registry)
        {
            return registry;
        }

        registry = new WorkOutboxRegistry();
        services.AddSingleton(registry);
        services.AddSingleton<IValidateOptions<WorkOutboxRegistrationOptions>>(new WorkOutboxRegistryValidator(registry));
        services.AddOptions<WorkOutboxRegistrationOptions>().ValidateOnStart();
        return registry;
    }

    public WorkOutboxSourceRegistration AddSource(string sourceName, Type implementationType, IReadOnlyList<WorkOutboxEventTypeV1>? publishes)
    {
        if (!WorkOutboxRegistrationNamesV1.IsValidName(sourceName))
        {
            throw new ArgumentException(
                $"Outbox source name must be lower-case ASCII segments of at most {WorkOutboxRegistrationNamesV1.MaxNameLength} characters.",
                nameof(sourceName));
        }

        if (sources.ContainsKey(sourceName))
        {
            throw new InvalidOperationException($"Outbox source '{sourceName}' is already registered.");
        }

        if (publishes is null || publishes.Count == 0)
        {
            throw new ArgumentException($"Outbox source '{sourceName}' must declare at least one event type.", nameof(publishes));
        }

        var declared = new HashSet<WorkOutboxEventTypeV1>();
        foreach (var eventType in publishes)
        {
            if (eventType is null
                || !WorkOutboxRegistrationNamesV1.IsValidEventType(eventType.EventType)
                || !WorkOutboxRegistrationNamesV1.IsValidVersion(eventType.Version))
            {
                throw new ArgumentException($"Outbox source '{sourceName}' declares an invalid event type or version.", nameof(publishes));
            }

            if (!declared.Add(eventType))
            {
                throw new ArgumentException(
                    $"Outbox source '{sourceName}' declares '{eventType.EventType}' v{eventType.Version} more than once.", nameof(publishes));
            }
        }

        var registration = new WorkOutboxSourceRegistration(sourceName, implementationType, publishes.ToArray());
        sources.Add(sourceName, registration);
        return registration;
    }

    public WorkInboxConsumerRegistration AddConsumer(
        string consumerName, Type implementationType, IReadOnlyList<WorkInboxSubscriptionV1>? subscriptions)
    {
        if (!WorkOutboxRegistrationNamesV1.IsValidName(consumerName))
        {
            throw new ArgumentException(
                $"Inbox consumer name must be lower-case ASCII segments of at most {WorkOutboxRegistrationNamesV1.MaxNameLength} characters.",
                nameof(consumerName));
        }

        if (consumers.ContainsKey(consumerName))
        {
            throw new InvalidOperationException($"Inbox consumer '{consumerName}' is already registered.");
        }

        if (subscriptions is null || subscriptions.Count == 0)
        {
            throw new ArgumentException($"Inbox consumer '{consumerName}' must subscribe to at least one event.", nameof(subscriptions));
        }

        var seen = new HashSet<WorkInboxSubscriptionV1>();
        foreach (var subscription in subscriptions)
        {
            if (subscription is null
                || !WorkOutboxRegistrationNamesV1.IsValidName(subscription.SourceName)
                || !WorkOutboxRegistrationNamesV1.IsValidEventType(subscription.EventType)
                || !WorkOutboxRegistrationNamesV1.IsValidVersion(subscription.Version))
            {
                throw new ArgumentException($"Inbox consumer '{consumerName}' has an invalid subscription.", nameof(subscriptions));
            }

            if (!seen.Add(subscription))
            {
                throw new ArgumentException(
                    $"Inbox consumer '{consumerName}' subscribes to '{subscription.SourceName}/{subscription.EventType}' "
                    + $"v{subscription.Version} more than once.",
                    nameof(subscriptions));
            }
        }

        var registration = new WorkInboxConsumerRegistration(consumerName, implementationType, subscriptions.ToArray());
        consumers.Add(consumerName, registration);
        return registration;
    }

    public void AllowWithoutConsumer(string sourceName, WorkOutboxEventTypeV1 eventType, string reason)
    {
        ArgumentNullException.ThrowIfNull(eventType);
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        if (!WorkOutboxRegistrationNamesV1.IsValidName(sourceName)
            || !WorkOutboxRegistrationNamesV1.IsValidEventType(eventType.EventType)
            || !WorkOutboxRegistrationNamesV1.IsValidVersion(eventType.Version)
            || !withoutConsumer.TryAdd(new WorkInboxSubscriptionV1(sourceName, eventType.EventType, eventType.Version), reason))
        {
            throw new ArgumentException($"'{sourceName}/{eventType.EventType}' v{eventType.Version} is invalid or listed twice.", nameof(eventType));
        }
    }

    /// <summary>AG-064: true while an event of this type must wait: nobody asks for it and it is not on the written list. Declared or not.</summary>
    public bool WaitsForConsumer(string sourceName, string eventType, int version)
    {
        var item = new WorkInboxSubscriptionV1(sourceName, eventType, version);
        return !withoutConsumer.ContainsKey(item) && !consumers.Values.Any(consumer => consumer.Subscriptions.Contains(item));
    }

    /// <summary>
    /// AG-064: the declared events no registered consumer asks for and the written list does not name. An enabled dispatcher does not
    /// start while there is one.
    /// </summary>
    public IReadOnlyList<WorkOutboxUnsubscribedEventV1> EventsWithoutConsumer()
    {
        var asked = consumers.Values.SelectMany(consumer => consumer.Subscriptions).ToHashSet();
        return [.. sources.Values
            .SelectMany(source => source.Publishes.Select(item => new WorkInboxSubscriptionV1(source.SourceName, item.EventType, item.Version)))
            .Where(item => !asked.Contains(item) && !withoutConsumer.ContainsKey(item))
            .OrderBy(item => item.SourceName, StringComparer.Ordinal).ThenBy(item => item.EventType, StringComparer.Ordinal).ThenBy(item => item.Version)
            .Select(item => new WorkOutboxUnsubscribedEventV1(item.SourceName, item.EventType, item.Version))];
    }

    /// <summary>Cross-reference errors; empty when every subscription names a registered source and a declared event.</summary>
    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        foreach (var consumer in consumers.Values.OrderBy(c => c.ConsumerName, StringComparer.Ordinal))
        {
            foreach (var subscription in consumer.Subscriptions)
            {
                if (!sources.TryGetValue(subscription.SourceName, out var source))
                {
                    errors.Add($"Inbox consumer '{consumer.ConsumerName}' subscribes to unregistered source '{subscription.SourceName}'.");
                    continue;
                }

                if (!source.Publishes.Contains(new WorkOutboxEventTypeV1(subscription.EventType, subscription.Version)))
                {
                    errors.Add(
                        $"Inbox consumer '{consumer.ConsumerName}' subscribes to '{subscription.EventType}' v{subscription.Version}, "
                        + $"which source '{subscription.SourceName}' does not declare.");
                }

                if (withoutConsumer.ContainsKey(subscription))
                {
                    errors.Add(
                        $"'{subscription.SourceName}/{subscription.EventType}' v{subscription.Version} is on the list of events without a "
                        + $"consumer, but '{consumer.ConsumerName}' subscribes to it.");
                }
            }
        }

        errors.AddRange(withoutConsumer.Keys.Where(item => !sources.ContainsKey(item.SourceName))
            .Select(item => $"The list of events without a consumer names unregistered source '{item.SourceName}'."));
        return errors;
    }
}

/// <summary>One of <see cref="WorkOutboxDispatcherStatesV1"/>; for the health answer and the authorized list.</summary>
public interface IWorkOutboxDispatcherStateV1
{
    string State { get; }
}

internal sealed class WorkOutboxDispatcherStateV1(WorkOutboxRegistry registry, IOptions<WorkOutboxDispatcherOptions> options) : IWorkOutboxDispatcherStateV1
{
    public string State => !options.Value.Enabled ? WorkOutboxDispatcherStatesV1.Off
        : registry.EventsWithoutConsumer().Count > 0 ? WorkOutboxDispatcherStatesV1.BlockedMissingConsumer : WorkOutboxDispatcherStatesV1.On;
}

/// <summary>Marker options whose start-up validation checks the registration cross references.</summary>
internal sealed class WorkOutboxRegistrationOptions
{
}

internal sealed class WorkOutboxRegistryValidator(WorkOutboxRegistry registry) : IValidateOptions<WorkOutboxRegistrationOptions>
{
    public ValidateOptionsResult Validate(string? name, WorkOutboxRegistrationOptions options)
    {
        var errors = registry.Validate();
        return errors.Count == 0 ? ValidateOptionsResult.Success : ValidateOptionsResult.Fail(errors);
    }
}

/// <summary>Presents a registered <see cref="IWorkOutboxEventSourceV1"/> to the dispatcher under its registered name.</summary>
internal sealed class WorkOutboxEventSourceAdapter(WorkOutboxSourceRegistration registration, IWorkOutboxEventSourceV1 source)
    : IOutboxSourceV1
{
    public string SourceName => registration.SourceName;

    public async Task<IReadOnlyList<OutboxMessageEnvelopeV1>> ReadAfterAsync(
        string? afterPosition, int maxCount, CancellationToken cancellationToken)
    {
        var events = await source.ReadAfterAsync(afterPosition, maxCount, cancellationToken)
            ?? throw new InvalidOperationException($"Outbox source '{registration.SourceName}' returned no event list.");
        var envelopes = new OutboxMessageEnvelopeV1[events.Count];
        for (var index = 0; index < events.Count; index++)
        {
            // A null entry has no position to skip past, so it is a source failure (the cursor does not move).
            var item = events[index]
                ?? throw new InvalidOperationException($"Outbox source '{registration.SourceName}' returned a null event.");
            envelopes[index] = new OutboxMessageEnvelopeV1(
                registration.SourceName,
                item.EventId,
                item.CompanyId,
                item.EventType,
                item.Version,
                item.PayloadJson,
                item.OccurredAtUtc,
                item.CorrelationId,
                item.CausationId,
                item.Position);
        }

        return envelopes;
    }
}

/// <summary>Presents a registered <see cref="IWorkInboxConsumerV1"/> to the dispatcher under its registered name.</summary>
internal sealed class WorkInboxConsumerAdapter(WorkInboxConsumerRegistration registration, Func<IWorkInboxConsumerV1> consumerFactory)
    : IOutboxConsumerV1
{
    private readonly Lazy<IWorkInboxConsumerV1> consumer = new(consumerFactory);
    private readonly IReadOnlyCollection<OutboxSubscriptionV1> subscriptions = registration.Subscriptions
        .Select(s => new OutboxSubscriptionV1(s.SourceName, s.EventType, s.Version))
        .ToArray();

    public string ConsumerName => registration.ConsumerName;

    public IReadOnlyCollection<OutboxSubscriptionV1> Subscriptions => subscriptions;

    public Task HandleAsync(OutboxMessageEnvelopeV1 message, CancellationToken cancellationToken) =>
        consumer.Value.HandleAsync(
            new WorkInboxEventV1(
                message.SourceName,
                message.MessageId,
                message.CompanyId,
                message.EventType,
                message.SchemaVersion,
                message.PayloadJson,
                message.OccurredAtUtc,
                message.CorrelationId,
                message.CausationId),
            cancellationToken);
}
