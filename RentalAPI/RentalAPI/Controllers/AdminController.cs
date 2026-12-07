using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Domain.Constants;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = AppRoles.SocietyAdmin)]
public class AdminController : ControllerBase
{
    private readonly IResidentApprovalService _residentApprovalService;
    private readonly IResidentService _residentService;
    private readonly ISecurityStaffService _securityStaffService;
    private readonly ICurrentUser _currentUser;
    private readonly ITenantContext _tenantContext;

    public AdminController(
        IResidentApprovalService residentApprovalService,
        IResidentService residentService,
        ISecurityStaffService securityStaffService,
        ICurrentUser currentUser,
        ITenantContext tenantContext)
    {
        _residentApprovalService = residentApprovalService;
        _residentService = residentService;
        _securityStaffService = securityStaffService;
        _currentUser = currentUser;
        _tenantContext = tenantContext;
    }

    [HttpGet("pendingResidents")]
    public async Task<IActionResult> GetPendingResidents()
    {
        var societyId = await _tenantContext.GetRequiredSocietyIdAsync();
        var residents = await _residentApprovalService.GetPendingResidentsAsync(societyId);
        return Ok(residents);
    }

    [HttpGet("ApprovedResidents")]
    public async Task<IActionResult> GetApprovedResidents()
    {
        var societyId = await _tenantContext.GetRequiredSocietyIdAsync();
        var residents = await _residentApprovalService.GetApprovedResidentsAsync(societyId);
        return Ok(residents);
    }

    [HttpPut("approve/{id}")]
    public async Task<IActionResult> ApproveResident(int id)
    {
        var societyId = await _tenantContext.GetRequiredSocietyIdAsync();
        var result = await _residentApprovalService.ApproveResidentAsync(id, societyId);
        if (!result)
        {
            return NotFound();
        }

        return Ok("Resident approved successfully.");
    }

    [HttpPut("reject/{id}")]
    public async Task<IActionResult> RejectResident(int id)
    {
        var societyId = await _tenantContext.GetRequiredSocietyIdAsync();
        var result = await _residentApprovalService.RejectResidentAsync(id, societyId);
        if (!result)
        {
            return NotFound();
        }

        return Ok("Resident rejected successfully.");
    }

    [HttpPost("resident")]
    public async Task<IActionResult> RegisterResidentByAdmin([FromBody] CreateResidentUserDto dto)
    {
        var adminUserId = _currentUser.GetRequiredUserId();
        await _tenantContext.GetRequiredSocietyIdAsync();
        var result = await _residentService.RegisterResidentByAdminAsync(adminUserId, dto);
        return Ok(result);
    }

    [HttpPost("gate-staff")]
    public async Task<IActionResult> RegisterGateStaff([FromBody] CreateSecurityUserDto dto)
    {
        var username = _currentUser.UserName;
        if (string.IsNullOrWhiteSpace(username))
        {
            return Unauthorized(new { message = "User is not authenticated." });
        }

        await _tenantContext.GetRequiredSocietyIdAsync();
        var result = await _securityStaffService.RegisterGateStaffAsync(username, dto);
        return Ok(result);
    }

    [HttpGet("gate-staff")]
    public async Task<IActionResult> GetGateStaff()
    {
        var adminUserId = _currentUser.GetRequiredUserId();
        await _tenantContext.GetRequiredSocietyIdAsync();

        var data = await _securityStaffService.GetGateSecurityStaffAsync(adminUserId);
        return Ok(data);
    }
}
