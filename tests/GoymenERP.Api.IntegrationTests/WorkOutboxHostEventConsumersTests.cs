using System.Reflection;
using System.Text.RegularExpressions;
using GoymenERP.Modules.Work.Infrastructure.Outbox;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

/// <summary>
/// AG-064 gate: every event the host's sources declare has a registered consumer, and every event type the code writes to an outbox is
/// declared or stands on a written list. An exception is written here with its name and reason, and turns red as soon as it is no
/// longer needed. No SQL, no dispatch.
/// </summary>
public sealed partial class WorkOutboxHostEventConsumersTests(GoymenErpApiFactory factory) : IClassFixture<GoymenErpApiFactory>
{
    /// <summary>Event to reason. Both must be gone before the dispatcher is enabled.</summary>
    private static readonly Dictionary<string, string> WithoutConsumer = new(StringComparer.Ordinal)
    {
        ["finance.outbox.v1|finance.expense-payment.rejection-reversed.v1|1"] = "Accounting consumer is in the #1441 chain; remove when that chain is merged.",
        ["purchasing|purchasing.order-line.closed.v1|1"] = "The contract names Inventory as the consumer and Inventory has none yet; remove when it exists or a decision says it is not needed.",
        ["sales|sales.return-invoice.finalized.v1|1"] = "Accounting consumer for the sales return voucher is being prepared; remove when it is merged.",
    };

    /// <summary>Written event types no registered source can return, with the reason. The dispatcher never sees their outbox.</summary>
    private static readonly Dictionary<string, string> WithoutSource = new(StringComparer.Ordinal)
    {
        ["counterparty.party.deactivated.v1"] = "Counterparty has no outbox source; its contract leaves dispatch outside the command.",
        ["counterparty.party.merged.v1"] = "Counterparty has no outbox source; the modules that hold the merged party do not consume it yet.",
        ["identity.founder.bootstrapped.v1"] = "Written without a company before the first company exists; the dispatcher reads per company.",
        ["work.desired-state.applied.v2"] = "Work's own outbox has no source; no module asks for it.",
    };

    /// <summary>A writer that gets its event type as a parameter, and the class whose constants are all it is given.</summary>
    private static readonly Dictionary<string, string> TypesGivenAsParameter = new(StringComparer.Ordinal)
    {
        ["FinanceFinancialMovementOutboxV1.cs"] = "FinanceFinancialMovementEventsV1",
    };

    [Fact]
    public void Every_event_type_the_code_writes_to_an_outbox_is_declared_or_on_a_written_list()
    {
        var registry = factory.Services.GetRequiredService<WorkOutboxRegistry>();
        var (written, unread) = WrittenEventTypes();
        Assert.True(unread.Count == 0, "The event type of this outbox write could not be read: " + string.Join(", ", unread));
        Assert.True(written.Count > 20, $"Only {written.Count} written event types were found; the reading is broken.");

        var known = registry.Sources.SelectMany(source => source.Publishes).Select(item => item.EventType)
            .Concat(registry.WithoutConsumer.Keys.Select(item => item.EventType)).ToHashSet(StringComparer.Ordinal);
        var silent = written.Where(item => !known.Contains(item.Key) && !WithoutSource.ContainsKey(item.Key)).Select(item => $"{item.Key} ({item.Value})");
        Assert.True(!silent.Any(), "Written to an outbox, but neither declared nor on a written list: " + string.Join(", ", silent));
        var stale = WithoutSource.Keys.Where(item => known.Contains(item) || !written.ContainsKey(item))
            .Concat(registry.WithoutConsumer.Keys.Select(item => item.EventType).Where(item => !written.ContainsKey(item)));
        Assert.True(!stale.Any(), "Remove from the written list, no longer needed: " + string.Join(", ", stale));
    }

    /// <summary>
    /// Reads every row the backend adds to an outbox from the source text and resolves its event type constant. A write in a form this
    /// reading does not know is returned as unread and turns the gate red, never left out.
    /// </summary>
    private static (Dictionary<string, string> Written, List<string> Unread) WrittenEventTypes()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var backend = Path.Combine(Assert.IsType<DirectoryInfo>(root).FullName, "src", "backend");
        var types = AppDomain.CurrentDomain.GetAssemblies().Where(item => item.GetName().Name!.StartsWith("GoymenERP.", StringComparison.Ordinal))
            .SelectMany(item => item.GetTypes()).ToLookup(item => item.Name, StringComparer.Ordinal);
        var written = new Dictionary<string, string>(StringComparer.Ordinal);
        var unread = new List<string>();
        foreach (var path in Directory.EnumerateFiles(backend, "*.cs", SearchOption.AllDirectories))
        {
            var folders = path.Split(Path.DirectorySeparatorChar);
            if (folders.Contains("obj") || folders.Contains("bin") || folders.Contains("Migrations")) continue;
            var text = File.ReadAllText(path);
            var file = Path.GetFileName(path);
            foreach (Match match in OutboxWrite().Matches(text))
            {
                var line = $"{file}:{text.AsSpan(0, match.Index).Count('\n') + 1}";
                var values = Resolve(path, file, text, match, types);
                if (values.Length == 0) unread.Add(line);
                foreach (var value in values) written.TryAdd(value, line);
            }
        }

        return (written, unread);
    }

    private static string[] Resolve(string path, string file, string text, Match write, ILookup<string, Type> types)
    {
        var start = write.Index + write.Length;
        var row = text;
        var argument = Argument().Match(text, start);
        if (argument.Groups["name"].Success && !argument.Groups["call"].Success)
        {
            // A local variable: read on from its last assignment before the write.
            var assigned = Regex.Matches(text[..write.Index], $@"\b{argument.Groups["name"].Value}\s*=(?!=)").LastOrDefault();
            if (assigned is null) return [];
            start = assigned.Index + assigned.Length;
            argument = Argument().Match(text, start);
        }

        if (!argument.Success) return [];
        if (argument.Groups["name"].Success)
        {
            // A helper: read on from its declaration, in this file or in another part of the same class.
            var declared = new Regex($@"Outbox\w+\??\s+{argument.Groups["name"].Value}\s*\(");
            row = Directory.EnumerateFiles(Path.GetDirectoryName(path)!, file.Split('.')[0] + "*.cs").Select(File.ReadAllText).Prepend(text)
                .FirstOrDefault(part => declared.IsMatch(part));
            if (row is null) return [];
            start = declared.Match(row).Index;
        }

        if (write.Value.Contains("CompanySetupOutboxMessages", StringComparison.Ordinal))
        {
            // This outbox holds one event type only; the row has no type column.
            return Constant(types["OrganizationCompanyOpenedV1"], "EventType");
        }

        var expression = EventType().Match(row, start, Math.Min(1500, row.Length - start));
        if (!expression.Success) return [];
        if (expression.Groups["type"].Success)
        {
            var type = expression.Groups["type"].Value;
            var alias = Regex.Match(row, $@"using {type} = [\w.]*?(\w+);");
            return Constant(types[alias.Success ? alias.Groups[1].Value : type], expression.Groups["field"].Value);
        }

        if (TypesGivenAsParameter.TryGetValue(file, out var given))
        {
            return [.. types[given].SelectMany(type => type.GetFields(BindingFlags.Public | BindingFlags.Static)).Where(field => field.IsLiteral && field.Name != "SourceName")
                .Select(field => field.GetRawConstantValue()).OfType<string>().Where(value => VersionedName().IsMatch(value))];
        }

        var owners = Regex.Matches(row, @"\bclass (\w+)|using static [\w.]*?(\w+);").Select(item => item.Groups[1].Success ? item.Groups[1].Value : item.Groups[2].Value);
        return Constant(owners.SelectMany(owner => types[owner]), expression.Groups["field"].Value);
    }

    private static string[] Constant(IEnumerable<Type> owners, string field) =>
        [.. owners.Select(type => type.GetField(field, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static))
            .Where(item => item is { IsLiteral: true }).Select(item => item!.GetRawConstantValue()).OfType<string>().Distinct(StringComparer.Ordinal)];

    [GeneratedRegex(@"\w*Outbox\w*Messages\.Add(Range|Async)?\(|\.Add(Range|Async)?\((?=new \w*Outbox(Row|Message|MessageRow)\b)|INSERT INTO \[\w+\]\.\[\w*Outbox")]
    private static partial Regex OutboxWrite();

    [GeneratedRegex(@"\G\s*(new\b|(?<name>\w+)(?<call>\s*\()?)")]
    private static partial Regex Argument();

    [GeneratedRegex(@"\bEventType\s*=\s*((?<type>\w+)\.)?(?<field>\w+)|(?<=[,(]\s*)(?<type>\w+)\.(?<field>EventType)\b")]
    private static partial Regex EventType();

    [GeneratedRegex(@"^[a-z0-9.-]+\.v\d+$")]
    private static partial Regex VersionedName();

    [Fact]
    public void Every_declared_event_has_a_registered_consumer_or_a_written_exception_that_is_still_needed()
    {
        var registry = factory.Services.GetRequiredService<WorkOutboxRegistry>();
        Assert.Empty(registry.Validate());
        Assert.NotEmpty(registry.Sources);
        var missing = registry.EventsWithoutConsumer().Select(item => $"{item.SourceName}|{item.EventType}|{item.SchemaVersion}").ToArray();

        var unexplained = missing.Except(WithoutConsumer.Keys, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unexplained.Length == 0, "No consumer is registered for: " + string.Join(", ", unexplained));
        var stale = WithoutConsumer.Keys.Except(missing, StringComparer.Ordinal).Order(StringComparer.Ordinal).ToArray();
        Assert.True(stale.Length == 0, "Remove the exception, the event has a consumer (or is no longer published): " + string.Join(", ", stale));
        Assert.All(WithoutConsumer.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason)));
    }
}
