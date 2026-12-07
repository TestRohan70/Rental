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
using Premisus.Domain.Exceptions;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Identity;

public sealed class TenantContext : ITenantContext
{
    private readonly ICurrentUser _currentUser;
    private readonly AppDbContext _context;

    public TenantContext(ICurrentUser currentUser, AppDbContext context)
    {
        _currentUser = currentUser;
        _context = context;
    }

    public async Task<TenantResolution> ResolveAsync(CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetRequiredUserId();

        var user = await _context.SysmUsers
            .AsNoTracking()
            .Include(u => u.RoleNavigation)
            .FirstOrDefaultAsync(u => u.Id == userId && u.IsActive, cancellationToken);

        if (user == null)
        {
            throw new UnauthorizedAccessException("Authenticated user account is missing or inactive.");
        }

        var roleCode = (user.RoleNavigation?.Code ?? user.Role ?? string.Empty).Trim().ToUpperInvariant();

        if (roleCode == AppRoles.SuperAdmin)
        {
            return new TenantResolution(true, null, roleCode, user.Id);
        }

        if (roleCode == AppRoles.SocietyAdmin)
        {
            var adminAccount = await _context.PmAdminAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.IsActive &&
                    ((user.AdminID.HasValue && a.ID == user.AdminID.Value) ||
                     (user.Email != null && a.Email.ToLower() == user.Email.ToLower())), cancellationToken);

            if (adminAccount == null)
            {
                throw new ForbiddenDomainException("SocietyAdmin is not associated with an active society.");
            }

            return new TenantResolution(false, adminAccount.SocietyID, roleCode, user.Id);
        }

        if (roleCode == AppRoles.Security)
        {
            var securityMapping = await _context.SocietySecurityMappings
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.UserID == user.Id && m.IsActive, cancellationToken);

            if (securityMapping == null)
            {
                throw new ForbiddenDomainException("Security user is not associated with an active society.");
            }

            return new TenantResolution(false, securityMapping.SocietyID, roleCode, user.Id);
        }

        if (roleCode == AppRoles.Resident)
        {
            var resident = await _context.Residents
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.UserId == user.Id, cancellationToken);

            if (resident == null || !string.Equals(resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
            {
                throw new ForbiddenDomainException("Resident account is not approved.");
            }

            var societyIds = await _context.ResidentFlatMappings
                .AsNoTracking()
                .Where(m => m.ResidentId == resident.Id && m.IsActive)
                .Select(m => m.SocietyWingFlatConfig.SocietyId)
                .Distinct()
                .ToListAsync(cancellationToken);

            if (societyIds.Count != 1)
            {
                throw new ForbiddenDomainException("Unable to uniquely resolve resident's active society.");
            }

            return new TenantResolution(false, societyIds[0], roleCode, user.Id);
        }

        throw new ForbiddenDomainException("User role is not authorized for tenant resolution.");
    }

    public async Task<int> GetRequiredSocietyIdAsync(CancellationToken cancellationToken = default)
    {
        var resolution = await ResolveAsync(cancellationToken);
        if (!resolution.SocietyId.HasValue || resolution.SocietyId.Value <= 0)
        {
            throw new ForbiddenDomainException("A valid society context is required for this operation.");
        }

        return resolution.SocietyId.Value;
    }
}
