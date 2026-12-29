using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using RentalAPI.Constants;
using RentalAPI.Hubs;
using RentalAPI.Models;
using RentalAPI.Services.IServices;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace RentalAPI.Services
{
    public class NotificationService : INotificationService
    {
        private readonly AppDbContext _context;
        private readonly ILogger<NotificationService> _logger;
        private readonly IHubContext<NotificationHub> _hubContext;
        private readonly IFcmPushService _fcmPushService;

        public NotificationService(
            AppDbContext context,
            ILogger<NotificationService> logger,
            IHubContext<NotificationHub> hubContext,
            IFcmPushService fcmPushService)
        {
            _context = context;
            _logger = logger;
            _hubContext = hubContext;
            _fcmPushService = fcmPushService;
        }

        public async Task CreateResidentRegistrationNotification(Resident resident)
        {
            var admins = await _context.SysmUsers
                .Include(u => u.RoleNavigation)
                .Where(x => x.RoleNavigation != null &&
                            (x.RoleNavigation.Code == AppRoles.SuperAdmin || x.RoleNavigation.Code == AppRoles.SocietyAdmin))
                .ToListAsync();

            if (!admins.Any())
            {
                return;
            }

            var notifications = admins.Select(admin => new Notification
            {
                UserId = admin.Id,
                ResidentId = resident.Id,
                Title = "New Resident Request",
                Message = $"{resident.Name} requested approval.",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            }).ToList();

            await _context.Notifications.AddRangeAsync(notifications);
            await _context.SaveChangesAsync();

            foreach (var notification in notifications)
            {
                await PushToUserAsync(notification);
            }
        }

        public async Task CreateUnplannedVisitorNotification(VisitorRequest request)
        {
            var resident = await _context.Residents
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == request.ResidentId);

            if (resident?.UserId == null)
            {
                return;
            }

            var flatDisplay = await ResolveFlatDisplayAsync(request);
            var purposePart = string.IsNullOrWhiteSpace(request.Purpose) ? string.Empty : $" Purpose: {request.Purpose}.";

            var notification = new Notification
            {
                UserId = resident.UserId.Value,
                ResidentId = resident.Id,
                Title = "New Visitor Request",
                Message = $"Visitor {request.VisitorName} is waiting for your approval at the gate for Wing {request.Wing}, Flat {flatDisplay}.{purposePart}",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            };

            await _context.Notifications.AddAsync(notification);
            await _context.SaveChangesAsync();

            await PushToUserAsync(notification, new Dictionary<string, string>
            {
                ["type"] = "visitor_approval",
                ["visitorRequestId"] = request.Id.ToString(),
                ["visitorName"] = request.VisitorName ?? string.Empty,
                ["wing"] = request.Wing ?? string.Empty,
                ["flatNumber"] = flatDisplay,
                ["purpose"] = request.Purpose ?? string.Empty
            });
        }

        public async Task CreateUnplannedVisitorApprovedNotification(VisitorRequest request)
        {
            if (!request.SecurityUserId.HasValue)
            {
                return;
            }

            var flatDisplay = await ResolveFlatDisplayAsync(request);

            var notification = new Notification
            {
                UserId = request.SecurityUserId.Value,
                ResidentId = request.ResidentId,
                Title = "Visitor Request Approved",
                Message = $"Resident approved visitor {request.VisitorName} for Wing {request.Wing}, Flat {flatDisplay}. Ready for gate check-in.",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            };

            await _context.Notifications.AddAsync(notification);
            await _context.SaveChangesAsync();
            await PushToUserAsync(notification);
        }

        public async Task CreateUnplannedVisitorRejectedNotification(VisitorRequest request)
        {
            if (!request.SecurityUserId.HasValue)
            {
                return;
            }

            var flatDisplay = await ResolveFlatDisplayAsync(request);

            var notification = new Notification
            {
                UserId = request.SecurityUserId.Value,
                ResidentId = request.ResidentId,
                Title = "Visitor Request Rejected",
                Message = $"Resident rejected the visitor request for {request.VisitorName} (Wing {request.Wing}, Flat {flatDisplay}).",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            };

            await _context.Notifications.AddAsync(notification);
            await _context.SaveChangesAsync();
            await PushToUserAsync(notification);
        }

        public async Task CreatePlannedVisitorCreatedNotification(VisitorRequest request)
        {
            await Task.CompletedTask;
        }

        public async Task CreateVisitorCheckedInNotification(VisitorRequest request)
        {
            var resident = await _context.Residents
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == request.ResidentId);

            if (resident?.UserId == null)
            {
                return;
            }

            var notification = new Notification
            {
                UserId = resident.UserId.Value,
                ResidentId = resident.Id,
                Title = "Visitor Checked In",
                Message = $"Visitor {request.VisitorName} has checked in at the gate.",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            };

            await _context.Notifications.AddAsync(notification);
            await _context.SaveChangesAsync();
            await PushToUserAsync(notification);
        }

        public async Task CreateVisitorCheckedOutNotification(VisitorRequest request)
        {
            var resident = await _context.Residents
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == request.ResidentId);

            if (resident?.UserId == null)
            {
                return;
            }

            var notification = new Notification
            {
                UserId = resident.UserId.Value,
                ResidentId = resident.Id,
                Title = "Visitor Checked Out",
                Message = $"Visitor {request.VisitorName} has checked out.",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            };

            await _context.Notifications.AddAsync(notification);
            await _context.SaveChangesAsync();
            await PushToUserAsync(notification);
        }

        private async Task<string> ResolveFlatDisplayAsync(VisitorRequest request)
        {
            if (!string.IsNullOrWhiteSpace(request.SocietyWingFlatConfig?.FlatNumber))
            {
                return request.SocietyWingFlatConfig.FlatNumber;
            }

            if (request.SocietyWingFlatConfigId.HasValue)
            {
                var flatNum = await _context.PmSocietyWingFlatConfigs
                    .AsNoTracking()
                    .Where(c => c.Id == request.SocietyWingFlatConfigId.Value)
                    .Select(c => c.FlatNumber)
                    .FirstOrDefaultAsync();

                if (!string.IsNullOrWhiteSpace(flatNum))
                {
                    return flatNum;
                }
            }

            return request.FlatNo is > 0 ? request.FlatNo.Value.ToString() : "-";
        }

        private async Task PushToUserAsync(
            Notification notification,
            Dictionary<string, string>? extraData = null)
        {
            try
            {
                await _hubContext.Clients
                    .User(notification.UserId.ToString())
                    .SendAsync("NotificationReceived", new
                    {
                        notification.Id,
                        notification.UserId,
                        notification.ResidentId,
                        notification.Title,
                        notification.Message,
                        notification.IsRead,
                        CreatedDate = DateTime.SpecifyKind(notification.CreatedDate, DateTimeKind.Utc)
                    });
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SignalR push failed for UserId {UserId}", notification.UserId);
            }

            try
            {
                var data = new Dictionary<string, string>
                {
                    ["notificationId"] = notification.Id.ToString(),
                    ["residentId"] = notification.ResidentId?.ToString() ?? string.Empty,
                    ["title"] = notification.Title,
                    ["body"] = notification.Message,
                    ["route"] = "/notifications"
                };

                if (extraData != null)
                {
                    foreach (var kv in extraData)
                    {
                        data[kv.Key] = kv.Value;
                    }
                }

                await _fcmPushService.SendToUserAsync(
                    notification.UserId,
                    notification.Title,
                    notification.Message,
                    data);
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "FCM push failed for UserId {UserId}", notification.UserId);
            }
        }
    }
}
