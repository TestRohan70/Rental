using Premisus.Application.Features.NotificationManagement.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.NotificationManagement.Interfaces;

public interface INotificationQueryRepository
{
    Task<bool> IsUserActiveAsync(int userId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<NotificationItemDto>> GetLatestForUserAsync(
        int userId,
        int take,
        CancellationToken cancellationToken = default);

    Task<int> GetUnreadCountAsync(
        int userId,
        CancellationToken cancellationToken = default);

    Task<bool> MarkAsReadAsync(
        int userId,
        int notificationId,
        CancellationToken cancellationToken = default);

    Task<int> MarkAllAsReadAsync(
        int userId,
        CancellationToken cancellationToken = default);
}
