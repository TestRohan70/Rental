using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.NotificationManagement.Interfaces;

public interface INotificationRealtimePublisher
{
    Task PublishToUserAsync(int userId, object payload, CancellationToken cancellationToken = default);
}
