using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.VisitorManagement.Interfaces;

public sealed record VisitorSecurityUserContext(int UserId, string? UserName, string? Email, int SocietyId);
public sealed record VisitorMonitoringScope(bool IsGlobal, int? SocietyId);

/// <summary>
/// EF Core persistence port for visitor workflows and gate/resident queries.
/// </summary>
public interface IVisitorRepository
{
    Task<bool> HasPhotoAsync(string storedPath, int? residentId, int? societyId, CancellationToken cancellationToken);

    Task<VisitorStatus?> GetStatusByCodeAsync(string normalizedCode, CancellationToken cancellationToken = default);
    Task<Resident?> GetResidentBySysmUserIdAsync(int sysmUserId, CancellationToken cancellationToken = default);
    Task<SysmUser?> GetActiveUserWithRoleAsync(int sysmUserId, CancellationToken cancellationToken = default);
    Task<int?> GetActiveSecuritySocietyIdAsync(int sysmUserId, CancellationToken cancellationToken = default);
    Task<int?> GetActiveSocietyAdminSocietyIdAsync(SysmUser user, CancellationToken cancellationToken = default);

    Task<List<ResidentFlatMapping>> GetActiveResidentFlatMappingsWithConfigAsync(int residentId, CancellationToken cancellationToken = default);
    Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigInSocietyAsync(int configId, int societyId, CancellationToken cancellationToken = default);
    Task<PmSocietyWingFlatConfig?> GetActiveFlatConfigByHierarchyAsync(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken = default);
    Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsForConfigAsync(int configId, CancellationToken cancellationToken = default);
    Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(int societyId, string normalizedWing, string flatCode, CancellationToken cancellationToken = default);
    Task<List<int>> GetActiveFlatConfigIdsByUnitAsync(int societyId, string normalizedWing, string flatCode, int? floorId = null, CancellationToken cancellationToken = default);
    Task<List<ResidentFlatMapping>> GetActiveApprovedResidentMappingsByUnitAsync(int societyId, string normalizedWing, string flatCode, int? floorId, CancellationToken cancellationToken = default);

    Task AddVisitorRequestAsync(VisitorRequest request, CancellationToken cancellationToken = default);
    Task<VisitorRequest?> GetResidentOwnedRequestForUpdateAsync(int requestId, int residentId, CancellationToken cancellationToken = default);
    Task<VisitorRequest?> GetSocietyRequestForUpdateAsync(int requestId, int societyId, CancellationToken cancellationToken = default);
    Task<VisitorRequest?> GetSocietyRequestWithConfigForUpdateAsync(int requestId, int societyId, CancellationToken cancellationToken = default);
    Task<VisitorRequest?> GetRequestWithDetailsByIdAsync(int requestId, CancellationToken cancellationToken = default);

    Task<bool> HasActiveVisitAsync(int visitorRequestId, CancellationToken cancellationToken = default);
    Task<VisitorVisit?> GetActiveVisitForUpdateAsync(int visitorRequestId, CancellationToken cancellationToken = default);
    Task AddVisitorVisitAsync(VisitorVisit visit, CancellationToken cancellationToken = default);

    Task<List<VisitorRequest>> GetResidentRequestsWithDetailsAsync(int residentId, CancellationToken cancellationToken = default);
    Task<List<VisitorRequest>> GetGateRequestsWithDetailsAsync(int societyId, int pendingStatusId, int approvedStatusId, CancellationToken cancellationToken = default);
    Task<List<VisitorVisit>> GetActiveVisitsWithRequestDetailsAsync(int? societyId, CancellationToken cancellationToken = default);
    Task<List<VisitorRequest>> GetSocietyHistoryWithDetailsAsync(
        int? societyId,
        string? normalizedStatus,
        string? normalizedVisitType,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);

    Task<List<WingDto>> GetSocietyWingsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<bool> ActiveWingBelongsToSocietyAsync(int societyId, int wingId, CancellationToken cancellationToken = default);
    Task<List<FloorDto>> GetSocietyFloorsAsync(int societyId, int wingId, CancellationToken cancellationToken = default);
    Task<List<FlatDto>> GetSocietyFlatsAsync(int societyId, int wingId, int floorId, CancellationToken cancellationToken = default);
}
