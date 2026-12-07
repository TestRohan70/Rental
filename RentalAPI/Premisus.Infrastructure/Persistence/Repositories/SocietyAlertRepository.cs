using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Premisus.Infrastructure.Persistence.Repositories;

public class SocietyAlertRepository : ISocietyAlertRepository
{
    public Task<SocietyAlert> CreateAsync(int createdBySecurityId, CreateSocietyAlertDto dto)
    {
        throw new NotSupportedException("SocietyAlert functionality is not present in the current database schema.");
    }

    public Task<List<SocietyAlert>> GetAllAsync()
    {
        return Task.FromResult(new List<SocietyAlert>());
    }

    public Task<List<SocietyAlert>> GetBySecurityIdAsync(int securityId)
    {
        return Task.FromResult(new List<SocietyAlert>());
    }
}
