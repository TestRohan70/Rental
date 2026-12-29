using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyConfiguration.Interfaces;

/// <summary>
/// Application service orchestrating society wing, floor, flat, and mapping workflows.
/// </summary>
public interface ISocietyConfigurationService
{
    Task<List<FlatCategoryDto>> GetFlatCategoriesAsync(CancellationToken cancellationToken = default);

    Task<List<WingResponseDto>> GetActiveWingsAsync(CancellationToken cancellationToken = default);
    Task<List<FloorResponseDto>> GetActiveFloorsAsync(int societyId, int? wingId = null, CancellationToken cancellationToken = default);
    Task<List<FlatResponseDto>> GetActiveFlatsAsync(CancellationToken cancellationToken = default);
    Task<List<SocietyFlatConfigResponseDto>> GetSocietyFlatsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<List<ResidentFlatConfigResponseDto>> GetActiveFlatConfigurationsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default);
    Task<List<WingListDto>> GetAllWingsAsync(int societyId, string? search, bool? isActive, CancellationToken cancellationToken = default);
    Task<WingListDto?> GetWingByIdAsync(int id, CancellationToken cancellationToken = default);

    Task<WingListDto> CreateWingAsync(CreateWingDto dto, CancellationToken cancellationToken = default);
    Task<WingListDto> UpdateWingAsync(int id, UpdateWingDto dto, CancellationToken cancellationToken = default);
    Task DeleteWingAsync(int id, CancellationToken cancellationToken = default);

    Task<FloorListDto> CreateFloorAsync(CreateFloorDto dto, CancellationToken cancellationToken = default);

    Task<PmFlatConfigResponseDto> CreateFlatConfigAsync(CreatePmFlatConfigDto dto, CancellationToken cancellationToken = default);
    Task<PmFlatConfigResponseDto> CreateFlatAsync(CreateFlatDto dto, CancellationToken cancellationToken = default);

    Task<FlatResponseDto> AddMappingAsync(int societyId, CreateSocietyMappingDto dto, CancellationToken cancellationToken = default);
    Task DeactivateWingForSocietyAsync(int societyId, int wingId, CancellationToken cancellationToken = default);
    Task DeactivateFloorForSocietyAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default);
    Task DeactivateFlatAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default);
    Task DeleteSocietyAsync(int societyId, CancellationToken cancellationToken = default);
}
