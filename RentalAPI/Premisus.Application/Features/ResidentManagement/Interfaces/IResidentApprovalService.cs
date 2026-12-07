using Premisus.Application.Features.ResidentManagement.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Interfaces;

/// <summary>
/// Application service for SocietyAdmin resident listing and approval/rejection workflows.
/// </summary>
public interface IResidentApprovalService
{
    Task<List<PendingResidentDto>> GetPendingResidentsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<List<PendingResidentDto>> GetApprovedResidentsAsync(int societyId, CancellationToken cancellationToken = default);
    Task<bool> ApproveResidentAsync(int residentId, int societyId, CancellationToken cancellationToken = default);
    Task<bool> RejectResidentAsync(int residentId, int societyId, CancellationToken cancellationToken = default);
}
