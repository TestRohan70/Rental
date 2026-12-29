using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Premisus.Infrastructure.Persistence;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.IntegrationTests.Postgres;

/// <summary>
/// Helpers for transaction-scoped rollback and targeted cleanup of records created
/// by individual PostgreSQL integration tests. Never runs blanket table wipes.
/// </summary>
public static class PostgresTestIsolationHelper
{
    public static string CreateUniqueTag(string prefix = "pgt") =>
        $"{prefix}_{Guid.NewGuid():N}"[..16];

    public static async Task<PostgresRollbackTransactionScope> BeginRollbackScopeAsync(
        AppDbContext db,
        CancellationToken cancellationToken = default)
    {
        var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        return new PostgresRollbackTransactionScope(transaction);
    }
}

public sealed class PostgresRollbackTransactionScope : IAsyncDisposable
{
    private readonly IDbContextTransaction _transaction;
    private bool _disposed;

    internal PostgresRollbackTransactionScope(IDbContextTransaction transaction)
    {
        _transaction = transaction;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _transaction.RollbackAsync();
        await _transaction.DisposeAsync();
    }
}

/// <summary>
/// Tracks specific primary keys inserted during an HTTP-level integration test
/// and deletes only those exact IDs in reverse foreign-key dependency order on teardown.
/// </summary>
public sealed class PostgresCreatedRecordTracker
{
    public List<int> VisitorVisitIds { get; } = new();
    public List<int> VisitorRequestIds { get; } = new();
    public List<int> NotificationIds { get; } = new();
    public List<int> ResidentFlatMappingIds { get; } = new();
    public List<int> ResidentIds { get; } = new();
    public List<int> SocietySecurityMappingIds { get; } = new();
    public List<int> SocietyWingFlatConfigIds { get; } = new();
    public List<int> FlatConfigIds { get; } = new();
    public List<int> FloorIds { get; } = new();
    public List<int> WingIds { get; } = new();
    public List<int> SysmUserIds { get; } = new();
    public List<int> PmAdminAccountIds { get; } = new();
    public List<int> PmAccountIds { get; } = new();

    public async Task CleanupTrackedRecordsAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        await DeleteByIdsAsync(db, db.VisitorVisits, VisitorVisitIds, cancellationToken);
        await DeleteByIdsAsync(db, db.VisitorRequests, VisitorRequestIds, cancellationToken);
        await DeleteByIdsAsync(db, db.Notifications, NotificationIds, cancellationToken);
        await DeleteByIdsAsync(db, db.ResidentFlatMappings, ResidentFlatMappingIds, cancellationToken);
        await DeleteByIdsAsync(db, db.Residents, ResidentIds, cancellationToken);
        await DeleteByIdsAsync(db, db.SocietySecurityMappings, SocietySecurityMappingIds, cancellationToken);
        await DeleteByIdsAsync(db, db.PmSocietyWingFlatConfigs, SocietyWingFlatConfigIds, cancellationToken);
        await DeleteByIdsAsync(db, db.PmFlatConfigs, FlatConfigIds, cancellationToken);
        await DeleteByIdsAsync(db, db.FloorMasters, FloorIds, cancellationToken);
        await DeleteByIdsAsync(db, db.WingMasters, WingIds, cancellationToken);
        await DeleteByIdsAsync(db, db.SysmUsers, SysmUserIds, cancellationToken);
        await DeleteByIdsAsync(db, db.PmAdminAccounts, PmAdminAccountIds, cancellationToken);
        await DeleteByIdsAsync(db, db.PmAccounts, PmAccountIds, cancellationToken);
    }

    private static async Task DeleteByIdsAsync<TEntity>(
        AppDbContext db,
        DbSet<TEntity> dbSet,
        List<int> ids,
        CancellationToken cancellationToken)
        where TEntity : class
    {
        if (ids.Count == 0)
        {
            return;
        }

        var removedAny = false;
        foreach (var id in ids.Distinct())
        {
            var entity = await dbSet.FindAsync(new object[] { id }, cancellationToken);
            if (entity is not null)
            {
                dbSet.Remove(entity);
                removedAny = true;
            }
        }

        if (removedAny)
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }
}
