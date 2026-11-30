using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.EntityFrameworkCore;

namespace GoymenERP.Api.IntegrationTests;

// Pure classification evidence; native transaction cleanup and winner replay still require real SQL.
public sealed class FinanceOfficialInvoiceImportDeadlockPolicyTests
{
    public static TheoryData<int, int> ReviewedSqlWrappers
    {
        get
        {
            var cases = new TheoryData<int, int>();
            foreach (var number in new[] { 1205, 1222, 2601, 2627, 547, -2 })
                for (var shape = 0; shape < 4; shape++) cases.Add(number, shape);
            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(ReviewedSqlWrappers))]
    public void Only_deadlock_in_the_four_reviewed_provider_shapes_allows_cleaned_winner_lookup(int number, int shape)
    {
        var sql = SqlConcurrencyWrapperPolicyTests.SqlFailure(number);
        Exception error = shape switch
        {
            0 => sql,
            1 => new DbUpdateException("SENTETIK save", sql),
            2 => new InvalidOperationException("SENTETIK query", sql),
            3 => new InvalidOperationException("SENTETIK save wrapper", new DbUpdateException("SENTETIK save", sql)),
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };
        Assert.Equal(number == 1205, FinanceOfficialInvoiceImportApprovalServiceV1.IsImportApprovalDeadlock(error));
    }

    [Fact]
    public void Cancellation_unrelated_errors_and_unreviewed_depth_never_allow_winner_lookup()
    {
        var sql = SqlConcurrencyWrapperPolicyTests.SqlFailure(1205);
        Exception[] errors =
        [
            new InvalidOperationException("SENTETIK invariant"),
            new DbUpdateException("SENTETIK non-SQL save"),
            new OperationCanceledException("SENTETIK cancellation", sql),
            new UnauthorizedAccessException("SENTETIK authority", sql),
            new AggregateException(sql),
            new InvalidOperationException("SENTETIK authority wrapper", new UnauthorizedAccessException("SENTETIK authority", sql)),
            new InvalidOperationException("SENTETIK extra depth", new InvalidOperationException("SENTETIK nested", sql)),
        ];
        Assert.All(errors, error => Assert.False(FinanceOfficialInvoiceImportApprovalServiceV1.IsImportApprovalDeadlock(error)));
    }
}
