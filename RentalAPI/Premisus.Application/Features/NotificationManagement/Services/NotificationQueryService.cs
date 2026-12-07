using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.NotificationManagement.Services;

public sealed class NotificationQueryService : INotificationQueryService
{
    private const int DefaultMaxNotifications = 100;
    private readonly INotificationQueryRepository _repository;

    public NotificationQueryService(INotificationQueryRepository repository)
    {
        _repository = repository;
    }

    public async Task<IReadOnlyList<NotificationItemDto>> GetForUserAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);

        var items = await _repository.GetLatestForUserAsync(userId, DefaultMaxNotifications, cancellationToken);

        return items
            .Select(n => n with
            {
                CreatedDate = DateTime.SpecifyKind(n.CreatedDate, DateTimeKind.Utc)
            })
            .ToList();
    }

    public async Task<UnreadCountResponseDto> GetUnreadCountAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);

        var unreadCount = await _repository.GetUnreadCountAsync(userId, cancellationToken);
        return new UnreadCountResponseDto(unreadCount);
    }

    public async Task MarkAsReadAsync(
        int userId,
        int notificationId,
        CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);

        if (notificationId <= 0)
        {
            return;
        }

        await _repository.MarkAsReadAsync(userId, notificationId, cancellationToken);
    }

    public async Task MarkAllAsReadAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        ValidateUserId(userId);

        await _repository.MarkAllAsReadAsync(userId, cancellationToken);
    }

    private static void ValidateUserId(int userId)
    {
        if (userId <= 0)
        {
            throw new UnauthorizedAccessException("Authenticated user identity is missing or invalid.");
        }
    }
}
