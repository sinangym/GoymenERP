using GoymenERP.BuildingBlocks.Observability;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;

namespace GoymenERP.Api.Errors;

public sealed class ErpUnhandledExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<ErpUnhandledExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted)
        {
            return false;
        }

        // 503, not 409: reads can be the victim too. The losing transaction is rolled back; the same key may retry.
        var transient = IsDeadlockVictim(exception);
        var (status, code) = transient
            ? (StatusCodes.Status503ServiceUnavailable, ErpProblemCodes.TransientConflict)
            : (StatusCodes.Status500InternalServerError, ErpProblemCodes.InternalError);
        var correlationContext = httpContext.RequestServices
            .GetService<ICorrelationContext>();
        if (correlationContext?.IsResolved == true)
        {
            logger.LogError(
                "Unhandled request failure was redacted. Code={ErrorCode} CorrelationId={CorrelationId}",
                code,
                correlationContext.CorrelationId);
        }
        else
        {
            logger.LogError(
                "Unhandled request failure was redacted. Code={ErrorCode}",
                code);
        }

        httpContext.Response.StatusCode = status;
        if (transient)
        {
            httpContext.Response.Headers.RetryAfter = "1";
        }

        await problemDetailsService.WriteAsync(new ProblemDetailsContext
        {
            HttpContext = httpContext,
            Exception = exception,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
            },
        });
        return true;
    }

    /// <summary>1205 anywhere in the chain: SQL Server has already rolled the transaction back.</summary>
    internal static bool IsDeadlockVictim(Exception? exception)
    {
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            if (current is SqlException { Number: 1205 })
            {
                return true;
            }
        }

        return false;
    }
}
