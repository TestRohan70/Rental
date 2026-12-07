using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Interfaces;

public interface IAdminRepository
{
    Task<List<PendingResidentDto>> GetPendingResidents(int societyId);
    Task<List<PendingResidentDto>> GetApprovedResidents(int societyId);
    Task<Resident?> GetResidentForStatusUpdateAsync(int residentId, int societyId, CancellationToken cancellationToken = default);

    Task<List<SysmUser>> GetGateSecurityStaff(int adminUserId);
    Task<int?> GetActiveAdminAccountIdByUsernameAsync(string username, CancellationToken cancellationToken = default);
    Task<int?> GetActiveAdminSocietyIdByAccountIdAsync(int adminAccountId, CancellationToken cancellationToken = default);

    Task<bool> SocietyExistsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<bool> SocietyHasActiveSocietyAdminAsync(int societyId, CancellationToken cancellationToken = default);
    Task<bool> UserExistsByEmailOrUserNameAsync(string email, string userName, CancellationToken cancellationToken = default);
    Task<int?> GetRoleIdByCodeAsync(string roleCode, CancellationToken cancellationToken = default);

    Task AddUserAsync(SysmUser user, CancellationToken cancellationToken = default);
    Task AddSocietySecurityMappingAsync(SocietySecurityMapping mapping, CancellationToken cancellationToken = default);
    Task AddAndSaveSocietyUserMappingAsync(SocietyUserMapping mapping, CancellationToken cancellationToken = default);
}
