using Premisus.Application.Features.SecurityManagement.DTOs;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SecurityManagement.Interfaces;

public sealed record GateStaffCreatedDto(string Message, int Id, string? UserName, string? Email);

/// <summary>
/// Application service orchestrating gate security staff provisioning and queries.
/// </summary>
public interface ISecurityStaffService
{
    Task<GateStaffCreatedDto> RegisterGateStaffAsync(
        string adminUsername,
        CreateSecurityUserDto dto,
        CancellationToken cancellationToken = default);

    Task<List<GateStaffResponseDto>> GetGateSecurityStaffAsync(
        int adminUserId,
        CancellationToken cancellationToken = default);
}
