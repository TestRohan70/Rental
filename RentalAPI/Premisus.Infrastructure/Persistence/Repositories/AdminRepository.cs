using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core persistence repository for resident approvals, gate security staff lookups, and admin mapping persistence.
/// </summary>
public class AdminRepository : IAdminRepository
{
    private readonly AppDbContext _context;
    private readonly ILogger<AdminRepository> _logger;

    public AdminRepository(AppDbContext context, ILogger<AdminRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public async Task<List<PendingResidentDto>> GetPendingResidents(int societyId)
    {
        var items = await _context.Residents
            .Where(r => r.Status == "Pending" &&
                (r.User == null || r.User.IsActive) &&
                r.FlatMappings.Any(fm =>
                    fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId))
            .Select(r => new PendingResidentDto
            {
                Id = r.Id,
                UserId = r.UserId,
                Name = r.Name,
                Role = r.User.RoleNavigation.Name,
                Wing = r.FlatMappings
                    .Where(fm => fm.SocietyWingFlatConfig.SocietyId == societyId)
                    .Select(fm => fm.SocietyWingFlatConfig.Wing.Name)
                    .FirstOrDefault(),
                flatNo = r.FlatMappings
                    .Where(fm => fm.SocietyWingFlatConfig.SocietyId == societyId)
                    .Select(fm => fm.SocietyWingFlatConfig.FlatNumber)
                    .FirstOrDefault(),
                CreatedDate = r.CreatedDate,
                Status = r.Status
            })
            .ToListAsync();

        foreach (var item in items)
        {
            item.CreatedDate = UtcDateTime.SpecifyUtc(item.CreatedDate);
        }

        return items;
    }

    public async Task<List<PendingResidentDto>> GetApprovedResidents(int societyId)
    {
        var items = await _context.Residents
            .Where(r => r.Status == "Approved" &&
                (r.User == null || r.User.IsActive) &&
                r.FlatMappings.Any(fm =>
                    fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId))
            .Select(r => new PendingResidentDto
            {
                Id = r.Id,
                UserId = r.UserId,
                Name = r.Name,
                Role = r.User.RoleNavigation.Name,
                Wing = r.FlatMappings
                    .Where(fm => fm.SocietyWingFlatConfig.SocietyId == societyId)
                    .Select(fm => fm.SocietyWingFlatConfig.Wing.Name)
                    .FirstOrDefault(),
                flatNo = r.FlatMappings
                    .Where(fm => fm.SocietyWingFlatConfig.SocietyId == societyId)
                    .Select(fm => fm.SocietyWingFlatConfig.FlatNumber)
                    .FirstOrDefault(),
                CreatedDate = r.CreatedDate,
                Status = r.Status
            })
            .ToListAsync();

        foreach (var item in items)
        {
            item.CreatedDate = UtcDateTime.SpecifyUtc(item.CreatedDate);
        }

        return items;
    }

    public Task<Resident?> GetResidentForStatusUpdateAsync(
        int residentId,
        int societyId,
        CancellationToken cancellationToken = default)
    {
        return _context.Residents
            .Include(r => r.User)
            .Include(r => r.FlatMappings)
                .ThenInclude(fm => fm.SocietyWingFlatConfig)
            .Where(x => x.Id == residentId &&
                x.Status != "Inactive" &&
                (x.User == null || x.User.IsActive) &&
                x.FlatMappings.Any(fm =>
                    fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<List<SysmUser>> GetGateSecurityStaff(int adminUserId)
    {
        var admin = await _context.SysmUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == adminUserId && u.IsActive);

        if (admin == null)
        {
            return new List<SysmUser>();
        }

        var societyId = await _context.PmAdminAccounts
            .AsNoTracking()
            .Where(a => a.IsActive &&
                ((admin.AdminID.HasValue && a.ID == admin.AdminID.Value) ||
                 (admin.Email != null && a.Email.ToLower() == admin.Email.ToLower())))
            .Select(a => a.SocietyID)
            .FirstOrDefaultAsync();

        if (societyId == 0)
        {
            return new List<SysmUser>();
        }

        return await _context.SocietySecurityMappings
            .AsNoTracking()
            .Include(m => m.User)
                .ThenInclude(u => u.RoleNavigation)
            .Where(m =>
                m.SocietyID == societyId &&
                m.IsActive &&
                m.User != null &&
                m.User.IsActive &&
                m.User.RoleNavigation != null &&
                m.User.RoleNavigation.Code == AppRoles.Security)
            .Select(m => m.User!)
            .ToListAsync();
    }

    public Task<int?> GetActiveAdminAccountIdByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
        _context.PmAdminAccounts
            .Where(a => a.IsActive &&
                        (a.Username == username || a.Email == username))
            .Select(a => (int?)a.ID)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<int?> GetActiveAdminSocietyIdByAccountIdAsync(int adminAccountId, CancellationToken cancellationToken = default) =>
        _context.PmAdminAccounts
            .AsNoTracking()
            .Where(a => a.ID == adminAccountId && a.IsActive)
            .Select(a => (int?)a.SocietyID)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<bool> SocietyExistsAsync(int societyId, CancellationToken cancellationToken = default) =>
        _context.PmAccounts.AnyAsync(s => s.ID == societyId, cancellationToken);

    public async Task<bool> SocietyHasActiveSocietyAdminAsync(int societyId, CancellationToken cancellationToken = default)
    {
        var hasCanonicalAdmin = await _context.PmAdminAccounts
            .AsNoTracking()
            .AnyAsync(a => a.SocietyID == societyId && a.IsActive, cancellationToken);

        if (hasCanonicalAdmin)
        {
            return true;
        }

        return await _context.SocietyUserMappings
            .Include(m => m.User)
                .ThenInclude(u => u.RoleNavigation)
            .AnyAsync(m =>
                m.SocietyId == societyId &&
                m.IsActive &&
                m.User != null &&
                m.User.IsActive &&
                m.User.RoleNavigation != null &&
                m.User.RoleNavigation.Code == AppRoles.SocietyAdmin,
                cancellationToken);
    }

    public Task<bool> UserExistsByEmailOrUserNameAsync(string email, string userName, CancellationToken cancellationToken = default) =>
        _context.SysmUsers.AnyAsync(u =>
            u.Email == email ||
            (u.UserName != null && u.UserName == userName),
            cancellationToken);

    public Task<int?> GetRoleIdByCodeAsync(string roleCode, CancellationToken cancellationToken = default) =>
        _context.Roles
            .AsNoTracking()
            .Where(r => r.Code == roleCode)
            .Select(r => (int?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public Task AddUserAsync(SysmUser user, CancellationToken cancellationToken = default) =>
        _context.SysmUsers.AddAsync(user, cancellationToken).AsTask();

    public Task AddSocietySecurityMappingAsync(SocietySecurityMapping mapping, CancellationToken cancellationToken = default) =>
        _context.SocietySecurityMappings.AddAsync(mapping, cancellationToken).AsTask();

    public async Task AddAndSaveSocietyUserMappingAsync(SocietyUserMapping mapping, CancellationToken cancellationToken = default)
    {
        try
        {
            await _context.SocietyUserMappings.AddAsync(mapping, cancellationToken);
            await _context.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex)
        {
            _logger.LogWarning(ex, "Unique constraint collision creating SocietyUserMapping for SocietyId {SocietyId}", mapping.SocietyId);
            if (ex.InnerException?.Message.Contains("SocietyUserMapping", StringComparison.OrdinalIgnoreCase) == true ||
                ex.InnerException?.Message.Contains("IX_", StringComparison.OrdinalIgnoreCase) == true ||
                ex.InnerException?.Message.Contains("UX_", StringComparison.OrdinalIgnoreCase) == true ||
                ex.InnerException?.Message.Contains("UQ_", StringComparison.OrdinalIgnoreCase) == true ||
                ex.InnerException?.Message.Contains("UNIQUE", StringComparison.OrdinalIgnoreCase) == true)
            {
                throw new InvalidOperationException("This society already has an assigned Society Admin.", ex);
            }

            throw;
        }
    }
}
