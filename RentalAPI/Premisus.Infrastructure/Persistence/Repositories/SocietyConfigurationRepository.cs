using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;

namespace Premisus.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core persistence repository for society configuration masters and wing/floor/flat mappings.
/// </summary>
public class SocietyConfigurationRepository : ISocietyConfigurationRepository
{
    private readonly AppDbContext _context;
    private readonly ILogger<SocietyConfigurationRepository> _logger;

    public SocietyConfigurationRepository(AppDbContext context, ILogger<SocietyConfigurationRepository> logger)
    {
        _context = context;
        _logger = logger;
    }

    public Task<List<FlatCategoryDto>> GetFlatCategoriesAsync(CancellationToken cancellationToken = default) =>
        _context.FlatCategoryMasters.AsNoTracking()
            .Where(category => category.Type != null && category.Type.Trim() != "")
            .OrderBy(category => category.Id)
            .Select(category => new FlatCategoryDto(category.Id, category.Type!))
            .ToListAsync(cancellationToken);

    public async Task<List<SocietyFlatConfigResponseDto>> GetSocietyFlatsAsync(
        int societyId,
        CancellationToken cancellationToken = default)
    {
        return await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(config => config.SocietyId == societyId && config.IsActive)
            .OrderBy(config => config.WingId)
            .ThenBy(config => config.FloorId)
            .ThenBy(config => config.FlatNumber)
            .Select(config => new SocietyFlatConfigResponseDto
            {
                Id = config.Id,
                FlatId = config.FlatID,
                SocietyId = config.SocietyId,
                WingId = config.WingId,
                WingCode = config.Wing.Code,
                WingName = config.Wing.Name,
                FloorId = config.FloorId,
                FloorName = config.Floor.Name,
                FloorNumber = config.Floor.FloorNumber,
                Code = config.FlatNumber ?? string.Empty,
                TypeId = config.FlatTypeId,
                TypeName = config.FlatType != null ? config.FlatType.Type : null,
                IsActive = config.IsActive
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<WingResponseDto>> GetActiveWingsAsync(CancellationToken cancellationToken = default)
    {
        return await _context.WingMasters
            .AsNoTracking()
            .Where(x => x.IsActive)
            .OrderBy(x => x.Name)
            .Select(x => new WingResponseDto
            {
                Id = x.Id,
                Code = x.Code,
                Name = x.Name,
                IsActive = x.IsActive
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<FloorResponseDto>> GetActiveFloorsAsync(
        int societyId,
        int? wingId = null,
        CancellationToken cancellationToken = default)
    {
        var floors = _context.FloorMasters
            .AsNoTracking()
            .Where(floor => floor.IsActive && floor.SocietyID == societyId);

        if (wingId.HasValue)
        {
            var requestedWingId = wingId.Value;
            floors = floors.Where(floor =>
                floor.WingID == requestedWingId &&
                _context.WingMasters.Any(wing =>
                    wing.Id == requestedWingId &&
                    wing.SocietyID == societyId &&
                    wing.IsActive));
        }

        return await floors
            .OrderBy(x => x.FloorNumber)
            .Select(x => new FloorResponseDto
            {
                Id = x.Id,
                SocietyID = x.SocietyID ?? societyId,
                WingID = x.WingID ?? 0,
                Code = x.Code ?? string.Empty,
                Name = x.Name,
                FloorNumber = x.FloorNumber,
                IsActive = x.IsActive,
                FlatCount = _context.PmSocietyWingFlatConfigs.Count(config =>
                    config.SocietyId == societyId &&
                    config.WingId == x.WingID &&
                    config.FloorId == x.Id &&
                    config.IsActive &&
                    config.Floor.IsActive)
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<ResidentFlatConfigResponseDto>> GetActiveFlatConfigurationsAsync(
        int societyId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default)
    {
        return await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(config =>
                config.SocietyId == societyId &&
                config.WingId == wingId &&
                config.FloorId == floorId &&
                config.IsActive &&
                config.Wing.IsActive &&
                config.Wing.SocietyID == societyId &&
                config.Floor.IsActive &&
                config.Floor.SocietyID == societyId &&
                config.Floor.WingID == wingId)
            .OrderBy(config => config.FlatNumber ?? (config.FlatType != null ? config.FlatType.Type : string.Empty))
            .Select(config => new ResidentFlatConfigResponseDto
            {
                SocietyWingFlatConfigId = config.Id,
                FlatId = config.FlatID,
                FlatNumber = config.FlatNumber,
                FlatTypeName = config.FlatType != null ? config.FlatType.Type : null,
                FloorId = config.FloorId,
                FloorName = config.Floor.Name,
                WingId = config.WingId,
                WingName = config.Wing.Name
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<FlatResponseDto>> GetActiveFlatsAsync(CancellationToken cancellationToken = default)
    {
        return await _context.FlatMasters
            .AsNoTracking()
            .Include(x => x.Type)
            .OrderBy(x => x.Code)
            .Select(x => new FlatResponseDto
            {
                Id = x.Id,
                Code = x.Code,
                TypeId = x.TypeId,
                TypeName = x.Type != null ? x.Type.Type : null,
                IsActive = true
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<List<WingListDto>> GetAllWingsAsync(
        int societyId,
        string? search,
        bool? isActive,
        CancellationToken cancellationToken = default)
    {
        var query = _context.WingMasters
            .AsNoTracking()
            .Where(x => x.SocietyID == societyId);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim().ToLower();
            query = query.Where(x =>
                x.Code.ToLower().Contains(term) ||
                x.Name.ToLower().Contains(term));
        }

        if (isActive.HasValue)
        {
            query = query.Where(x => x.IsActive == isActive.Value);
        }

        return await query
            .OrderBy(x => x.Name)
            .Select(x => new WingListDto
            {
                Id = x.Id,
                SocietyID = x.SocietyID,
                Code = x.Code,
                Name = x.Name,
                IsActive = x.IsActive
            })
            .ToListAsync(cancellationToken);
    }

    public async Task<WingListDto?> GetWingByIdAsync(int id, CancellationToken cancellationToken = default)
    {
        var wing = await _context.WingMasters.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, cancellationToken);
        if (wing is null) return null;
        return new WingListDto { Id = wing.Id, Code = wing.Code, Name = wing.Name, IsActive = wing.IsActive };
    }

    public Task<bool> SocietyExistsAsync(int societyId, CancellationToken cancellationToken = default) =>
        _context.PmAccounts.AnyAsync(x => x.ID == societyId, cancellationToken);

    public Task<PmAccount?> GetSocietyEntityByIdAsync(int societyId, CancellationToken cancellationToken = default) =>
        _context.PmAccounts.FirstOrDefaultAsync(x => x.ID == societyId, cancellationToken);

    public void RemoveSociety(PmAccount society) =>
        _context.PmAccounts.Remove(society);

    public Task<bool> HasActiveSocietyConfigsAsync(int societyId, CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs.AnyAsync(x => x.SocietyId == societyId && x.IsActive, cancellationToken);

    public Task<bool> HasActiveResidentMappingsForSocietyAsync(int societyId, CancellationToken cancellationToken = default) =>
        _context.ResidentFlatMappings.AnyAsync(x => x.SocietyWingFlatConfig.SocietyId == societyId && x.IsActive, cancellationToken);

    public Task<bool> ActiveWingExistsAsync(int wingId, CancellationToken cancellationToken = default) =>
        _context.WingMasters.AnyAsync(x => x.Id == wingId && x.IsActive, cancellationToken);

    public Task<bool> ActiveWingBelongsToSocietyAsync(int wingId, int societyId, CancellationToken cancellationToken = default) =>
        _context.WingMasters.AnyAsync(x => x.Id == wingId && x.SocietyID == societyId && x.IsActive, cancellationToken);

    public Task<bool> ActiveWingCodeExistsAsync(int societyId, string code, int? excludeWingId = null, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToLower();
        return excludeWingId.HasValue
            ? _context.WingMasters.AnyAsync(x => x.SocietyID == societyId && x.Id != excludeWingId.Value && x.Code.ToLower() == normalized && x.IsActive, cancellationToken)
            : _context.WingMasters.AnyAsync(x => x.SocietyID == societyId && x.Code.ToLower() == normalized && x.IsActive, cancellationToken);
    }

    public Task<bool> ActiveWingNameExistsAsync(int societyId, string name, int? excludeWingId = null, CancellationToken cancellationToken = default)
    {
        var normalized = name.Trim().ToLower();
        return excludeWingId.HasValue
            ? _context.WingMasters.AnyAsync(x => x.SocietyID == societyId && x.Id != excludeWingId.Value && x.Name.ToLower() == normalized && x.IsActive, cancellationToken)
            : _context.WingMasters.AnyAsync(x => x.SocietyID == societyId && x.Name.ToLower() == normalized && x.IsActive, cancellationToken);
    }

    public Task<WingMaster?> GetInactiveWingByCodeAsync(int societyId, string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToLower();
        return _context.WingMasters
            .FirstOrDefaultAsync(x => x.SocietyID == societyId && !x.IsActive && x.Code.ToLower() == normalized, cancellationToken);
    }

    public Task<WingMaster?> GetWingEntityByIdAsync(int id, CancellationToken cancellationToken = default) =>
        _context.WingMasters.FirstOrDefaultAsync(x => x.Id == id, cancellationToken);

    public async Task AddWingAsync(WingMaster wing, CancellationToken cancellationToken = default)
    {
        _logger.LogDebug("Adding wing {WingCode} for SocietyID {SocietyId}", wing.Code, wing.SocietyID);
        await _context.WingMasters.AddAsync(wing, cancellationToken);
    }

    public Task<bool> WingHasActiveConfigsAsync(int wingId, CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs.AnyAsync(x => x.WingId == wingId && x.IsActive, cancellationToken);

    public Task<bool> ActiveFloorExistsAsync(int floorId, CancellationToken cancellationToken = default) =>
        _context.FloorMasters.AnyAsync(x => x.Id == floorId && x.IsActive, cancellationToken);

    public Task<bool> ActiveFloorBelongsToWingAndSocietyAsync(int floorId, int wingId, int societyId, CancellationToken cancellationToken = default) =>
        _context.FloorMasters.AnyAsync(x =>
            x.Id == floorId &&
            x.WingID == wingId &&
            x.SocietyID == societyId &&
            x.IsActive,
            cancellationToken);

    public Task AddFloorAsync(FloorMaster floor, CancellationToken cancellationToken = default) =>
        _context.FloorMasters.AddAsync(floor, cancellationToken).AsTask();

    public Task<string?> GetFlatTypeNameAsync(int flatTypeId, CancellationToken cancellationToken = default) =>
        _context.FlatCategoryMasters
            .AsNoTracking()
            .Where(x => x.Id == flatTypeId)
            .Select(x => (string?)x.Type)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<PmFlatConfig?> GetActiveFlatConfigByIdAsync(int flatId, CancellationToken cancellationToken = default) =>
        _context.PmFlatConfigs
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == flatId && x.IsActive, cancellationToken);

    public Task<bool> ActiveFlatNumberExistsAsync(
        int societyId,
        int wingId,
        int floorId,
        string flatNumber,
        int? excludeConfigId = null,
        CancellationToken cancellationToken = default)
    {
        var normalized = flatNumber.Trim().ToLower();
        return _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .AnyAsync(x =>
                (!excludeConfigId.HasValue || x.Id != excludeConfigId.Value) &&
                x.SocietyId == societyId &&
                x.WingId == wingId &&
                x.FloorId == floorId &&
                x.IsActive &&
                ((x.FlatNumber != null && x.FlatNumber.Trim().ToLower() == normalized) ||
                 (x.FlatNumber == null &&
                  _context.PmFlatConfigs.Any(f =>
                      f.Id == x.FlatID &&
                      f.IsActive &&
                      f.FlatNumber != null &&
                      f.FlatNumber.Trim().ToLower() == normalized))),
                cancellationToken);
    }

    public Task AddFlatConfigAsync(PmFlatConfig flatConfig, CancellationToken cancellationToken = default) =>
        _context.PmFlatConfigs.AddAsync(flatConfig, cancellationToken).AsTask();

    public Task<bool> HasActiveWingFlatMappingAsync(int societyId, int wingId, int floorId, int flatTypeId, CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .AnyAsync(x =>
                x.SocietyId == societyId &&
                x.WingId == wingId &&
                x.FloorId == floorId &&
                x.FlatTypeId == flatTypeId &&
                x.IsActive,
                cancellationToken);

    public Task<PmSocietyWingFlatConfig?> FindWingFlatMappingAsync(int societyId, int wingId, int floorId, int flatTypeId, CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs
            .Include(x => x.FlatType)
            .FirstOrDefaultAsync(x =>
                x.SocietyId == societyId &&
                x.WingId == wingId &&
                x.FloorId == floorId &&
                x.FlatTypeId == flatTypeId,
                cancellationToken);

    public Task AddSocietyWingFlatConfigAsync(PmSocietyWingFlatConfig mapping, CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs.AddAsync(mapping, cancellationToken).AsTask();

    public async Task<int> DeactivateWingConfigsAsync(int societyId, int wingId, CancellationToken cancellationToken = default)
    {
        var configs = await _context.PmSocietyWingFlatConfigs
            .Where(x => x.SocietyId == societyId && x.WingId == wingId && x.IsActive)
            .ToListAsync(cancellationToken);

        foreach (var config in configs)
        {
            config.IsActive = false;
        }

        return configs.Count;
    }

    public async Task<int> DeactivateFloorConfigsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default)
    {
        var configs = await _context.PmSocietyWingFlatConfigs
            .Where(x => x.SocietyId == societyId && x.WingId == wingId && x.FloorId == floorId && x.IsActive)
            .ToListAsync(cancellationToken);

        foreach (var config in configs)
        {
            config.IsActive = false;
        }

        // Deactivate society-wing-owned floors too so empty floors can be removed while preserving global templates (SocietyID == null).
        var floor = await _context.FloorMasters
            .FirstOrDefaultAsync(f =>
                f.Id == floorId &&
                f.SocietyID == societyId &&
                f.WingID == wingId &&
                f.IsActive,
                cancellationToken);

        var affected = configs.Count;
        if (floor is not null)
        {
            floor.IsActive = false;
            affected++;
        }

        return affected;
    }

    public async Task<bool> DeactivateFlatConfigAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default)
    {
        var config = await _context.PmSocietyWingFlatConfigs
            .FirstOrDefaultAsync(x =>
                x.SocietyId == societyId &&
                x.WingId == wingId &&
                x.FloorId == floorId &&
                (x.Id == flatId || x.FlatTypeId == flatId) &&
                x.IsActive,
                cancellationToken);

        if (config is null)
        {
            return false;
        }

        config.IsActive = false;
        return true;
    }
}
