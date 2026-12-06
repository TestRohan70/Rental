using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;

namespace RentalAPI.Hubs;

[Authorize]
public class NotificationHub : Hub
{
}
