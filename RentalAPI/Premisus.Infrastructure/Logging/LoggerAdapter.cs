using Microsoft.Extensions.Logging;
using Premisus.Application.Common.Interfaces;
using System;

namespace Premisus.Infrastructure.Logging;

/// <summary>
/// Production logger adapter forwarding Application IAppLogger&lt;T&gt; calls to ILogger&lt;T&gt;.
/// </summary>
public sealed class LoggerAdapter<T> : IAppLogger<T>
{
    private readonly ILogger<T> _logger;

    public LoggerAdapter(ILogger<T> logger)
    {
        _logger = logger;
    }

    public void LogInformation(string message, params object?[] args) =>
        _logger.LogInformation(message, args);

    public void LogWarning(Exception? exception, string message, params object?[] args) =>
        _logger.LogWarning(exception, message, args);

    public void LogError(Exception? exception, string message, params object?[] args) =>
        _logger.LogError(exception, message, args);
}
