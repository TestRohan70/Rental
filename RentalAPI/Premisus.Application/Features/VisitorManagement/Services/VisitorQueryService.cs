using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Domain.Constants;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.VisitorManagement.Services;

/// <summary>
/// Application query service for visitor feeds, active visits, society history, and unit resident lookups.
/// </summary>
public sealed class VisitorQueryService : IVisitorQueryService
{
    private readonly IVisitorRepository _repository;
    private readonly IPhotoUrlSigner? _photoUrlSigner;
    private readonly IPhotoStorageService? _photoStorage;

    public VisitorQueryService(
        IVisitorRepository repository,
        IPhotoUrlSigner? photoUrlSigner = null,
        IPhotoStorageService? photoStorage = null)
    {
        _repository = repository;
        _photoUrlSigner = photoUrlSigner;
        _photoStorage = photoStorage;
    }

    public async Task<bool> CanReadPhotoAsync(int userId, string fileName, CancellationToken cancellationToken)
    {
        var normalizedPath = VisitorPhotoReference.TryNormalizePersistedReference(fileName);
        if (normalizedPath is null)
        {
            return false;
        }

        var user = await _repository.GetActiveUserWithRoleAsync(userId, cancellationToken);
        if (user == null) return false;

        if (string.Equals(user.RoleNavigation?.Code ?? user.Role, AppRoles.Resident, StringComparison.OrdinalIgnoreCase))
        {
            var resident = await VisitorRequestMapper.GetApprovedResidentBySysmUserIdAsync(_repository, userId, cancellationToken);
            return await _repository.HasPhotoAsync(normalizedPath, resident.Id, null, cancellationToken);
        }

        var scope = await VisitorRequestMapper.DeriveMonitoringScopeAsync(_repository, userId, cancellationToken);
        if (!scope.IsGlobal && !scope.SocietyId.HasValue) return false;
        return await _repository.HasPhotoAsync(normalizedPath, null, scope.SocietyId, cancellationToken);
    }

    public async Task<bool> PhotoExistsAsync(string photoPathOrFileName, CancellationToken cancellationToken = default)
    {
        var normalizedPath = VisitorPhotoReference.TryNormalizePersistedReference(photoPathOrFileName);
        if (normalizedPath is null)
        {
            return false;
        }

        return await _repository.HasPhotoAsync(normalizedPath, null, null, cancellationToken);
    }

    public async Task<List<VisitorRequestResponseDto>> GetResidentRequestsAsync(
        int currentUserId,
        CancellationToken cancellationToken = default)
    {
        var resident = await VisitorRequestMapper.GetApprovedResidentBySysmUserIdAsync(_repository, currentUserId, cancellationToken);
        var requests = await _repository.GetResidentRequestsWithDetailsAsync(resident.Id, cancellationToken);
        return await VisitorRequestMapper.MapListToDtoAsync(requests, _photoStorage, _photoUrlSigner, cancellationToken);
    }

    public async Task<List<VisitorRequestResponseDto>> GetGateRequestsAsync(
        int currentUserId,
        CancellationToken cancellationToken = default)
    {
        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);
        var pendingStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(_repository, VisitorStatusConstants.Pending, cancellationToken);
        var approvedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(_repository, VisitorStatusConstants.Approved, cancellationToken);

        var requests = await _repository.GetGateRequestsWithDetailsAsync(
            securityContext.SocietyId, pendingStatus.Id, approvedStatus.Id, cancellationToken);

        return await VisitorRequestMapper.MapListToDtoAsync(requests, _photoStorage, _photoUrlSigner, cancellationToken);
    }

    public async Task<List<VisitorRequestResponseDto>> GetCurrentlyInsideAsync(
        int currentUserId,
        CancellationToken cancellationToken = default)
    {
        var scope = await VisitorRequestMapper.DeriveMonitoringScopeAsync(_repository, currentUserId, cancellationToken);
        var activeVisits = await _repository.GetActiveVisitsWithRequestDetailsAsync(
            scope.IsGlobal ? null : scope.SocietyId, cancellationToken);

        var deduplicated = activeVisits
            .GroupBy(v => v.VisitorRequestId)
            .Select(g => g.OrderByDescending(v => v.CheckInDateTime).First())
            .ToList();

        var results = new List<VisitorRequestResponseDto>(deduplicated.Count);
        foreach (var visit in deduplicated)
        {
            results.Add(await VisitorRequestMapper.MapRequestWithVisitToDtoAsync(
                visit.VisitorRequest, visit, _photoStorage, _photoUrlSigner, cancellationToken));
        }

        return results;
    }

    public async Task<List<VisitorRequestResponseDto>> GetSocietyHistoryAsync(
        int currentUserId,
        string? statusCode = null,
        string? visitType = null,
        int page = 1,
        int pageSize = 200,
        CancellationToken cancellationToken = default)
    {
        var scope = await VisitorRequestMapper.DeriveMonitoringScopeAsync(_repository, currentUserId, cancellationToken);

        var normalizedStatus = string.IsNullOrWhiteSpace(statusCode)
            ? null
            : statusCode.Trim().ToUpperInvariant();
        var normalizedType = string.IsNullOrWhiteSpace(visitType)
            ? null
            : visitType.Trim().ToUpperInvariant();

        var safePage = page < 1 ? 1 : page;
        var safePageSize = pageSize < 1 ? 200 : Math.Min(pageSize, 500);

        var requests = await _repository.GetSocietyHistoryWithDetailsAsync(
            scope.IsGlobal ? null : scope.SocietyId,
            normalizedStatus,
            normalizedType,
            safePage,
            safePageSize,
            cancellationToken);

        return await VisitorRequestMapper.MapListToDtoAsync(requests, _photoStorage, _photoUrlSigner, cancellationToken);
    }

    public async Task<List<WingDto>> GetSocietyWingsAsync(
        int currentUserId,
        CancellationToken cancellationToken = default)
    {
        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);
        return await _repository.GetSocietyWingsAsync(securityContext.SocietyId, cancellationToken);
    }

    public async Task<List<FloorDto>> GetSocietyFloorsAsync(
        int currentUserId,
        int wingId,
        CancellationToken cancellationToken = default)
    {
        if (wingId <= 0)
        {
            return new List<FloorDto>();
        }

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);

        if (!await _repository.ActiveWingBelongsToSocietyAsync(securityContext.SocietyId, wingId, cancellationToken))
        {
            return new List<FloorDto>();
        }

        return await _repository.GetSocietyFloorsAsync(securityContext.SocietyId, wingId, cancellationToken);
    }

    public async Task<List<FlatDto>> GetSocietyFlatsAsync(
        int currentUserId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default)
    {
        if (wingId <= 0 || floorId <= 0)
        {
            return new List<FlatDto>();
        }

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);
        return await _repository.GetSocietyFlatsAsync(securityContext.SocietyId, wingId, floorId, cancellationToken);
    }

    public Task<(ResidentLookupResponseDto? Data, string? ErrorMessage)> LookupResidentAsync(
        int currentUserId,
        string? wing,
        string? flatNo,
        CancellationToken cancellationToken = default) =>
        LookupResidentAsync(currentUserId, wing, flatNo, floorId: null, cancellationToken);

    public async Task<(ResidentLookupResponseDto? Data, string? ErrorMessage)> LookupResidentAsync(
        int currentUserId,
        string? wing,
        string? flatNo,
        int? floorId,
        CancellationToken cancellationToken = default)
    {
        var trimmedFlat = flatNo?.Trim();
        if (string.IsNullOrWhiteSpace(wing) ||
            string.IsNullOrEmpty(trimmedFlat) ||
            (int.TryParse(trimmedFlat, NumberStyles.Integer, CultureInfo.InvariantCulture, out var numericFlat) && numericFlat <= 0))
        {
            return (null, "Wing and a valid flat number are required.");
        }

        if (floorId is <= 0)
        {
            return (null, "Selected floor is invalid.");
        }

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);
        var normalizedWing = wing.Trim().ToUpperInvariant();
        var flatNoString = trimmedFlat;

        var matchingFlatConfigIds = await _repository.GetActiveFlatConfigIdsByUnitAsync(
            securityContext.SocietyId, normalizedWing, flatNoString, floorId, cancellationToken);

        if (matchingFlatConfigIds.Count > 1)
        {
            return (null, $"Multiple active flats match Wing {normalizedWing} and Flat {flatNoString} across floors. Specify floorId to disambiguate.");
        }

        var residentMappings = await _repository.GetActiveApprovedResidentMappingsByUnitAsync(
            securityContext.SocietyId, normalizedWing, flatNoString, floorId, cancellationToken);

        var (resolved, resolutionError) = VisitorRequestMapper.ResolveSingleApprovedMapping(residentMappings);
        if (resolved?.Resident is null)
        {
            return (null, resolutionError ?? $"No approved resident found for Wing {normalizedWing} and Flat {flatNoString} in your society.");
        }

        var flatDisplay = resolved.SocietyWingFlatConfig?.FlatNumber ?? flatNoString;

        return (new ResidentLookupResponseDto
        {
            Id = resolved.Resident.Id,
            Name = resolved.Resident.Name,
            Wing = resolved.SocietyWingFlatConfig?.Wing?.Name ?? normalizedWing,
            FlatNo = flatDisplay,
            SocietyWingFlatConfigId = resolved.SocietyWingFlatConfigId,
            OwnershipType = resolved.OwnershipType
        }, null);
    }

    public async Task<(ResidentLookupResponseDto? Data, string? ErrorMessage)> LookupResidentByFlatConfigAsync(
        int currentUserId,
        int wingId,
        int floorId,
        int flatId,
        CancellationToken cancellationToken = default)
    {
        if (wingId <= 0 || floorId <= 0 || flatId <= 0)
        {
            return (null, "Wing, floor, and flat selections are required.");
        }

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);

        var config = await _repository.GetActiveFlatConfigByHierarchyAsync(
            securityContext.SocietyId, wingId, floorId, flatId, cancellationToken);

        if (config is null)
        {
            return (null, "No active flat configuration found for this unit in your society.");
        }

        var residentMappings = await _repository.GetActiveApprovedResidentMappingsForConfigAsync(config.Id, cancellationToken);
        var flatDisplay = config.FlatNumber ?? config.FlatType?.Type ?? string.Empty;

        if (residentMappings.Count == 0)
        {
            return (null, $"No approved resident found for Wing {config.Wing?.Name} Flat {flatDisplay} in your society.");
        }

        var (resolved, resolutionError) = VisitorRequestMapper.ResolveSingleApprovedMapping(residentMappings);
        if (resolved?.Resident is null)
        {
            return (null, resolutionError ?? "Unable to unambiguously resolve approved resident for this flat.");
        }

        return (new ResidentLookupResponseDto
        {
            Id = resolved.Resident.Id,
            Name = resolved.Resident.Name,
            Wing = config.Wing?.Name,
            FlatNo = flatDisplay,
            SocietyWingFlatConfigId = config.Id,
            OwnershipType = resolved.OwnershipType
        }, null);
    }
}
