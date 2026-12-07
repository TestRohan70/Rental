using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Premisus.Application.Features.NotificationManagement.DTOs;

namespace Premisus.Application.Features.NotificationManagement.Interfaces;

public interface INotificationQueryService
{
    Task<IReadOnlyList<NotificationItemDto>> GetForUserAsync(int userId, CancellationToken cancellationToken = default);
    Task<UnreadCountResponseDto> GetUnreadCountAsync(int userId, CancellationToken cancellationToken = default);
    Task MarkAsReadAsync(int userId, int notificationId, CancellationToken cancellationToken = default);
    Task MarkAllAsReadAsync(int userId, CancellationToken cancellationToken = default);
}
