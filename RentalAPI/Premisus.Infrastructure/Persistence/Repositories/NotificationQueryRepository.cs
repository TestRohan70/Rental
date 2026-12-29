using Microsoft.EntityFrameworkCore;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

public sealed class NotificationQueryRepository : INotificationQueryRepository
{
    private readonly AppDbContext _context;

    public NotificationQueryRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<bool> IsUserActiveAsync(int userId, CancellationToken cancellationToken = default) =>
        _context.SysmUsers.AnyAsync(user => user.Id == userId && user.IsActive, cancellationToken);

    public async Task<IReadOnlyList<NotificationItemDto>> GetLatestForUserAsync(
        int userId,
        int take,
        CancellationToken cancellationToken = default)
    {
        return await _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedDate)
            .Take(take)
            .Select(n => new NotificationItemDto(
                n.Id,
                n.UserId,
                n.ResidentId,
                n.Title,
                n.Message,
                n.IsRead,
                n.CreatedDate))
            .ToListAsync(cancellationToken);
    }

    public async Task<int> GetUnreadCountAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        return await _context.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead, cancellationToken);
    }

    public async Task<bool> MarkAsReadAsync(
        int userId,
        int notificationId,
        CancellationToken cancellationToken = default)
    {
        var notification = await _context.Notifications
            .FirstOrDefaultAsync(n => n.Id == notificationId && n.UserId == userId, cancellationToken);

        if (notification is null)
        {
            return false;
        }

        notification.IsRead = true;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<int> MarkAllAsReadAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        var unread = await _context.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync(cancellationToken);

        if (unread.Count == 0)
        {
            return 0;
        }

        foreach (var notification in unread)
        {
            notification.IsRead = true;
        }

        await _context.SaveChangesAsync(cancellationToken);
        return unread.Count;
    }
}
