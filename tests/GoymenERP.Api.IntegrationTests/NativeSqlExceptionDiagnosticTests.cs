using Microsoft.Extensions.Logging;

namespace GoymenERP.Api.IntegrationTests;

public sealed class NativeSqlExceptionDiagnosticTests
{
    [Theory]
    [InlineData(468)] [InlineData(207)] [InlineData(208)] [InlineData(547)]
    [InlineData(2601)] [InlineData(2627)] [InlineData(2714)] [InlineData(1776)]
    [InlineData(1205)] [InlineData(1222)] [InlineData(4060)] [InlineData(18456)]
    public void Typed_sql_number_projects_only_a_closed_alias(int number)
    {
        var sql = SqlConcurrencyWrapperPolicyTests.SqlFailure(number);
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_" + number,
            NativeSqlExceptionDiagnostic.Marker(new TextMustNotBeReadException(sql)));
    }

    [Fact]
    public void Timeout_unknown_branch_and_depth_are_closed()
    {
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_timeout",
            NativeSqlExceptionDiagnostic.Marker(SqlConcurrencyWrapperPolicyTests.SqlFailure(-2)));
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_unknown",
            NativeSqlExceptionDiagnostic.Marker(SqlConcurrencyWrapperPolicyTests.SqlFailure(99999)));
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_unknown", NativeSqlExceptionDiagnostic.Marker(
            new AggregateException(SqlConcurrencyWrapperPolicyTests.SqlFailure(207),
                SqlConcurrencyWrapperPolicyTests.SqlFailure(208))));
        Exception error = SqlConcurrencyWrapperPolicyTests.SqlFailure(207);
        for (var i = 0; i < 7; i++) error = new TextMustNotBeReadException(error);
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_207", NativeSqlExceptionDiagnostic.Marker(error));
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_unknown",
            NativeSqlExceptionDiagnostic.Marker(new TextMustNotBeReadException(error)));
        Assert.Null(NativeSqlExceptionDiagnostic.Marker(new TextMustNotBeReadException(null)));
    }

    [Fact]
    public void Incomplete_nine_known_type_chain_preserves_root_but_marks_the_emitted_leaf_unknown()
    {
        Exception error = SqlConcurrencyWrapperPolicyTests.SqlFailure(207);
        error = new OverflowException("DO_NOT_EXPORT", error);
        error = new TimeoutException("DO_NOT_EXPORT", error);
        error = new NotSupportedException("DO_NOT_EXPORT", error);
        error = new UnauthorizedAccessException("DO_NOT_EXPORT", error);
        error = new System.IO.IOException("DO_NOT_EXPORT", error);
        error = new FormatException("DO_NOT_EXPORT", error);
        error = new ArgumentException("DO_NOT_EXPORT", error);
        var complete = NativeSqlExceptionDiagnostic.CanonicalBlock(error);
        Assert.Contains("Microsoft.Data.SqlClient.SqlException : redacted", complete);
        error = new InvalidOperationException("DO_NOT_EXPORT", error);
        var incomplete = NativeSqlExceptionDiagnostic.CanonicalBlock(error);
        Assert.StartsWith("System.InvalidOperationException : redacted\n", incomplete);
        Assert.EndsWith(new string('-', 28) + " System.Exception : redacted", incomplete);
        Assert.DoesNotContain("System.OverflowException", incomplete);
        Assert.DoesNotContain("Microsoft.Data.SqlClient.SqlException", incomplete);
        Assert.DoesNotContain("DO_NOT_EXPORT", incomplete);
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_unknown", NativeSqlExceptionDiagnostic.Marker(error));
    }

    [Fact]
    public void Optional_logger_is_instance_local_and_never_formats_state_or_reads_text()
    {
        var left = new List<string>(); var right = new List<string>();
        using var leftProvider = new NativeSqlDiagnosticLoggerProvider(left.Add);
        using var rightProvider = new NativeSqlDiagnosticLoggerProvider(right.Add);
        var logger = leftProvider.CreateLogger("DO_NOT_EXPORT private-host");
        var error = new TextMustNotBeReadException(SqlConcurrencyWrapperPolicyTests.SqlFailure(208));
        logger.Log(LogLevel.Error, new EventId(987654321), "DO_NOT_EXPORT SELECT secret",
            error, (_, _) => throw new InvalidOperationException("Formatter must not run."));
        Assert.Equal(2, left.Count);
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_208", left[1]);
        Assert.Contains("Microsoft.Data.SqlClient.SqlException : redacted", left[0]);
        Assert.DoesNotContain("DO_NOT_EXPORT", string.Join("\n", left));
        Assert.DoesNotContain("SENTETIK", string.Join("\n", left));
        Assert.Empty(right);
        logger.Log(LogLevel.Information, default, "private", error, (_, _) => throw new Exception());
        leftProvider.Dispose();
        logger.Log(LogLevel.Error, default, "private", error, (_, _) => throw new Exception());
        Assert.Equal(2, left.Count);
    }

    [Fact]
    public void Expired_sink_cannot_replace_the_original_failure()
    {
        var original = new InvalidOperationException("DO_NOT_EXPORT", SqlConcurrencyWrapperPolicyTests.SqlFailure(207));
        var caught = Assert.Throws<InvalidOperationException>((Action)(() =>
        {
            try { throw original; }
            catch (Exception error)
            {
                NativeSqlExceptionDiagnostic.WriteFailure(_ => throw new Exception("expired sink"), error);
                throw;
            }
        }));
        Assert.Same(original, caught);
    }

    [Fact]
    public void Canonical_transport_never_reads_private_text_and_frames_use_only_admitted_paths()
    {
        var block = NativeSqlExceptionDiagnostic.CanonicalBlock(new TextMustNotBeReadException(
            new InvalidOperationException("DO_NOT_EXPORT private-host SELECT private", SqlConcurrencyWrapperPolicyTests.SqlFailure(207))));
        Assert.Contains("System.InvalidOperationException : redacted", block);
        Assert.DoesNotContain("DO_NOT_EXPORT", block);
        Assert.DoesNotContain("private-host", block);
        Assert.DoesNotContain("SELECT", block);
        const string source = "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs";
        Assert.Equal("   at SafeDiagnostic.Frame() in " + source + ":line 42",
            NativeSqlExceptionDiagnostic.SourceFrame("C:/private-host/" + source, 42));
        Assert.Null(NativeSqlExceptionDiagnostic.SourceFrame("C:/private-host/private.cs", 42));
        Assert.Null(NativeSqlExceptionDiagnostic.SourceFrame("C:/private-host/../" + source, 42));
        Assert.Null(NativeSqlExceptionDiagnostic.SourceFrame(source, 0));
        Assert.Null(NativeSqlExceptionDiagnostic.SourceFrame(source, 1000000));
    }

    private sealed class TextMustNotBeReadException(Exception? inner) : Exception("DO_NOT_EXPORT", inner)
    {
        public override string Message => throw new InvalidOperationException("Do not read Message.");
        public override string ToString() => throw new InvalidOperationException("Do not read ToString.");
    }
}
