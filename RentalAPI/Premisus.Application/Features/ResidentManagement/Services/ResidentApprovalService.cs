using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Services;

/// <summary>
/// Application service for SocietyAdmin resident approval queries and status transitions.
/// </summary>
public sealed class ResidentApprovalService : IResidentApprovalService
{
    private readonly IResidentRepository _residents;
    private readonly IAdminRepository _adminRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ICurrentUser _currentUser;

    public ResidentApprovalService(
        IAdminRepository adminRepository,
        IUnitOfWork unitOfWork,
        ICurrentUser currentUser,
        IResidentRepository residents)
    {
        _residents = residents;
        _adminRepository = adminRepository;
        _unitOfWork = unitOfWork;
        _currentUser = currentUser;
    }

    public Task<List<PendingResidentDto>> GetPendingResidentsAsync(int societyId, CancellationToken cancellationToken = default) =>
        _adminRepository.GetPendingResidents(societyId);

    public Task<List<PendingResidentDto>> GetApprovedResidentsAsync(int societyId, CancellationToken cancellationToken = default) =>
        _adminRepository.GetApprovedResidents(societyId);

    public Task<bool> ApproveResidentAsync(int residentId, int societyId, CancellationToken cancellationToken = default) =>
        UpdateResidentStatusAsync(residentId, societyId, "Approved", cancellationToken);

    public Task<bool> RejectResidentAsync(int residentId, int societyId, CancellationToken cancellationToken = default) =>
        UpdateResidentStatusAsync(residentId, societyId, "Rejected", cancellationToken);

    private async Task<bool> UpdateResidentStatusAsync(
        int residentId,
        int societyId,
        string status,
        CancellationToken cancellationToken)
    {
        var adminUserId = _currentUser.GetRequiredUserId();

        return await _unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var resident = await _adminRepository.GetResidentForStatusUpdateAsync(residentId, societyId, ct);
            if (resident is null) return false;

            if (status == "Approved" && resident.Status != "Approved")
            {
                var societyMappings = resident.FlatMappings
                    .Where(m => m.IsActive && m.SocietyWingFlatConfig.SocietyId == societyId)
                    .OrderBy(m => m.SocietyWingFlatConfigId)
                    .ToList();

                foreach (var mapping in societyMappings)
                {
                    await _residents.LockFlatConfigForUpdateAsync(societyId, mapping.SocietyWingFlatConfigId, ct);
                    var peers = await _residents.GetActiveApprovedFlatPeersForUpdateAsync(
                        societyId, mapping.SocietyWingFlatConfigId, resident.Id, ct);
                    ResidentPrimaryPolicy.ApplyOnActivation(mapping, peers);
                }
            }

            resident.Status = status;
            resident.ApprovedBy = adminUserId;
            resident.UpdatedDate = DateTime.UtcNow;
            await _unitOfWork.SaveChangesAsync(ct);
            return true;
        }, cancellationToken);
    }
}
