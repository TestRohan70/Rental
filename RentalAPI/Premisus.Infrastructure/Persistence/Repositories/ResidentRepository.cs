using Microsoft.EntityFrameworkCore;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using System.Collections.Generic;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core persistence repository for resident data and scoped resident queries.
/// </summary>
public class ResidentRepository : IResidentRepository
{
    private readonly AppDbContext _context;

    public ResidentRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<List<ResidentResponseDto>> GetAllScopedAsync(int? societyId, int? onlyResidentUserId = null)
    {
        var query = BuildScopedQuery(societyId, onlyResidentUserId);
        var residents = await query.OrderByDescending(r => r.CreatedDate).ToListAsync();
        return residents.Select(MapToDto).ToList();
    }

    public async Task<ResidentResponseDto?> GetByIdScopedAsync(int id, int? societyId, int? onlyResidentUserId = null)
    {
        var resident = await BuildScopedQuery(societyId, onlyResidentUserId)
            .FirstOrDefaultAsync(r => r.Id == id);
        return resident == null ? null : MapToDto(resident);
    }

    public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default) =>
        _context.SysmUsers.AnyAsync(x => x.Email == email, cancellationToken);

    public Task<int?> GetRoleIdByCodeAsync(string roleCode, CancellationToken cancellationToken = default) =>
        _context.Roles
            .AsNoTracking()
            .Where(r => r.Code == roleCode)
            .Select(r => (int?)r.Id)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<int?> ResolveSocietyAdminSocietyIdAsync(int adminUserId, CancellationToken cancellationToken = default)
    {
        var adminUser = await _context.SysmUsers
            .Include(u => u.RoleNavigation)
            .FirstOrDefaultAsync(u => u.Id == adminUserId && u.IsActive, cancellationToken);

        if (adminUser is null)
        {
            return null;
        }

        return await _context.PmAdminAccounts
            .AsNoTracking()
            .Where(a => a.IsActive &&
                ((adminUser.AdminID.HasValue && a.ID == adminUser.AdminID.Value) ||
                 (adminUser.Email != null && a.Email.ToLower() == adminUser.Email.ToLower())))
            .Select(a => (int?)a.SocietyID)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public Task<FlatConfigSummary?> GetActiveFlatConfigSummaryAsync(int configId, CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(c =>
                c.Id == configId &&
                c.IsActive &&
                c.Society != null &&
                c.Society.IsActive &&
                c.Wing != null &&
                c.Wing.IsActive &&
                c.Floor != null &&
                c.Floor.IsActive)
            .Select(c => new FlatConfigSummary(c.Id, c.SocietyId, c.WingId, c.FloorId, c.FlatID))
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> HasApprovedPrimaryForUpdateAsync(
        int societyId, int configId, CancellationToken cancellationToken = default)
    {
        await LockFlatConfigForUpdateAsync(societyId, configId, cancellationToken);

        return await _context.ResidentFlatMappings.AnyAsync(m =>
            m.SocietyWingFlatConfigId == configId && m.IsPrimary && m.IsActive &&
            m.Resident.Status != null && m.Resident.Status.ToUpper() == "APPROVED" &&
            (m.Resident.User == null || m.Resident.User.IsActive), cancellationToken);
    }

    public async Task LockFlatConfigForUpdateAsync(
        int societyId, int configId, CancellationToken cancellationToken = default)
    {
        // Serialize competing approvals and succession on the flat, including when no primary exists yet.
        if (_context.Database.IsRelational())
        {
            if (_context.Database.CurrentTransaction is null)
                throw new InvalidOperationException("Flat primary operations require an active transaction.");

            FormattableString select;
            if (_context.Database.IsNpgsql())
                select = $"""SELECT "ID" FROM "pmSocietyWingFlatConfig" WHERE "ID" = {configId} AND "SocietyID" = {societyId} AND "IsActive" FOR UPDATE""";
            else if (_context.Database.IsSqlServer())
                select = $"""SELECT [ID] FROM [pmSocietyWingFlatConfig] WITH (UPDLOCK,HOLDLOCK) WHERE [ID] = {configId} AND [SocietyID] = {societyId} AND [IsActive] = 1""";
            else
                throw new NotSupportedException("Primary selection needs a supported locking provider.");

            var locked = await _context.Database.SqlQuery<int>(select).ToListAsync(cancellationToken);
            if (locked.Count != 1)
                throw new InvalidOperationException("Selected flat configuration is invalid or inactive.");
        }
        else if (!await _context.PmSocietyWingFlatConfigs.AnyAsync(c =>
                     c.Id == configId && c.SocietyId == societyId && c.IsActive, cancellationToken))
        {
            throw new InvalidOperationException("Selected flat configuration is invalid or inactive.");
        }
    }

    public Task<List<ResidentFlatMapping>> GetActiveApprovedFlatPeersForUpdateAsync(
        int societyId,
        int configId,
        int? excludeResidentId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.ResidentFlatMappings
            .Include(m => m.Resident)
                .ThenInclude(r => r.User)
            .Where(m =>
                m.SocietyWingFlatConfigId == configId &&
                m.IsActive &&
                m.SocietyWingFlatConfig.SocietyId == societyId &&
                m.SocietyWingFlatConfig.IsActive &&
                m.Resident != null &&
                m.Resident.Status != null &&
                m.Resident.Status.ToUpper() == "APPROVED" &&
                (m.Resident.User == null || m.Resident.User.IsActive));

        if (excludeResidentId.HasValue)
        {
            query = query.Where(m => m.ResidentId != excludeResidentId.Value);
        }

        return query.ToListAsync(cancellationToken);
    }

    public Task AddUserAsync(SysmUser user, CancellationToken cancellationToken = default) =>
        _context.SysmUsers.AddAsync(user, cancellationToken).AsTask();

    public Task AddResidentAsync(Resident resident, CancellationToken cancellationToken = default) =>
        _context.Residents.AddAsync(resident, cancellationToken).AsTask();

    public Task AddResidentFlatMappingAsync(ResidentFlatMapping mapping, CancellationToken cancellationToken = default) =>
        _context.ResidentFlatMappings.AddAsync(mapping, cancellationToken).AsTask();

    public Task<Resident?> GetResidentForUpdateScopedAsync(
        int id,
        int? societyId,
        int? onlyResidentUserId = null,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Residents
            .Include(r => r.User)
            .Include(r => r.FlatMappings)
                .ThenInclude(fm => fm.SocietyWingFlatConfig)
            .Where(r => r.Id == id &&
                r.Status != "Inactive" &&
                (r.User == null || r.User.IsActive));

        if (onlyResidentUserId.HasValue)
        {
            query = query.Where(r => r.UserId == onlyResidentUserId.Value);
        }
        else if (societyId.HasValue)
        {
            query = query.Where(r => r.FlatMappings.Any(fm =>
                fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId.Value));
        }

        return query.FirstOrDefaultAsync(cancellationToken);
    }

    public Task<Resident?> GetResidentForDeleteScopedAsync(
        int id,
        int? societyId,
        CancellationToken cancellationToken = default)
    {
        var query = _context.Residents
            .Include(r => r.User)
            .Include(r => r.FlatMappings)
                .ThenInclude(fm => fm.SocietyWingFlatConfig)
            .Where(r => r.Id == id &&
                r.Status != "Inactive" &&
                (r.User == null || r.User.IsActive));

        if (societyId.HasValue)
        {
            query = query.Where(r => r.FlatMappings.Any(fm =>
                fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId.Value));
        }

        return query.FirstOrDefaultAsync(cancellationToken);
    }

    private IQueryable<Resident> BuildScopedQuery(int? societyId, int? onlyResidentUserId)
    {
        var query = _context.Residents
            .AsNoTracking()
            .Include(r => r.User)
            .Include(r => r.FlatMappings)
                .ThenInclude(fm => fm.SocietyWingFlatConfig)
            .Where(r => r.Status != "Inactive" &&
                (r.User == null || r.User.IsActive));

        if (onlyResidentUserId.HasValue)
        {
            query = query.Where(r => r.UserId == onlyResidentUserId.Value);
        }
        else if (societyId.HasValue)
        {
            query = query.Where(r => r.FlatMappings.Any(fm =>
                fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId.Value));
        }

        return query;
    }

    private static ResidentResponseDto MapToDto(Resident r)
    {
        var primaryMapping = r.FlatMappings.FirstOrDefault(m => m.IsActive && m.IsPrimary)
                             ?? r.FlatMappings.FirstOrDefault(m => m.IsActive);

        return new ResidentResponseDto
        {
            Id = r.Id,
            UserId = r.UserId,
            Name = r.Name,
            Address = r.Address,
            Parking = r.Parking,
            NoofParking = r.NoofParking,
            Status = r.Status,
            ApprovedBy = r.ApprovedBy,
            CreatedDate = UtcDateTime.SpecifyUtc(r.CreatedDate),
            UpdatedDate = UtcDateTime.SpecifyUtc(r.UpdatedDate),
            UserName = r.User?.UserName,
            Email = r.User?.Email,
            SocietyId = primaryMapping?.SocietyWingFlatConfig?.SocietyId
        };
    }
}
