using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Premisus.Infrastructure.Persistence;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.BuildingBlocks.Infrastructure;

/// <summary>
/// Lightweight database readiness check with short-lived caching to avoid redundant probes per burst.
/// Never surfaces connection details or exception internals in health responses.
/// </summary>
public sealed class DatabaseReadinessHealthCheck : IHealthCheck
{
    private static readonly TimeSpan HealthyCacheWindow = TimeSpan.FromSeconds(5);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly ILogger<DatabaseReadinessHealthCheck> _logger;
    private readonly object _cacheLock = new();
    private DateTime _lastHealthyUtc = DateTime.MinValue;

    public DatabaseReadinessHealthCheck(
        IServiceScopeFactory scopeFactory,
        ILogger<DatabaseReadinessHealthCheck> logger)
    {
        _scopeFactory = scopeFactory;
        _logger = logger;
    }

    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context,
        CancellationToken cancellationToken = default)
    {
        lock (_cacheLock)
        {
            if (DateTime.UtcNow - _lastHealthyUtc < HealthyCacheWindow)
            {
                return HealthCheckResult.Healthy("Database dependency is available.");
            }
        }

        try
        {
            using var scope = _scopeFactory.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            if (!db.Database.IsRelational())
            {
                MarkHealthy();
                return HealthCheckResult.Healthy("In-memory database is available.");
            }

            var canConnect = await db.Database.CanConnectAsync(cancellationToken);
            if (!canConnect)
            {
                return HealthCheckResult.Unhealthy("Database dependency is unavailable.");
            }

            MarkHealthy();
            return HealthCheckResult.Healthy("Database dependency is available.");
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Database readiness probe failed.");
            return HealthCheckResult.Unhealthy("Database dependency is unavailable.");
        }
    }

    private void MarkHealthy()
    {
        lock (_cacheLock)
        {
            _lastHealthyUtc = DateTime.UtcNow;
        }
    }
}
