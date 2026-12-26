using System.Text.RegularExpressions;
using GoymenERP.Modules.Accounting.Application;
using GoymenERP.Modules.Accounting.Application.Inbox;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>AG-078: no money event of Finance may exist without a written accounting route.</summary>
public sealed partial class AccountingFinanceEventRoutesV1Tests
{
    [Fact]
    public void Every_event_type_in_the_Finance_source_has_one_written_route()
    {
        var published = PublishedEventTypes();

        // The scan itself must see the known publishers, or an empty result would pass.
        Assert.Contains("finance.credit-movement.recorded.v1", published);
        Assert.Contains("finance.expense-payment.recorded.v1", published);
        Assert.Contains("finance.payment-allocation.created.v1", published);
        Assert.Empty(published.Except(AccountingFinanceEventRoutesV1.All.Keys, StringComparer.Ordinal));
        Assert.All(AccountingFinanceEventRoutesV1.All.Values, route => Assert.False(string.IsNullOrWhiteSpace(route.Reason)));
    }

    [Theory]
    [InlineData("finance.expense-payment.rejection-reversed.v1")]
    [InlineData("finance.cash-transfer.rejection-reversed.v1")]
    [InlineData("finance.cash-exchange.rejection-reversed.v1")]
    public void A_rejected_movement_belongs_to_the_counter_voucher_path_and_makes_no_voucher_here(string eventType)
    {
        Assert.Equal(AccountingFinanceEventRouteKindV1.CounterVoucher, AccountingFinanceEventRoutesV1.All[eventType].Kind);
        Assert.DoesNotContain(AccountingFinancePartyMovementInboxV1.Subscriptions, item => item.EventType == eventType);
    }

    [Theory]
    [InlineData("const string LoanEventType = \"finance.loan.recorded.v1\";", "finance.loan.recorded.v1")]
    [InlineData("static class FinanceCardEventsV1 { public const string Spent = \"finance.card.spent.v1\"; }", "finance.card.spent.v1")]
    [InlineData("static class CardCommands { const string CommandName = \"finance.card.spend.v1\"; }", null)]
    [InlineData("// const string LoanEventType = \"finance.loan.recorded.v1\";", null)]
    [InlineData("/* const string LoanEventType = \"finance.loan.recorded.v1\"; */", null)]
    [InlineData("/// <summary>class LoanEventsV1</summary>\nstatic class LoanCommands { const string Name = \"finance.loan.spend.v1\"; }", null)]
    [InlineData("const string Url = \"https://x\"; const string LoanEventType = \"finance.loan.recorded.v1\";", "finance.loan.recorded.v1")]
    public void The_scan_finds_a_new_event_and_leaves_command_names_out(string source, string? expected) =>
        Assert.Equal(expected is null ? [] : new[] { expected }, EventTypes(source));

    private static HashSet<string> PublishedEventTypes()
    {
        var root = new DirectoryInfo(AppContext.BaseDirectory);
        while (root is not null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        var finance = Path.Combine(root!.FullName, "src", "backend", "Modules", "Finance");
        return Directory.EnumerateFiles(finance, "*.cs", SearchOption.AllDirectories)
            .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .SelectMany(path => EventTypes(File.ReadAllText(path))).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>A constant is an event type when its name ends with EventType or it lives in an ...Events or ...EventsV1 class.</summary>
    private static IEnumerable<string> EventTypes(string source)
    {
        source = Comment().Replace(source, match => match.Value.StartsWith('"') ? match.Value : " ");
        var types = TypeName().Matches(source);
        return Constant().Matches(source).Where(constant => constant.Groups["name"].Value != "SourceName")
            .Where(constant => constant.Groups["name"].Value.EndsWith("EventType", StringComparison.Ordinal)
                || EventsClass().IsMatch(types.LastOrDefault(type => type.Index < constant.Index)?.Groups["name"].Value ?? string.Empty))
            .Select(constant => constant.Groups["value"].Value);
    }

    /// <summary>A string literal or a comment: only the comment is dropped, so a type named in a comment is no published event.</summary>
    [GeneratedRegex("""
        "(?:\\.|[^"\\\n])*"|//[^\n]*|/\*[\s\S]*?\*/
        """, RegexOptions.IgnorePatternWhitespace)]
    private static partial Regex Comment();

    [GeneratedRegex(@"\b(?:class|record|struct|interface)\s+(?<name>\w+)")]
    private static partial Regex TypeName();

    [GeneratedRegex("""const\s+string\s+(?<name>\w+)\s*=\s*"(?<value>finance\.[a-z.\-]+\.v\d+)";""")]
    private static partial Regex Constant();

    [GeneratedRegex(@"Events?(?:V\d+)?$")]
    private static partial Regex EventsClass();
}
