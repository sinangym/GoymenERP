using Microsoft.Data.SqlClient;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace GoymenERP.Api.IntegrationTests;

// Test diagnostics only. Never inspect exception text, SQL, parameters or connection metadata.
internal static class NativeSqlExceptionDiagnostic
{
    private const string Prefix = "CI_SAFE_SQL_ERROR:";
    // Bounded to the seven representatives, known owners and admitted failing inventory regressions.
    // Every literal was admitted from git ls-files; the summary consumer independently
    // verifies tracked membership and source line bounds before publishing a frame.
    private static readonly HashSet<string> SourcePaths = new(StringComparer.Ordinal)
    {
        "src/backend/GoymenERP.Api/Endpoints/ManufacturingEndpoints.cs",
        "src/backend/GoymenERP.Api/ManufacturingRuntime/ManufacturingPlanAllocationHost.cs",
        "src/backend/GoymenERP.Api/WorkRuntime/WorkDecisionDelegationLeaseV1.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingFiscalCorrectionStoreV1.Origins.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingFiscalCorrectionStoreV1.Source.cs",
        "src/backend/Modules/Accounting/GoymenERP.Modules.Accounting.Infrastructure/Persistence/AccountingFiscalCorrectionStoreV1.cs",
        "src/backend/Modules/Finance/GoymenERP.Modules.Finance.Infrastructure/FinanceBankAccountService.cs",
        "src/backend/Modules/Identity/GoymenERP.Modules.Identity.Infrastructure/Services/IdentityDecisionAuthorityReadSessionV1.cs",
        "src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/InventoryStore.Allocations.BaseUnitV2.cs",
        "src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/InventoryStore.Allocations.cs",
        "src/backend/Modules/Inventory/GoymenERP.Modules.Inventory.Infrastructure/Persistence/InventoryStore.cs",
        "src/backend/Modules/Manufacturing/GoymenERP.Modules.Manufacturing.Application/ManufacturingApiV1.cs",
        "src/backend/Modules/Manufacturing/GoymenERP.Modules.Manufacturing.Infrastructure/Persistence/ManufacturingStore.cs",
        "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationReadSessionV1.cs",
        "src/backend/Modules/Work/GoymenERP.Modules.Work.Infrastructure/Delegations/WorkDelegationServiceV1.cs",
        "tests/GoymenERP.Api.IntegrationTests/AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests.FiscalCorrections.cs",
        "tests/GoymenERP.Api.IntegrationTests/AccountingSourceDocumentAdmissionSqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/CounterpartyIdentityDecisionSafetySqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/FinanceBankAccountSqlServerRelationalAcceptanceTests.DelegationLease.cs",
        "tests/GoymenERP.Api.IntegrationTests/FinanceBankAccountSqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.BaseTransferV2.cs",
        "tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/ManufacturingApiSqlServerRelationalAcceptanceTests.CostGenerationRollback.cs",
        "tests/GoymenERP.Api.IntegrationTests/ManufacturingApiSqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/NativeFinanceDelegationProofV1.cs",
        "tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.CustomerReturnDelegationLease.cs",
        "tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.UnorderedBaseUnitCosts.cs",
        "tests/GoymenERP.Api.IntegrationTests/InventorySqlServerRelationalAcceptanceTests.UnorderedBaseUnitPartialCosts.cs",
        "tests/GoymenERP.Api.IntegrationTests/SalesOrderSignedApprovalSqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/SqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/SqlServerTestDatabase.cs",
        "tests/GoymenERP.Api.IntegrationTests/WorkDelegationSqlServerRelationalAcceptanceTests.cs",
        "tests/GoymenERP.Api.IntegrationTests/WorkOutboxDispatchSqlServerRelationalAcceptanceTests.cs",
    };
    private static readonly HashSet<string> ExceptionTypes = new(StringComparer.Ordinal)
    {
        "GoymenERP.Api.WorkRuntime.WorkDecisionException",
        "System.InvalidOperationException",
        "System.ArgumentException",
        "System.ArgumentNullException",
        "System.ArgumentOutOfRangeException",
        "System.NullReferenceException",
        "System.ObjectDisposedException",
        "System.TimeoutException",
        "System.IO.IOException",
        "System.IO.InvalidDataException",
        "System.FormatException",
        "System.OverflowException",
        "System.NotSupportedException",
        "System.UnauthorizedAccessException",
        "System.OperationCanceledException",
        "System.Threading.Tasks.TaskCanceledException",
        "System.Collections.Generic.KeyNotFoundException",
        "Microsoft.EntityFrameworkCore.DbUpdateException",
        "Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException",
        "Microsoft.Data.SqlClient.SqlException",
        "Xunit.Sdk.XunitException",
        "Xunit.Sdk.MatchesException",
        "Xunit.Sdk.NotStrictEqualException",
        "Xunit.Sdk.InRangeException",
        "Xunit.Sdk.StartsWithException",
        "Xunit.Sdk.StrictEqualException",
        "Xunit.Sdk.EqualException",
        "Xunit.Sdk.IsTypeException",
        "Xunit.Sdk.NotEqualException",
        "Xunit.Sdk.CollectionException",
        "Xunit.Sdk.NotInRangeException",
        "Xunit.Sdk.MultipleException",
        "Xunit.Sdk.NotEmptyException",
        "Xunit.Sdk.ThrowsAnyException",
        "Xunit.Sdk.DoesNotContainException",
        "Xunit.Sdk.EquivalentException",
        "Xunit.Sdk.SingleException",
        "Xunit.Sdk.NullException",
        "Xunit.Sdk.FalseException",
        "Xunit.Sdk.IsAssignableFromException",
        "Xunit.Sdk.NotSameException",
        "Xunit.Sdk.AllException",
        "Xunit.Sdk.EndsWithException",
        "Xunit.Sdk.FailException",
        "Xunit.Sdk.EmptyException",
        "Xunit.Sdk.TrueException",
        "Xunit.Sdk.NotNullException",
        "Xunit.Sdk.IsNotTypeException",
        "Xunit.Sdk.DoesNotMatchException",
        "Xunit.Sdk.SameException",
        "Xunit.Sdk.ThrowsException",
        "Xunit.Sdk.ContainsException",
    };

    public static string CanonicalBlock(Exception error)
    {
        var chain = new List<Exception>();
        for (Exception? current = error; current is not null && chain.Count < 8; current = current.InnerException)
        {
            chain.Add(current);
            if (current is AggregateException aggregate && aggregate.InnerExceptions.Count > 1) break;
        }
        var incomplete = chain.Count == 8 && chain[^1].InnerException is not null;
        var lines = new List<string>();
        for (var index = 0; index < chain.Count; index++)
        {
            var type = chain[index].GetType().FullName ?? string.Empty;
            // An incomplete chain cannot certify its last emitted exception as the actual leaf.
            if (incomplete && index == chain.Count - 1) type = "System.Exception";
            if (!ExceptionTypes.Contains(type)) type = "System.Exception";
            lines.Add(string.Concat(Enumerable.Repeat("----", index)) + (index == 0 ? "" : " ") + type + " : redacted");
        }
        // Inner failures precede the outer test wrapper when locating an actual frame.
        for (var index = chain.Count - 1; index >= 0; index--)
        {
            var stack = new System.Diagnostics.StackTrace(chain[index], true);
            for (var frameIndex = 0; frameIndex < Math.Min(stack.FrameCount, 64); frameIndex++)
            {
                var frame = stack.GetFrame(frameIndex);
                if (frame is null) continue;
                if (SourceFrame(frame.GetFileName(), frame.GetFileLineNumber()) is not { } source) continue;
                lines.Add(source);
                return string.Join("\n", lines);
            }
        }
        return string.Join("\n", lines);
    }

    internal static string? SourceFrame(string? fileName, int line)
    {
        if (fileName is null || fileName.Length > 4096 || line is < 1 or > 999999) return null;
        var normalized = fileName.Replace('\\', '/');
        if (normalized.Split('/').Any(part => part is "." or "..")) return null;
        foreach (var path in SourcePaths)
            if (normalized == path || normalized.EndsWith("/" + path, StringComparison.Ordinal))
                return "   at SafeDiagnostic.Frame() in " + path + ":line "
                    + line.ToString(System.Globalization.CultureInfo.InvariantCulture);
        return null;
    }

    public static string? Marker(Exception error)
    {
        string? code = null;
        Exception? current = error;
        for (var depth = 0; current is not null && depth < 8; depth++, current = current.InnerException)
        {
            if (current is AggregateException aggregate && aggregate.InnerExceptions.Count > 1)
                return Prefix + "sql_error_unknown";
            if (current is not SqlException sql) continue;
            var candidate = sql.Number switch
            {
                156 or 468 or 207 or 208 or 547 or 2601 or 2627 or 2714 or 1776 or 1205 or 1222 or 4060 or 18456
                    => "sql_error_" + sql.Number.ToString(System.Globalization.CultureInfo.InvariantCulture),
                -2 => "sql_error_timeout",
                _ => "sql_error_unknown",
            };
            code = code is null || code == candidate ? candidate : "sql_error_unknown";
        }
        if (current is not null) return Prefix + "sql_error_unknown";
        return code is null ? null : Prefix + code;
    }

    public static void WriteFailure(Action<string> write, Exception error)
    {
        try
        {
            write(CanonicalBlock(error));
            if (Marker(error) is { } marker) write(marker);
            write("CI_SAFE_FRAMEWORK_ORIGIN:" + FrameworkOrigin(error));
        }
        catch (Exception)
        {
            // Diagnostics must never replace the original failure (including an expired xUnit sink).
        }
    }

    internal static string FrameworkOrigin(Exception error)
    {
        var leaf = error;
        for (var depth = 0; depth < 8; depth++)
        {
            if (leaf is AggregateException aggregate && aggregate.InnerExceptions.Count > 1) return "unknown";
            if (leaf.InnerException is not { } inner) break;
            if (depth == 7) return "unknown";
            leaf = inner;
        }
        // Only the actual leaf's first frame identifies its origin. An outer DI
        // activation frame must not relabel a failure thrown by application code.
        var type = new System.Diagnostics.StackTrace(leaf, false).GetFrame(0)?.GetMethod()?.DeclaringType;
        return FrameworkOrigin(type?.Assembly.GetName().Name, type?.FullName);
    }

    internal static string FrameworkOrigin(string? assembly, string? type) => (assembly, type) switch
    {
        ("Microsoft.Extensions.DependencyInjection", "Microsoft.Extensions.DependencyInjection.ServiceLookup.CallSiteFactory"
            or "Microsoft.Extensions.DependencyInjection.ServiceLookup.CallSiteChain"
            or "Microsoft.Extensions.DependencyInjection.ServiceLookup.ThrowHelper") => "dependency_injection",
        ("Microsoft.Extensions.DependencyInjection.Abstractions", "Microsoft.Extensions.DependencyInjection.ActivatorUtilities"
            or "Microsoft.Extensions.DependencyInjection.ServiceProviderServiceExtensions") => "dependency_injection",
        ("Microsoft.EntityFrameworkCore", "Microsoft.EntityFrameworkCore.Query.QueryableMethodTranslatingExpressionVisitor"
            or "Microsoft.EntityFrameworkCore.Query.QueryCompilationContext"
            or "Microsoft.EntityFrameworkCore.Query.Internal.QueryCompiler") => "ef_query",
        ("Microsoft.EntityFrameworkCore.Relational", "Microsoft.EntityFrameworkCore.Query.RelationalSqlTranslatingExpressionVisitor"
            or "Microsoft.EntityFrameworkCore.Query.RelationalQueryableMethodTranslatingExpressionVisitor") => "ef_query",
        ("System.Text.Json", "System.Text.Json.ThrowHelper") => "json",
        _ => "unknown",
    };
}

internal sealed class NativeSqlDiagnosticLoggerProvider(Action<string> write) : ILoggerProvider
{
    private readonly Action<string> sink = write;
    private int disposed;
    private int exceptionBlocks;
    public ILogger CreateLogger(string categoryName) => new NativeSqlLogger(this);
    public void Dispose() => Interlocked.Exchange(ref disposed, 1);

    internal void Capture(Exception exception)
    {
        if (Volatile.Read(ref disposed) != 0) return;
        // The opt-in exception observer and logger share one per-host canonical block.
        if (Interlocked.Increment(ref exceptionBlocks) == 1)
            NativeSqlExceptionDiagnostic.WriteFailure(write: sink, error: exception);
        else
        {
            try
            {
                if (NativeSqlExceptionDiagnostic.Marker(exception) is { } marker) sink(marker);
            }
            catch (Exception) { /* A diagnostic cannot replace a native failure. */ }
        }
    }

    private sealed class NativeSqlLogger(NativeSqlDiagnosticLoggerProvider owner) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Warning && logLevel != LogLevel.None
            && Volatile.Read(ref owner.disposed) == 0;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || exception is null) return;
            owner.Capture(exception);
        }
    }
}

// Installed only by the SQL test factory's explicit per-instance safe-output callback.
// The real handler still owns the response and its production redaction policy.
internal sealed class NativeSqlDiagnosticExceptionObserver(
    IHostEnvironment environment, NativeSqlDiagnosticLoggerProvider diagnostics) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (environment.IsEnvironment("Testing")) diagnostics.Capture(exception);
        return ValueTask.FromResult(false);
    }
}
