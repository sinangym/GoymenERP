using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.DependencyInjection;

namespace GoymenERP.Api.IntegrationTests;

public sealed class NativeSqlExceptionDiagnosticTests
{
    [Theory]
    [InlineData(156)] [InlineData(468)] [InlineData(207)] [InlineData(208)] [InlineData(547)]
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
        Assert.Equal(3, left.Count);
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_208", left[1]);
        Assert.Contains("Microsoft.Data.SqlClient.SqlException : redacted", left[0]);
        Assert.DoesNotContain("DO_NOT_EXPORT", string.Join("\n", left));
        Assert.DoesNotContain("SENTETIK", string.Join("\n", left));
        Assert.Empty(right);
        logger.Log(LogLevel.Information, default, "private", error, (_, _) => throw new Exception());
        leftProvider.Dispose();
        logger.Log(LogLevel.Error, default, "private", error, (_, _) => throw new Exception());
        Assert.Equal(3, left.Count);
    }

    [Theory]
    [InlineData("Testing", true)]
    [InlineData("Production", false)]
    public async Task Opt_in_observer_only_captures_testing_and_leaves_the_real_handler_response_unchanged(string environment, bool captures)
    {
        var lines = new List<string>();
        using var diagnostics = new NativeSqlDiagnosticLoggerProvider(lines.Add);
        var observer = new NativeSqlDiagnosticExceptionObserver(new DiagnosticEnvironment(environment), diagnostics);
        var context = new DefaultHttpContext(); context.Response.StatusCode = 500;
        var error = new TextMustNotBeReadException(SqlConcurrencyWrapperPolicyTests.SqlFailure(208));

        Assert.False(await observer.TryHandleAsync(context, error, default));
        Assert.Equal(500, context.Response.StatusCode);
        Assert.Equal(captures ? 3 : 0, lines.Count);
        Assert.DoesNotContain("DO_NOT_EXPORT", string.Join("\n", lines));
        if (captures) Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_208", lines[1]);
    }

    [Fact]
    public async Task Observer_and_logger_share_one_canonical_exception_block_per_host()
    {
        var lines = new List<string>();
        using var diagnostics = new NativeSqlDiagnosticLoggerProvider(lines.Add);
        var observer = new NativeSqlDiagnosticExceptionObserver(new DiagnosticEnvironment("Testing"), diagnostics);
        var error = new InvalidOperationException("DO_NOT_EXPORT", SqlConcurrencyWrapperPolicyTests.SqlFailure(207));
        Assert.False(await observer.TryHandleAsync(new DefaultHttpContext(), error, default));
        diagnostics.CreateLogger("private").Log(LogLevel.Error, default, "private", error,
            (_, _) => throw new InvalidOperationException("Formatter must not run."));
        Assert.Equal(4, lines.Count);
        Assert.Single(lines, value => value.StartsWith("System.InvalidOperationException : redacted", StringComparison.Ordinal));
        Assert.Equal("CI_SAFE_SQL_ERROR:sql_error_207", lines[3]);
        Assert.DoesNotContain("DO_NOT_EXPORT", string.Join("\n", lines));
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

    [Theory]
    [InlineData("Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.DependencyInjection.ServiceLookup.CallSiteFactory", "dependency_injection")]
    [InlineData("Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.DependencyInjection.ServiceLookup.CallSiteChain", "dependency_injection")]
    [InlineData("Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.DependencyInjection.ServiceLookup.ThrowHelper", "dependency_injection")]
    [InlineData("Microsoft.Extensions.DependencyInjection.Abstractions", "Microsoft.Extensions.DependencyInjection.ActivatorUtilities", "dependency_injection")]
    [InlineData("Microsoft.Extensions.DependencyInjection.Abstractions", "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions", "dependency_injection")]
    [InlineData("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Query.QueryableMethodTranslatingExpressionVisitor", "ef_query")]
    [InlineData("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Query.QueryCompilationContext", "ef_query")]
    [InlineData("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Query.Internal.QueryCompiler", "ef_query")]
    [InlineData("Microsoft.EntityFrameworkCore.Relational", "Microsoft.EntityFrameworkCore.Query.RelationalSqlTranslatingExpressionVisitor", "ef_query")]
    [InlineData("Microsoft.EntityFrameworkCore.Relational", "Microsoft.EntityFrameworkCore.Query.RelationalQueryableMethodTranslatingExpressionVisitor", "ef_query")]
    [InlineData("System.Text.Json", "System.Text.Json.ThrowHelper", "json")]
    [InlineData("private-host", "System.Text.Json.ThrowHelper", "unknown")]
    [InlineData("System.Text.Json", "System.Text.Json.ThrowHelper.Private", "unknown")]
    [InlineData("Microsoft.Extensions.DependencyInjection", "Private.CallSiteFactory", "unknown")]
    [InlineData(null, null, "unknown")]
    public void Framework_origin_uses_only_exact_closed_assembly_and_type_pairs(string? assembly, string? type, string expected)
    {
        Assert.Equal(expected, NativeSqlExceptionDiagnostic.FrameworkOrigin(assembly, type));
    }

    [Fact]
    public void Actual_DI_origin_is_distinct_from_an_application_failure_during_activation()
    {
        var services = new ServiceCollection();
        services.AddTransient<NeedsMissingDependency>();
        services.AddTransient<MissingDependency>(_ => throw new InvalidOperationException("DO_NOT_EXPORT private-host SELECT private"));
        using (var provider = services.BuildServiceProvider())
        {
            var applicationError = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<MissingDependency>());
            Assert.Equal("unknown", NativeSqlExceptionDiagnostic.FrameworkOrigin(applicationError));
        }
        services.RemoveAt(services.Count - 1);
        using var missingProvider = services.BuildServiceProvider();
        var missing = Assert.Throws<InvalidOperationException>(() => missingProvider.GetRequiredService<NeedsMissingDependency>());
        var wrapped = new TextMustNotBeReadException(missing);
        Assert.Equal("dependency_injection", NativeSqlExceptionDiagnostic.FrameworkOrigin(wrapped));
        var lines = new List<string>();
        NativeSqlExceptionDiagnostic.WriteFailure(lines.Add, wrapped);
        Assert.Equal("CI_SAFE_FRAMEWORK_ORIGIN:dependency_injection", lines[^1]);
        Assert.DoesNotContain("MissingDependency", string.Join("\n", lines));
        Assert.DoesNotContain("DO_NOT_EXPORT", string.Join("\n", lines));
        Assert.Equal("unknown", NativeSqlExceptionDiagnostic.FrameworkOrigin(new TextMustNotBeReadException(null)));
        Assert.Equal("unknown", NativeSqlExceptionDiagnostic.FrameworkOrigin(new AggregateException(missing, missing)));
        Exception deep = missing;
        for (var depth = 0; depth < 8; depth++) deep = new TextMustNotBeReadException(deep);
        Assert.Equal("unknown", NativeSqlExceptionDiagnostic.FrameworkOrigin(deep));
    }

    [Theory]
    [InlineData("src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs")]
    [InlineData("src/backend/Modules/Manufacturing/GoymenERP.Modules.Manufacturing.Application/ManufacturingApiV1.cs")]
    [InlineData("src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/FinanceBankAccountService.cs")]
    [InlineData("tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.CustomerReturnDelegationLease.cs")]
    [InlineData("tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.UnorderedBaseUnitCosts.cs")]
    [InlineData("tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.UnorderedBaseUnitPartialCosts.cs")]
    public void Canonical_transport_never_reads_private_text_and_frames_use_only_admitted_paths(string source)
    {
        var block = NativeSqlExceptionDiagnostic.CanonicalBlock(new TextMustNotBeReadException(
            new InvalidOperationException("DO_NOT_EXPORT private-host SELECT private", SqlConcurrencyWrapperPolicyTests.SqlFailure(207))));
        Assert.Contains("System.InvalidOperationException : redacted", block);
        Assert.DoesNotContain("DO_NOT_EXPORT", block);
        Assert.DoesNotContain("private-host", block);
        Assert.DoesNotContain("SELECT", block);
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

    private sealed class MissingDependency { }

    private sealed class NeedsMissingDependency(MissingDependency dependency)
    {
        public MissingDependency Dependency { get; } = dependency;
    }

    private sealed class DiagnosticEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "SyntheticDiagnosticHost";
        public string ContentRootPath { get; set; } = string.Empty;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
