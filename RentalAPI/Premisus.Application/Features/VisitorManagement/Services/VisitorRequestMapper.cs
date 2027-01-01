using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.VisitorManagement.Services;

internal static class VisitorRequestMapper
{
    public static async Task<VisitorStatus> GetRequiredStatusByCodeAsync(
        IVisitorRepository repository,
        string code,
        CancellationToken cancellationToken)
    {
        var normalizedCode = code.Trim().ToUpperInvariant();
        return await repository.GetStatusByCodeAsync(normalizedCode, cancellationToken)
            ?? throw new InvalidOperationException($"Visitor status code '{code}' not found in database.");
    }

    public static async Task<Resident> GetApprovedResidentBySysmUserIdAsync(
        IVisitorRepository repository,
        int sysmUserId,
        CancellationToken cancellationToken)
    {
        var user = await repository.GetActiveUserWithRoleAsync(sysmUserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Authenticated resident account is inactive or missing.");

        var roleCode = user.RoleNavigation?.Code ?? user.Role;
        if (!string.Equals(roleCode, AppRoles.Resident, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Only residents can perform this operation.");
        }

        var resident = await repository.GetResidentBySysmUserIdAsync(sysmUserId, cancellationToken)
            ?? throw new InvalidOperationException("Authenticated user is not registered as a resident.");

        if (!string.Equals(resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Resident account is not approved.");
        }

        return resident;
    }

    public static async Task<VisitorSecurityUserContext> GetSecurityUserContextAsync(
        IVisitorRepository repository,
        int sysmUserId,
        CancellationToken cancellationToken)
    {
        var user = await repository.GetActiveUserWithRoleAsync(sysmUserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Authenticated security user not found or inactive.");

        var roleCode = user.RoleNavigation?.Code ?? user.Role;
        if (!string.Equals(roleCode, AppRoles.Security, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Only security personnel can perform gate operations.");
        }

        var societyId = await repository.GetActiveSecuritySocietyIdAsync(sysmUserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Security user is not associated with any active society.");

        return new VisitorSecurityUserContext(user.Id, user.UserName, user.Email, societyId);
    }

    public static async Task<VisitorMonitoringScope> DeriveMonitoringScopeAsync(
        IVisitorRepository repository,
        int sysmUserId,
        CancellationToken cancellationToken)
    {
        var user = await repository.GetActiveUserWithRoleAsync(sysmUserId, cancellationToken)
            ?? throw new UnauthorizedAccessException("Authenticated user not found or inactive.");

        var roleCode = user.RoleNavigation?.Code ?? user.Role;

        if (string.Equals(roleCode, AppRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return new VisitorMonitoringScope(true, null);
        }

        if (string.Equals(roleCode, AppRoles.Security, StringComparison.OrdinalIgnoreCase))
        {
            var securitySocietyId = await repository.GetActiveSecuritySocietyIdAsync(sysmUserId, cancellationToken)
                ?? throw new UnauthorizedAccessException("Security user is not associated with any active society.");

            return new VisitorMonitoringScope(false, securitySocietyId);
        }

        if (string.Equals(roleCode, AppRoles.SocietyAdmin, StringComparison.OrdinalIgnoreCase))
        {
            var adminSocietyId = await repository.GetActiveSocietyAdminSocietyIdAsync(user, cancellationToken)
                ?? throw new UnauthorizedAccessException("SocietyAdmin is not associated with any active society.");

            return new VisitorMonitoringScope(false, adminSocietyId);
        }

        throw new UnauthorizedAccessException("You are not authorized to access society visitor records.");
    }

    public static (ResidentFlatMapping? Mapping, string? Error) ResolveSingleApprovedMapping(
        List<ResidentFlatMapping> residentMappings)
    {
        if (residentMappings.Count == 0)
        {
            return (null, null);
        }

        var primaryMappings = residentMappings.Where(m => m.IsPrimary).ToList();
        if (primaryMappings.Count == 1)
        {
            return (primaryMappings[0], null);
        }

        if (primaryMappings.Count > 1)
        {
            return (null, "Multiple primary approved residents are mapped to this flat. Please contact administration.");
        }

        if (residentMappings.Count == 1)
        {
            return (residentMappings[0], null);
        }

        return (null, "Multiple approved residents are mapped to this flat without a primary resident.");
    }

    public static async Task<List<VisitorRequestResponseDto>> MapListToDtoAsync(
        List<VisitorRequest> requests,
        IPhotoStorageService? photoStorage,
        IPhotoUrlSigner? photoUrlSigner,
        CancellationToken cancellationToken = default)
    {
        var list = new List<VisitorRequestResponseDto>(requests.Count);
        foreach (var request in requests)
        {
            var activeVisit = request.VisitorVisits?.OrderByDescending(v => v.CreatedDate).FirstOrDefault();
            list.Add(await MapRequestWithVisitToDtoAsync(request, activeVisit, photoStorage, photoUrlSigner, cancellationToken));
        }
        return list;
    }

    public static async Task<VisitorRequestResponseDto> MapRequestWithVisitToDtoAsync(
        VisitorRequest request,
        VisitorVisit? activeVisit,
        IPhotoStorageService? photoStorage,
        IPhotoUrlSigner? photoUrlSigner,
        CancellationToken cancellationToken = default)
    {
        var dto = MapRequestWithVisitToDto(request, activeVisit, photoUrlSigner: null);
        if (string.IsNullOrWhiteSpace(request.VisitorPhotoUrl))
        {
            dto.VisitorPhotoUrl = null;
            return dto;
        }

        if (photoStorage is not null)
        {
            dto.VisitorPhotoUrl = await photoStorage.GetReadUrlAsync(request.VisitorPhotoUrl, cancellationToken);
        }
        else if (photoUrlSigner is not null)
        {
            dto.VisitorPhotoUrl = photoUrlSigner.SignPhotoPath(request.VisitorPhotoUrl);
        }

        return dto;
    }

    public static List<VisitorRequestResponseDto> MapListToDto(
        List<VisitorRequest> requests,
        IPhotoUrlSigner? photoUrlSigner)
    {
        return requests.Select(request =>
        {
            var activeVisit = request.VisitorVisits?.OrderByDescending(v => v.CreatedDate).FirstOrDefault();
            return MapRequestWithVisitToDto(request, activeVisit, photoUrlSigner);
        }).ToList();
    }

    public static VisitorRequestResponseDto MapRequestWithVisitToDto(
        VisitorRequest request,
        VisitorVisit? activeVisit,
        IPhotoUrlSigner? photoUrlSigner)
    {
        var wingName = !string.IsNullOrWhiteSpace(request.Wing)
            ? request.Wing
            : request.SocietyWingFlatConfig?.Wing?.Name;

        var flatCode = ResolveFlatDisplay(request);
        var signedPhotoUrl = photoUrlSigner?.SignPhotoPath(request.VisitorPhotoUrl) ?? request.VisitorPhotoUrl;

        return new VisitorRequestResponseDto
        {
            Id = request.Id,
            VisitorName = request.VisitorName,
            VisitorPhone = request.VisitorPhone,
            Purpose = request.Purpose,
            Wing = wingName,
            FlatNo = flatCode,
            ResidentId = request.ResidentId,
            ResidentName = request.Resident?.Name ?? "Resident",
            SecurityUserId = request.SecurityUserId,
            SecurityUserName = request.SecurityUser?.UserName ?? request.SecurityUser?.Email,
            CreatedDate = SpecifyUtc(request.CreatedDate),
            RespondedDate = SpecifyUtc(request.RespondedDate),
            AcknowledgedDate = SpecifyUtc(request.AcknowledgedDate),
            VisitorPhotoUrl = signedPhotoUrl,
            SocietyId = request.SocietyId,
            SocietyName = request.Society?.SocName,
            SocietyWingFlatConfigId = request.SocietyWingFlatConfigId,
            VisitType = request.VisitType,
            ExpectedArrivalDateTime = SpecifyUtc(request.ExpectedArrivalDateTime),
            OTPExpiresAt = SpecifyUtc(request.OTPExpiresAt),
            OTPVerifiedAt = SpecifyUtc(request.OTPVerifiedAt),
            StatusId = request.StatusId,
            StatusCode = request.Status?.Code,
            StatusName = request.Status?.Name,
            CheckInDateTime = SpecifyUtc(activeVisit?.CheckInDateTime),
            CheckOutDateTime = SpecifyUtc(activeVisit?.CheckOutDateTime)
        };
    }

    public static string? ResolveFlatDisplay(VisitorRequest request)
    {
        if (!string.IsNullOrWhiteSpace(request.SocietyWingFlatConfig?.FlatNumber))
        {
            return request.SocietyWingFlatConfig.FlatNumber;
        }

        if (request.FlatNo is > 0)
        {
            return request.FlatNo.Value.ToString();
        }

        return request.SocietyWingFlatConfig?.FlatType?.Type;
    }

    public static DateTime NormalizeInputUtc(DateTime dt)
    {
        return dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
    }

    public static DateTime SpecifyUtc(DateTime dt) => UtcDateTime.SpecifyUtc(dt);

    public static DateTime? SpecifyUtc(DateTime? dt) => UtcDateTime.SpecifyUtc(dt);
}
