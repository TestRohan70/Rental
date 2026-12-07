using Microsoft.EntityFrameworkCore;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Domain.Entities;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

public sealed class AuthUserRepository : IAuthUserRepository
{
    private readonly AppDbContext _context;

    public AuthUserRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<SysmUser?> FindUserByUserNameOrEmailAsync(
        string userNameOrEmail,
        CancellationToken cancellationToken = default)
    {
        var normalized = userNameOrEmail.Trim().ToLower();

        return await _context.SysmUsers
            .AsNoTracking()
            .Include(u => u.RoleNavigation)
            .Include(u => u.Resident)
            .FirstOrDefaultAsync(u =>
                (u.UserName != null && u.UserName.ToLower() == normalized) ||
                (u.Email != null && u.Email.ToLower() == normalized),
                cancellationToken);
    }

    public async Task<PmAdminAccount?> FindActiveSocietyAdminAccountAsync(
        int? adminId,
        string? email,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = email?.ToLower();

        return await _context.PmAdminAccounts
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.IsActive &&
                ((adminId.HasValue && p.ID == adminId.Value) ||
                 (normalizedEmail != null && p.Email.ToLower() == normalizedEmail)),
                cancellationToken);
    }

    public async Task<int?> GetActiveSecuritySocietyIdAsync(
        int userId,
        CancellationToken cancellationToken = default)
    {
        return await _context.SocietySecurityMappings
            .AsNoTracking()
            .Where(m => m.UserID == userId && m.IsActive)
            .Select(m => (int?)m.SocietyID)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<int?> GetPrimaryActiveResidentSocietyIdAsync(
        int residentId,
        CancellationToken cancellationToken = default)
    {
        return await _context.ResidentFlatMappings
            .AsNoTracking()
            .Where(m => m.ResidentId == residentId && m.IsActive)
            .OrderByDescending(m => m.IsPrimary)
            .Select(m => (int?)m.SocietyWingFlatConfig.SocietyId)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<bool> UpgradePasswordHashIfUnchangedAsync(
        int userId,
        string expectedPreviousPassword,
        string newPasswordHash,
        DateTime updatedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var user = await _context.SysmUsers
            .FirstOrDefaultAsync(u => u.Id == userId && u.Password == expectedPreviousPassword, cancellationToken);

        if (user is null)
        {
            return false;
        }

        user.Password = newPasswordHash;
        user.UpdatedDate = updatedAtUtc;
        await _context.SaveChangesAsync(cancellationToken);
        return true;
    }
}
