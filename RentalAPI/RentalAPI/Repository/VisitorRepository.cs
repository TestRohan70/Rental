using Microsoft.EntityFrameworkCore;
using RentalAPI.Constants;
using RentalAPI.DTO;
using RentalAPI.Models;
using RentalAPI.Repository.IRepository;
using RentalAPI.Services;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace RentalAPI.Repository;

public class VisitorRepository : IVisitorRepository
{
    private readonly AppDbContext _context;
    private readonly INotificationService _notificationService;

    public VisitorRepository(AppDbContext context, INotificationService notificationService)
    {
        _context = context;
        _notificationService = notificationService;
    }

    public async Task<PlannedVisitorResponseDto> CreatePlannedAsync(int currentUserId, CreatePlannedVisitorRequestDto dto)
    {
        if (dto == null)
        {
            throw new ArgumentNullException(nameof(dto));
        }

        if (string.IsNullOrWhiteSpace(dto.VisitorName))
        {
            throw new InvalidOperationException("Visitor name is required.");
        }

        var trimmedPhone = string.IsNullOrWhiteSpace(dto.VisitorPhone) ? null : dto.VisitorPhone.Trim();
        if (trimmedPhone != null && trimmedPhone.Length > 20)
        {
            throw new InvalidOperationException("Visitor phone number must be 20 characters or fewer.");
        }

        var resident = await GetResidentBySysmUserIdAsync(currentUserId);
        if (resident == null)
        {
            throw new InvalidOperationException("Authenticated user is not registered as a resident.");
        }

        if (!string.Equals(resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Only approved residents can create planned visitor passes.");
        }

        var activeMappings = await _context.ResidentFlatMappings
            .AsNoTracking()
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.Wing)
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.FlatType)
            .Where(m => m.ResidentId == resident.Id && m.IsActive && m.SocietyWingFlatConfig.IsActive)
            .ToListAsync();

        if (activeMappings.Count == 0)
        {
            throw new InvalidOperationException("No active flat is mapped to the authenticated resident.");
        }

        ResidentFlatMapping? resolvedMapping = null;
        var primaryMappings = activeMappings.Where(m => m.IsPrimary).ToList();

        if (primaryMappings.Count == 1)
        {
            resolvedMapping = primaryMappings[0];
        }
        else if (primaryMappings.Count > 1)
        {
            throw new InvalidOperationException("Multiple primary flats found for the authenticated resident. Please contact administration.");
        }
        else if (activeMappings.Count == 1)
        {
            resolvedMapping = activeMappings[0];
        }
        else
        {
            throw new InvalidOperationException("Multiple active flats found for the authenticated resident. Please configure a primary flat.");
        }

        if (resolvedMapping == null || resolvedMapping.SocietyWingFlatConfig == null)
        {
            throw new InvalidOperationException("Unable to resolve active flat configuration for the authenticated resident.");
        }

        var approvedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Approved);
        var societyId = resolvedMapping.SocietyWingFlatConfig.SocietyId;

        var plainOtp = RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        var otpHash = BCrypt.Net.BCrypt.HashPassword(plainOtp);
        var otpExpiresAt = DateTime.UtcNow.AddHours(24);

        var wingName = resolvedMapping.SocietyWingFlatConfig.Wing?.Name ?? string.Empty;
        var flatCode = resolvedMapping.SocietyWingFlatConfig.FlatNumber ?? resolvedMapping.SocietyWingFlatConfig.FlatType?.Type ?? string.Empty;
        int? flatNo = int.TryParse(flatCode, out int parsedFlatNo) ? parsedFlatNo : null;

        var expectedArrival = dto.ExpectedArrivalDateTime.HasValue
            ? NormalizeInputUtc(dto.ExpectedArrivalDateTime.Value)
            : DateTime.UtcNow;

        var request = new VisitorRequest
        {
            VisitorName = dto.VisitorName.Trim(),
            VisitorPhone = trimmedPhone,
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

        await _context.VisitorRequests.AddAsync(request);
        await _context.SaveChangesAsync();

        await _notificationService.CreatePlannedVisitorCreatedNotification(request);

        return new PlannedVisitorResponseDto
        {
            Message = "Planned visitor pass created successfully",
            VisitorRequestId = request.Id,
            Otp = plainOtp,
            OtpExpiresAt = otpExpiresAt
        };
    }

    public async Task<VisitorRequestResponseDto> CreateUnplannedAsync(int currentUserId, CreateUnplannedVisitorRequestDto dto, string? photoUrl)
    {
        if (dto == null)
        {
            throw new ArgumentNullException(nameof(dto));
        }

        if (string.IsNullOrWhiteSpace(dto.VisitorName))
        {
            throw new InvalidOperationException("Visitor name is required.");
        }

        var trimmedPhone = string.IsNullOrWhiteSpace(dto.VisitorPhone) ? null : dto.VisitorPhone.Trim();
        if (trimmedPhone != null && trimmedPhone.Length > 20)
        {
            throw new InvalidOperationException("Visitor phone number must be 20 characters or fewer.");
        }

        var (securityUser, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var flatConfig = await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Include(c => c.Wing)
            .Include(c => c.Floor)
            .Include(c => c.FlatType)
            .FirstOrDefaultAsync(c =>
                c.Id == dto.SocietyWingFlatConfigId &&
                c.SocietyId == societyId &&
                c.IsActive &&
                c.Wing.IsActive &&
                c.Wing.SocietyID == societyId &&
                c.Floor.IsActive &&
                c.Floor.SocietyID == societyId &&
                c.Floor.WingID == c.WingId);

        if (flatConfig == null)
        {
            throw new InvalidOperationException("Selected flat configuration is invalid or does not belong to your society.");
        }

        var residentMappings = await _context.ResidentFlatMappings
            .AsNoTracking()
            .Include(m => m.Resident)
            .Where(m => m.SocietyWingFlatConfigId == dto.SocietyWingFlatConfigId &&
                        m.IsActive &&
                        m.Resident != null &&
                        m.Resident.Status != null &&
                        m.Resident.Status.ToUpper() == "APPROVED")
            .ToListAsync();

        var primaryMappings = residentMappings.Where(m => m.IsPrimary).ToList();
        Resident? targetResident = null;

        if (primaryMappings.Count == 1)
        {
            targetResident = primaryMappings[0].Resident;
        }
        else if (primaryMappings.Count > 1)
        {
            throw new InvalidOperationException("Multiple primary approved residents found for this flat. Please contact administration.");
        }
        else if (residentMappings.Count == 1)
        {
            targetResident = residentMappings[0].Resident;
        }
        else if (residentMappings.Count > 1)
        {
            throw new InvalidOperationException("Multiple approved residents found for this flat without a primary resident.");
        }

        if (targetResident == null)
        {
            throw new InvalidOperationException("No approved resident found for this flat.");
        }

        var pendingStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Pending);
        var wingName = flatConfig.Wing?.Name ?? string.Empty;
        var flatCode = flatConfig.FlatNumber ?? flatConfig.FlatType?.Type ?? string.Empty;
        int? flatNo = int.TryParse(flatCode, out int parsedFlatNo) ? parsedFlatNo : null;

        var request = new VisitorRequest
        {
            VisitorName = dto.VisitorName.Trim(),
            VisitorPhone = trimmedPhone,
            Purpose = string.IsNullOrWhiteSpace(dto.Purpose) ? null : dto.Purpose.Trim(),
            Wing = wingName,
            FlatNo = flatNo,
            ResidentId = targetResident.Id,
            SecurityUserId = securityUser.Id,
            SocietyId = societyId,
            SocietyWingFlatConfigId = dto.SocietyWingFlatConfigId,
            VisitType = "UNPLANNED",
            ExpectedArrivalDateTime = DateTime.UtcNow,
            VisitorPhotoUrl = photoUrl,
            StatusId = pendingStatus.Id,
            CreatedDate = DateTime.UtcNow
        };

        await _context.VisitorRequests.AddAsync(request);
        await _context.SaveChangesAsync();

        await _notificationService.CreateUnplannedVisitorNotification(request);

        return await MapToResponseDtoAsync(request);
    }

    public async Task<VisitorRequestResponseDto?> ApproveUnplannedAsync(int currentUserId, int requestId)
    {
        var resident = await GetApprovedResidentBySysmUserIdAsync(currentUserId);

        var request = await _context.VisitorRequests
            .FirstOrDefaultAsync(r => r.Id == requestId && r.ResidentId == resident.Id);

        if (request == null)
        {
            return null;
        }

        if (!string.Equals(request.VisitType, "UNPLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only unplanned visitor requests can be approved.");
        }

        var pendingStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Pending);
        if (request.StatusId != pendingStatus.Id)
        {
            throw new InvalidOperationException("Only pending visitor requests can be approved.");
        }

        var approvedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Approved);
        request.StatusId = approvedStatus.Id;
        request.RespondedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        await _notificationService.CreateUnplannedVisitorApprovedNotification(request);

        return await MapToResponseDtoAsync(request);
    }

    public async Task<VisitorRequestResponseDto?> RejectUnplannedAsync(int currentUserId, int requestId)
    {
        var resident = await GetApprovedResidentBySysmUserIdAsync(currentUserId);

        var request = await _context.VisitorRequests
            .FirstOrDefaultAsync(r => r.Id == requestId && r.ResidentId == resident.Id);

        if (request == null)
        {
            return null;
        }

        if (!string.Equals(request.VisitType, "UNPLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only unplanned visitor requests can be rejected.");
        }

        var pendingStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Pending);
        if (request.StatusId != pendingStatus.Id)
        {
            throw new InvalidOperationException("Only pending visitor requests can be rejected.");
        }

        var rejectedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Rejected);
        request.StatusId = rejectedStatus.Id;
        request.RespondedDate = DateTime.UtcNow;

        await _context.SaveChangesAsync();

        await _notificationService.CreateUnplannedVisitorRejectedNotification(request);

        return await MapToResponseDtoAsync(request);
    }

    public async Task<VisitorRequestResponseDto?> CancelPlannedAsync(int currentUserId, int requestId)
    {
        var resident = await GetApprovedResidentBySysmUserIdAsync(currentUserId);

        var request = await _context.VisitorRequests
            .FirstOrDefaultAsync(r => r.Id == requestId && r.ResidentId == resident.Id);

        if (request == null)
        {
            return null;
        }

        if (!string.Equals(request.VisitType, "PLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Only planned visitor passes can be cancelled.");
        }

        var approvedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Approved);
        var pendingStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Pending);

        if (request.StatusId != approvedStatus.Id && request.StatusId != pendingStatus.Id)
        {
            throw new InvalidOperationException("Only active approved or pending planned visitor passes can be cancelled.");
        }

        var cancelledStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Cancelled);
        request.StatusId = cancelledStatus.Id;

        await _context.SaveChangesAsync();

        return await MapToResponseDtoAsync(request);
    }

    public async Task<bool> VerifyOtpAsync(int currentUserId, VerifyOtpDto dto)
    {
        if (dto == null || string.IsNullOrWhiteSpace(dto.Otp))
        {
            throw new InvalidOperationException("OTP is required.");
        }

        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var request = await _context.VisitorRequests
            .FirstOrDefaultAsync(r => r.Id == dto.VisitorRequestId && r.SocietyId == societyId);

        if (request == null)
        {
            throw new KeyNotFoundException("Visitor request not found for your society.");
        }

        if (!string.Equals(request.VisitType, "PLANNED", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("OTP verification is only valid for PLANNED visitor passes.");
        }

        var approvedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Approved);
        if (request.StatusId != approvedStatus.Id)
        {
            throw new InvalidOperationException("Visitor pass is not in APPROVED state.");
        }

        if (request.OTPVerifiedAt.HasValue)
        {
            throw new InvalidOperationException("OTP has already been verified and single-used.");
        }

        if (request.OTPExpiresAt.HasValue && SpecifyUtc(request.OTPExpiresAt.Value) < DateTime.UtcNow)
        {
            var expiredStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Expired);
            request.StatusId = expiredStatus.Id;
            await _context.SaveChangesAsync();
            throw new InvalidOperationException("OTP has expired.");
        }

        if (string.IsNullOrEmpty(request.OTPHash))
        {
            throw new InvalidOperationException("No OTP hash exists for this request.");
        }

        bool isValid;
        try
        {
            isValid = BCrypt.Net.BCrypt.Verify(dto.Otp.Trim(), request.OTPHash);
        }
        catch
        {
            isValid = false;
        }

        if (!isValid)
        {
            throw new InvalidOperationException("Invalid OTP entered.");
        }

        request.OTPVerifiedAt = DateTime.UtcNow;
        await _context.SaveChangesAsync();

        return true;
    }

    public async Task<VisitorVisitResponseDto> CheckInAsync(int currentUserId, CheckInDto dto)
    {
        if (dto == null)
        {
            throw new ArgumentNullException(nameof(dto));
        }

        var (securityUser, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var request = await _context.VisitorRequests
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .FirstOrDefaultAsync(r => r.Id == dto.VisitorRequestId && r.SocietyId == societyId);

        if (request == null)
        {
            throw new KeyNotFoundException("Visitor request not found for your society.");
        }

        var approvedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Approved);
        var checkedInStatus = await GetStatusByCodeAsync(VisitorStatusConstants.CheckedIn);

        if (request.StatusId != approvedStatus.Id)
        {
            throw new InvalidOperationException("Only APPROVED visitor requests can be checked in.");
        }

        if (string.Equals(request.VisitType, "PLANNED", StringComparison.OrdinalIgnoreCase))
        {
            if (!request.OTPVerifiedAt.HasValue)
            {
                throw new InvalidOperationException("OTP must be verified prior to check-in for planned visitors.");
            }
        }

        var activeVisitExists = await _context.VisitorVisits
            .AnyAsync(v => v.VisitorRequestId == request.Id && v.CheckInDateTime != null && v.CheckOutDateTime == null);

        if (activeVisitExists)
        {
            throw new InvalidOperationException("Visitor is already checked in.");
        }

        var now = DateTime.UtcNow;
        var visit = new VisitorVisit
        {
            VisitorRequestId = request.Id,
            CheckInDateTime = now,
            CheckInSecurityUserId = securityUser.Id,
            Gate = string.IsNullOrWhiteSpace(dto.Gate) ? "Main Gate" : dto.Gate.Trim(),
            StatusId = checkedInStatus.Id,
            CreatedDate = now
        };

        request.StatusId = checkedInStatus.Id;
        request.SecurityUserId ??= securityUser.Id;
        request.AcknowledgedDate = now;

        await _context.VisitorVisits.AddAsync(visit);
        await _context.SaveChangesAsync();

        await _notificationService.CreateVisitorCheckedInNotification(request);

        var wing = request.Wing ?? request.SocietyWingFlatConfig?.Wing?.Name;
        var flat = ResolveFlatDisplay(request);

        return new VisitorVisitResponseDto
        {
            Id = visit.Id,
            VisitorRequestId = request.Id,
            VisitorName = request.VisitorName,
            Wing = wing,
            FlatNo = flat,
            CheckInDateTime = SpecifyUtc(visit.CheckInDateTime),
            CheckOutDateTime = null,
            CheckInSecurityUserId = securityUser.Id,
            CheckInSecurityUserName = securityUser.UserName ?? securityUser.Email,
            Gate = visit.Gate,
            StatusId = checkedInStatus.Id,
            StatusCode = checkedInStatus.Code,
            StatusName = checkedInStatus.Name,
            CreatedDate = SpecifyUtc(visit.CreatedDate)
        };
    }

    public async Task<VisitorVisitResponseDto> CheckOutAsync(int currentUserId, CheckOutDto dto)
    {
        if (dto == null)
        {
            throw new ArgumentNullException(nameof(dto));
        }

        var (securityUser, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var request = await _context.VisitorRequests
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .FirstOrDefaultAsync(r => r.Id == dto.VisitorRequestId && r.SocietyId == societyId);

        if (request == null)
        {
            throw new KeyNotFoundException("Visitor request not found for your society.");
        }

        var checkedInStatus = await GetStatusByCodeAsync(VisitorStatusConstants.CheckedIn);
        if (request.StatusId != checkedInStatus.Id)
        {
            throw new InvalidOperationException("Only currently checked-in visitors can be checked out.");
        }

        var activeVisit = await _context.VisitorVisits
            .FirstOrDefaultAsync(v => v.VisitorRequestId == request.Id && v.CheckInDateTime != null && v.CheckOutDateTime == null);

        if (activeVisit == null)
        {
            throw new InvalidOperationException("No active check-in session found for this visitor.");
        }

        var checkedOutStatus = await GetStatusByCodeAsync(VisitorStatusConstants.CheckedOut);

        activeVisit.CheckOutDateTime = DateTime.UtcNow;
        activeVisit.CheckOutSecurityUserId = securityUser.Id;
        activeVisit.StatusId = checkedOutStatus.Id;

        request.StatusId = checkedOutStatus.Id;

        await _context.SaveChangesAsync();

        await _notificationService.CreateVisitorCheckedOutNotification(request);

        var wing = request.Wing ?? request.SocietyWingFlatConfig?.Wing?.Name;
        var flat = ResolveFlatDisplay(request);

        return new VisitorVisitResponseDto
        {
            Id = activeVisit.Id,
            VisitorRequestId = request.Id,
            VisitorName = request.VisitorName,
            Wing = wing,
            FlatNo = flat,
            CheckInDateTime = SpecifyUtc(activeVisit.CheckInDateTime),
            CheckOutDateTime = SpecifyUtc(activeVisit.CheckOutDateTime),
            CheckInSecurityUserId = activeVisit.CheckInSecurityUserId,
            CheckOutSecurityUserId = securityUser.Id,
            CheckOutSecurityUserName = securityUser.UserName ?? securityUser.Email,
            Gate = activeVisit.Gate,
            StatusId = checkedOutStatus.Id,
            StatusCode = checkedOutStatus.Code,
            StatusName = checkedOutStatus.Name,
            CreatedDate = SpecifyUtc(activeVisit.CreatedDate)
        };
    }

    public async Task<List<VisitorRequestResponseDto>> GetResidentRequestsAsync(int currentUserId)
    {
        var resident = await GetApprovedResidentBySysmUserIdAsync(currentUserId);

        var requests = await _context.VisitorRequests
            .AsNoTracking()
            .Include(r => r.Resident)
            .Include(r => r.SecurityUser)
            .Include(r => r.Society)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .Include(r => r.Status)
            .Include(r => r.VisitorVisits)
            .Where(r => r.ResidentId == resident.Id)
            .OrderByDescending(r => r.CreatedDate)
            .ToListAsync();

        return MapListToDto(requests);
    }

    public async Task<List<VisitorRequestResponseDto>> GetGateRequestsAsync(int currentUserId)
    {
        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var pendingStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Pending);
        var approvedStatus = await GetStatusByCodeAsync(VisitorStatusConstants.Approved);

        var requests = await _context.VisitorRequests
            .AsNoTracking()
            .Include(r => r.Resident)
            .Include(r => r.SecurityUser)
            .Include(r => r.Society)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .Include(r => r.Status)
            .Include(r => r.VisitorVisits)
            .Where(r => r.SocietyId == societyId &&
                        (r.StatusId == pendingStatus.Id || r.StatusId == approvedStatus.Id))
            .OrderByDescending(r => r.CreatedDate)
            .ToListAsync();

        return MapListToDto(requests);
    }

    public async Task<List<VisitorRequestResponseDto>> GetCurrentlyInsideAsync(int currentUserId)
    {
        var (isGlobal, societyId) = await DeriveSocietyScopeForMonitoringAsync(currentUserId);

        var query = _context.VisitorVisits
            .AsNoTracking()
            .Include(v => v.VisitorRequest)
                .ThenInclude(r => r.Resident)
            .Include(v => v.VisitorRequest)
                .ThenInclude(r => r.SecurityUser)
            .Include(v => v.VisitorRequest)
                .ThenInclude(r => r.Society)
            .Include(v => v.VisitorRequest)
                .ThenInclude(r => r.SocietyWingFlatConfig)
                    .ThenInclude(c => c!.Wing)
            .Include(v => v.VisitorRequest)
                .ThenInclude(r => r.SocietyWingFlatConfig)
                    .ThenInclude(c => c!.FlatType)
            .Include(v => v.VisitorRequest)
                .ThenInclude(r => r.Status)
            .Where(v => v.CheckInDateTime != null && v.CheckOutDateTime == null);

        if (!isGlobal)
        {
            query = query.Where(v => v.VisitorRequest.SocietyId == societyId!.Value);
        }

        var activeVisits = await query
            .OrderByDescending(v => v.CheckInDateTime)
            .ToListAsync();

        // Deduplicate by VisitorRequestId (AsNoTracking creates distinct references per visit)
        var deduplicated = activeVisits
            .GroupBy(v => v.VisitorRequestId)
            .Select(g => g.OrderByDescending(v => v.CheckInDateTime).First())
            .ToList();

        return deduplicated
            .Select(visit => MapRequestWithVisitToDto(visit.VisitorRequest, visit))
            .ToList();
    }

    public async Task<List<VisitorRequestResponseDto>> GetSocietyHistoryAsync(
        int currentUserId,
        string? statusCode = null,
        string? visitType = null,
        int page = 1,
        int pageSize = 200)
    {
        var (isGlobal, societyId) = await DeriveSocietyScopeForMonitoringAsync(currentUserId);

        var query = _context.VisitorRequests
            .AsNoTracking()
            .Include(r => r.Resident)
            .Include(r => r.SecurityUser)
            .Include(r => r.Society)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .Include(r => r.Status)
            .Include(r => r.VisitorVisits)
            .AsQueryable();

        if (!isGlobal)
        {
            query = query.Where(r => r.SocietyId == societyId!.Value);
        }

        if (!string.IsNullOrWhiteSpace(statusCode))
        {
            var normalizedStatus = statusCode.Trim().ToUpperInvariant();
            query = query.Where(r => r.Status != null && r.Status.Code.ToUpper() == normalizedStatus);
        }

        if (!string.IsNullOrWhiteSpace(visitType))
        {
            var normalizedType = visitType.Trim().ToUpperInvariant();
            query = query.Where(r => r.VisitType != null && r.VisitType.ToUpper() == normalizedType);
        }

        var safePage = page < 1 ? 1 : page;
        var safePageSize = pageSize < 1 ? 200 : Math.Min(pageSize, 500);

        var requests = await query
            .OrderByDescending(r => r.CreatedDate)
            .Skip((safePage - 1) * safePageSize)
            .Take(safePageSize)
            .ToListAsync();

        return MapListToDto(requests);
    }

    public async Task<List<WingDto>> GetSocietyWingsAsync(int currentUserId)
    {
        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        return await _context.WingMasters
            .AsNoTracking()
            .Where(w => w.SocietyID == societyId && w.IsActive)
            .OrderBy(w => w.Name)
            .Select(w => new WingDto
            {
                Id = w.Id,
                Code = w.Code,
                Name = w.Name
            })
            .ToListAsync();
    }

    public async Task<List<FloorDto>> GetSocietyFloorsAsync(int currentUserId, int wingId)
    {
        if (wingId <= 0)
        {
            return new List<FloorDto>();
        }

        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var wingBelongsToSociety = await _context.WingMasters
            .AsNoTracking()
            .AnyAsync(w => w.Id == wingId && w.SocietyID == societyId && w.IsActive);

        if (!wingBelongsToSociety)
        {
            return new List<FloorDto>();
        }

        return await _context.FloorMasters
            .AsNoTracking()
            .Where(f => f.SocietyID == societyId && f.WingID == wingId && f.IsActive)
            .OrderBy(f => f.FloorNumber)
            .Select(f => new FloorDto
            {
                Id = f.Id,
                Code = f.Code ?? string.Empty,
                Name = f.Name,
                FloorNumber = f.FloorNumber
            })
            .ToListAsync();
    }

    public async Task<List<FlatDto>> GetSocietyFlatsAsync(int currentUserId, int wingId, int floorId)
    {
        if (wingId <= 0 || floorId <= 0)
        {
            return new List<FlatDto>();
        }

        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        return await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(c => c.SocietyId == societyId &&
                        c.WingId == wingId &&
                        c.FloorId == floorId &&
                        c.IsActive &&
                        c.Wing.IsActive &&
                        c.Wing.SocietyID == societyId &&
                        c.Floor.IsActive &&
                        c.Floor.SocietyID == societyId &&
                        c.Floor.WingID == wingId)
            .OrderBy(fl => fl.FlatNumber ?? (fl.FlatType != null ? fl.FlatType.Type : ""))
            .Select(fl => new FlatDto
            {
                Id = fl.Id,
                Code = fl.FlatNumber ?? (fl.FlatType != null ? fl.FlatType.Type : string.Empty) ?? string.Empty
            })
            .ToListAsync();
    }

    public async Task<(object? Data, string? ErrorMessage)> LookupResidentAsync(int currentUserId, string? wing, int? flatNo)
    {
        if (string.IsNullOrWhiteSpace(wing) || !flatNo.HasValue || flatNo.Value <= 0)
        {
            return (null, "Wing and a valid flat number are required.");
        }

        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);
        var normalizedWing = wing.Trim().ToUpperInvariant();
        var flatNoString = flatNo.Value.ToString();

<<<<<<< HEAD
        var societyId = await ResolveSecuritySocietyIdAsync(currentUserId);

        if (!societyId.HasValue)
        {
            return (null, "Authenticated security user is not mapped to an active society.");
        }

        var resolvedSocietyId = societyId.Value;

        var residentMapping = await _context.ResidentFlatMappings
=======
        var residentMappings = await _context.ResidentFlatMappings
>>>>>>> d56be1c95a3dba84fe3d22ad80a8dbefef264a28
            .AsNoTracking()
            .Include(m => m.Resident)
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.Wing)
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.FlatType)
            .Where(m => m.IsActive &&
<<<<<<< HEAD
                        m.SocietyWingFlatConfig.SocietyId == resolvedSocietyId &&
                        (m.SocietyWingFlatConfig.Wing.Code.ToUpper() == normalizedWing || m.SocietyWingFlatConfig.Wing.Name.ToUpper() == normalizedWing) &&
                        (m.SocietyWingFlatConfig.FlatNumber == flatNo.ToString() || m.SocietyWingFlatConfig.FlatType.Type == flatNo.ToString()) &&
                        m.Resident.Status == "Approved")
            .FirstOrDefaultAsync();
=======
                        m.SocietyWingFlatConfig.IsActive &&
                        m.SocietyWingFlatConfig.SocietyId == societyId &&
                        (m.SocietyWingFlatConfig.Wing.Code.ToUpper() == normalizedWing ||
                         m.SocietyWingFlatConfig.Wing.Name.ToUpper() == normalizedWing) &&
                        (m.SocietyWingFlatConfig.FlatNumber == flatNoString ||
                         (m.SocietyWingFlatConfig.FlatType != null && m.SocietyWingFlatConfig.FlatType.Type == flatNoString)) &&
                        m.Resident != null &&
                        m.Resident.Status != null &&
                        m.Resident.Status.ToUpper() == "APPROVED")
            .ToListAsync();
>>>>>>> d56be1c95a3dba84fe3d22ad80a8dbefef264a28

        var (resolved, resolutionError) = ResolveSingleApprovedMapping(residentMappings);
        if (resolved == null)
        {
            return (null, resolutionError ?? $"No approved resident found for Wing {normalizedWing} and Flat {flatNo} in your society.");
        }

        var res = resolved.Resident;
        var flatDisplay = resolved.SocietyWingFlatConfig.FlatNumber ?? flatNoString;

        return (new
        {
            res.Id,
            res.Name,
            Wing = resolved.SocietyWingFlatConfig.Wing?.Name ?? normalizedWing,
            FlatNo = flatDisplay,
            SocietyWingFlatConfigId = resolved.SocietyWingFlatConfigId,
            OwnershipType = resolved.OwnershipType
        }, null);
    }

    public async Task<(object? Data, string? ErrorMessage)> LookupResidentByFlatConfigAsync(int currentUserId, int wingId, int floorId, int flatId)
    {
        if (wingId <= 0 || floorId <= 0 || flatId <= 0)
        {
            return (null, "Wing, floor, and flat selections are required.");
        }

        var (_, societyId) = await GetSecurityUserAndSocietyIdAsync(currentUserId);

        var config = await _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Include(c => c.Wing)
            .Include(c => c.Floor)
            .Include(c => c.FlatType)
            .FirstOrDefaultAsync(c =>
                c.SocietyId == societyId &&
                c.WingId == wingId &&
                c.FloorId == floorId &&
                c.Id == flatId &&
                c.IsActive &&
                c.Wing.IsActive &&
                c.Wing.SocietyID == societyId &&
                c.Floor.IsActive &&
                c.Floor.SocietyID == societyId &&
                c.Floor.WingID == wingId);

        if (config == null)
        {
            return (null, "No active flat configuration found for this unit in your society.");
        }

        var residentMappings = await _context.ResidentFlatMappings
            .AsNoTracking()
            .Include(m => m.Resident)
            .Where(m => m.SocietyWingFlatConfigId == config.Id &&
                        m.IsActive &&
                        m.Resident != null &&
                        m.Resident.Status != null &&
                        m.Resident.Status.ToUpper() == "APPROVED")
            .ToListAsync();

        var flatDisplay = config.FlatNumber ?? config.FlatType?.Type ?? string.Empty;
        if (residentMappings.Count == 0)
        {
            return (null, $"No approved resident found for Wing {config.Wing?.Name} Flat {flatDisplay} in your society.");
        }

        var (resolved, resolutionError) = ResolveSingleApprovedMapping(residentMappings);
        if (resolved == null)
        {
            return (null, resolutionError ?? "Unable to unambiguously resolve approved resident for this flat.");
        }

        var res = resolved.Resident;

        return (new
        {
            res.Id,
            res.Name,
            Wing = config.Wing?.Name,
            FlatNo = flatDisplay,
            SocietyWingFlatConfigId = config.Id,
            OwnershipType = resolved.OwnershipType
        }, null);
    }

    // Helper Methods
    private static (ResidentFlatMapping? Mapping, string? Error) ResolveSingleApprovedMapping(List<ResidentFlatMapping> residentMappings)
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

    private async Task<VisitorStatus> GetStatusByCodeAsync(string code)
    {
        var normalizedCode = code.Trim().ToUpperInvariant();
        var status = await _context.VisitorStatuses
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Code.ToUpper() == normalizedCode);

        if (status == null)
        {
            throw new InvalidOperationException($"Visitor status code '{code}' not found in database.");
        }

        return status;
    }

    private async Task<Resident?> GetResidentBySysmUserIdAsync(int sysmUserId)
    {
        return await _context.Residents
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.UserId == sysmUserId);
    }

<<<<<<< HEAD
    private async Task<int?> ResolveSecuritySocietyIdAsync(int sysmUserId)
    {
        var securitySocietyId = await _context.SocietySecurityMappings
            .AsNoTracking()
            .Where(m => m.UserID == sysmUserId && m.IsActive)
            .Select(m => (int?)m.SocietyID)
            .FirstOrDefaultAsync();

        if (securitySocietyId.HasValue)
        {
            return securitySocietyId;
        }

        return await _context.SocietyUserMappings
            .AsNoTracking()
            .Where(m => m.UserId == sysmUserId && m.IsActive)
            .Select(m => (int?)m.SocietyId)
            .FirstOrDefaultAsync();
    }

    private async Task<(SysmUser User, int SocietyId)> GetSecurityUserAndSocietyIdAsync(int sysmUserId)
    {
        var user = await _context.SysmUsers
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == sysmUserId && u.IsActive);

        if (user == null)
        {
            throw new InvalidOperationException("Authenticated security user not found or inactive.");
        }

        var societyId = await ResolveSecuritySocietyIdAsync(sysmUserId);

        if (!societyId.HasValue)
        {
            throw new InvalidOperationException("Security user is not associated with any active society.");
        }

        return (user, societyId.Value);
    }

    private async Task<int?> DeriveSocietyIdForUserAsync(int sysmUserId)
=======
    private async Task<Resident> GetApprovedResidentBySysmUserIdAsync(int sysmUserId)
>>>>>>> d56be1c95a3dba84fe3d22ad80a8dbefef264a28
    {
        var user = await _context.SysmUsers
            .AsNoTracking()
            .Include(u => u.RoleNavigation)
            .FirstOrDefaultAsync(u => u.Id == sysmUserId && u.IsActive);

        if (user == null)
        {
            throw new UnauthorizedAccessException("Authenticated resident account is inactive or missing.");
        }

        var roleCode = user.RoleNavigation?.Code ?? user.Role;
        if (!string.Equals(roleCode, AppRoles.Resident, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Only residents can perform this operation.");
        }

        var resident = await GetResidentBySysmUserIdAsync(sysmUserId);
        if (resident == null)
        {
            throw new InvalidOperationException("Authenticated user is not registered as a resident.");
        }

        if (!string.Equals(resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Resident account is not approved.");
        }

        return resident;
    }

    private async Task<(SysmUser User, int SocietyId)> GetSecurityUserAndSocietyIdAsync(int sysmUserId)
    {
        var user = await _context.SysmUsers
            .AsNoTracking()
            .Include(u => u.RoleNavigation)
            .FirstOrDefaultAsync(u => u.Id == sysmUserId && u.IsActive);

        if (user == null)
        {
            throw new UnauthorizedAccessException("Authenticated security user not found or inactive.");
        }

        var roleCode = user.RoleNavigation?.Code ?? user.Role;
        if (!string.Equals(roleCode, AppRoles.Security, StringComparison.OrdinalIgnoreCase))
        {
            throw new UnauthorizedAccessException("Only security personnel can perform gate operations.");
        }

        var mapping = await _context.SocietySecurityMappings
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.UserID == sysmUserId && m.IsActive);

        if (mapping == null)
        {
            throw new UnauthorizedAccessException("Security user is not associated with any active society.");
        }

        return (user, mapping.SocietyID);
    }

    private async Task<(bool IsGlobal, int? SocietyId)> DeriveSocietyScopeForMonitoringAsync(int sysmUserId)
    {
        var user = await _context.SysmUsers
            .AsNoTracking()
            .Include(u => u.RoleNavigation)
            .FirstOrDefaultAsync(u => u.Id == sysmUserId && u.IsActive);

        if (user == null)
        {
            throw new UnauthorizedAccessException("Authenticated user not found or inactive.");
        }

        var roleCode = user.RoleNavigation?.Code ?? user.Role;

        if (string.Equals(roleCode, AppRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase))
        {
            return (true, null);
        }

<<<<<<< HEAD
        if (roleCode == AppRoles.Security)
        {
            return await ResolveSecuritySocietyIdAsync(sysmUserId);
        }

        if (roleCode == AppRoles.SocietyAdmin)
        {
            var adminSocietyId = await _context.PmAdminAccounts
                .AsNoTracking()
                .Where(p => p.IsActive &&
                    ((user.AdminID.HasValue && p.ID == user.AdminID.Value) ||
                     (user.Email != null && p.Email == user.Email)))
                .Select(p => (int?)p.SocietyID)
                .FirstOrDefaultAsync();

            if (adminSocietyId.HasValue)
            {
                return adminSocietyId;
            }

            return await _context.SocietyUserMappings
                .AsNoTracking()
                .Where(m => m.UserId == sysmUserId && m.IsActive)
                .Select(m => (int?)m.SocietyId)
                .FirstOrDefaultAsync();
        }
=======
        if (string.Equals(roleCode, AppRoles.Security, StringComparison.OrdinalIgnoreCase))
        {
            var mapping = await _context.SocietySecurityMappings
                .AsNoTracking()
                .FirstOrDefaultAsync(m => m.UserID == sysmUserId && m.IsActive);
>>>>>>> d56be1c95a3dba84fe3d22ad80a8dbefef264a28

            if (mapping == null)
            {
                throw new UnauthorizedAccessException("Security user is not associated with any active society.");
            }

            return (false, mapping.SocietyID);
        }

        if (string.Equals(roleCode, AppRoles.SocietyAdmin, StringComparison.OrdinalIgnoreCase))
        {
            var adminAccount = await _context.PmAdminAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(a => a.IsActive &&
                    ((user.AdminID.HasValue && a.ID == user.AdminID.Value) ||
                     (user.Email != null && a.Email.ToLower() == user.Email.ToLower())));

            if (adminAccount == null)
            {
                throw new UnauthorizedAccessException("SocietyAdmin is not associated with any active society.");
            }

            return (false, adminAccount.SocietyID);
        }

        throw new UnauthorizedAccessException("You are not authorized to access society visitor records.");
    }

    private async Task<VisitorRequestResponseDto> MapToResponseDtoAsync(VisitorRequest request)
    {
        if (request.Status == null && request.StatusId.HasValue)
        {
            request.Status = await _context.VisitorStatuses
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.Id == request.StatusId.Value);
        }

        if (request.Resident == null)
        {
            request.Resident = await _context.Residents
                .AsNoTracking()
                .FirstOrDefaultAsync(r => r.Id == request.ResidentId) ?? new Resident();
        }

        if (request.Society == null && request.SocietyId.HasValue)
        {
            request.Society = await _context.PmAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(s => s.ID == request.SocietyId.Value);
        }

        if (request.SocietyWingFlatConfig == null && request.SocietyWingFlatConfigId.HasValue)
        {
            request.SocietyWingFlatConfig = await _context.PmSocietyWingFlatConfigs
                .AsNoTracking()
                .Include(c => c.Wing)
                .Include(c => c.FlatType)
                .FirstOrDefaultAsync(c => c.Id == request.SocietyWingFlatConfigId.Value);
        }

        var activeVisit = request.VisitorVisits?.OrderByDescending(v => v.CreatedDate).FirstOrDefault();
        return MapRequestWithVisitToDto(request, activeVisit);
    }

    private List<VisitorRequestResponseDto> MapListToDto(List<VisitorRequest> requests)
    {
        return requests.Select(request =>
        {
            var activeVisit = request.VisitorVisits?.OrderByDescending(v => v.CreatedDate).FirstOrDefault();
            return MapRequestWithVisitToDto(request, activeVisit);
        }).ToList();
    }

    private static VisitorRequestResponseDto MapRequestWithVisitToDto(VisitorRequest request, VisitorVisit? activeVisit)
    {
        var wingName = !string.IsNullOrWhiteSpace(request.Wing)
            ? request.Wing
            : request.SocietyWingFlatConfig?.Wing?.Name;

        var flatCode = ResolveFlatDisplay(request);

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
            VisitorPhotoUrl = request.VisitorPhotoUrl,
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

    private static string? ResolveFlatDisplay(VisitorRequest request)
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

    private static DateTime NormalizeInputUtc(DateTime dt)
    {
        return dt.Kind switch
        {
            DateTimeKind.Utc => dt,
            DateTimeKind.Local => dt.ToUniversalTime(),
            _ => DateTime.SpecifyKind(dt, DateTimeKind.Utc)
        };
    }

    private static DateTime SpecifyUtc(DateTime dt)
    {
        return dt.Kind == DateTimeKind.Utc ? dt : DateTime.SpecifyKind(dt, DateTimeKind.Utc);
    }

    private static DateTime? SpecifyUtc(DateTime? dt)
    {
        return dt.HasValue ? SpecifyUtc(dt.Value) : null;
    }
}
