using Premisus.Application.Features.SecurityManagement.DTOs;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SecurityManagement.Interfaces;

public sealed record SocietyAlertDto(
    int Id,
    string Title,
    string Message,
    string AlertType,
    int CreatedBySecurityId,
    DateTime CreatedDate);

/// <summary>
/// Application service for security alerts.
/// </summary>
public interface ISocietyAlertService
{
    Task<SocietyAlertDto> CreateAsync(int createdBySecurityId, CreateSocietyAlertDto dto, CancellationToken cancellationToken = default);
    Task<List<SocietyAlertDto>> GetBySecurityIdAsync(int securityId, CancellationToken cancellationToken = default);
}
