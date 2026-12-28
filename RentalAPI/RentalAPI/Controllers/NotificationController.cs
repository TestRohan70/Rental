using System.Security.Claims;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalAPI.Models;

namespace RentalAPI.Controllers;

[Route("api/[controller]")]
[ApiController]
[Authorize]
public class NotificationController : ControllerBase
{
    private readonly AppDbContext _context;

    public NotificationController(AppDbContext context)
    {
        _context = context;
    }

    private int GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (int.TryParse(claim, out int userId))
        {
            return userId;
        }
        throw new System.UnauthorizedAccessException("User ID claim missing from token.");
    }

    [HttpGet]
    public async Task<IActionResult> GetMyNotifications()
    {
        var userId = GetCurrentUserId();
        var notifications = await _context.Notifications
            .AsNoTracking()
            .Where(n => n.UserId == userId)
            .OrderByDescending(n => n.CreatedDate)
            .Take(100)
            .Select(n => new
            {
                n.Id,
                n.UserId,
                n.ResidentId,
                n.Title,
                n.Message,
                n.IsRead,
                CreatedDate = DateTime.SpecifyKind(n.CreatedDate, DateTimeKind.Utc)
            })
            .ToListAsync();

        return Ok(notifications);
    }

    [HttpGet("unread-count")]
    public async Task<IActionResult> GetUnreadCount()
    {
        var userId = GetCurrentUserId();
        var unreadCount = await _context.Notifications
            .AsNoTracking()
            .CountAsync(n => n.UserId == userId && !n.IsRead);

        return Ok(new { unreadCount });
    }

    [HttpPost("{id:int}/read")]
    public async Task<IActionResult> MarkAsRead(int id)
    {
        var userId = GetCurrentUserId();
        var notification = await _context.Notifications
            .FirstOrDefaultAsync(n => n.Id == id && n.UserId == userId);

        if (notification != null)
        {
            notification.IsRead = true;
            await _context.SaveChangesAsync();
        }

        return Ok(new { success = true });
    }

    [HttpPost("read-all")]
    public async Task<IActionResult> MarkAllAsRead()
    {
        var userId = GetCurrentUserId();
        var unread = await _context.Notifications
            .Where(n => n.UserId == userId && !n.IsRead)
            .ToListAsync();

        foreach (var n in unread)
        {
            n.IsRead = true;
        }

        await _context.SaveChangesAsync();
        return Ok(new { success = true });
    }

    [HttpPost("device-token")]
    public async Task<IActionResult> RegisterDeviceToken([FromBody] DeviceTokenDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto?.Token))
        {
            return BadRequest(new { message = "Device token is required." });
        }

        var userId = GetCurrentUserId();
        var trimmedToken = dto.Token.Trim();
        var platform = string.IsNullOrWhiteSpace(dto.Platform)
            ? "android"
            : dto.Platform.Trim().ToLowerInvariant();
        var now = DateTime.UtcNow;

        var existing = await _context.DeviceTokens
            .FirstOrDefaultAsync(t => t.Token == trimmedToken);

        if (existing != null)
        {
            existing.UserId = userId;
            existing.Platform = platform;
            existing.IsActive = true;
            existing.UpdatedDate = now;
        }
        else
        {
            await _context.DeviceTokens.AddAsync(new DeviceToken
            {
                UserId = userId,
                Token = trimmedToken,
                Platform = platform,
                IsActive = true,
                CreatedDate = now,
                UpdatedDate = now
            });
        }

        await _context.SaveChangesAsync();
        return Ok(new { success = true, message = "Device token registered." });
    }

    [HttpDelete("device-token")]
    public async Task<IActionResult> RemoveDeviceToken(
        [FromQuery] string? token,
        [FromBody] RemoveDeviceTokenDto? dto)
    {
        var rawToken = !string.IsNullOrWhiteSpace(token) ? token : dto?.Token;
        if (string.IsNullOrWhiteSpace(rawToken))
        {
            return BadRequest(new { message = "Device token is required." });
        }

        var userId = GetCurrentUserId();
        var trimmedToken = rawToken.Trim();

        var existing = await _context.DeviceTokens
            .FirstOrDefaultAsync(t => t.Token == trimmedToken && t.UserId == userId);

        if (existing != null)
        {
            existing.IsActive = false;
            existing.UpdatedDate = DateTime.UtcNow;
            await _context.SaveChangesAsync();
        }

        return Ok(new { success = true });
    }
}

public class DeviceTokenDto
{
    public string Token { get; set; } = string.Empty;
    public string? Platform { get; set; }
}

public class RemoveDeviceTokenDto
{
    public string Token { get; set; } = string.Empty;
}
