using GoymenERP.BuildingBlocks.Observability;
using GoymenERP.Modules.Finance.Infrastructure;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace GoymenERP.Api.Errors;

/// <summary>
/// YOL-D259: the Finance opening cut-off guard refused a save. Nothing of it was written (the save threw before any row).
/// A date on or before the cut-off is 422 problem+json with <c>code</c> and the date's <c>field</c>; a cut-off, gate or
/// deadline that cannot be read, or a cut-off not set yet (title "Kesim tarihi henüz onaylanmadı."), is the platform's 503 (the guard's code goes to the log only), so the user may
/// retry with the same key. Registered before <see cref="ErpUnhandledExceptionHandler"/>, so neither leaks as a 500.
/// </summary>
public sealed class FinanceOpeningCutoffExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<FinanceOpeningCutoffExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted || Find(exception) is not { } violation) return false;
        var correlation = httpContext.RequestServices.GetService<ICorrelationContext>();
        var correlationId = correlation?.IsResolved == true ? correlation.CorrelationId : null;
        if (violation.IsUnavailable)
        {
            logger.LogWarning("YOL-D259 opening cut-off guard unavailable. Code={ErrorCode} Row={Row} CorrelationId={CorrelationId}",
                violation.Code, violation.Row, correlationId);
            httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            await problemDetailsService.WriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                // The platform writes every 503's text; the exception tells it the not-configured case (K-117).
                Exception = violation,
                ProblemDetails = new ProblemDetails { Status = StatusCodes.Status503ServiceUnavailable },
            });
            return true;
        }

        logger.LogInformation("YOL-D259 record before the opening cut-off refused. Row={Row} Field={Field} CorrelationId={CorrelationId}",
            violation.Row, violation.Field, correlationId);
        httpContext.Response.StatusCode = StatusCodes.Status422UnprocessableEntity;
        var problem = new ProblemDetails
        {
            Status = StatusCodes.Status422UnprocessableEntity,
            Title = "Kayıt tarihi açılış kesim tarihinden sonra olmalıdır.",
            Detail = "Açılış kesim tarihi ve öncesine yeni kayıt girilmez; kaydı kesimden sonraki bir tarihle girin. "
                + "Ret, geri alma ve mahsup gibi işlem gününü alan kayıtları kesimden sonraki bir günde yineleyin.",
        };
        problem.Extensions["code"] = violation.Code;
        problem.Extensions["field"] = violation.Field;
        if (correlationId is not null) problem.Extensions["correlationId"] = correlationId;
        await problemDetailsService.WriteAsync(new ProblemDetailsContext { HttpContext = httpContext, ProblemDetails = problem });
        return true;
    }

    private static FinanceOpeningCutoffViolationException? Find(Exception? exception)
    {
        for (var depth = 0; exception is not null && depth < 8; depth++, exception = exception.InnerException)
        {
            if (exception is FinanceOpeningCutoffViolationException violation) return violation;
        }

        return null;
    }
}
