using Npgsql;
using System;
using System.Collections.Generic;

namespace Premisus.IntegrationTests.Postgres;

/// <summary>
/// Fail-closed validator ensuring PostgreSQL integration tests can target ONLY
/// the dedicated local <c>Premisus306_IntegrationTest</c> database supplied via
/// <see cref="EnvVarName"/> and never fall back to development or remote databases.
/// </summary>
public static class PostgresTestTargetValidator
{
    public const string EnvVarName = "PREMISUS_PG_TEST_CONNECTION";
    public const string ExpectedDatabaseName = "Premisus306_IntegrationTest";
    public const string ExpectedProvider = "PostgreSQL";
    public const int DefaultPort = 5432;

    private static readonly HashSet<string> AllowedLocalHosts = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost",
        "127.0.0.1",
        "::1"
    };

    public static bool IsEnvironmentConfigured() =>
        !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(EnvVarName));

    public static PostgresTargetValidationResult ValidateFromEnvironment(
        string? databaseProvider = ExpectedProvider,
        int? approvedPortOverride = null)
    {
        var raw = Environment.GetEnvironmentVariable(EnvVarName);
        return Validate(raw, databaseProvider, approvedPortOverride);
    }

    public static PostgresTestTargetOptions GetValidatedFromEnvironmentOrThrow(
        string? databaseProvider = ExpectedProvider,
        int? approvedPortOverride = null)
    {
        var result = ValidateFromEnvironment(databaseProvider, approvedPortOverride);
        if (!result.IsValid || result.Options is null)
        {
            throw new InvalidOperationException(
                result.ErrorMessage ?? $"Environment variable '{EnvVarName}' failed PostgreSQL test target validation.");
        }

        return result.Options;
    }

    public static PostgresTargetValidationResult Validate(
        string? connectionString,
        string? databaseProvider = ExpectedProvider,
        int? approvedPortOverride = null)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.NotConfigured,
                null,
                $"PostgreSQL integration testing is disabled because '{EnvVarName}' is not set.");
        }

        if (!string.Equals(databaseProvider?.Trim(), ExpectedProvider, StringComparison.Ordinal))
        {
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.Rejected,
                null,
                $"DatabaseProvider must be '{ExpectedProvider}' for PostgreSQL integration tests.");
        }

        NpgsqlConnectionStringBuilder builder;
        try
        {
            builder = new NpgsqlConnectionStringBuilder(connectionString);
        }
        catch (Exception)
        {
            // Never include raw exception text or connection string details in case secrets were present.
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.Rejected,
                null,
                "Invalid PostgreSQL test connection string format. Target rejected safely without exposing connection details.");
        }

        var host = builder.Host?.Trim() ?? string.Empty;
        if (string.IsNullOrEmpty(host) ||
            host.Contains(',', StringComparison.Ordinal) ||
            host.Contains("supabase", StringComparison.OrdinalIgnoreCase) ||
            !AllowedLocalHosts.Contains(host))
        {
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.Rejected,
                null,
                "PostgreSQL test target rejected: Host must be a single local loopback host (localhost, 127.0.0.1, or ::1).");
        }

        var expectedPort = approvedPortOverride ?? DefaultPort;
        if (builder.Port != expectedPort)
        {
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.Rejected,
                null,
                $"PostgreSQL test target rejected: Port must equal {expectedPort}.");
        }

        var database = builder.Database?.Trim() ?? string.Empty;
        if (!string.Equals(database, ExpectedDatabaseName, StringComparison.Ordinal))
        {
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.Rejected,
                null,
                $"PostgreSQL test target rejected: Database must be '{ExpectedDatabaseName}'.");
        }

        if (string.IsNullOrWhiteSpace(builder.Username))
        {
            return new PostgresTargetValidationResult(
                PostgresTargetValidationStatus.Rejected,
                null,
                "PostgreSQL test target rejected: Username must be explicitly specified.");
        }

        return new PostgresTargetValidationResult(
            PostgresTargetValidationStatus.Valid,
            new PostgresTestTargetOptions(builder.ConnectionString, host, builder.Port, database),
            null);
    }
}
