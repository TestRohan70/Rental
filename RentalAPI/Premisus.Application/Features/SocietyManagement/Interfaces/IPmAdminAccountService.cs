using Premisus.Application.Features.SocietyManagement.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyManagement.Interfaces;

public sealed record ProvisionedPmAdminResult(int AdminAccountId, int SocietyId, int UserId);

public interface IPmAdminAccountService
{
    Task<PmAdminAccountResponseDto> CreateAsync(PmAdminAccountCreateDto dto);
    Task<ProvisionedPmAdminResult> ProvisionAccountAsync(PmAdminAccountCreateDto dto, CancellationToken cancellationToken = default);
    Task<List<PmAdminAccountResponseDto>> GetAllAsync();
    Task<List<PmAdminAccountResponseDto>> GetByIdAsync(int societyId);
}
