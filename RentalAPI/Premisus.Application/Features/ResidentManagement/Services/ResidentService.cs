using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Domain.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Services;

/// <summary>
/// Application orchestration service for resident onboarding, scoped queries, profile updates, and deletions.
/// </summary>
public sealed class ResidentService : IResidentService
{
    private readonly IResidentRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly INotificationService _notificationService;

    public ResidentService(
        IResidentRepository repository,
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher,
        INotificationService notificationService)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _notificationService = notificationService;
    }

    public async Task<ResidentResponseDto> SelfRegisterAsync(
        SelfRegisterResidentDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var normalizedOwnership = NormalizeOwnershipType(dto.OwnershipType);
        var email = dto.Email.Trim();

        if (await _repository.EmailExistsAsync(email, cancellationToken))
        {
            throw new InvalidOperationException("Email already exists. Please try with another email.");
        }

        var config = await _repository.GetActiveFlatConfigSummaryAsync(dto.SocietyWingFlatConfigId, cancellationToken);
        if (config is null || config.FlatId <= 0 || config.FloorId <= 0 || config.WingId <= 0 || config.SocietyId <= 0)
        {
            throw new InvalidOperationException("Selected flat configuration is invalid, inactive, or has incomplete relationships.");
        }

        var residentRoleId = await _repository.GetRoleIdByCodeAsync(AppRoles.Resident, cancellationToken)
            ?? throw new InvalidOperationException("RESIDENT role not found in system.");

        var passwordHash = _passwordHasher.HashPassword(dto.Password);

        var resident = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var sysUser = new SysmUser
            {
                UserName = email,
                Email = email,
                Password = passwordHash,
                RoleId = residentRoleId,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddUserAsync(sysUser, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var createdResident = new Resident
            {
                UserId = sysUser.Id,
                Name = dto.Name.Trim(),
                Status = "Pending",
                ApprovedBy = null,
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddResidentAsync(createdResident, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var mapping = new ResidentFlatMapping
            {
                ResidentId = createdResident.Id,
                SocietyWingFlatConfigId = config.Id,
                OwnershipType = normalizedOwnership,
                IsPrimary = false, // Assign a primary only after approval.
                StartDate = DateTime.UtcNow,
                EndDate = null,
                IsActive = true
            };

            await _repository.AddResidentFlatMappingAsync(mapping, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            return createdResident;
        }, cancellationToken);

        await _notificationService.CreateResidentRegistrationNotification(resident);

        return MapSummaryDto(resident);
    }

    public Task<ResidentResponseDto> RegisterAsync(
        CreateResidentDto dto,
        CancellationToken cancellationToken = default) =>
        RegisterCoreAsync(dto, tenant: null, cancellationToken);

    public Task<ResidentResponseDto> RegisterAsync(
        CreateResidentDto dto,
        TenantResolution tenant,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(tenant);
        return RegisterCoreAsync(dto, tenant, cancellationToken);
    }

    private async Task<ResidentResponseDto> RegisterCoreAsync(
        CreateResidentDto dto,
        TenantResolution? tenant,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (tenant is not null && !tenant.IsGlobalAdmin)
        {
            if (!tenant.SocietyId.HasValue || tenant.SocietyId.Value <= 0)
            {
                throw new ForbiddenDomainException("A valid society context is required to register a resident.");
            }

            if (dto.SocietyId.HasValue && dto.SocietyId.Value != tenant.SocietyId.Value)
            {
                throw new ForbiddenDomainException("You cannot register residents for another society.");
            }
        }

        if (dto.SocietyWingFlatConfigId.HasValue && dto.SocietyWingFlatConfigId.Value <= 0)
        {
            throw new ArgumentException("Selected flat configuration is invalid.");
        }

        FlatConfigSummary? config = null;
        if (dto.SocietyWingFlatConfigId.HasValue)
        {
            config = await _repository.GetActiveFlatConfigSummaryAsync(dto.SocietyWingFlatConfigId.Value, cancellationToken)
                ?? throw new InvalidOperationException("Selected flat configuration is invalid or inactive.");

            if (tenant is not null && !tenant.IsGlobalAdmin && config.SocietyId != tenant.SocietyId!.Value)
            {
                throw new ForbiddenDomainException("You can only register residents in your assigned society.");
            }

            if (dto.SocietyId.HasValue && config.SocietyId != dto.SocietyId.Value)
            {
                throw new InvalidOperationException("Selected flat configuration does not belong to the specified society.");
            }
        }

        var email = dto.Email.Trim();

        if (await _repository.EmailExistsAsync(email, cancellationToken))
        {
            throw new InvalidOperationException("Email already exists.");
        }

        var residentRoleId = await _repository.GetRoleIdByCodeAsync(AppRoles.Resident, cancellationToken)
            ?? throw new InvalidOperationException("RESIDENT role not found.");

        var passwordHash = _passwordHasher.HashPassword(dto.Password);

        var resident = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var sysUser = new SysmUser
            {
                UserName = email,
                Email = email,
                Password = passwordHash,
                RoleId = residentRoleId,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddUserAsync(sysUser, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var createdResident = new Resident
            {
                UserId = sysUser.Id,
                Name = dto.Name.Trim(),
                Status = "Pending",
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddResidentAsync(createdResident, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            if (config is not null)
            {
                var mapping = new ResidentFlatMapping
                {
                    ResidentId = createdResident.Id,
                    SocietyWingFlatConfigId = config.Id,
                    OwnershipType = "Owner",
                    IsPrimary = false,
                    StartDate = DateTime.UtcNow,
                    IsActive = true
                };

                await _repository.AddResidentFlatMappingAsync(mapping, innerCt);
                await _unitOfWork.SaveChangesAsync(innerCt);
            }

            return createdResident;
        }, cancellationToken);

        await _notificationService.CreateResidentRegistrationNotification(resident);

        var result = MapSummaryDto(resident);
        result.SocietyId = config?.SocietyId;
        return result;
    }

    public async Task<ResidentResponseDto> RegisterResidentByAdminAsync(
        int adminUserId,
        CreateResidentUserDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var adminSocietyId = await _repository.ResolveSocietyAdminSocietyIdAsync(adminUserId, cancellationToken);
        if (!adminSocietyId.HasValue)
        {
            throw new InvalidOperationException("Only an active SocietyAdmin can register residents.");
        }

        var config = await _repository.GetActiveFlatConfigSummaryAsync(dto.SocietyWingFlatConfigId, cancellationToken);
        if (config is null)
        {
            throw new InvalidOperationException("Selected flat configuration is invalid or inactive.");
        }

        if (config.SocietyId != adminSocietyId.Value)
        {
            throw new InvalidOperationException("You can only register residents in your assigned society.");
        }

        var email = dto.Email.Trim();

        if (await _repository.EmailExistsAsync(email, cancellationToken))
        {
            throw new InvalidOperationException("Email already exists.");
        }

        var residentRoleId = await _repository.GetRoleIdByCodeAsync(AppRoles.Resident, cancellationToken)
            ?? throw new InvalidOperationException("RESIDENT role not found.");

        var passwordHash = _passwordHasher.HashPassword(dto.Password);
        var ownershipType = string.IsNullOrWhiteSpace(dto.OwnershipType) ? "Owner" : dto.OwnershipType.Trim();

        var resident = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var sysUser = new SysmUser
            {
                UserName = email,
                Email = email,
                Password = passwordHash,
                RoleId = residentRoleId,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddUserAsync(sysUser, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var createdResident = new Resident
            {
                UserId = sysUser.Id,
                Name = dto.Name.Trim(),
                Address = dto.Address?.Trim(),
                Parking = dto.Parking,
                NoofParking = dto.NoOfParking,
                Status = "Approved",
                ApprovedBy = adminUserId,
                CreatedDate = DateTime.UtcNow
            };

            await _repository.AddResidentAsync(createdResident, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var mapping = new ResidentFlatMapping
            {
                ResidentId = createdResident.Id,
                SocietyWingFlatConfigId = config.Id,
                OwnershipType = ownershipType,
                StartDate = DateTime.UtcNow,
                IsActive = true
            };

            await _repository.LockFlatConfigForUpdateAsync(config.SocietyId, config.Id, innerCt);
            var peers = await _repository.GetActiveApprovedFlatPeersForUpdateAsync(
                config.SocietyId, config.Id, createdResident.Id, innerCt);
            ResidentPrimaryPolicy.ApplyOnActivation(mapping, peers);

            await _repository.AddResidentFlatMappingAsync(mapping, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            return createdResident;
        }, cancellationToken);

        return MapSummaryDto(resident);
    }

    public Task<List<ResidentResponseDto>> GetAllScopedAsync(
        int? societyId,
        int? onlyResidentUserId = null,
        CancellationToken cancellationToken = default) =>
        _repository.GetAllScopedAsync(societyId, onlyResidentUserId);

    public Task<ResidentResponseDto?> GetByIdScopedAsync(
        int id,
        int? societyId,
        int? onlyResidentUserId = null,
        CancellationToken cancellationToken = default) =>
        _repository.GetByIdScopedAsync(id, societyId, onlyResidentUserId);

    public async Task<ResidentResponseDto?> UpdateScopedAsync(
        int id,
        UpdateResidentDto dto,
        int? societyId,
        int? onlyResidentUserId = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var existing = await _repository.GetResidentForUpdateScopedAsync(id, societyId, onlyResidentUserId, cancellationToken);
        if (existing is null)
        {
            return null;
        }

        existing.Name = dto.Name.Trim();
        existing.Address = dto.Address?.Trim();
        existing.Parking = dto.Parking;
        existing.NoofParking = dto.NoofParking;
        existing.UpdatedDate = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        var primaryMapping = existing.FlatMappings.FirstOrDefault(m => m.IsActive && m.IsPrimary)
                             ?? existing.FlatMappings.FirstOrDefault(m => m.IsActive);

        return new ResidentResponseDto
        {
            Id = existing.Id,
            UserId = existing.UserId,
            Name = existing.Name,
            Address = existing.Address,
            Parking = existing.Parking,
            NoofParking = existing.NoofParking,
            Status = existing.Status,
            ApprovedBy = existing.ApprovedBy,
            CreatedDate = UtcDateTime.SpecifyUtc(existing.CreatedDate),
            UpdatedDate = UtcDateTime.SpecifyUtc(existing.UpdatedDate),
            UserName = existing.User?.UserName,
            Email = existing.User?.Email,
            SocietyId = primaryMapping?.SocietyWingFlatConfig?.SocietyId
        };
    }

    public Task<bool> DeleteScopedAsync(
        int id,
        int? societyId,
        CancellationToken cancellationToken = default) =>
        DeleteScopedAsync(id, societyId, successorResidentId: null, cancellationToken);

    public async Task<bool> DeleteScopedAsync(
        int id,
        int? societyId,
        int? successorResidentId,
        CancellationToken cancellationToken = default)
    {
        var resident = await _repository.GetResidentForDeleteScopedAsync(id, societyId, cancellationToken);
        if (resident is null ||
            string.Equals(resident.Status, "Inactive", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var utcNow = DateTime.UtcNow;

            // Lock affected flats deterministically by SocietyWingFlatConfigId to prevent concurrent deadlocks,
            // and resolve all succession requirements before deactivating the departing resident/user.
            var activeMappings = resident.FlatMappings
                .Where(m => m.IsActive)
                .OrderBy(m => m.SocietyWingFlatConfigId)
                .ToList();

            foreach (var mapping in activeMappings)
            {
                var mappingSocietyId = mapping.SocietyWingFlatConfig?.SocietyId ?? societyId ?? 0;
                if (mapping.IsPrimary && mappingSocietyId > 0)
                {
                    await _repository.LockFlatConfigForUpdateAsync(
                        mappingSocietyId, mapping.SocietyWingFlatConfigId, innerCt);
                    var peers = await _repository.GetActiveApprovedFlatPeersForUpdateAsync(
                        mappingSocietyId, mapping.SocietyWingFlatConfigId, resident.Id, innerCt);
                    ResidentPrimaryPolicy.ResolveSuccessionOnDeactivation(mapping, peers, successorResidentId);
                }
                else
                {
                    mapping.IsPrimary = false;
                }
            }

            resident.Status = "Inactive";
            resident.UpdatedDate = utcNow;

            foreach (var mapping in activeMappings)
            {
                mapping.IsActive = false;
                mapping.EndDate = utcNow;
            }

            if (resident.User is not null)
            {
                resident.User.IsActive = false;
                resident.User.UpdatedDate = utcNow;
            }

            await _unitOfWork.SaveChangesAsync(innerCt);
        }, cancellationToken);

        return true;
    }

    private static string NormalizeOwnershipType(string? ownershipType)
    {
        var raw = ownershipType?.Trim() ?? string.Empty;
        if (raw.Equals("Owner", StringComparison.OrdinalIgnoreCase))
        {
            return "Owner";
        }

        if (raw.Equals("Tenant", StringComparison.OrdinalIgnoreCase))
        {
            return "Tenant";
        }

        throw new ArgumentException("Invalid ownership type. Allowed values: Owner, Tenant.");
    }

    private static ResidentResponseDto MapSummaryDto(Resident resident) => new()
    {
        Id = resident.Id,
        UserId = resident.UserId,
        Name = resident.Name,
        Address = resident.Address,
        Parking = resident.Parking,
        NoofParking = resident.NoofParking,
        Status = resident.Status,
        ApprovedBy = resident.ApprovedBy,
        CreatedDate = UtcDateTime.SpecifyUtc(resident.CreatedDate),
        UpdatedDate = UtcDateTime.SpecifyUtc(resident.UpdatedDate)
    };
}
