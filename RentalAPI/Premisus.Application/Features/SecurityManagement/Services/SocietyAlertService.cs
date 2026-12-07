using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SecurityManagement.Services;

/// <summary>
/// Application service for security alerts.
/// </summary>
public sealed class SocietyAlertService : ISocietyAlertService
{
    private readonly ISocietyAlertRepository _alertRepository;

    public SocietyAlertService(ISocietyAlertRepository alertRepository)
    {
        _alertRepository = alertRepository;
    }

    public async Task<SocietyAlertDto> CreateAsync(
        int createdBySecurityId,
        CreateSocietyAlertDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        var alert = await _alertRepository.CreateAsync(createdBySecurityId, dto);
        return new SocietyAlertDto(
            alert.Id,
            alert.Title,
            alert.Message,
            alert.AlertType,
            alert.CreatedBySecurityId,
            alert.CreatedDate);
    }

    public async Task<List<SocietyAlertDto>> GetBySecurityIdAsync(
        int securityId,
        CancellationToken cancellationToken = default)
    {
        var alerts = await _alertRepository.GetBySecurityIdAsync(securityId);
        return alerts.Select(a => new SocietyAlertDto(
            a.Id,
            a.Title,
            a.Message,
            a.AlertType,
            a.CreatedBySecurityId,
            a.CreatedDate)).ToList();
    }
}
