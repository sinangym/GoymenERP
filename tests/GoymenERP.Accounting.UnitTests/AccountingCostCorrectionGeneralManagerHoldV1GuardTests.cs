using GoymenERP.Modules.Accounting.Domain;
using GoymenERP.Modules.Accounting.Infrastructure.Persistence;

namespace GoymenERP.Accounting.UnitTests;

/// <summary>
/// FNS-D265 test stand-in guard (temporary until the General Manager step 52697; then the stand-in and this guard are deleted,
/// train item K-88): the hold is ON by default and only a test may lift it. No production source under <c>src/backend/</c> calls
/// <see cref="AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests"/> or sets its flag; adding
/// such a call turns this guard red.
/// </summary>
public sealed class AccountingCostCorrectionGeneralManagerHoldV1GuardTests
{
    private const string StandInName = nameof(AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests);
    private const string DefiningFile = "AccountingCostCorrectionGeneralManagerHoldV1.cs";

    [Fact]
    public void FNS_D265_the_hold_refuses_by_default_and_again_after_the_test_scope_ends()
    {
        AssertHeld();

        using (AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests())
        {
            AccountingCostCorrectionGeneralManagerHoldV1.RefuseUntilGeneralManagerStep();
        }

        AssertHeld();
    }

    [Fact]
    public async Task FNS_D265_a_flow_started_outside_the_test_scope_stays_held()
    {
        var outside = new TaskCompletionSource();
        var held = Task.Run(async () =>
        {
            await outside.Task;
            AssertHeld();
        });

        using (AccountingCostCorrectionGeneralManagerHoldV1.SyntheticGeneralManagerDecisionForTests())
        {
            outside.SetResult();
            await held;
        }
    }

    [Fact]
    public void FNS_D265_no_production_source_calls_the_test_stand_in_or_sets_its_flag()
    {
        var root = FindRepositoryRoot();
        var offenders = Directory.EnumerateFiles(Path.Combine(root, "src", "backend"), "*.cs", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Where(path => Path.GetFileName(path) != DefiningFile)
            .Where(path => File.ReadAllText(path).Contains(StandInName, StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(root, path))
            .ToArray();
        Assert.Empty(offenders);

        var defining = Directory.EnumerateFiles(Path.Combine(root, "src", "backend"), DefiningFile, SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .ToArray();
        var text = File.ReadAllText(Assert.Single(defining));
        Assert.Equal(1, Occurrences(text, "SyntheticDecision.Value = true"));
        Assert.Equal(1, Occurrences(text, StandInName + "("));
        Assert.Contains("internal static IDisposable " + StandInName + "()", text, StringComparison.Ordinal);
    }

    private static void AssertHeld()
    {
        var refusal = Assert.Throws<AccountingDomainException>(AccountingCostCorrectionGeneralManagerHoldV1.RefuseUntilGeneralManagerStep);
        Assert.Equal(AccountingErrorCodes.CostCorrectionGeneralManagerPending, refusal.Code);
    }

    private static bool IsBuildOutput(string path)
    {
        var separator = Path.DirectorySeparatorChar;
        return path.Contains($"{separator}bin{separator}", StringComparison.Ordinal)
            || path.Contains($"{separator}obj{separator}", StringComparison.Ordinal);
    }

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (var index = text.IndexOf(value, StringComparison.Ordinal); index >= 0;
             index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal))
        {
            count++;
        }

        return count;
    }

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
