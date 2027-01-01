using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Interfaces;

/// <summary>
/// Application service orchestrating resident registration, scoped queries, updates, and deletions.
/// </summary>
public interface IResidentService
{
    Task<ResidentResponseDto> SelfRegisterAsync(SelfRegisterResidentDto dto, CancellationToken cancellationToken = default);
    Task<ResidentResponseDto> RegisterAsync(CreateResidentDto dto, CancellationToken cancellationToken = default);
    Task<ResidentResponseDto> RegisterAsync(CreateResidentDto dto, TenantResolution tenant, CancellationToken cancellationToken = default);
    Task<ResidentResponseDto> RegisterResidentByAdminAsync(int adminUserId, CreateResidentUserDto dto, CancellationToken cancellationToken = default);
    Task<List<ResidentResponseDto>> GetAllScopedAsync(int? societyId, int? onlyResidentUserId = null, CancellationToken cancellationToken = default);
    Task<ResidentResponseDto?> GetByIdScopedAsync(int id, int? societyId, int? onlyResidentUserId = null, CancellationToken cancellationToken = default);
    Task<ResidentResponseDto?> UpdateScopedAsync(int id, UpdateResidentDto dto, int? societyId, int? onlyResidentUserId = null, CancellationToken cancellationToken = default);
    Task<bool> DeleteScopedAsync(int id, int? societyId, CancellationToken cancellationToken = default);
    Task<bool> DeleteScopedAsync(int id, int? societyId, int? successorResidentId, CancellationToken cancellationToken = default);
}
