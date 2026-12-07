using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[AllowAnonymous]
[ApiController]
[Route("api/public")]
public class PublicController : ControllerBase
{
    private readonly IPublicSocietyQueryService _publicSocietyQueryService;
    private readonly IResidentService _residentService;

    public PublicController(
        IPublicSocietyQueryService publicSocietyQueryService,
        IResidentService residentService)
    {
        _publicSocietyQueryService = publicSocietyQueryService;
        _residentService = residentService;
    }

    [HttpGet("societies/lookup")]
    public async Task<IActionResult> LookupSociety([FromQuery] string? code, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return BadRequest(new { message = "Society code is required." });
        }

        var society = await _publicSocietyQueryService.LookupSocietyAsync(code, cancellationToken);

        if (society == null)
        {
            return NotFound(new { message = "Invalid society code." });
        }

        return Ok(society);
    }

    [HttpGet("societies/{societyId}/wings")]
    public async Task<IActionResult> GetWingsForSociety(int societyId, CancellationToken cancellationToken)
    {
        var wings = await _publicSocietyQueryService.GetWingsForSocietyAsync(societyId, cancellationToken);
        return Ok(wings);
    }

    [HttpGet("societies/{societyId}/wings/{wingId}/floors")]
    public async Task<IActionResult> GetFloorForWing(int societyId, int wingId, CancellationToken cancellationToken)
    {
        var floors = await _publicSocietyQueryService.GetFloorsForWingAsync(societyId, wingId, cancellationToken);
        return Ok(floors);
    }

    [HttpGet("societies/{societyId}/wings/{wingId}/floors/{floorId}/flats")]
    public async Task<IActionResult> GetFlatsForWing(int societyId, int wingId, int floorId, CancellationToken cancellationToken)
    {
        var configs = await _publicSocietyQueryService.GetFlatsForFloorAsync(societyId, wingId, floorId, cancellationToken);
        return Ok(configs);
    }

    [HttpPost("resident/signup")]
    [EnableRateLimiting("public-signup")]
    public async Task<IActionResult> SelfRegisterResident([FromBody] SelfRegisterResidentDto dto)
    {
        if (!ModelState.IsValid)
        {
            return BadRequest(ModelState);
        }

        try
        {
            await _residentService.SelfRegisterAsync(dto);
            return StatusCode(201, new { message = "Registration successful. Your account is pending approval." });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("already registered", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("already exists", StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new { message = ex.Message });
            }

            return BadRequest(new { message = ex.Message });
        }
    }
}
