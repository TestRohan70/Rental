using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Interfaces;

public sealed record FlatConfigSummary(int Id, int SocietyId, int WingId, int FloorId, int FlatId);

public interface IResidentRepository
{
    Task<List<ResidentResponseDto>> GetAllScopedAsync(int? societyId, int? onlyResidentUserId = null);
    Task<ResidentResponseDto?> GetByIdScopedAsync(int id, int? societyId, int? onlyResidentUserId = null);

    // Persistence primitives orchestrated by IResidentService
    Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default);
    Task<int?> GetRoleIdByCodeAsync(string roleCode, CancellationToken cancellationToken = default);
    Task<int?> ResolveSocietyAdminSocietyIdAsync(int adminUserId, CancellationToken cancellationToken = default);
    Task<FlatConfigSummary?> GetActiveFlatConfigSummaryAsync(int configId, CancellationToken cancellationToken = default);
    Task<bool> HasApprovedPrimaryForUpdateAsync(int societyId, int configId, CancellationToken cancellationToken = default);
    Task LockFlatConfigForUpdateAsync(int societyId, int configId, CancellationToken cancellationToken = default);
    Task<List<ResidentFlatMapping>> GetActiveApprovedFlatPeersForUpdateAsync(
        int societyId,
        int configId,
        int? excludeResidentId = null,
        CancellationToken cancellationToken = default);
    Task AddUserAsync(SysmUser user, CancellationToken cancellationToken = default);
    Task AddResidentAsync(Resident resident, CancellationToken cancellationToken = default);
    Task AddResidentFlatMappingAsync(ResidentFlatMapping mapping, CancellationToken cancellationToken = default);
    Task<Resident?> GetResidentForUpdateScopedAsync(int id, int? societyId, int? onlyResidentUserId = null, CancellationToken cancellationToken = default);
    Task<Resident?> GetResidentForDeleteScopedAsync(int id, int? societyId, CancellationToken cancellationToken = default);
}
