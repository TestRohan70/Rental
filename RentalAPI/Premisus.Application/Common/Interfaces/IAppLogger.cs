using System;

namespace Premisus.Application.Common.Interfaces;

/// <summary>
/// Framework-neutral structured logging port bridged to Microsoft.Extensions.Logging in Infrastructure.
/// </summary>
public interface IAppLogger<T>
{
    void LogInformation(string message, params object?[] args);
    void LogWarning(Exception? exception, string message, params object?[] args);
    void LogError(Exception? exception, string message, params object?[] args);
}
