using Premisus.Application.Features.SocietyManagement.DTOs;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Interfaces;

public sealed record SocietyAdminCreatedDto(int Id, int SocietyId, int UserId);

/// <summary>
/// Application service for provisioning a SocietyAdmin account and SocietyUserMapping.
/// </summary>
public interface ISocietyAdminProvisioningService
{
    Task<SocietyAdminCreatedDto> CreateSocietyAdminAsync(CreateSocietyAdminDto dto, CancellationToken cancellationToken = default);
}
