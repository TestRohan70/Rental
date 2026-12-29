using System;
using Xunit;

namespace Premisus.IntegrationTests.Postgres;

/// <summary>
/// Opt-in xUnit fact attribute for live local PostgreSQL integration tests.
/// Automatically skips execution when <see cref="PostgresTestTargetValidator.EnvVarName"/>
/// is missing, or when a test is blocked on an unapplied database prerequisite.
/// </summary>
[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class PostgresIntegrationFactAttribute : FactAttribute
{
    public PostgresIntegrationFactAttribute(string? blockedReason = null)
    {
        if (!string.IsNullOrWhiteSpace(blockedReason))
        {
            Skip = $"Deferred/Blocked: {blockedReason}";
            return;
        }

        if (!PostgresTestTargetValidator.IsEnvironmentConfigured())
        {
            Skip = $"Skipped: {PostgresTestTargetValidator.EnvVarName} is not configured (PostgreSQL tests are opt-in only).";
        }
    }
}
