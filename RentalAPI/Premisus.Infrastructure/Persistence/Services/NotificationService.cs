using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Microsoft.EntityFrameworkCore;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Microsoft.Extensions.Logging;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Services
{
    public class NotificationService : INotificationService
    {
        private readonly AppDbContext _context;
        private readonly ILogger<NotificationService> _logger;
        private readonly INotificationRealtimePublisher _realtimePublisher;

        public NotificationService(
            AppDbContext context,
            ILogger<NotificationService> logger,
            INotificationRealtimePublisher realtimePublisher)
        {
            _context = context;
            _logger = logger;
            _realtimePublisher = realtimePublisher;
        }

        public async Task CreateResidentRegistrationNotification(Resident resident)
        {
            var societyIds = await _context.ResidentFlatMappings
                .Where(m => m.ResidentId == resident.Id && m.IsActive &&
                    m.SocietyWingFlatConfig.IsActive && m.SocietyWingFlatConfig.Society.IsActive)
                .Select(m => m.SocietyWingFlatConfig.SocietyId)
                .Distinct().Take(2).ToListAsync();

            if (societyIds.Count != 1 || societyIds[0] <= 0)
            {
                _logger.LogWarning("Registration notification skipped: {Reason} active society",
                    societyIds.Count == 0 ? "missing" : "ambiguous or invalid");
                return;
            }

            var societyId = societyIds[0];
            // AdminID is the provisioned account FK. General membership alone does not grant admin access.
            var admins = await _context.SysmUsers
                .Where(u => u.IsActive && u.RoleNavigation != null && u.RoleNavigation.IsActive &&
                    (u.RoleNavigation.Code == AppRoles.SuperAdmin ||
                     (u.RoleNavigation.Code == AppRoles.SocietyAdmin &&
                      _context.PmAdminAccounts.Any(account => account.ID == u.AdminID &&
                          account.IsActive && account.SocietyID == societyId))))
                .Select(u => u.Id)
                .Distinct()
                .ToListAsync();

            if (!admins.Any())
            {
                return;
            }

            var notifications = admins.Select(admin => new Notification
            {
                UserId = admin,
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

        private static string WingLabel(string? wing) =>
            wing?.StartsWith("Wing ", StringComparison.OrdinalIgnoreCase) == true ? wing : $"Wing {wing}";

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
                Message = $"Visitor {request.VisitorName} is waiting for your approval at the gate for {WingLabel(request.Wing)}, Flat {flatDisplay}.{purposePart}",
                IsRead = false,
                CreatedDate = DateTime.UtcNow
            };

            await _context.Notifications.AddAsync(notification);
            await _context.SaveChangesAsync();
            await PushToUserAsync(notification);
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
                Message = $"Resident approved visitor {request.VisitorName} for {WingLabel(request.Wing)}, Flat {flatDisplay}. Ready for gate check-in.",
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
                Message = $"Resident rejected the visitor request for {request.VisitorName} ({WingLabel(request.Wing)}, Flat {flatDisplay}).",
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

        private async Task PushToUserAsync(Notification notification)
        {
            try
            {
                await _realtimePublisher.PublishToUserAsync(
                    notification.UserId,
                    new NotificationItemDto(
                        notification.Id,
                        notification.UserId,
                        notification.ResidentId,
                        notification.Title,
                        notification.Message,
                        notification.IsRead,
                        UtcDateTime.SpecifyUtc(notification.CreatedDate)));
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "SignalR push failed for UserId {UserId}", notification.UserId);
            }
        }
    }
}
