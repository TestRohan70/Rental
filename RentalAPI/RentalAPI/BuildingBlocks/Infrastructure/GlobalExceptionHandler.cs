using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;
using Premisus.Domain.Exceptions;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.BuildingBlocks.Infrastructure;

public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        var (statusCode, title, detail) = exception switch
        {
            UnauthorizedAccessException => (
                httpContext.User?.Identity?.IsAuthenticated == true
                    ? StatusCodes.Status403Forbidden
                    : StatusCodes.Status401Unauthorized,
                "Unauthorized",
                exception.Message),
            ForbiddenDomainException => (StatusCodes.Status403Forbidden, "Forbidden", exception.Message),
            NotFoundDomainException or KeyNotFoundException => (StatusCodes.Status404NotFound, "Not Found", exception.Message),
            ConflictDomainException => (StatusCodes.Status409Conflict, "Conflict", exception.Message),
            TooManyAttemptsDomainException => (StatusCodes.Status429TooManyRequests, "Too Many Requests", exception.Message),
            ValidationDomainException or ArgumentException => (StatusCodes.Status400BadRequest, "Validation Error", exception.Message),
            InvalidOperationException => (
                exception.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("already checked in", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("Multiple", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("duplicate", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("already mapped", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("already has an assigned", StringComparison.OrdinalIgnoreCase) ||
                exception.Message.Contains("active Society Admins", StringComparison.OrdinalIgnoreCase)
                    ? StatusCodes.Status409Conflict
                    : StatusCodes.Status400BadRequest,
                "Invalid Operation",
                exception.Message),
            NotSupportedException => (StatusCodes.Status501NotImplemented, "Not Supported", exception.Message),
            DbUpdateException dbEx when IsUniqueConstraintViolation(dbEx) => (
                StatusCodes.Status409Conflict,
                "Conflict",
                "A record with the same unique value already exists."),
            DbUpdateException => (
                StatusCodes.Status500InternalServerError,
                "Database Error",
                "A database constraint prevented completing this operation."),
            _ => (
                StatusCodes.Status500InternalServerError,
                "Internal Server Error",
                "An unexpected error occurred while processing your request.")
        };

        if (statusCode >= 500)
        {
            _logger.LogError(exception, "Unhandled exception on {Method} {Path}", httpContext.Request.Method, httpContext.Request.Path);
        }
        else
        {
            _logger.LogWarning("Handled exception ({StatusCode}) on {Method} {Path}: {Message}",
                statusCode, httpContext.Request.Method, httpContext.Request.Path, detail);
        }

        var problem = new ProblemDetails
        {
            Status = statusCode,
            Title = title,
            Detail = detail,
            Instance = httpContext.Request.Path
        };

        problem.Extensions["message"] = detail;
        problem.Extensions["correlationId"] = httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = statusCode;
        await httpContext.Response.WriteAsJsonAsync(problem, cancellationToken);
        return true;
    }

    private static bool IsUniqueConstraintViolation(DbUpdateException exception)
    {
        for (Exception? current = exception.InnerException; current is not null; current = current.InnerException)
        {
            if (current is PostgresException pgEx &&
                string.Equals(pgEx.SqlState, PostgresErrorCodes.UniqueViolation, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
