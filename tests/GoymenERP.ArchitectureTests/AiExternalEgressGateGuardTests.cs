namespace GoymenERP.ArchitectureTests;

/// <summary>
/// AI-D78 / AI-T5: the external AI wire (<c>IAiExternalTransportV1</c>) is reached only through the single last gate
/// (<c>AiExternalEgressGateV1</c>), which refuses a body without a masking clearance and re-checks every decoded string.
/// A new external caller (composer, document extraction, evaluation) must build its request under a masking session and
/// send it through the gate; adding a file here is a K3 review decision.
/// </summary>
public sealed partial class AiExternalEgressGateGuardTests
{
    /// <summary>Any member call named SendAsync (dot, null-conditional or null-forgiving access, any spacing).</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"[.?!]\s*SendAsync\s*[<(]")]
    private static partial System.Text.RegularExpressions.Regex WireCall();

    /// <summary>A file that names the wire interface or one of its implementations.</summary>
    private static bool ReferencesTheWire(string text) =>
        text.Contains("IAiExternalTransportV1", StringComparison.Ordinal)
        || text.Contains("NoEgressAiExternalTransport", StringComparison.Ordinal);

    private const string ExternalRoot = "src/backend/GoymenERP.Api/Ai/External/";
    private const string GatePath = ExternalRoot + "AiExternalEgressGate.cs";

    [Fact]
    public void Only_the_egress_gate_calls_the_external_transport()
    {
        Assert.Equal(
            new[] { GatePath },
            FindProductionSourcesMatching(text => ReferencesTheWire(text) && WireCall().IsMatch(text)));
    }

    [Fact]
    public void The_external_transport_is_referenced_only_by_reviewed_files()
    {
        Assert.Equal(
            new[]
            {
                "src/backend/GoymenERP.Api/Ai/AiRuntimeServiceCollectionExtensions.cs",
                "src/backend/GoymenERP.Api/Ai/Evaluation/AiProviderComparisonV1.cs",
                GatePath,
                ExternalRoot + "AiExternalTransport.cs",
            }.Order(StringComparer.Ordinal),
            FindProductionSourcesMatching(ReferencesTheWire));
    }

    private static IReadOnlyList<string> FindProductionSourcesMatching(Func<string, bool> predicate)
    {
        var repositoryRoot = FindRepositoryRoot();
        var root = Path.Combine(repositoryRoot, "src/backend/");
        return Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(path => !Path.GetRelativePath(root, path).Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                .Any(segment => segment is "bin" or "obj"))
            .Where(path => predicate(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(repositoryRoot, path).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
    }

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("Repository root not found.");
    }
}
