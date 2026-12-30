using Microsoft.EntityFrameworkCore;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

/// <summary>
/// EF Core persistence repository for visitor requests, active visits, and unit lookups.
/// </summary>
public class VisitorRepository : IVisitorRepository
{
    private readonly AppDbContext _context;

    public VisitorRepository(AppDbContext context)
    {
        _context = context;
    }

    public Task<VisitorStatus?> GetStatusByCodeAsync(string normalizedCode, CancellationToken cancellationToken = default) =>
        _context.VisitorStatuses
            .AsNoTracking()
            .FirstOrDefaultAsync(s => s.Code.ToUpper() == normalizedCode, cancellationToken);

    public Task<Resident?> GetResidentBySysmUserIdAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
        _context.Residents
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.UserId == sysmUserId, cancellationToken);

    public Task<SysmUser?> GetActiveUserWithRoleAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
        _context.SysmUsers
            .AsNoTracking()
            .Include(u => u.RoleNavigation)
            .FirstOrDefaultAsync(u => u.Id == sysmUserId && u.IsActive, cancellationToken);

    public Task<int?> GetActiveSecuritySocietyIdAsync(int sysmUserId, CancellationToken cancellationToken = default) =>
        _context.SocietySecurityMappings
            .AsNoTracking()
            .Where(m => m.UserID == sysmUserId && m.IsActive)
            .Select(m => (int?)m.SocietyID)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<int?> GetActiveSocietyAdminSocietyIdAsync(SysmUser user, CancellationToken cancellationToken = default) =>
        _context.PmAdminAccounts
            .AsNoTracking()
            .Where(a => a.IsActive &&
                ((user.AdminID.HasValue && a.ID == user.AdminID.Value) ||
                 (user.Email != null && a.Email.ToLower() == user.Email.ToLower())))
            .Select(a => (int?)a.SocietyID)
            .FirstOrDefaultAsync(cancellationToken);

    public Task<List<ResidentFlatMapping>> GetActiveResidentFlatMappingsWithConfigAsync(
        int residentId,
        CancellationToken cancellationToken = default) =>
        _context.ResidentFlatMappings
            .AsNoTracking()
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.Wing)
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.FlatType)
            .Where(m => m.ResidentId == residentId && m.IsActive && m.SocietyWingFlatConfig.IsActive)
            .ToListAsync(cancellationToken);

    public Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigInSocietyAsync(
        int configId,
        int societyId,
        CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Include(c => c.Wing)
            .Include(c => c.Floor)
            .Include(c => c.FlatType)
            .FirstOrDefaultAsync(c =>
                c.Id == configId &&
                c.SocietyId == societyId &&
                c.IsActive &&
                c.Wing.IsActive &&
                c.Wing.SocietyID == societyId &&
                c.Floor.IsActive &&
                c.Floor.SocietyID == societyId &&
                c.Floor.WingID == c.WingId,
                cancellationToken);

    public Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigByHierarchyAsync(
        int societyId,
        int wingId,
        int floorId,
        int flatId,
        CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs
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
                c.Floor.WingID == wingId,
                cancellationToken);

    public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsForConfigAsync(
        int configId,
        CancellationToken cancellationToken = default) =>
        _context.ResidentFlatMappings
            .AsNoTracking()
            .Include(m => m.Resident)
                .ThenInclude(r => r.User)
            .Where(m => m.SocietyWingFlatConfigId == configId &&
                        m.IsActive &&
                        m.Resident != null &&
                        m.Resident.Status != null &&
                        m.Resident.Status.ToUpper() == "APPROVED" &&
                        (m.Resident.User == null || m.Resident.User.IsActive))
            .ToListAsync(cancellationToken);

    public Task<List<int>> GetActiveFlatConfigIdsByUnitAsync(
        int societyId,
        string normalizedWing,
        string flatCode,
        int? floorId = null,
        CancellationToken cancellationToken = default)
    {
        var normalizedFlat = flatCode.Trim().ToLower();
        return _context.PmSocietyWingFlatConfigs
            .AsNoTracking()
            .Where(c => c.IsActive &&
                        c.SocietyId == societyId &&
                        c.Wing.IsActive &&
                        c.Floor.IsActive &&
                        (!floorId.HasValue || c.FloorId == floorId.Value) &&
                        (c.Wing.Code.ToUpper() == normalizedWing ||
                         c.Wing.Name.ToUpper() == normalizedWing) &&
                        ((c.FlatNumber != null && c.FlatNumber.Trim().ToLower() == normalizedFlat) ||
                         (c.FlatNumber == null &&
                          _context.PmFlatConfigs.Any(f =>
                              f.Id == c.FlatID &&
                              f.IsActive &&
                              f.FlatNumber != null &&
                              f.FlatNumber.Trim().ToLower() == normalizedFlat)) ||
                         (c.FlatNumber == null && c.FlatType != null && c.FlatType.Type != null && c.FlatType.Type.Trim().ToLower() == normalizedFlat)))
            .Select(c => c.Id)
            .Distinct()
            .ToListAsync(cancellationToken);
    }

    public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(
        int societyId,
        string normalizedWing,
        string flatCode,
        CancellationToken cancellationToken = default) =>
        GetActiveApprovedResidentMappingsByUnitAsync(societyId, normalizedWing, flatCode, floorId: null, cancellationToken);

    public Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(
        int societyId,
        string normalizedWing,
        string flatCode,
        int? floorId,
        CancellationToken cancellationToken = default)
    {
        var normalizedFlat = flatCode.Trim().ToLower();
        return _context.ResidentFlatMappings
            .AsNoTracking()
            .Include(m => m.Resident)
                .ThenInclude(r => r.User)
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.Wing)
            .Include(m => m.SocietyWingFlatConfig)
                .ThenInclude(c => c.FlatType)
            .Where(m => m.IsActive &&
                        m.SocietyWingFlatConfig.IsActive &&
                        m.SocietyWingFlatConfig.SocietyId == societyId &&
                        (!floorId.HasValue || m.SocietyWingFlatConfig.FloorId == floorId.Value) &&
                        (m.SocietyWingFlatConfig.Wing.Code.ToUpper() == normalizedWing ||
                         m.SocietyWingFlatConfig.Wing.Name.ToUpper() == normalizedWing) &&
                        ((m.SocietyWingFlatConfig.FlatNumber != null && m.SocietyWingFlatConfig.FlatNumber.Trim().ToLower() == normalizedFlat) ||
                         (m.SocietyWingFlatConfig.FlatNumber == null &&
                          _context.PmFlatConfigs.Any(f =>
                              f.Id == m.SocietyWingFlatConfig.FlatID &&
                              f.IsActive &&
                              f.FlatNumber != null &&
                              f.FlatNumber.Trim().ToLower() == normalizedFlat)) ||
                         (m.SocietyWingFlatConfig.FlatNumber == null && m.SocietyWingFlatConfig.FlatType != null && m.SocietyWingFlatConfig.FlatType.Type != null && m.SocietyWingFlatConfig.FlatType.Type.Trim().ToLower() == normalizedFlat)) &&
                        m.Resident != null &&
                        m.Resident.Status != null &&
                        m.Resident.Status.ToUpper() == "APPROVED" &&
                        (m.Resident.User == null || m.Resident.User.IsActive))
            .ToListAsync(cancellationToken);
    }

    public Task AddVisitorRequestAsync(VisitorRequest request, CancellationToken cancellationToken = default) =>
        _context.VisitorRequests.AddAsync(request, cancellationToken).AsTask();

    public Task<VisitorRequest?> GetResidentOwnedRequestForUpdateAsync(
        int requestId,
        int residentId,
        CancellationToken cancellationToken = default) =>
        _context.VisitorRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.ResidentId == residentId, cancellationToken);

    public Task<VisitorRequest?> GetSocietyRequestForUpdateAsync(
        int requestId,
        int societyId,
        CancellationToken cancellationToken = default) =>
        _context.VisitorRequests.FirstOrDefaultAsync(r => r.Id == requestId && r.SocietyId == societyId, cancellationToken);

    public Task<VisitorRequest?> GetSocietyRequestWithConfigForUpdateAsync(
        int requestId,
        int societyId,
        CancellationToken cancellationToken = default) =>
        _context.VisitorRequests
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .FirstOrDefaultAsync(r => r.Id == requestId && r.SocietyId == societyId, cancellationToken);

    public Task<VisitorRequest?> GetRequestWithDetailsByIdAsync(
        int requestId,
        CancellationToken cancellationToken = default) =>
        BuildDetailedRequestsQuery()
            .FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);

    public Task<bool> HasActiveVisitAsync(int visitorRequestId, CancellationToken cancellationToken = default) =>
        _context.VisitorVisits.AnyAsync(
            v => v.VisitorRequestId == visitorRequestId && v.CheckInDateTime != null && v.CheckOutDateTime == null,
            cancellationToken);

    public Task<VisitorVisit?> GetActiveVisitForUpdateAsync(
        int visitorRequestId,
        CancellationToken cancellationToken = default) =>
        _context.VisitorVisits.FirstOrDefaultAsync(
            v => v.VisitorRequestId == visitorRequestId && v.CheckInDateTime != null && v.CheckOutDateTime == null,
            cancellationToken);

    public Task AddVisitorVisitAsync(VisitorVisit visit, CancellationToken cancellationToken = default) =>
        _context.VisitorVisits.AddAsync(visit, cancellationToken).AsTask();

    public Task<bool> HasPhotoAsync(string storedPath, int? residentId, int? societyId, CancellationToken cancellationToken) =>
        _context.VisitorRequests.AnyAsync(r =>
            r.VisitorPhotoUrl == storedPath &&
            (!residentId.HasValue || r.ResidentId == residentId.Value) &&
            (!societyId.HasValue || r.SocietyId == societyId.Value), cancellationToken);

    public Task<List<VisitorRequest>> GetResidentRequestsWithDetailsAsync(
        int residentId,
        CancellationToken cancellationToken = default) =>
        BuildDetailedRequestsQuery()
            .Where(r => r.ResidentId == residentId)
            .OrderByDescending(r => r.CreatedDate)
            .ToListAsync(cancellationToken);

    public Task<List<VisitorRequest>> GetGateRequestsWithDetailsAsync(
        int societyId,
        int pendingStatusId,
        int approvedStatusId,
        CancellationToken cancellationToken = default) =>
        BuildDetailedRequestsQuery()
            .Where(r => r.SocietyId == societyId &&
                        (r.StatusId == pendingStatusId || r.StatusId == approvedStatusId))
            .OrderByDescending(r => r.CreatedDate)
            .ToListAsync(cancellationToken);

    public Task<List<VisitorVisit>> GetActiveVisitsWithRequestDetailsAsync(
        int? societyId,
        CancellationToken cancellationToken = default)
    {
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

        if (societyId.HasValue)
        {
            query = query.Where(v => v.VisitorRequest.SocietyId == societyId.Value);
        }

        return query
            .OrderByDescending(v => v.CheckInDateTime)
            .ToListAsync(cancellationToken);
    }

    public Task<List<VisitorRequest>> GetSocietyHistoryWithDetailsAsync(
        int? societyId,
        string? normalizedStatus,
        string? normalizedVisitType,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = BuildDetailedRequestsQuery();

        if (societyId.HasValue)
        {
            query = query.Where(r => r.SocietyId == societyId.Value);
        }

        if (!string.IsNullOrWhiteSpace(normalizedStatus))
        {
            query = query.Where(r => r.Status != null && r.Status.Code.ToUpper() == normalizedStatus);
        }

        if (!string.IsNullOrWhiteSpace(normalizedVisitType))
        {
            query = query.Where(r => r.VisitType != null && r.VisitType.ToUpper() == normalizedVisitType);
        }

        return query
            .OrderByDescending(r => r.CreatedDate)
            .Skip((page - 1) * pageSize)
            .Take(pageSize)
            .ToListAsync(cancellationToken);
    }

    public Task<List<WingDto>> GetSocietyWingsAsync(int societyId, CancellationToken cancellationToken = default) =>
        _context.WingMasters
            .AsNoTracking()
            .Where(w => w.SocietyID == societyId && w.IsActive)
            .OrderBy(w => w.Name)
            .Select(w => new WingDto
            {
                Id = w.Id,
                Code = w.Code,
                Name = w.Name
            })
            .ToListAsync(cancellationToken);

    public Task<bool> ActiveWingBelongsToSocietyAsync(
        int societyId,
        int wingId,
        CancellationToken cancellationToken = default) =>
        _context.WingMasters
            .AsNoTracking()
            .AnyAsync(w => w.Id == wingId && w.SocietyID == societyId && w.IsActive, cancellationToken);

    public Task<List<FloorDto>> GetSocietyFloorsAsync(
        int societyId,
        int wingId,
        CancellationToken cancellationToken = default) =>
        _context.FloorMasters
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
            .ToListAsync(cancellationToken);

    public Task<List<FlatDto>> GetSocietyFlatsAsync(
        int societyId,
        int wingId,
        int floorId,
        CancellationToken cancellationToken = default) =>
        _context.PmSocietyWingFlatConfigs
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
            .ToListAsync(cancellationToken);

    private IQueryable<VisitorRequest> BuildDetailedRequestsQuery() =>
        _context.VisitorRequests
            .AsNoTracking()
            .Include(r => r.Resident)
            .Include(r => r.SecurityUser)
            .Include(r => r.Society)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.Wing)
            .Include(r => r.SocietyWingFlatConfig)
                .ThenInclude(c => c!.FlatType)
            .Include(r => r.Status)
            .Include(r => r.VisitorVisits);
}
