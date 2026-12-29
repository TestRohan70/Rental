using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Domain.Constants;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[ApiController]
[Route("api/padmin")]
[Authorize(Roles = AppRoles.SuperAdmin)]
public class PAdminController : ControllerBase
{
    private readonly ISocietyConfigurationService _configurationService;
    private readonly ISocietyAdminProvisioningService _societyAdminProvisioningService;

    public PAdminController(
        ISocietyConfigurationService configurationService,
        ISocietyAdminProvisioningService societyAdminProvisioningService)
    {
        _configurationService = configurationService;
        _societyAdminProvisioningService = societyAdminProvisioningService;
    }

    [HttpGet("masters/flat-categories")]
    public async Task<IActionResult> GetFlatCategories(CancellationToken cancellationToken) =>
        Ok(await _configurationService.GetFlatCategoriesAsync(cancellationToken));

    [HttpGet("masters/wings")]
    public async Task<IActionResult> GetWings(CancellationToken cancellationToken)
    {
        var data = await _configurationService.GetActiveWingsAsync(cancellationToken);
        return Ok(data);
    }

    [HttpGet("masters/floors")]
    public async Task<IActionResult> GetFloors(
        [FromQuery] int societyId,
        [FromQuery] int? wingId,
        CancellationToken cancellationToken)
    {
        if (societyId <= 0 || wingId is <= 0)
            return BadRequest(new { message = "A valid societyId and optional wingId are required." });

        var data = await _configurationService.GetActiveFloorsAsync(societyId, wingId, cancellationToken);
        return Ok(data);
    }

    [HttpPost("masters/floors")]
    public async Task<IActionResult> CreateFloor(
        [FromBody] CreateFloorDto dto,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await _configurationService.CreateFloorAsync(dto, cancellationToken);
        return Ok(result);
    }

    [HttpGet("masters/flats")]
    public async Task<IActionResult> GetFlats(CancellationToken cancellationToken)
    {
        var data = await _configurationService.GetActiveFlatsAsync(cancellationToken);
        return Ok(data);
    }

    [HttpPost("societies/{societyId:int}/admin")]
    public async Task<IActionResult> CreateSocietyAdmin(
        [FromRoute] int societyId,
        [FromBody] CreateSocietyAdminRequestDto req,
        CancellationToken cancellationToken)
    {
        var dto = new CreateSocietyAdminDto
        {
            SocietyId = societyId,
            UserName = req.UserName,
            Email = req.Email,
            Password = req.Password
        };

        var mapping = await _societyAdminProvisioningService.CreateSocietyAdminAsync(dto, cancellationToken);
        return Ok(new
        {
            message = "SocietyAdmin created and assigned successfully.",
            mapping.Id,
            mapping.SocietyId,
            mapping.UserId
        });
    }

    [HttpPost("society-admin")]
    public async Task<IActionResult> CreateSocietyAdminLegacy(
        [FromQuery] int? societyId,
        [FromBody] CreateSocietyAdminDto req,
        CancellationToken cancellationToken)
    {
        var resolvedSocietyId = req.SocietyId > 0 ? req.SocietyId : (societyId ?? 0);
        var dto = new CreateSocietyAdminDto
        {
            SocietyId = resolvedSocietyId,
            UserName = req.UserName,
            Email = req.Email,
            Password = req.Password
        };

        var mapping = await _societyAdminProvisioningService.CreateSocietyAdminAsync(dto, cancellationToken);
        return Ok(new
        {
            message = "SocietyAdmin created and assigned successfully.",
            mapping.Id,
            mapping.SocietyId,
            mapping.UserId
        });
    }

    [HttpDelete("societies/{id:int}")]
    public async Task<IActionResult> DeleteSociety(int id, CancellationToken cancellationToken)
    {
        await _configurationService.DeleteSocietyAsync(id, cancellationToken);
        return Ok(new { message = "Society deleted successfully." });
    }

    [HttpGet("societies/{societyId:int}/flats")]
    public async Task<IActionResult> GetSocietyFlats(int societyId, CancellationToken cancellationToken)
    {
        if (societyId <= 0)
            return BadRequest(new { message = "A valid societyId is required." });

        var data = await _configurationService.GetSocietyFlatsAsync(societyId, cancellationToken);
        return Ok(data);
    }

    [HttpPost("societies/{societyId:int}/mappings")]
    public async Task<IActionResult> AddMapping(int societyId, [FromBody] CreateSocietyMappingDto dto, CancellationToken cancellationToken)
    {
        var result = await _configurationService.AddMappingAsync(societyId, dto, cancellationToken);
        return Ok(result);
    }

    [HttpDelete("societies/{societyId:int}/wings/{wingId:int}")]
    public async Task<IActionResult> DeactivateWing(int societyId, int wingId, CancellationToken cancellationToken)
    {
        await _configurationService.DeactivateWingForSocietyAsync(societyId, wingId, cancellationToken);
        return Ok(new { message = "Wing configuration deactivated." });
    }

    [HttpDelete("societies/{societyId:int}/wings/{wingId:int}/floors/{floorId:int}")]
    public async Task<IActionResult> DeactivateFloor(int societyId, int wingId, int floorId, CancellationToken cancellationToken)
    {
        await _configurationService.DeactivateFloorForSocietyAsync(societyId, wingId, floorId, cancellationToken);
        return Ok(new { message = "Floor configuration deactivated." });
    }

    [HttpDelete("societies/{societyId:int}/wings/{wingId:int}/floors/{floorId:int}/flats/{flatId:int}")]
    public async Task<IActionResult> DeactivateFlat(int societyId, int wingId, int floorId, int flatId, CancellationToken cancellationToken)
    {
        await _configurationService.DeactivateFlatAsync(societyId, wingId, floorId, flatId, cancellationToken);
        return Ok(new { message = "Flat deactivated." });
    }

    // ──────────────── Wing Master CRUD ────────────────
    [HttpGet("wings")]
    public async Task<IActionResult> GetAllWings(
        [FromQuery] int societyId,
        [FromQuery] string? search,
        [FromQuery] bool? isActive,
        CancellationToken cancellationToken)
    {
        var data = await _configurationService.GetAllWingsAsync(
            societyId,
            search,
            isActive,
            cancellationToken);

        return Ok(data);
    }

    [HttpGet("wings/{id:int}")]
    public async Task<IActionResult> GetWing(int id, CancellationToken cancellationToken)
    {
        var data = await _configurationService.GetWingByIdAsync(id, cancellationToken);
        return data is null ? NotFound(new { message = "Wing not found." }) : Ok(data);
    }

    [HttpPost("wings")]
    public async Task<IActionResult> CreateWing([FromBody] CreateWingDto dto, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await _configurationService.CreateWingAsync(dto, cancellationToken);
        return Ok(result);
    }

    [HttpPut("wings/{id:int}")]
    public async Task<IActionResult> UpdateWing(int id, [FromBody] UpdateWingDto dto, CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid) return BadRequest(ModelState);
        var result = await _configurationService.UpdateWingAsync(id, dto, cancellationToken);
        return Ok(result);
    }

    [HttpDelete("wings/{id:int}")]
    public async Task<IActionResult> DeleteWing(int id, CancellationToken cancellationToken)
    {
        await _configurationService.DeleteWingAsync(id, cancellationToken);
        return Ok(new { message = "Wing deactivated successfully." });
    }

    [HttpPost("masters/flats")]
    public async Task<IActionResult> CreateFlat(
        [FromBody] CreateFlatDto dto,
        CancellationToken cancellationToken)
    {
        if (!ModelState.IsValid)
            return BadRequest(ModelState);

        var result = await _configurationService.CreateFlatAsync(dto, cancellationToken);
        return Ok(result);
    }
}
