using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.ResidentManagement.Services;

/// <summary>
/// Application orchestration service that delegates SocietyAdmin provisioning to the canonical PmAdminAccountService flow.
/// </summary>
public sealed class SocietyAdminProvisioningService : ISocietyAdminProvisioningService
{
    private readonly IPmAdminAccountService _pmAdminAccountService;

    public SocietyAdminProvisioningService(IPmAdminAccountService pmAdminAccountService)
    {
        _pmAdminAccountService = pmAdminAccountService;
    }

    public async Task<SocietyAdminCreatedDto> CreateSocietyAdminAsync(
        CreateSocietyAdminDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var trimmedUserName = dto.UserName?.Trim() ?? string.Empty;
        var trimmedEmail = dto.Email?.Trim() ?? string.Empty;

        var provisioned = await _pmAdminAccountService.ProvisionAccountAsync(new PmAdminAccountCreateDto
        {
            SocietyID = dto.SocietyId,
            Name = trimmedUserName,
            Email = trimmedEmail,
            Phone = null,
            Username = trimmedUserName,
            Password = dto.Password
        }, cancellationToken);

        return new SocietyAdminCreatedDto(provisioned.AdminAccountId, provisioned.SocietyId, provisioned.UserId);
    }
}
