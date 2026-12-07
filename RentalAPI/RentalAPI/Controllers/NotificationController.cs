using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class NotificationController : ControllerBase
{
    private readonly INotificationQueryService _notificationQueryService;
    private readonly ICurrentUser _currentUser;

    public NotificationController(
        INotificationQueryService notificationQueryService,
        ICurrentUser currentUser)
    {
        _notificationQueryService = notificationQueryService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<IActionResult> GetMyNotifications(CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var notifications = await _notificationQueryService.GetForUserAsync(userId, cancellationToken);
        return Ok(notifications);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount(CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var result = await _notificationQueryService.GetUnreadCountAsync(userId, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkAsRead(int id, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        await _notificationQueryService.MarkAsReadAsync(userId, id, cancellationToken);
        return Ok(new { success = true });
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllAsRead(CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        await _notificationQueryService.MarkAllAsReadAsync(userId, cancellationToken);
        return Ok(new { success = true });
    }
}
