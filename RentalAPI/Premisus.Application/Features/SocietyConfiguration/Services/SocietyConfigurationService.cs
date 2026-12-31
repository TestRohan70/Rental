using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyConfiguration.Services;

/// <summary>
/// Application orchestration service for society configuration validation, creation, mapping, and deactivation workflows.
/// </summary>
public sealed class SocietyConfigurationService : ISocietyConfigurationService
{
    private readonly ISocietyConfigurationRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public SocietyConfigurationService(
        ISocietyConfigurationRepository repository,
        IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
    }

    public Task<List<FlatCategoryDto>> GetFlatCategoriesAsync(CancellationToken cancellationToken = default) =>
        _repository.GetFlatCategoriesAsync(cancellationToken);

    public Task<List<WingResponseDto>> GetActiveWingsAsync(CancellationToken cancellationToken = default) =>
        _repository.GetActiveWingsAsync(cancellationToken);

    public Task<List<FloorResponseDto>> GetActiveFloorsAsync(
        int societyId,
        int? wingId = null,
        CancellationToken cancellationToken = default) =>
        _repository.GetActiveFloorsAsync(societyId, wingId, cancellationToken);

    public Task<List<FlatResponseDto>> GetActiveFlatsAsync(CancellationToken cancellationToken = default) =>
        _repository.GetActiveFlatsAsync(cancellationToken);

    public Task<List<SocietyFlatConfigResponseDto>> GetSocietyFlatsAsync(
        int societyId,
        CancellationToken cancellationToken = default) =>
        _repository.GetSocietyFlatsAsync(societyId, cancellationToken);

    public Task<List<ResidentFlatConfigResponseDto>> GetActiveFlatConfigurationsAsync(
        int societyId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default) =>
        _repository.GetActiveFlatConfigurationsAsync(societyId, wingId, floorId, cancellationToken);

    public Task<List<WingListDto>> GetAllWingsAsync(
        int societyId,
        string? search,
        bool? isActive,
        CancellationToken cancellationToken = default) =>
        _repository.GetAllWingsAsync(societyId, search, isActive, cancellationToken);

    public Task<WingListDto?> GetWingByIdAsync(int id, CancellationToken cancellationToken = default) =>
        _repository.GetWingByIdAsync(id, cancellationToken);

    public async Task<WingListDto> CreateWingAsync(CreateWingDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var code = dto.Code.Trim();
        var name = dto.Name.Trim();

        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Wing Code is required.");
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Wing Name is required.");

        if (await _repository.ActiveWingCodeExistsAsync(dto.SocietyID, code, null, cancellationToken))
            throw new InvalidOperationException("A wing with this code already exists.");

        if (await _repository.ActiveWingNameExistsAsync(dto.SocietyID, name, null, cancellationToken))
            throw new InvalidOperationException("An active wing with this name already exists.");

        var inactiveWing = await _repository.GetInactiveWingByCodeAsync(dto.SocietyID, code, cancellationToken);
        if (inactiveWing is not null)
        {
            inactiveWing.Code = code;
            inactiveWing.Name = name;
            inactiveWing.IsActive = dto.IsActive;
            await _unitOfWork.SaveChangesAsync(cancellationToken);

            return new WingListDto
            {
                Id = inactiveWing.Id,
                SocietyID = inactiveWing.SocietyID,
                Code = inactiveWing.Code,
                Name = inactiveWing.Name,
                IsActive = inactiveWing.IsActive
            };
        }

        var wing = new WingMaster
        {
            SocietyID = dto.SocietyID,
            Code = code,
            Name = name,
            IsActive = dto.IsActive
        };

        await _repository.AddWingAsync(wing, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new WingListDto
        {
            Id = wing.Id,
            SocietyID = wing.SocietyID,
            Code = wing.Code,
            Name = wing.Name,
            IsActive = wing.IsActive
        };
    }

    public async Task<WingListDto> UpdateWingAsync(int id, UpdateWingDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var wing = await _repository.GetWingEntityByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Wing not found.");

        var code = dto.Code.Trim();
        var name = dto.Name.Trim();

        if (string.IsNullOrWhiteSpace(code))
            throw new InvalidOperationException("Wing Code is required.");
        if (string.IsNullOrWhiteSpace(name))
            throw new InvalidOperationException("Wing Name is required.");

        if (await _repository.ActiveWingCodeExistsAsync(wing.SocietyID, code, id, cancellationToken))
            throw new InvalidOperationException("A wing with this code already exists.");

        if (await _repository.ActiveWingNameExistsAsync(wing.SocietyID, name, id, cancellationToken))
            throw new InvalidOperationException("An active wing with this name already exists.");

        wing.Code = code;
        wing.Name = name;
        wing.IsActive = dto.IsActive;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new WingListDto
        {
            Id = wing.Id,
            SocietyID = wing.SocietyID,
            Code = wing.Code,
            Name = wing.Name,
            IsActive = wing.IsActive
        };
    }

    public async Task DeleteWingAsync(int id, CancellationToken cancellationToken = default)
    {
        var wing = await _repository.GetWingEntityByIdAsync(id, cancellationToken)
            ?? throw new KeyNotFoundException("Wing not found.");

        if (await _repository.WingHasActiveConfigsAsync(id, cancellationToken))
            throw new InvalidOperationException("Cannot delete this wing because it is used in an active society configuration.");

        wing.IsActive = false;
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task<FloorListDto> CreateFloorAsync(CreateFloorDto dto, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.SocietyId <= 0)
            throw new InvalidOperationException("Society is required.");

        if (dto.WingId <= 0)
            throw new InvalidOperationException("Wing is required.");

        if (string.IsNullOrWhiteSpace(dto.Name))
            throw new InvalidOperationException("Floor name is required.");

        if (!await _repository.ActiveWingBelongsToSocietyAsync(dto.WingId, dto.SocietyId, cancellationToken))
            throw new InvalidOperationException("Selected wing does not belong to the selected society.");

        var floor = new FloorMaster
        {
            SocietyID = dto.SocietyId,
            WingID = dto.WingId,
            Name = dto.Name.Trim(),
            FloorNumber = dto.FloorNumber,
            IsActive = dto.IsActive
        };

        await _repository.AddFloorAsync(floor, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return new FloorListDto
        {
            Id = floor.Id,
            SocietyID = floor.SocietyID ?? dto.SocietyId,
            WingID = floor.WingID ?? dto.WingId,
            Name = floor.Name,
            FloorNumber = floor.FloorNumber,
            IsActive = floor.IsActive
        };
    }

    public Task<PmFlatConfigResponseDto> CreateFlatConfigAsync(
        CreatePmFlatConfigDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return CreateFlatAndMappingCoreAsync(
            dto.SocietyId,
            dto.WingId,
            dto.FloorId,
            dto.Code,
            dto.TypeId,
            cancellationToken);
    }

    public Task<PmFlatConfigResponseDto> CreateFlatAsync(
        CreateFlatDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);
        return CreateFlatAndMappingCoreAsync(
            dto.SocietyId,
            dto.WingId,
            dto.FloorId,
            dto.Code,
            dto.TypeId,
            cancellationToken);
    }

    public async Task<FlatResponseDto> AddMappingAsync(
        int societyId,
        CreateSocietyMappingDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (societyId <= 0)
            throw new InvalidOperationException("Society is required.");

        if (dto.WingId <= 0)
            throw new InvalidOperationException("Wing is required.");

        if (dto.FloorId <= 0)
            throw new InvalidOperationException("Floor is required.");

        if (dto.FlatId.HasValue && dto.FlatId.Value <= 0)
            throw new InvalidOperationException("Selected flat configuration is invalid.");

        if (!await _repository.SocietyExistsAsync(societyId, cancellationToken))
            throw new InvalidOperationException("Society not found.");

        if (!await _repository.ActiveWingBelongsToSocietyAsync(dto.WingId, societyId, cancellationToken))
            throw new InvalidOperationException("Selected wing is invalid, inactive, or does not belong to this society.");

        if (!await _repository.ActiveFloorBelongsToWingAndSocietyAsync(dto.FloorId, dto.WingId, societyId, cancellationToken))
            throw new InvalidOperationException("Selected floor is invalid, inactive, or does not belong to the selected wing.");

        PmFlatConfig? flatConfig = null;
        if (dto.FlatId is > 0)
        {
            flatConfig = await _repository.GetActiveFlatConfigByIdAsync(dto.FlatId.Value, cancellationToken)
                ?? throw new InvalidOperationException("Selected flat configuration does not exist or is inactive.");

            if (dto.FlatTypeId is > 0 && flatConfig.FlatTypeID != dto.FlatTypeId.Value)
                throw new InvalidOperationException("Selected flat does not match the specified flat type.");
        }

        var flatTypeId = dto.FlatTypeId is > 0
            ? dto.FlatTypeId.Value
            : (flatConfig?.FlatTypeID ?? 0);

        if (flatTypeId <= 0)
            throw new InvalidOperationException("A valid FlatId or Flat Type is required.");

        var flatTypeName = await _repository.GetFlatTypeNameAsync(flatTypeId, cancellationToken)
            ?? throw new InvalidOperationException("Selected flat type is invalid.");

        if (await _repository.HasActiveWingFlatMappingAsync(societyId, dto.WingId, dto.FloorId, flatTypeId, cancellationToken))
        {
            throw new InvalidOperationException($"Flat Type {flatTypeName ?? flatTypeId.ToString()} is already mapped to this floor.");
        }

        return await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var existing = await _repository.FindWingFlatMappingAsync(societyId, dto.WingId, dto.FloorId, flatTypeId, innerCt);
            PmSocietyWingFlatConfig savedConfig;

            if (existing is not null)
            {
                if (existing.IsActive)
                    throw new InvalidOperationException("This society mapping already exists.");

                var resolvedFlatNumber = !string.IsNullOrWhiteSpace(dto.FlatNumber)
                    ? dto.FlatNumber.Trim()
                    : (existing.FlatNumber?.Trim() ?? flatConfig?.FlatNumber?.Trim());

                await EnsureUniqueActiveFlatNumberAsync(
                    societyId, dto.WingId, dto.FloorId, resolvedFlatNumber, existing.Id, innerCt);

                if (existing.FlatID <= 0 && flatConfig is not null)
                {
                    existing.FlatID = flatConfig.Id;
                }

                if (!string.IsNullOrWhiteSpace(resolvedFlatNumber))
                {
                    existing.FlatNumber = resolvedFlatNumber;
                }

                existing.IsActive = true;
                savedConfig = existing;
            }
            else
            {
                if (flatConfig is null)
                    throw new InvalidOperationException("A valid existing FlatId is required to create a new flat mapping.");

                var flatNumber = !string.IsNullOrWhiteSpace(dto.FlatNumber)
                    ? dto.FlatNumber.Trim()
                    : flatConfig.FlatNumber?.Trim();

                await EnsureUniqueActiveFlatNumberAsync(
                    societyId, dto.WingId, dto.FloorId, flatNumber, excludeConfigId: null, innerCt);

                savedConfig = new PmSocietyWingFlatConfig
                {
                    SocietyId = societyId,
                    WingId = dto.WingId,
                    FloorId = dto.FloorId,
                    FlatID = flatConfig.Id,
                    FlatTypeId = flatConfig.FlatTypeID,
                    FlatNumber = flatNumber,
                    IsActive = true
                };

                await _repository.AddSocietyWingFlatConfigAsync(savedConfig, innerCt);
            }

            await _unitOfWork.SaveChangesAsync(innerCt);

            var resolvedTypeName = savedConfig.FlatType?.Type ?? flatTypeName;
            return MapConfigToFlatDto(savedConfig, resolvedTypeName);
        }, cancellationToken);
    }

    public async Task DeactivateWingForSocietyAsync(int societyId, int wingId, CancellationToken cancellationToken = default)
    {
        var affected = await _repository.DeactivateWingConfigsAsync(societyId, wingId, cancellationToken);
        if (affected == 0)
            throw new InvalidOperationException("Wing is not configured for this society.");

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task DeactivateFloorForSocietyAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default)
    {
        var affected = await _repository.DeactivateFloorConfigsAsync(societyId, wingId, floorId, cancellationToken);
        if (affected == 0)
            throw new InvalidOperationException("Floor is not configured for this society wing.");

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task DeactivateFlatAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default)
    {
        var deactivated = await _repository.DeactivateFlatConfigAsync(societyId, wingId, floorId, flatId, cancellationToken);
        if (!deactivated)
            throw new InvalidOperationException("Flat configuration not found.");

        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    public async Task DeleteSocietyAsync(int societyId, CancellationToken cancellationToken = default)
    {
        var society = await _repository.GetSocietyEntityByIdAsync(societyId, cancellationToken)
            ?? throw new InvalidOperationException("Society not found.");

        if (await _repository.HasActiveSocietyConfigsAsync(societyId, cancellationToken))
            throw new InvalidOperationException("Society cannot be deleted because it has active wing/floor/flat configuration.");

        if (await _repository.HasActiveResidentMappingsForSocietyAsync(societyId, cancellationToken))
            throw new InvalidOperationException("Society cannot be deleted because residents are linked to it.");

        _repository.RemoveSociety(society);
        await _unitOfWork.SaveChangesAsync(cancellationToken);
    }

    private async Task<PmFlatConfigResponseDto> CreateFlatAndMappingCoreAsync(
        int societyId,
        int wingId,
        int floorId,
        string codeInput,
        int typeId,
        CancellationToken cancellationToken)
    {
        if (societyId <= 0)
            throw new InvalidOperationException("Society is required.");

        if (wingId <= 0)
            throw new InvalidOperationException("Wing is required.");

        if (floorId <= 0)
            throw new InvalidOperationException("Floor is required.");

        if (string.IsNullOrWhiteSpace(codeInput))
            throw new InvalidOperationException("Flat number is required.");

        if (typeId <= 0)
            throw new InvalidOperationException("Flat type is required.");

        var code = codeInput.Trim();

        if (!await _repository.SocietyExistsAsync(societyId, cancellationToken))
            throw new InvalidOperationException("Selected society does not exist.");

        if (!await _repository.ActiveWingBelongsToSocietyAsync(wingId, societyId, cancellationToken))
            throw new InvalidOperationException("Selected wing does not belong to the selected society.");

        if (!await _repository.ActiveFloorBelongsToWingAndSocietyAsync(floorId, wingId, societyId, cancellationToken))
            throw new InvalidOperationException("Selected floor does not belong to the selected wing.");

        var flatTypeName = await _repository.GetFlatTypeNameAsync(typeId, cancellationToken)
            ?? throw new InvalidOperationException("Selected flat type does not exist.");

        await EnsureUniqueActiveFlatNumberAsync(societyId, wingId, floorId, code, excludeConfigId: null, cancellationToken);

        // Wrap multi-entity flat creation and mapping insertion inside one transaction so partial failure cannot leave orphan flat configs.
        return await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var flat = new PmFlatConfig
            {
                FlatNumber = code,
                FlatTypeID = typeId,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddFlatConfigAsync(flat, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var mapping = new PmSocietyWingFlatConfig
            {
                SocietyId = societyId,
                WingId = wingId,
                FloorId = floorId,
                FlatID = flat.Id,
                FlatTypeId = typeId,
                FlatNumber = code,
                IsActive = true
            };

            await _repository.AddSocietyWingFlatConfigAsync(mapping, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            return new PmFlatConfigResponseDto
            {
                Id = flat.Id,
                SocietyId = societyId,
                WingId = wingId,
                FloorId = floorId,
                Code = flat.FlatNumber,
                TypeId = flat.FlatTypeID,
                TypeName = flatTypeName,
                IsActive = flat.IsActive
            };
        }, cancellationToken);
    }

    private async Task EnsureUniqueActiveFlatNumberAsync(
        int societyId,
        int wingId,
        int floorId,
        string? flatNumber,
        int? excludeConfigId,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(flatNumber))
        {
            return;
        }

        var trimmed = flatNumber.Trim();
        if (await _repository.ActiveFlatNumberExistsAsync(societyId, wingId, floorId, trimmed, excludeConfigId, cancellationToken))
        {
            throw new InvalidOperationException($"Flat number '{trimmed}' already exists.");
        }
    }

    private static FlatResponseDto MapConfigToFlatDto(PmSocietyWingFlatConfig config, string? flatTypeName)
    {
        var code = !string.IsNullOrWhiteSpace(config.FlatNumber)
            ? config.FlatNumber
            : (flatTypeName ?? string.Empty);

        return new FlatResponseDto
        {
            Id = config.Id,
            Code = code,
            FlatNumber = config.FlatNumber,
            TypeId = config.FlatTypeId,
            TypeName = flatTypeName,
            IsActive = config.IsActive
        };
    }
}
