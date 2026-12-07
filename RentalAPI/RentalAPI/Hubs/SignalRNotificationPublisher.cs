using Microsoft.AspNetCore.SignalR;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.Hubs;

public sealed class SignalRNotificationPublisher : INotificationRealtimePublisher
{
    private readonly IHubContext<NotificationHub> _hubContext;

    public SignalRNotificationPublisher(IHubContext<NotificationHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public Task PublishToUserAsync(int userId, object payload, CancellationToken cancellationToken = default)
    {
        return _hubContext.Clients
            .User(userId.ToString())
            .SendAsync("NotificationReceived", payload, cancellationToken);
    }
}
