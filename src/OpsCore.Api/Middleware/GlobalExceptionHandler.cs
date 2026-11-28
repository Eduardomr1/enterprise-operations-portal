using System.Diagnostics;
using System.Text.Json;
using OpsCore.Domain.Exceptions;
using FluentValidation;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace OpsCore.Api.Middleware;

public sealed class GlobalExceptionHandler(
    ILogger<GlobalExceptionHandler> logger,
    IHostEnvironment environment) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var traceId = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        var (statusCode, title, errorCode, detail, validationErrors) = MapException(exception);

        if (statusCode >= 500)
        {
            logger.LogError(exception, "Unhandled exception while processing {Method} {Path} (TraceId: {TraceId})",
                httpContext.Request.Method, httpContext.Request.Path, traceId);
        }
        else
        {
            logger.LogWarning("Handled domain/request exception {ErrorCode} ({StatusCode}) on {Method} {Path}: {Message}",
                errorCode, statusCode, httpContext.Request.Method, httpContext.Request.Path, exception.Message);
        }

        ProblemDetails problem = validationErrors is not null
            ? new ValidationProblemDetails(validationErrors)
            {
                Type = $"https://httpstatuses.io/{statusCode}",
                Title = title,
                Status = statusCode,
                Detail = detail,
                Instance = httpContext.Request.Path
            }
            : new ProblemDetails
            {
                Type = $"https://httpstatuses.io/{statusCode}",
                Title = title,
                Status = statusCode,
                Detail = detail,
                Instance = httpContext.Request.Path
            };

        problem.Extensions["traceId"] = traceId;
        problem.Extensions["errorCode"] = errorCode;
        problem.Extensions["timestampUtc"] = DateTime.UtcNow;

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(
            problem,
            problem.GetType(),
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);
        return true;
    }

    private (int StatusCode, string Title, string ErrorCode, string Detail, IDictionary<string, string[]>? ValidationErrors) MapException(Exception exception)
    {
        return exception switch
        {
            ValidationException validationEx => (
                StatusCodes.Status400BadRequest,
                "Validation Failed",
                "validation.failed",
                "One or more validation errors occurred.",
                validationEx.Errors
                    .GroupBy(e => e.PropertyName)
                    .ToDictionary(g => g.Key, g => g.Select(e => e.ErrorMessage).Distinct().ToArray())),

            DomainException domainEx => (
                domainEx.StatusCode,
                domainEx.StatusCode switch
                {
                    401 => "Unauthorized",
                    403 => "Forbidden",
                    404 => "Resource Not Found",
                    409 => "Conflict",
                    422 => "Business Rule Violation",
                    _ => "Domain Error"
                },
                domainEx.ErrorCode,
                domainEx.Message,
                null),

            DbUpdateConcurrencyException => (
                StatusCodes.Status409Conflict,
                "Optimistic Concurrency Conflict",
                "persistence.concurrency_conflict",
                "The record was modified by another transaction. Refresh the latest state and retry.",
                null),

            JsonException jsonEx => (
                StatusCodes.Status400BadRequest,
                "Malformed JSON Payload",
                "request.invalid_json",
                jsonEx.Message,
                null),

            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "server.unexpected_error",
                environment.IsDevelopment() ? exception.Message : "An unexpected error occurred. Contact support with the traceId.",
                null)
        };
    }
}
