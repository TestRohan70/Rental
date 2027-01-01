using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Domain.Constants;
using RentalAPI.Contracts.Visitor;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class VisitorController : ControllerBase
{
    private readonly IVisitorWorkflowService _workflowService;
    private readonly IVisitorQueryService _queryService;
    private readonly IPhotoStorageService _photoStorage;
    private readonly IPhotoUrlSigner _photoUrlSigner;
    private readonly ICurrentUser _currentUser;

    public VisitorController(
        IVisitorWorkflowService workflowService,
        IVisitorQueryService queryService,
        IPhotoStorageService photoStorage,
        IPhotoUrlSigner photoUrlSigner,
        ICurrentUser currentUser)
    {
        _workflowService = workflowService;
        _queryService = queryService;
        _photoStorage = photoStorage;
        _photoUrlSigner = photoUrlSigner;
        _currentUser = currentUser;
    }

    [HttpPost("planned")]
    [Authorize(Roles = AppRoles.Resident)]
    public async Task<IActionResult> CreatePlanned([FromBody] CreatePlannedVisitorRequestDto dto, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var result = await _workflowService.CreatePlannedAsync(userId, dto, cancellationToken);
        return Ok(result);
    }

    [HttpPost("unplanned")]
    [Authorize(Roles = AppRoles.Security)]
    [RequestSizeLimit(5_242_880)]
    public async Task<IActionResult> CreateUnplanned([FromForm] CreateUnplannedVisitorFormDto form, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var dto = new CreateUnplannedVisitorRequestDto
        {
            VisitorName = form.VisitorName,
            VisitorPhone = form.VisitorPhone,
            Purpose = form.Purpose,
            SocietyWingFlatConfigId = form.SocietyWingFlatConfigId
        };

        if (form.VisitorPhoto != null)
        {
            await using var photoStream = form.VisitorPhoto.OpenReadStream();
            var contentType = form.VisitorPhoto.Headers != null && !string.IsNullOrWhiteSpace(form.VisitorPhoto.ContentType)
                ? form.VisitorPhoto.ContentType
                : "application/octet-stream";

            var payload = new FileUploadPayload(
                photoStream,
                form.VisitorPhoto.FileName,
                contentType,
                form.VisitorPhoto.Length);

            var resultWithPhoto = await _workflowService.CreateUnplannedAsync(userId, dto, payload, cancellationToken);
            return Ok(resultWithPhoto);
        }

        var result = await _workflowService.CreateUnplannedAsync(userId, dto, photo: null, cancellationToken);
        return Ok(result);
    }

    [HttpGet("resident")]
    [Authorize(Roles = AppRoles.Resident)]
    public async Task<IActionResult> GetResidentRequests(CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetResidentRequestsAsync(userId, cancellationToken);
        return Ok(data);
    }

    [HttpGet("resident/{residentId:int}")]
    [Authorize(Roles = AppRoles.Resident)]
    public async Task<IActionResult> GetResidentRequestsLegacy(int residentId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetResidentRequestsAsync(userId, cancellationToken);
        return Ok(data);
    }

    [HttpPost("{id:int}/approve")]
    [HttpPut("{id:int}/approve")]
    [Authorize(Roles = AppRoles.Resident)]
    public async Task<IActionResult> Approve(int id, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var result = await _workflowService.ApproveUnplannedAsync(userId, id, cancellationToken);
        if (result is null)
        {
            return NotFound(new { message = "Visitor request not found." });
        }

        return Ok(result);
    }

    [HttpPost("{id:int}/reject")]
    [HttpPut("{id:int}/reject")]
    [Authorize(Roles = AppRoles.Resident)]
    public async Task<IActionResult> Reject(int id, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var result = await _workflowService.RejectUnplannedAsync(userId, id, cancellationToken);
        if (result is null)
        {
            return NotFound(new { message = "Visitor request not found." });
        }

        return Ok(result);
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = AppRoles.Resident)]
    public async Task<IActionResult> Cancel(int id, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var result = await _workflowService.CancelPlannedAsync(userId, id, cancellationToken);
        if (result is null)
        {
            return NotFound(new { message = "Visitor request not found." });
        }

        return Ok(result);
    }

    [HttpGet("gate")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> GetGateRequests(CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetGateRequestsAsync(userId, cancellationToken);
        return Ok(data);
    }

    [HttpGet("gate/{securityId:int}")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> GetGateRequestsLegacy(int securityId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetGateRequestsAsync(userId, cancellationToken);
        return Ok(data);
    }

    [HttpGet("gate/{securityId:int}/history")]
    [Authorize(Roles = $"{AppRoles.Security},{AppRoles.SocietyAdmin},{AppRoles.SuperAdmin}")]
    public async Task<IActionResult> GetGateRequestHistoryLegacy(int securityId, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetSocietyHistoryAsync(userId, cancellationToken: cancellationToken);
        return Ok(data);
    }

    [HttpPost("verify-otp")]
    [Authorize(Roles = AppRoles.Security)]
    [EnableRateLimiting("otp-verify")]
    public async Task<IActionResult> VerifyOtp([FromBody] VerifyOtpDto dto, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var verified = await _workflowService.VerifyOtpAsync(userId, dto, cancellationToken);
        return Ok(new { success = verified, message = "OTP verified successfully." });
    }

    [HttpPost("{id:int}/check-in")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> CheckIn(int id, [FromBody] CheckInDto? dto, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var checkInDto = dto ?? new CheckInDto { VisitorRequestId = id };
        checkInDto.VisitorRequestId = id;

        var result = await _workflowService.CheckInAsync(userId, checkInDto, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:int}/check-out")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> CheckOut(int id, [FromBody] CheckOutDto? dto, CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var checkOutDto = dto ?? new CheckOutDto { VisitorRequestId = id };
        checkOutDto.VisitorRequestId = id;

        var result = await _workflowService.CheckOutAsync(userId, checkOutDto, cancellationToken);
        return Ok(result);
    }

    [HttpGet("inside")]
    [Authorize(Roles = $"{AppRoles.Security},{AppRoles.SocietyAdmin},{AppRoles.SuperAdmin}")]
    public async Task<IActionResult> GetCurrentlyInside(CancellationToken cancellationToken)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetCurrentlyInsideAsync(userId, cancellationToken);
        return Ok(data);
    }

    [HttpGet("society/history")]
    [Authorize(Roles = $"{AppRoles.Security},{AppRoles.SocietyAdmin},{AppRoles.SuperAdmin}")]
    public async Task<IActionResult> GetSocietyHistory(
        [FromQuery] string? status = null,
        [FromQuery] string? visitType = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 200,
        CancellationToken cancellationToken = default)
    {
        var userId = _currentUser.GetRequiredUserId();
        var data = await _queryService.GetSocietyHistoryAsync(userId, status, visitType, page, pageSize, cancellationToken);
        return Ok(data);
    }

    [HttpGet("wings")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> GetWings(CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.GetRequiredUserId();
        var wings = await _queryService.GetSocietyWingsAsync(currentUserId, cancellationToken);
        return Ok(wings);
    }

    [HttpGet("floors")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> GetFloors([FromQuery] int wingId, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.GetRequiredUserId();
        var floors = await _queryService.GetSocietyFloorsAsync(currentUserId, wingId, cancellationToken);
        return Ok(floors);
    }

    [HttpGet("flats")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> GetFlats([FromQuery] int wingId, [FromQuery] int floorId, CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.GetRequiredUserId();
        var flats = await _queryService.GetSocietyFlatsAsync(currentUserId, wingId, floorId, cancellationToken);
        return Ok(flats);
    }

    [HttpGet("lookup")]
    [Authorize(Roles = AppRoles.Security)]
    public async Task<IActionResult> LookupResident(
        [FromQuery] int? wingId,
        [FromQuery] int? floorId,
        [FromQuery] int? flatId,
        [FromQuery] string? wing,
        [FromQuery] string? flatNo,
        CancellationToken cancellationToken)
    {
        var currentUserId = _currentUser.GetRequiredUserId();

        if (wingId.HasValue && floorId.HasValue && flatId.HasValue)
        {
            var (idData, idError) = await _queryService.LookupResidentByFlatConfigAsync(
                currentUserId, wingId.Value, floorId.Value, flatId.Value, cancellationToken);
            if (idData is null)
            {
                if (idError != null && idError.Contains("Multiple", StringComparison.OrdinalIgnoreCase))
                {
                    return Conflict(new { message = idError });
                }
                return NotFound(new { message = idError ?? "No approved resident found for this unit." });
            }
            return Ok(idData);
        }

        var (data, errorMessage) = await _queryService.LookupResidentAsync(currentUserId, wing, flatNo, floorId, cancellationToken);
        if (data is null)
        {
            if (errorMessage != null && errorMessage.Contains("Multiple", StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new { message = errorMessage });
            }
            if (errorMessage != null &&
                (errorMessage.Contains("required", StringComparison.OrdinalIgnoreCase) ||
                 errorMessage.Equals("Selected floor is invalid.", StringComparison.OrdinalIgnoreCase)))
            {
                return BadRequest(new { message = errorMessage });
            }
            return NotFound(new { message = errorMessage ?? "No approved resident found for this unit." });
        }

        return Ok(data);
    }

    [HttpGet("photos/{*photoPath}")]
    [AllowAnonymous]
    public async Task<IActionResult> GetVisitorPhoto(string photoPath, [FromQuery] long? exp, [FromQuery] string? sig, CancellationToken cancellationToken)
    {
        var normalizedPath = Premisus.Application.Features.VisitorManagement.Services.VisitorPhotoReference
            .TryNormalizePersistedReference(photoPath);
        if (normalizedPath is null)
        {
            return NotFound(new { message = "Visitor photo not found." });
        }

        var isAuthenticated = User?.Identity?.IsAuthenticated == true;
        var hasValidSignature = exp.HasValue &&
                                !string.IsNullOrWhiteSpace(sig) &&
                                _photoUrlSigner.ValidateSignedRequest(normalizedPath, exp.Value, sig);

        if (!hasValidSignature && (!isAuthenticated || Request.Query.ContainsKey("sig") || Request.Query.ContainsKey("exp")))
        {
            return Unauthorized(new { message = "Authentication or valid signed token is required to access visitor photos." });
        }

        if (isAuthenticated)
        {
            if (!await _queryService.CanReadPhotoAsync(_currentUser.GetRequiredUserId(), normalizedPath, cancellationToken))
            {
                return NotFound(new { message = "Visitor photo not found." });
            }
        }
        else if (!await _queryService.PhotoExistsAsync(normalizedPath, cancellationToken))
        {
            return NotFound(new { message = "Visitor photo not found." });
        }

        var fileResult = await _photoStorage.OpenReadAsync(normalizedPath, cancellationToken);
        if (fileResult is null)
        {
            return NotFound(new { message = "Visitor photo not found." });
        }

        Response.Headers["Cache-Control"] = "private, no-store";
        Response.Headers["X-Content-Type-Options"] = "nosniff";
        return File(fileResult.Stream, fileResult.ContentType);
    }
}
