using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Domain.Constants;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize(Roles = $"{AppRoles.SuperAdmin},{AppRoles.SocietyAdmin},{AppRoles.Resident}")]
public class ResidentController : ControllerBase
{
    private readonly IResidentService _residentService;
    private readonly ITenantContext _tenantContext;

    public ResidentController(IResidentService residentService, ITenantContext tenantContext)
    {
        _residentService = residentService;
        _tenantContext = tenantContext;
    }

    [HttpGet]
    public async Task<IActionResult> GetAll()
    {
        var tenant = await _tenantContext.ResolveAsync();

        if (tenant.IsGlobalAdmin)
        {
            return Ok(await _residentService.GetAllScopedAsync(societyId: null));
        }

        if (tenant.Role == AppRoles.Resident)
        {
            return Ok(await _residentService.GetAllScopedAsync(tenant.SocietyId, onlyResidentUserId: tenant.UserId));
        }

        return Ok(await _residentService.GetAllScopedAsync(tenant.SocietyId));
    }

    [HttpGet("{id}")]
    public async Task<IActionResult> GetById(int id)
    {
        var tenant = await _tenantContext.ResolveAsync();

        var data = tenant.IsGlobalAdmin
            ? await _residentService.GetByIdScopedAsync(id, societyId: null)
            : tenant.Role == AppRoles.Resident
                ? await _residentService.GetByIdScopedAsync(id, tenant.SocietyId, onlyResidentUserId: tenant.UserId)
                : await _residentService.GetByIdScopedAsync(id, tenant.SocietyId);

        if (data == null)
        {
            return NotFound();
        }

        return Ok(data);
    }

    [HttpPost]
    [Authorize(Roles = $"{AppRoles.SuperAdmin},{AppRoles.SocietyAdmin}")]
    public async Task<IActionResult> Add([FromBody] CreateResidentDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var tenant = await _tenantContext.ResolveAsync();
        var result = await _residentService.RegisterAsync(dto, tenant);
        return Ok(result);
    }

    [HttpPut("{id}")]
    [Authorize(Roles = $"{AppRoles.SuperAdmin},{AppRoles.SocietyAdmin},{AppRoles.Resident}")]
    public async Task<IActionResult> Update(int id, [FromBody] UpdateResidentDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        var tenant = await _tenantContext.ResolveAsync();

        var result = tenant.IsGlobalAdmin
            ? await _residentService.UpdateScopedAsync(id, dto, societyId: null)
            : tenant.Role == AppRoles.Resident
                ? await _residentService.UpdateScopedAsync(id, dto, tenant.SocietyId, onlyResidentUserId: tenant.UserId)
                : await _residentService.UpdateScopedAsync(id, dto, tenant.SocietyId);

        if (result == null)
        {
            return NotFound();
        }

        return Ok(result);
    }

    [HttpDelete("{id}")]
    [Authorize(Roles = $"{AppRoles.SuperAdmin},{AppRoles.SocietyAdmin}")]
    public async Task<IActionResult> Delete(int id, [FromQuery] int? successorResidentId = null)
    {
        var tenant = await _tenantContext.ResolveAsync();
        var result = tenant.IsGlobalAdmin
            ? await _residentService.DeleteScopedAsync(id, societyId: null, successorResidentId)
            : await _residentService.DeleteScopedAsync(id, tenant.SocietyId, successorResidentId);

        if (!result)
        {
            return NotFound();
        }

        return Ok("Deleted Successfully");
    }
}
