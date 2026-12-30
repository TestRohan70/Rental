using Microsoft.EntityFrameworkCore;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

public class PmAdminAccountRepository : IPmAdminAccountRepository
{
    private readonly AppDbContext _context;

    public PmAdminAccountRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<bool> SocietyExistsAsync(int societyId) =>
        _context.PmAccounts.AsNoTracking().AnyAsync(s => s.ID == societyId);

    public async Task<bool> HasActiveSocietyAdminAsync(int societyId) =>
        await CountActiveSocietyAdminsAsync(societyId) > 0;

    public async Task<int> CountActiveSocietyAdminsAsync(int societyId)
    {
        var canonicalCount = await _context.PmAdminAccounts
            .AsNoTracking()
            .CountAsync(a => a.SocietyID == societyId && a.IsActive);

        // Preserve read-only legacy SocietyUserMapping fallback count until verified DB audit completes.
        var legacyUnlinkedCount = await _context.SocietyUserMappings
            .AsNoTracking()
            .Where(m =>
                m.SocietyId == societyId &&
                m.IsActive &&
                m.User != null &&
                m.User.IsActive &&
                m.User.AdminID == null &&
                m.User.RoleNavigation != null &&
                m.User.RoleNavigation.Code == AppRoles.SocietyAdmin)
            .Select(m => m.UserId)
            .Distinct()
            .CountAsync();

        return canonicalCount + legacyUnlinkedCount;
    }

    public async Task<bool> EmailExistsAsync(string email)
    {
        var normalized = email.Trim().ToLower();
        return await _context.SysmUsers
                   .AnyAsync(u => u.Email != null && u.Email.ToLower() == normalized) ||
               await _context.PmAdminAccounts
                   .AnyAsync(a => a.Email.ToLower() == normalized);
    }

    public async Task<bool> UsernameExistsAsync(string username)
    {
        var normalized = username.Trim().ToLower();
        return await _context.SysmUsers
                   .AnyAsync(u => u.UserName != null && u.UserName.ToLower() == normalized) ||
               await _context.PmAdminAccounts
                   .AnyAsync(a => a.Username.ToLower() == normalized);
    }

    public async Task<Role?> GetRoleByCodeAsync(string roleCode)
    {
        return await _context.Roles
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Code == roleCode);
    }

    public async Task<PmAdminAccount> AddAccountAsync(PmAdminAccount account)
    {
        _context.PmAdminAccounts.Add(account);
        await _context.SaveChangesAsync();
        return account;
    }

    public async Task AddUserAsync(SysmUser user)
    {
        await _context.SysmUsers.AddAsync(user);
        await _context.SaveChangesAsync();
    }

    public async Task<List<PmAdminAccount>> GetAllAsync()
    {
        return await _context.PmAdminAccounts
            .AsNoTracking()
            .ToListAsync();
    }

    public async Task<List<PmAdminAccount>> GetByIdAsync(int societyId)
    {
        return await _context.PmAdminAccounts
            .AsNoTracking()
            .Where(x => x.SocietyID == societyId)
            .ToListAsync();
    }
}
