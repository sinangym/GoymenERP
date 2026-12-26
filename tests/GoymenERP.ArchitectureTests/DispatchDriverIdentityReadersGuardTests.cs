namespace GoymenERP.ArchitectureTests;

/// <summary>
/// LOJ-D31 / YOL-D271: only these files may name the driver's identity number. No AI tool, report or other module is among
/// them; a new reader is a reviewed decision, because no permission exists yet for an unmasked read.
/// </summary>
public sealed class DispatchDriverIdentityReadersGuardTests
{
    private static readonly string[] Reviewed =
    [
        "src/backend/GoymenERP.Api/LogisticsRuntime/LogisticsDispatchPdfComposer.cs",
        "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Application/Contracts/LogisticsDispatchTransportContractsV1.cs",
        "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Application/LogisticsDispatchTransportService.cs",
        "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Domain/Loading/DispatchNoteTransport.cs",
        "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Infrastructure/Persistence/LogisticsDbContext.DispatchTransports.cs",
        "src/backend/Modules/Logistics/GoymenERP.Modules.Logistics.Infrastructure/Persistence/LogisticsDispatchTransportStore.cs",
    ];

    [Fact]
    public void Only_the_reviewed_files_name_the_drivers_identity_number_and_no_AI_tool_reads_the_transport()
    {
        var root = FindRepositoryRoot();
        var sources = Directory.EnumerateFiles(Path.Combine(root, "src", "backend"), "*.cs", SearchOption.AllDirectories)
            .Select(path => (Path: Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/'), Full: path))
            .Where(file => !file.Path.Contains("/bin/", StringComparison.Ordinal) && !file.Path.Contains("/obj/", StringComparison.Ordinal)
                && !file.Path.Contains("/Migrations/", StringComparison.Ordinal))
            .Select(file => (file.Path, Text: File.ReadAllText(file.Full))).ToArray();

        Assert.Equal(Reviewed, sources.Where(file => file.Text.Contains("DriverNationalId", StringComparison.Ordinal))
            .Select(file => file.Path).Order(StringComparer.Ordinal));
        var aiFiles = sources.Where(file => file.Path.Contains("/Ai/", StringComparison.Ordinal)
            || file.Path.Contains("/AiKnowledge/", StringComparison.Ordinal)).ToArray();
        Assert.NotEmpty(aiFiles);
        Assert.DoesNotContain(aiFiles, file => file.Text.Contains("DispatchTransport", StringComparison.Ordinal)
            || file.Text.Contains("DispatchNoteTransport", StringComparison.Ordinal));
    }

    private static string FindRepositoryRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
            if (File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx"))) return directory.FullName;
        throw new DirectoryNotFoundException("Repository root was not found.");
    }
}
