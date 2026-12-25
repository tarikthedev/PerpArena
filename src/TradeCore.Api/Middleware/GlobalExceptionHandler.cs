using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace TradeCore.Api.Middleware;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;
    private readonly IHostEnvironment _environment;

    public GlobalExceptionHandler(
        ILogger<GlobalExceptionHandler> logger,
        IHostEnvironment environment)
    {
        _logger = logger;
        _environment = environment;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;
        var correlationId = httpContext.Items[CorrelationIdMiddleware.ItemKey]?.ToString();

        var (statusCode, title, typeUri, code, detail, isCritical) = MapException(exception);

        if (isCritical)
        {
            _logger.LogCritical(
                exception,
                "Critical invariant violation while processing {Method} {Path}. Code={Code}, TraceId={TraceId}, CorrelationId={CorrelationId}",
                httpContext.Request.Method,
                httpContext.Request.Path,
                code,
                traceId,
                correlationId);
        }
        else if (statusCode >= StatusCodes.Status500InternalServerError)
        {
            _logger.LogError(
                exception,
                "Unhandled exception while processing {Method} {Path}. Code={Code}, TraceId={TraceId}, CorrelationId={CorrelationId}",
                httpContext.Request.Method,
                httpContext.Request.Path,
                code,
                traceId,
                correlationId);
        }
        else
        {
            _logger.LogWarning(
                exception,
                "Handled persistence conflict while processing {Method} {Path}. Code={Code}, TraceId={TraceId}, CorrelationId={CorrelationId}",
                httpContext.Request.Method,
                httpContext.Request.Path,
                code,
                traceId,
                correlationId);
        }

        var problemDetails = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Type = typeUri,
            Detail = detail,
            Instance = httpContext.Request.Path
        };

        problemDetails.Extensions["code"] = code;
        problemDetails.Extensions["traceId"] = traceId;
        if (!string.IsNullOrEmpty(correlationId))
        {
            problemDetails.Extensions["correlationId"] = correlationId;
        }

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }

    private (int StatusCode, string Title, string TypeUri, string Code, string Detail, bool IsCritical) MapException(
        Exception exception)
    {
        if (exception is DbUpdateConcurrencyException)
        {
            return (
                StatusCodes.Status409Conflict,
                "Concurrency Conflict",
                "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                "concurrency.conflict",
                "The resource was modified by another concurrent operation. Please retry.",
                false);
        }

        var pgException = exception as PostgresException ?? exception.InnerException as PostgresException;
        if (pgException is not null)
        {
            return pgException.SqlState switch
            {
                PostgresErrorCodes.UniqueViolation => (
                    StatusCodes.Status409Conflict,
                    "Conflict",
                    "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                    "database.unique_violation",
                    "A record with the same unique key already exists.",
                    false),
                PostgresErrorCodes.DeadlockDetected or PostgresErrorCodes.LockNotAvailable => (
                    StatusCodes.Status503ServiceUnavailable,
                    "Service Unavailable",
                    "https://tools.ietf.org/html/rfc9110#section-15.6.4",
                    "database.lock_contention",
                    "The operation could not acquire required locks due to temporary contention. Please retry.",
                    false),
                PostgresErrorCodes.CheckViolation => (
                    StatusCodes.Status500InternalServerError,
                    "Internal Server Error",
                    "https://tools.ietf.org/html/rfc9110#section-15.6.1",
                    "database.invariant_violation",
                    "A financial integrity constraint rejected the operation.",
                    true),
                _ => DefaultServerError(exception)
            };
        }

        return DefaultServerError(exception);
    }

    private (int StatusCode, string Title, string TypeUri, string Code, string Detail, bool IsCritical) DefaultServerError(
        Exception exception) =>
        (
            StatusCodes.Status500InternalServerError,
            "Internal Server Error",
            "https://tools.ietf.org/html/rfc9110#section-15.6.1",
            "internal.error",
            _environment.IsDevelopment()
                ? exception.Message
                : "An unexpected error occurred while processing the request.",
            false);
}
