using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Domain.Entities;

namespace Premisus.Application.Features.SecurityManagement.Interfaces;

public interface ISocietyAlertRepository
{
    Task<SocietyAlert> CreateAsync(int createdBySecurityId, CreateSocietyAlertDto dto);

    Task<List<SocietyAlert>> GetAllAsync();

    Task<List<SocietyAlert>> GetBySecurityIdAsync(int securityId);
}
