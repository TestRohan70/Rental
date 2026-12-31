using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyConfiguration.Interfaces;

public interface ISocietyConfigurationRepository
{
    Task<List<SocietyFlatConfigResponseDto>> GetSocietyFlatsAsync(int societyId, CancellationToken cancellationToken = default);

    Task<List<FlatCategoryDto>> GetFlatCategoriesAsync(CancellationToken cancellationToken = default);

    Task<List<WingResponseDto>> GetActiveWingsAsync(CancellationToken cancellationToken = default);

    Task<List<FloorResponseDto>> GetActiveFloorsAsync(
        int societyId,
        int? wingId = null,
        CancellationToken cancellationToken = default);

    Task<List<ResidentFlatConfigResponseDto>> GetActiveFlatConfigurationsAsync(
        int societyId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default);

    Task<List<FlatResponseDto>> GetActiveFlatsAsync(CancellationToken cancellationToken = default);

    Task<List<WingListDto>> GetAllWingsAsync(
        int societyId,
        string? search,
        bool? isActive,
        CancellationToken cancellationToken = default);

    Task<WingListDto?> GetWingByIdAsync(int id, CancellationToken cancellationToken = default);

    // Persistence primitives orchestrated by ISocietyConfigurationService
    Task<bool> SocietyExistsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<PmAccount?> GetSocietyEntityByIdAsync(int societyId, CancellationToken cancellationToken = default);
    void RemoveSociety(PmAccount society);
    Task<bool> HasActiveSocietyConfigsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<bool> HasActiveResidentMappingsForSocietyAsync(int societyId, CancellationToken cancellationToken = default);

    Task<bool> ActiveWingExistsAsync(int wingId, CancellationToken cancellationToken = default);
    Task<bool> ActiveWingBelongsToSocietyAsync(int wingId, int societyId, CancellationToken cancellationToken = default);
    Task<bool> ActiveWingCodeExistsAsync(int societyId, string code, int? excludeWingId = null, CancellationToken cancellationToken = default);
    Task<bool> ActiveWingNameExistsAsync(int societyId, string name, int? excludeWingId = null, CancellationToken cancellationToken = default);
    Task<WingMaster?> GetInactiveWingByCodeAsync(int societyId, string code, CancellationToken cancellationToken = default);
    Task<WingMaster?> GetWingEntityByIdAsync(int id, CancellationToken cancellationToken = default);
    Task AddWingAsync(WingMaster wing, CancellationToken cancellationToken = default);
    Task<bool> WingHasActiveConfigsAsync(int wingId, CancellationToken cancellationToken = default);

    Task<bool> ActiveFloorExistsAsync(int floorId, CancellationToken cancellationToken = default);
    Task<bool> ActiveFloorBelongsToWingAndSocietyAsync(int floorId, int wingId, int societyId, CancellationToken cancellationToken = default);
    Task AddFloorAsync(FloorMaster floor, CancellationToken cancellationToken = default);

    Task<string?> GetFlatTypeNameAsync(int flatTypeId, CancellationToken cancellationToken = default);
    Task<PmFlatConfig?> GetActiveFlatConfigByIdAsync(int flatId, CancellationToken cancellationToken = default);
    Task<bool> ActiveFlatNumberExistsAsync(
        int societyId,
        int wingId,
        int floorId,
        string flatNumber,
        int? excludeConfigId = null,
        CancellationToken cancellationToken = default);
    Task AddFlatConfigAsync(PmFlatConfig flatConfig, CancellationToken cancellationToken = default);

    Task<bool> HasActiveWingFlatMappingAsync(int societyId, int wingId, int floorId, int flatTypeId, CancellationToken cancellationToken = default);
    Task<PmSocietyWingFlatConfig?> FindWingFlatMappingAsync(int societyId, int wingId, int floorId, int flatTypeId, CancellationToken cancellationToken = default);
    Task AddSocietyWingFlatConfigAsync(PmSocietyWingFlatConfig mapping, CancellationToken cancellationToken = default);

    Task<int> DeactivateWingConfigsAsync(int societyId, int wingId, CancellationToken cancellationToken = default);
    Task<int> DeactivateFloorConfigsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default);
    Task<bool> DeactivateFlatConfigAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default);
}
