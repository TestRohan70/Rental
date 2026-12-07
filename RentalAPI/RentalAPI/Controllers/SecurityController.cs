using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Domain.Constants;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AppRoles.Security)]
public class SecurityController : ControllerBase
{
    private readonly ISocietyAlertService _alertService;
    private readonly ICurrentUser _currentUser;
    private readonly ITenantContext _tenantContext;

    public SecurityController(
        ISocietyAlertService alertService,
        ICurrentUser currentUser,
        ITenantContext tenantContext)
    {
        _alertService = alertService;
        _currentUser = currentUser;
        _tenantContext = tenantContext;
    }

    [HttpPost("alerts")]
    public async Task<IActionResult> CreateAlert([FromBody] CreateSocietyAlertDto dto)
    {
        var securityUserId = _currentUser.GetRequiredUserId();
        await _tenantContext.GetRequiredSocietyIdAsync();

        var result = await _alertService.CreateAsync(createdBySecurityId: securityUserId, dto: dto);
        return Ok(result);
    }

    [HttpGet("alerts")]
    public async Task<IActionResult> GetAlerts()
    {
        var securityUserId = _currentUser.GetRequiredUserId();
        await _tenantContext.GetRequiredSocietyIdAsync();

        var data = await _alertService.GetBySecurityIdAsync(securityUserId);
        return Ok(data);
    }
}
