using System.Text.RegularExpressions;

namespace GoymenERP.Sales.UnitTests;

/// <summary>
/// Soru 11 (proje kuralı option (b)): the priceless-line rule lives in the submit COMMAND, so these source facts pin that it is the
/// ONLY way into approval — a new draft, a rejected one sent again, a revised approved order (back to Preparing), a copied or AI-prepared
/// draft all reach PendingApproval only through <c>SalesOrderDraft.Submit</c>, which only <c>SalesDraftService.SubmitDraftAsync</c>
/// calls, and the test-only switch is never referenced by production code.
/// </summary>
public sealed class SalesSubmissionPathArchitectureTests
{
    private const string SalesModule = "src/backend/Modules/Sales";

    [Fact]
    public void Only_the_domain_submit_enters_pending_approval_and_only_the_submit_command_calls_it()
    {
        var root = FindRepositoryRoot();
        var domain = Directory.GetFiles(Path.Combine(root, SalesModule, "GoymenERP.Modules.Sales.Domain"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path)).ToArray();
        var assignments = domain.SelectMany(path => Regex.Matches(File.ReadAllText(path),
                @"ApprovalState\s*=\s*InternalApprovalState\.PendingApproval\s*;").Select(_ => Path.GetFileName(path))).ToArray();
        Assert.Equal(["SalesOrderDraft.cs"], assignments);

        var backend = Directory.GetFiles(Path.Combine(root, "src/backend"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path)).ToArray();
        var callers = backend.SelectMany(path => Regex.Matches(File.ReadAllText(path),
                @"\b(draft|candidate|order|target)\.Submit\(\s*expected").Select(_ => Path.GetFileName(path))).ToArray();
        Assert.Equal(["SalesDraftService.cs"], callers);
        var service = File.ReadAllText(Path.Combine(root, SalesModule, "GoymenERP.Modules.Sales.Application/SalesDraftService.cs"));
        Assert.Matches(new Regex(@"draft\.RequireLinePricesEntered\(\);\s*\}\s*draft\.Submit\(expected", RegexOptions.Singleline), service);
    }

    [Fact]
    public void The_priceless_fixture_switch_is_referenced_by_no_production_code()
    {
        var root = FindRepositoryRoot();
        var references = Directory.GetFiles(Path.Combine(root, "src"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path) && File.ReadAllText(path).Contains("WithPricelessSubmissionForSyntheticTestFixtures", StringComparison.Ordinal))
            .Select(path => Path.GetFileName(path)!).ToArray();
        Assert.Equal(["SalesDraftService.LinePricePolicy.cs"], references);
    }

    private static bool IsBuildOutput(string path) =>
        path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
        || path.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal);

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "GoymenERP.slnx")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("Repository root not found.");
    }
}
