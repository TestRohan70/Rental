using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Domain.Exceptions;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.VisitorManagement.Services;

/// <summary>
/// Application orchestration service for planned/unplanned visitor pass creation, approvals, OTP verification, and gate check-in/out.
/// </summary>
public sealed class VisitorWorkflowService : IVisitorWorkflowService
{
    private readonly IVisitorRepository _repository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly IPhotoStorageService _photoStorage;
    private readonly INotificationService _notificationService;
    private readonly IAppLogger<VisitorWorkflowService> _logger;
    private readonly IPhotoUrlSigner? _photoUrlSigner;
    private readonly IOtpAttemptTracker? _otpAttemptTracker;

    public VisitorWorkflowService(
        IVisitorRepository repository,
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher,
        IPhotoStorageService photoStorage,
        INotificationService notificationService,
        IAppLogger<VisitorWorkflowService> logger,
        IPhotoUrlSigner? photoUrlSigner = null,
        IOtpAttemptTracker? otpAttemptTracker = null)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
        _photoStorage = photoStorage;
        _notificationService = notificationService;
        _logger = logger;
        _photoUrlSigner = photoUrlSigner;
        _otpAttemptTracker = otpAttemptTracker;
    }

    private static string? NormalizePhone(string? value)
    {
        var phone = value?.Trim();
        if (string.IsNullOrEmpty(phone)) return null;
        if (phone.Length > 20)
            throw new InvalidOperationException("Visitor phone cannot exceed 20 characters.");
        return phone;
    }

    public async Task<PlannedVisitorResponseDto> CreatePlannedAsync(
        int currentUserId,
        CreatePlannedVisitorRequestDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var phone = NormalizePhone(dto.VisitorPhone);
        if (string.IsNullOrWhiteSpace(dto.VisitorName))
        {
            throw new InvalidOperationException("Visitor name is required.");
        }

        var resident = await _repository.GetResidentBySysmUserIdAsync(currentUserId, cancellationToken)
            ?? throw new InvalidOperationException("Authenticated user is not registered as a resident.");

        if (!string.Equals(resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Only approved residents can create planned visitor passes.");
        }

        var activeMappings = await _repository.GetActiveResidentFlatMappingsWithConfigAsync(resident.Id, cancellationToken);
        if (activeMappings.Count == 0)
        {
            throw new InvalidOperationException("No active flat is mapped to the authenticated resident.");
        }

        var resolvedMapping = ResolveResidentFlatMapping(activeMappings);
        if (resolvedMapping.SocietyWingFlatConfig is null)
        {
            throw new InvalidOperationException("Unable to resolve active flat configuration for the authenticated resident.");
        }

        var approvedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Approved, cancellationToken);

        var societyId = resolvedMapping.SocietyWingFlatConfig.SocietyId;
        var plainOtp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var otpHash = _passwordHasher.HashPassword(plainOtp);
        var otpExpiresAt = DateTime.UtcNow.AddHours(24);

        var wingName = resolvedMapping.SocietyWingFlatConfig.Wing?.Name ?? string.Empty;
        var flatCode = resolvedMapping.SocietyWingFlatConfig.FlatNumber
            ?? resolvedMapping.SocietyWingFlatConfig.FlatType?.Type
            ?? string.Empty;
        int? flatNo = int.TryParse(flatCode, out int parsedFlatNo) ? parsedFlatNo : null;

        var expectedArrival = dto.ExpectedArrivalDateTime.HasValue
            ? VisitorRequestMapper.NormalizeInputUtc(dto.ExpectedArrivalDateTime.Value)
            : DateTime.UtcNow;

        var request = new VisitorRequest
        {
            VisitorName = dto.VisitorName.Trim(),
            VisitorPhone = phone,
            Purpose = string.IsNullOrWhiteSpace(dto.Purpose) ? null : dto.Purpose.Trim(),
            Wing = wingName,
            FlatNo = flatNo,
            ResidentId = resident.Id,
            SecurityUserId = null,
            SocietyId = societyId,
            SocietyWingFlatConfigId = resolvedMapping.SocietyWingFlatConfigId,
            VisitType = "PLANNED",
            ExpectedArrivalDateTime = expectedArrival,
            OTPHash = otpHash,
            OTPExpiresAt = otpExpiresAt,
            OTPVerifiedAt = null,
            StatusId = approvedStatus.Id,
            CreatedDate = DateTime.UtcNow
        };

        await _repository.AddVisitorRequestAsync(request, cancellationToken);
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await NotifySafelyAsync(
            () => _notificationService.CreatePlannedVisitorCreatedNotification(request),
            "CreatePlanned",
            request.Id);

        return new PlannedVisitorResponseDto
        {
            Message = "Planned visitor pass created successfully",
            VisitorRequestId = request.Id,
            Otp = plainOtp,
            OtpExpiresAt = otpExpiresAt
        };
    }

    public async Task<VisitorRequestResponseDto> CreateUnplannedAsync(
        int currentUserId,
        CreateUnplannedVisitorRequestDto dto,
        FileUploadPayload? photo,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var phone = NormalizePhone(dto.VisitorPhone);
        if (string.IsNullOrWhiteSpace(dto.VisitorName))
        {
            throw new InvalidOperationException("Visitor name is required.");
        }

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);

        var flatConfig = await _repository.GetActiveFlatConfigInSocietyAsync(
            dto.SocietyWingFlatConfigId, securityContext.SocietyId, cancellationToken)
            ?? throw new InvalidOperationException("Selected flat configuration is invalid or does not belong to your society.");

        var residentMappings = await _repository.GetActiveApprovedResidentMappingsForConfigAsync(
            dto.SocietyWingFlatConfigId, cancellationToken);

        var targetResident = ResolveTargetApprovedResident(residentMappings);
        var pendingStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Pending, cancellationToken);

        var uploadResult = photo is not null
            ? await _photoStorage.SaveAsync(new PhotoUploadRequest(photo, securityContext.SocietyId), cancellationToken)
            : null;
        string? photoUrl = uploadResult?.ObjectKey;

        var wingName = flatConfig.Wing?.Name ?? string.Empty;
        var flatCode = flatConfig.FlatNumber ?? flatConfig.FlatType?.Type ?? string.Empty;
        int? flatNo = int.TryParse(flatCode, out int parsedFlatNo) ? parsedFlatNo : null;

        var request = new VisitorRequest
        {
            VisitorName = dto.VisitorName.Trim(),
            VisitorPhone = phone,
            Purpose = string.IsNullOrWhiteSpace(dto.Purpose) ? null : dto.Purpose.Trim(),
            Wing = wingName,
            FlatNo = flatNo,
            ResidentId = targetResident.Id,
            SecurityUserId = securityContext.UserId,
            SocietyId = securityContext.SocietyId,
            SocietyWingFlatConfigId = dto.SocietyWingFlatConfigId,
            VisitType = "UNPLANNED",
            ExpectedArrivalDateTime = DateTime.UtcNow,
            VisitorPhotoUrl = photoUrl,
            StatusId = pendingStatus.Id,
            CreatedDate = DateTime.UtcNow
        };

        try
        {
            await _repository.AddVisitorRequestAsync(request, cancellationToken);
            await _unitOfWork.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            await DeleteSavedPhotoSafelyAsync(photoUrl);
            throw;
        }

        await NotifySafelyAsync(
            () => _notificationService.CreateUnplannedVisitorNotification(request),
            "CreateUnplanned",
            request.Id);

        return await LoadAndMapRequestDtoAsync(request, cancellationToken);
    }

    public async Task<VisitorRequestResponseDto?> ApproveUnplannedAsync(
        int currentUserId,
        int requestId,
        CancellationToken cancellationToken = default)
    {
        var resident = await VisitorRequestMapper.GetApprovedResidentBySysmUserIdAsync(_repository, currentUserId, cancellationToken);
        var request = await _repository.GetResidentOwnedRequestForUpdateAsync(requestId, resident.Id, cancellationToken);

        if (request is null)
        {
            return null;
        }

        if (!string.Equals(request.VisitType, "UNPLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only unplanned visitor requests can be approved.");
        }

        var pendingStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Pending, cancellationToken);
        if (request.StatusId != pendingStatus.Id)
        {
            throw new InvalidOperationException("Only pending visitor requests can be approved.");
        }

        var approvedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Approved, cancellationToken);
        request.StatusId = approvedStatus.Id;
        request.RespondedDate = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await NotifySafelyAsync(
            () => _notificationService.CreateUnplannedVisitorApprovedNotification(request),
            "ApproveUnplanned",
            request.Id);

        return await LoadAndMapRequestDtoAsync(request, cancellationToken);
    }

    public async Task<VisitorRequestResponseDto?> RejectUnplannedAsync(
        int currentUserId,
        int requestId,
        CancellationToken cancellationToken = default)
    {
        var resident = await VisitorRequestMapper.GetApprovedResidentBySysmUserIdAsync(_repository, currentUserId, cancellationToken);
        var request = await _repository.GetResidentOwnedRequestForUpdateAsync(requestId, resident.Id, cancellationToken);

        if (request is null)
        {
            return null;
        }

        if (!string.Equals(request.VisitType, "UNPLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only unplanned visitor requests can be rejected.");
        }

        var pendingStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Pending, cancellationToken);
        if (request.StatusId != pendingStatus.Id)
        {
            throw new InvalidOperationException("Only pending visitor requests can be rejected.");
        }

        var rejectedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Rejected, cancellationToken);
        request.StatusId = rejectedStatus.Id;
        request.RespondedDate = DateTime.UtcNow;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        await NotifySafelyAsync(
            () => _notificationService.CreateUnplannedVisitorRejectedNotification(request),
            "RejectUnplanned",
            request.Id);

        return await LoadAndMapRequestDtoAsync(request, cancellationToken);
    }

    public async Task<VisitorRequestResponseDto?> CancelPlannedAsync(
        int currentUserId,
        int requestId,
        CancellationToken cancellationToken = default)
    {
        var resident = await VisitorRequestMapper.GetApprovedResidentBySysmUserIdAsync(_repository, currentUserId, cancellationToken);
        var request = await _repository.GetResidentOwnedRequestForUpdateAsync(requestId, resident.Id, cancellationToken);

        if (request is null)
        {
            return null;
        }

        if (!string.Equals(request.VisitType, "PLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only planned visitor passes can be cancelled.");
        }

        var approvedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Approved, cancellationToken);
        var pendingStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Pending, cancellationToken);

        if (request.StatusId != approvedStatus.Id && request.StatusId != pendingStatus.Id)
        {
            throw new InvalidOperationException("Only active approved or pending planned visitor passes can be cancelled.");
        }

        var cancelledStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Cancelled, cancellationToken);
        request.StatusId = cancelledStatus.Id;

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return await LoadAndMapRequestDtoAsync(request, cancellationToken);
    }

    public async Task<bool> VerifyOtpAsync(
        int currentUserId,
        VerifyOtpDto dto,
        CancellationToken cancellationToken = default)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.Otp))
        {
            throw new InvalidOperationException("OTP is required.");
        }

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);

        var request = await _repository.GetSocietyRequestForUpdateAsync(dto.VisitorRequestId, securityContext.SocietyId, cancellationToken)
            ?? throw new KeyNotFoundException("Visitor request not found for your society.");

        if (!string.Equals(request.VisitType, "PLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("OTP verification is only valid for PLANNED visitor passes.");
        }

        var approvedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Approved, cancellationToken);
        if (request.StatusId != approvedStatus.Id)
        {
            throw new InvalidOperationException("Visitor pass is not in APPROVED state.");
        }

        if (request.OTPVerifiedAt.HasValue)
        {
            throw new InvalidOperationException("OTP has already been verified and single-used.");
        }

        var utcNow = DateTime.UtcNow;

        if (request.OTPExpiresAt.HasValue && VisitorRequestMapper.SpecifyUtc(request.OTPExpiresAt.Value) < utcNow)
        {
            var expiredStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
                _repository, VisitorStatusConstants.Expired, cancellationToken);
            request.StatusId = expiredStatus.Id;
            await _unitOfWork.SaveChangesAsync(cancellationToken);
            _otpAttemptTracker?.Reset(request.Id);
            throw new InvalidOperationException("OTP has expired.");
        }

        if (string.IsNullOrEmpty(request.OTPHash))
        {
            throw new InvalidOperationException("No OTP hash exists for this request.");
        }

        if (_otpAttemptTracker is not null && _otpAttemptTracker.IsLockedOut(request.Id, utcNow))
        {
            throw new TooManyAttemptsDomainException(
                "Too many invalid OTP attempts. OTP verification is temporarily locked. Please try again later.");
        }

        if (!_passwordHasher.VerifyStrictHash(request.OTPHash, dto.Otp.Trim()))
        {
            if (_otpAttemptTracker is not null)
            {
                var (isLockedOut, failedAttempts) = _otpAttemptTracker.RecordFailedAttempt(request.Id, utcNow);
                if (isLockedOut)
                {
                    _logger.LogWarning(
                        null,
                        "VisitorRequest {VisitorRequestId} in Society {SocietyId} temporarily locked after {FailedAttempts} failed OTP attempts.",
                        request.Id,
                        securityContext.SocietyId,
                        failedAttempts);
                    throw new TooManyAttemptsDomainException(
                        "Too many invalid OTP attempts. OTP verification is temporarily locked. Please try again later.");
                }
            }

            throw new InvalidOperationException("Invalid OTP entered.");
        }

        _otpAttemptTracker?.Reset(request.Id);
        request.OTPVerifiedAt = utcNow;
        await _unitOfWork.SaveChangesAsync(cancellationToken);

        return true;
    }

    public async Task<VisitorVisitResponseDto> CheckInAsync(
        int currentUserId,
        CheckInDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);

        var request = await _repository.GetSocietyRequestWithConfigForUpdateAsync(dto.VisitorRequestId, securityContext.SocietyId, cancellationToken)
            ?? throw new KeyNotFoundException("Visitor request not found for your society.");

        var approvedStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.Approved, cancellationToken);
        var checkedInStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.CheckedIn, cancellationToken);

        if (request.StatusId != approvedStatus.Id)
        {
            throw new InvalidOperationException("Only APPROVED visitor requests can be checked in.");
        }

        if (string.Equals(request.VisitType, "PLANNED", StringComparison.OrdinalIgnoreCase) &&
            !request.OTPVerifiedAt.HasValue)
        {
            throw new InvalidOperationException("OTP must be verified prior to check-in for planned visitors.");
        }

        if (await _repository.HasActiveVisitAsync(request.Id, cancellationToken))
        {
            throw new InvalidOperationException("Visitor is already checked in.");
        }

        var now = DateTime.UtcNow;
        var visit = new VisitorVisit
        {
            VisitorRequestId = request.Id,
            CheckInDateTime = now,
            CheckInSecurityUserId = securityContext.UserId,
            Gate = string.IsNullOrWhiteSpace(dto.Gate) ? "Main Gate" : dto.Gate.Trim(),
            StatusId = checkedInStatus.Id,
            CreatedDate = now
        };

        await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            request.StatusId = checkedInStatus.Id;
            request.SecurityUserId ??= securityContext.UserId;
            request.AcknowledgedDate = now;

            await _repository.AddVisitorVisitAsync(visit, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);
        }, cancellationToken);

        await NotifySafelyAsync(
            () => _notificationService.CreateVisitorCheckedInNotification(request),
            "CheckIn",
            request.Id);

        var wing = request.Wing ?? request.SocietyWingFlatConfig?.Wing?.Name;
        var flat = VisitorRequestMapper.ResolveFlatDisplay(request);

        return new VisitorVisitResponseDto
        {
            Id = visit.Id,
            VisitorRequestId = request.Id,
            VisitorName = request.VisitorName,
            Wing = wing,
            FlatNo = flat,
            CheckInDateTime = VisitorRequestMapper.SpecifyUtc(visit.CheckInDateTime),
            CheckOutDateTime = null,
            CheckInSecurityUserId = securityContext.UserId,
            CheckInSecurityUserName = securityContext.UserName ?? securityContext.Email,
            Gate = visit.Gate,
            StatusId = checkedInStatus.Id,
            StatusCode = checkedInStatus.Code,
            StatusName = checkedInStatus.Name,
            CreatedDate = VisitorRequestMapper.SpecifyUtc(visit.CreatedDate)
        };
    }

    public async Task<VisitorVisitResponseDto> CheckOutAsync(
        int currentUserId,
        CheckOutDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var securityContext = await VisitorRequestMapper.GetSecurityUserContextAsync(_repository, currentUserId, cancellationToken);

        var request = await _repository.GetSocietyRequestWithConfigForUpdateAsync(dto.VisitorRequestId, securityContext.SocietyId, cancellationToken)
            ?? throw new KeyNotFoundException("Visitor request not found for your society.");

        var checkedInStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.CheckedIn, cancellationToken);
        if (request.StatusId != checkedInStatus.Id)
        {
            throw new InvalidOperationException("Only currently checked-in visitors can be checked out.");
        }

        var activeVisit = await _repository.GetActiveVisitForUpdateAsync(request.Id, cancellationToken)
            ?? throw new InvalidOperationException("No active check-in session found for this visitor.");

        var checkedOutStatus = await VisitorRequestMapper.GetRequiredStatusByCodeAsync(
            _repository, VisitorStatusConstants.CheckedOut, cancellationToken);

        await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            activeVisit.CheckOutDateTime = DateTime.UtcNow;
            activeVisit.CheckOutSecurityUserId = securityContext.UserId;
            activeVisit.StatusId = checkedOutStatus.Id;
            request.StatusId = checkedOutStatus.Id;

            await _unitOfWork.SaveChangesAsync(innerCt);
        }, cancellationToken);

        await NotifySafelyAsync(
            () => _notificationService.CreateVisitorCheckedOutNotification(request),
            "CheckOut",
            request.Id);

        var wing = request.Wing ?? request.SocietyWingFlatConfig?.Wing?.Name;
        var flat = VisitorRequestMapper.ResolveFlatDisplay(request);

        return new VisitorVisitResponseDto
        {
            Id = activeVisit.Id,
            VisitorRequestId = request.Id,
            VisitorName = request.VisitorName,
            Wing = wing,
            FlatNo = flat,
            CheckInDateTime = VisitorRequestMapper.SpecifyUtc(activeVisit.CheckInDateTime),
            CheckOutDateTime = VisitorRequestMapper.SpecifyUtc(activeVisit.CheckOutDateTime),
            CheckInSecurityUserId = activeVisit.CheckInSecurityUserId,
            CheckOutSecurityUserId = securityContext.UserId,
            CheckOutSecurityUserName = securityContext.UserName ?? securityContext.Email,
            Gate = activeVisit.Gate,
            StatusId = checkedOutStatus.Id,
            StatusCode = checkedOutStatus.Code,
            StatusName = checkedOutStatus.Name,
            CreatedDate = VisitorRequestMapper.SpecifyUtc(activeVisit.CreatedDate)
        };
    }

    private async Task<VisitorRequestResponseDto> LoadAndMapRequestDtoAsync(
        VisitorRequest fallbackRequest,
        CancellationToken cancellationToken)
    {
        var hydrated = await _repository.GetRequestWithDetailsByIdAsync(fallbackRequest.Id, cancellationToken)
            ?? fallbackRequest;
        var activeVisit = hydrated.VisitorVisits?.OrderByDescending(v => v.CreatedDate).FirstOrDefault();
        return await VisitorRequestMapper.MapRequestWithVisitToDtoAsync(
            hydrated, activeVisit, _photoStorage, _photoUrlSigner, cancellationToken);
    }

    private async Task NotifySafelyAsync(Func<Task> notifyAction, string operationName, int requestId)
    {
        try
        {
            await notifyAction();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogError(
                ex,
                "Post-commit notification failed during {Operation} for VisitorRequestId {RequestId}.",
                operationName,
                requestId);
        }
    }

    private async Task DeleteSavedPhotoSafelyAsync(string? photoUrl)
    {
        if (string.IsNullOrWhiteSpace(photoUrl))
        {
            return;
        }

        try
        {
            await _photoStorage.DeleteAsync(photoUrl, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to delete orphaned visitor photo {PhotoUrl} after database persistence failure.",
                photoUrl);
        }
    }

    private static ResidentFlatMapping ResolveResidentFlatMapping(List<ResidentFlatMapping> activeMappings)
    {
        var primaryMappings = activeMappings.Where(m => m.IsPrimary).ToList();

        if (primaryMappings.Count == 1)
        {
            return primaryMappings[0];
        }

        if (primaryMappings.Count > 1)
        {
            throw new InvalidOperationException("Multiple primary flats found for the authenticated resident. Please contact administration.");
        }

        if (activeMappings.Count == 1)
        {
            return activeMappings[0];
        }

        throw new InvalidOperationException("Multiple active flats found for the authenticated resident. Please configure a primary flat.");
    }

    private static Resident ResolveTargetApprovedResident(List<ResidentFlatMapping> residentMappings)
    {
        var primaryMappings = residentMappings.Where(m => m.IsPrimary).ToList();

        if (primaryMappings.Count == 1 && primaryMappings[0].Resident is not null)
        {
            return primaryMappings[0].Resident!;
        }

        if (primaryMappings.Count > 1)
        {
            throw new InvalidOperationException("Multiple primary approved residents found for this flat. Please contact administration.");
        }

        if (residentMappings.Count == 1 && residentMappings[0].Resident is not null)
        {
            return residentMappings[0].Resident!;
        }

        if (residentMappings.Count > 1)
        {
            throw new InvalidOperationException("Multiple approved residents found for this flat without a primary resident.");
        }

        throw new InvalidOperationException("No approved resident found for this flat.");
    }
}
