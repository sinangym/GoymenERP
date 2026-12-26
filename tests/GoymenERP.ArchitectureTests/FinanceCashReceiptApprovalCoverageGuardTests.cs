using System.Text.RegularExpressions;

namespace GoymenERP.ArchitectureTests;

/// <summary>
/// 2A v3.1: every production member that reads what was collected on a linked dishonoured item — it names the
/// link (an opening batch line's <c>LinkedInstrumentId</c>, or one of the two dishonoured item source kinds) AND reads a
/// collection (an item's outstanding, or the receipt / payment / instrument allocation rows) — goes through the one approval
/// filter, <c>FinanceCashReceiptApproval</c>. The readers are derived from the source tree (no hand list): a new reader that
/// reads the collection without the filter turns this test red. Members that only write the link (an object initialiser's
/// <c>OutstandingAmountText = …</c>) or map the schema (a <c>ModelBuilder</c> member) are not readers.
/// </summary>
public sealed partial class FinanceCashReceiptApprovalCoverageGuardTests
{
    private const string FilterToken = "FinanceCashReceiptApproval.";

    [Fact]
    public void Every_member_reading_a_linked_dishonoured_items_collection_goes_through_the_one_cash_approval_filter()
    {
        var repositoryRoot = FindRepositoryRoot();
        var readers = new List<string>();
        var offenders = new List<string>();
        foreach (var path in FindProductionSourcesUnder(repositoryRoot, "src/backend/"))
        {
            foreach (var member in CollectionReaders(File.ReadAllText(Path.Combine(repositoryRoot, path))))
            {
                readers.Add($"{path}: {member.Signature}");
                if (!member.Body.Contains(FilterToken, StringComparison.Ordinal)) offenders.Add($"{path}: {member.Signature}");
            }
        }

        // The derivation finds the readers it must (the link's own collected / dated collected / settlement step at least).
        Assert.True(readers.Count(reader => reader.Contains("FinanceDishonouredInstrumentLink.cs", StringComparison.Ordinal)) >= 3,
            string.Join(Environment.NewLine, readers));
        Assert.True(offenders.Count == 0,
            "Bu üyeler bağlı karşılıksız evrak kalemindeki tahsilatı onay süzgecinden geçmeden okuyor: "
            + string.Join(Environment.NewLine, offenders));
    }

    [Fact]
    public void The_scanner_flags_a_new_reader_without_the_filter_and_ignores_writers_and_schema_members()
    {
        const string source = """
            internal static class Sample
            {
                internal static async Task<string?> NewReaderAsync(FinanceDbContext dbContext)
                {
                    var kind = FinanceOpenItemSourceKinds.OpeningDishonouredInstrumentReceivable;
                    return (await dbContext.OpenItems.FirstAsync(item => item.SourceKind == kind)).OutstandingAmountText;
                }

                internal static async Task<string?> FilteredReaderAsync(FinanceDbContext dbContext)
                {
                    var awaiting = FinanceCashReceiptApproval.AwaitingAllocations(dbContext);
                    return (await dbContext.OpenItemOpeningBatchLines.FirstAsync(line => line.LinkedInstrumentId != null)).OutstandingAmountText;
                }

                private static FinanceOpenItemRow Writer() => new()
                {
                    SourceKind = FinanceOpenItemSourceKinds.OpeningInstrumentReopenedReceivable, OutstandingAmountText = "1",
                };

                private void ConfigureLines(ModelBuilder model) =>
                    model.Entity<FinanceOpenItemOpeningBatchLineRow>().Property(x => x.OutstandingAmountText).HasMaxLength(64);
            }
            """;
        var members = CollectionReaders(source).ToList();
        Assert.Equal(["NewReaderAsync", "FilteredReaderAsync"], members.Select(member => member.Name));
        Assert.Equal(["NewReaderAsync"], members.Where(member => !member.Body.Contains(FilterToken, StringComparison.Ordinal))
            .Select(member => member.Name));
    }

    private sealed record Member(string Name, string Signature, string Body);

    [GeneratedRegex(@"LinkedInstrumentId|OpeningDishonouredInstrumentReceivable|OpeningInstrumentReopenedReceivable")]
    private static partial Regex LinkToken();

    // A READ of an outstanding amount (never an initialiser's assignment) or of an allocation table.
    [GeneratedRegex(@"\.OutstandingAmountText\b(?!\s*=[^=>])|\.Allocations\b|\.PaymentAllocations\b|\.CustomerInstrumentAllocations\b")]
    private static partial Regex CollectionToken();

    // A type member declared at the house's one indentation step (file-scoped namespaces, four spaces).
    [GeneratedRegex(@"^    (?:\[[^\]]*\]\s*)*(?:(?:internal|private|public|protected|static|async|override|sealed|readonly|partial|virtual|new)\s+)+[^=;(]*?\b(?<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?:<[^>]*>)?\(", RegexOptions.Multiline)]
    private static partial Regex MemberDeclaration();

    private static IEnumerable<Member> CollectionReaders(string source)
    {
        var lines = source.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        var starts = Enumerable.Range(0, lines.Length).Where(index => MemberDeclaration().IsMatch(lines[index])).ToList();
        for (var k = 0; k < starts.Count; k++)
        {
            var end = k + 1 < starts.Count ? starts[k + 1] : lines.Length;
            var body = string.Join('\n', lines[starts[k]..end].Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)));
            var signature = lines[starts[k]].Trim();
            if (signature.Contains("ModelBuilder", StringComparison.Ordinal)) continue;
            if (!LinkToken().IsMatch(body) || !CollectionToken().IsMatch(body)) continue;
            yield return new Member(MemberDeclaration().Match(lines[starts[k]]).Groups["name"].Value, signature, body);
        }
    }

    private static IReadOnlyList<string> FindProductionSourcesUnder(string repositoryRoot, string relativeRoot)
    {
        var root = Path.Combine(repositoryRoot, relativeRoot);
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsExcluded(path, root))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static bool IsExcluded(string path, string root)
    {
        var segments = Path.GetRelativePath(root, path).Split(
            new[] { Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar },
            StringSplitOptions.RemoveEmptyEntries);
        return segments.Contains("bin", StringComparer.OrdinalIgnoreCase)
            || segments.Contains("obj", StringComparer.OrdinalIgnoreCase)
            || segments.Contains("Migrations", StringComparer.Ordinal);
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new DirectoryNotFoundException("GoymenERP repository root was not found.");
    }
}
