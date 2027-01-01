using Microsoft.EntityFrameworkCore;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

/// <summary>
/// Read-only EF Core implementation for public society structure lookups.
/// Filters inactive societies, wings, floors, and flat configurations cleanly.
/// </summary>
public sealed class PublicSocietyQueryRepository : IPublicSocietyQueryRepository
{
    private readonly AppDbContext _context;

    public PublicSocietyQueryRepository(AppDbContext context)
    {
        _context = context;
    }

    public async Task<PublicSocietyLookupDto?> LookupSocietyAsync(
        string trimmedCode,
        CancellationToken cancellationToken = default)
    {
        return await _context.PmAccounts
            .AsNoTracking()
            .Where(s => s.IsActive && s.Code == trimmedCode)
            .Select(s => new PublicSocietyLookupDto(s.ID, s.Code, s.SocName))
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PublicWingDto>> GetWingsForSocietyAsync(
        int societyId,
        CancellationToken cancellationToken = default)
    {
        return await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(c =>
                c.SocietyId == societyId &&
                c.IsActive &&
                c.Society != null &&
                c.Society.IsActive &&
                c.Wing != null &&
                c.Wing.IsActive)
            .Select(c => c.Wing!)
            .Distinct()
            .OrderBy(w => w.Name)
            .Select(w => new PublicWingDto(w.Id, w.Code, w.Name))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PublicFloorDto>> GetFloorsForWingAsync(
        int societyId,
        int wingId,
        CancellationToken cancellationToken = default)
    {
        return await _context.FloorMasters
            .AsNoTracking()
            .Where(c =>
                c.SocietyID == societyId &&
                c.WingID == wingId &&
                c.IsActive &&
                _context.PmAccounts.Any(s => s.ID == societyId && s.IsActive) &&
                _context.WingMasters.Any(w => w.Id == wingId && w.SocietyID == societyId && w.IsActive))
            .Select(c => new PublicFloorDto(c.Id, c.Name, c.SocietyID ?? societyId))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<PublicFlatConfigDto>> GetFlatsForFloorAsync(
        int societyId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default)
    {
        return await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(c =>
                c.SocietyId == societyId &&
                c.WingId == wingId &&
                c.FloorId == floorId &&
                c.IsActive &&
                c.Society != null &&
                c.Society.IsActive &&
                c.Wing != null &&
                c.Wing.IsActive &&
                c.Floor != null &&
                c.Floor.IsActive)
            .OrderBy(c => c.Floor != null ? c.Floor.Name : string.Empty)
            .Select(c => new PublicFlatConfigDto(
                c.Id,
                c.Id,
                c.FlatTypeId,
                c.FlatNumber,
                c.FlatType != null ? (c.FlatType.Type ?? string.Empty) : string.Empty,
                c.FloorId,
                c.Floor != null ? (c.Floor.Name ?? string.Empty) : string.Empty,
                c.WingId,
                c.Wing != null ? (c.Wing.Name ?? string.Empty) : string.Empty))
            .ToListAsync(cancellationToken);
    }
}
