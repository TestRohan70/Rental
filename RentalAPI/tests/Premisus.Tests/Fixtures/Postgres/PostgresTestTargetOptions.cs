using System;

namespace Premisus.IntegrationTests.Postgres;

/// <summary>
/// Validated local PostgreSQL integration-test target metadata.
/// Excludes passwords and full connection strings from all public formatting.
/// </summary>
public sealed class PostgresTestTargetOptions
{
    internal PostgresTestTargetOptions(string connectionString, string host, int port, string database)
    {
        ConnectionString = connectionString;
        Host = host;
        Port = port;
        Database = database;
    }

    internal string ConnectionString { get; }

    public string Host { get; }
    public int Port { get; }
    public string Database { get; }
    public string Provider => PostgresTestTargetValidator.ExpectedProvider;

    public string ToRedactedSummary() =>
        $"Provider={Provider}; Host={Host}; Port={Port}; Database={Database}; Credentials=<REDACTED>";
}

public enum PostgresTargetValidationStatus
{
    Valid = 0,
    NotConfigured = 1,
    Rejected = 2
}

public sealed record PostgresTargetValidationResult(
    PostgresTargetValidationStatus Status,
    PostgresTestTargetOptions? Options,
    string? ErrorMessage)
{
    public bool IsValid => Status == PostgresTargetValidationStatus.Valid && Options is not null;
}
