using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalAPI.Constants;
using RentalAPI.DTO;
using RentalAPI.Repository.IRepository;
using RentalAPI.Services;
using System.Security.Claims;

namespace RentalAPI.Controllers;

[ApiController]
[Route("api/[controller]")]
[Authorize]
public class VisitorController : ControllerBase
{
    private readonly IVisitorRepository _visitorRepository;
    private readonly IVisitorPhotoStorageService _photoStorage;
    private readonly ILogger<VisitorController> _logger;

    public VisitorController(
        IVisitorRepository visitorRepository,
        IVisitorPhotoStorageService photoStorage,
        ILogger<VisitorController> logger)
    {
        _visitorRepository = visitorRepository;
        _photoStorage = photoStorage;
        _logger = logger;
    }

    private int GetCurrentUserId()
    {
        var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
        if (int.TryParse(claim, out int userId) && userId > 0)
        {
            return userId;
        }
        throw new InvalidOperationException("AUTH_CLAIM_MISSING");
    }

    [HttpPost("planned")]
    [Authorize(Roles = AppRoles.Resident)]
    public Task<IActionResult> CreatePlanned([FromBody] CreatePlannedVisitorRequestDto dto)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var result = await _visitorRepository.CreatePlannedAsync(userId, dto);
            return Ok(result);
        });
    }

    [HttpPost("unplanned")]
    [Authorize(Roles = AppRoles.Security)]
    [RequestSizeLimit(5_242_880)]
    public Task<IActionResult> CreateUnplanned([FromForm] CreateUnplannedVisitorFormDto form)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            string? photoUrl = null;

            if (form.VisitorPhoto != null)
            {
                photoUrl = await _photoStorage.SaveAsync(form.VisitorPhoto);
            }

            var dto = new CreateUnplannedVisitorRequestDto
            {
                VisitorName = form.VisitorName,
                VisitorPhone = form.VisitorPhone,
                Purpose = form.Purpose,
                SocietyWingFlatConfigId = form.SocietyWingFlatConfigId
            };

            var result = await _visitorRepository.CreateUnplannedAsync(userId, dto, photoUrl);
            return Ok(result);
        });
    }

    [HttpGet("resident")]
    [Authorize(Roles = AppRoles.Resident)]
    public Task<IActionResult> GetResidentRequests()
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetResidentRequestsAsync(userId);
            return Ok(data);
        });
    }

    [HttpGet("resident/{residentId:int}")]
    [Authorize(Roles = AppRoles.Resident)]
    public Task<IActionResult> GetResidentRequestsLegacy(int residentId)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetResidentRequestsAsync(userId);
            return Ok(data);
        });
    }

    [HttpPost("{id:int}/approve")]
    [HttpPut("{id:int}/approve")]
    [Authorize(Roles = AppRoles.Resident)]
    public Task<IActionResult> Approve(int id)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var result = await _visitorRepository.ApproveUnplannedAsync(userId, id);
            if (result is null)
            {
                return NotFound(new { message = "Visitor request not found." });
            }

            return Ok(result);
        });
    }

    [HttpPost("{id:int}/reject")]
    [HttpPut("{id:int}/reject")]
    [Authorize(Roles = AppRoles.Resident)]
    public Task<IActionResult> Reject(int id)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var result = await _visitorRepository.RejectUnplannedAsync(userId, id);
            if (result is null)
            {
                return NotFound(new { message = "Visitor request not found." });
            }

            return Ok(result);
        });
    }

    [HttpPost("{id:int}/cancel")]
    [Authorize(Roles = AppRoles.Resident)]
    public Task<IActionResult> Cancel(int id)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var result = await _visitorRepository.CancelPlannedAsync(userId, id);
            if (result is null)
            {
                return NotFound(new { message = "Visitor request not found." });
            }

            return Ok(result);
        });
    }

    [HttpGet("gate")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> GetGateRequests()
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetGateRequestsAsync(userId);
            return Ok(data);
        });
    }

    [HttpGet("gate/{securityId:int}")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> GetGateRequestsLegacy(int securityId)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetGateRequestsAsync(userId);
            return Ok(data);
        });
    }

    [HttpGet("gate/{securityId:int}/history")]
    [Authorize(Roles = $"{AppRoles.Security},{AppRoles.SocietyAdmin},{AppRoles.SuperAdmin}")]
    public Task<IActionResult> GetGateRequestHistoryLegacy(int securityId)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetSocietyHistoryAsync(userId);
            return Ok(data);
        });
    }

    [HttpPost("verify-otp")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> VerifyOtp([FromBody] VerifyOtpDto dto)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var verified = await _visitorRepository.VerifyOtpAsync(userId, dto);
            return Ok(new { success = verified, message = "OTP verified successfully." });
        });
    }

    [HttpPost("{id:int}/check-in")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> CheckIn(int id, [FromBody] CheckInDto? dto)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var checkInDto = dto ?? new CheckInDto { VisitorRequestId = id };
            checkInDto.VisitorRequestId = id;

            var result = await _visitorRepository.CheckInAsync(userId, checkInDto);
            return Ok(result);
        });
    }

    [HttpPost("{id:int}/check-out")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> CheckOut(int id, [FromBody] CheckOutDto? dto)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var checkOutDto = dto ?? new CheckOutDto { VisitorRequestId = id };
            checkOutDto.VisitorRequestId = id;

            var result = await _visitorRepository.CheckOutAsync(userId, checkOutDto);
            return Ok(result);
        });
    }

    [HttpGet("inside")]
    [Authorize(Roles = $"{AppRoles.Security},{AppRoles.SocietyAdmin},{AppRoles.SuperAdmin}")]
    public Task<IActionResult> GetCurrentlyInside()
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetCurrentlyInsideAsync(userId);
            return Ok(data);
        });
    }

    [HttpGet("society/history")]
    [Authorize(Roles = $"{AppRoles.Security},{AppRoles.SocietyAdmin},{AppRoles.SuperAdmin}")]
    public Task<IActionResult> GetSocietyHistory(
        [FromQuery] string? status = null,
        [FromQuery] string? visitType = null,
        [FromQuery] int page = 1,
        [FromQuery] int pageSize = 200)
    {
        return ExecuteAsync(async () =>
        {
            var userId = GetCurrentUserId();
            var data = await _visitorRepository.GetSocietyHistoryAsync(userId, status, visitType, page, pageSize);
            return Ok(data);
        });
    }

    [HttpGet("wings")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> GetWings()
    {
        return ExecuteAsync(async () =>
        {
            var currentUserId = GetCurrentUserId();
            var wings = await _visitorRepository.GetSocietyWingsAsync(currentUserId);
            return Ok(wings);
        });
    }

    [HttpGet("floors")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> GetFloors([FromQuery] int wingId)
    {
        return ExecuteAsync(async () =>
        {
            var currentUserId = GetCurrentUserId();
            var floors = await _visitorRepository.GetSocietyFloorsAsync(currentUserId, wingId);
            return Ok(floors);
        });
    }

    [HttpGet("flats")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> GetFlats([FromQuery] int wingId, [FromQuery] int floorId)
    {
        return ExecuteAsync(async () =>
        {
            var currentUserId = GetCurrentUserId();
            var flats = await _visitorRepository.GetSocietyFlatsAsync(currentUserId, wingId, floorId);
            return Ok(flats);
        });
    }

    [HttpGet("lookup")]
    [Authorize(Roles = AppRoles.Security)]
    public Task<IActionResult> LookupResident(
        [FromQuery] int? wingId,
        [FromQuery] int? floorId,
        [FromQuery] int? flatId,
        [FromQuery] string? wing,
        [FromQuery] int? flatNo)
    {
        return ExecuteAsync(async () =>
        {
            var currentUserId = GetCurrentUserId();

            if (wingId.HasValue && floorId.HasValue && flatId.HasValue)
            {
                var (idData, idError) = await _visitorRepository.LookupResidentByFlatConfigAsync(currentUserId, wingId.Value, floorId.Value, flatId.Value);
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

            var (data, errorMessage) = await _visitorRepository.LookupResidentAsync(currentUserId, wing, flatNo);
            if (data is null)
            {
                if (errorMessage != null && errorMessage.Contains("Multiple", StringComparison.OrdinalIgnoreCase))
                {
                    return Conflict(new { message = errorMessage });
                }
                return NotFound(new { message = errorMessage ?? "No approved resident found for this unit." });
            }

            return Ok(data);
        });
    }

    private async Task<IActionResult> ExecuteAsync(Func<Task<IActionResult>> action)
    {
        try
        {
            return await action();
        }
        catch (InvalidOperationException ex) when (ex.Message == "AUTH_CLAIM_MISSING")
        {
            return Unauthorized(new { message = "User identity claim missing or invalid." });
        }
        catch (UnauthorizedAccessException ex)
        {
            return StatusCode(StatusCodes.Status403Forbidden, new { message = ex.Message });
        }
        catch (KeyNotFoundException ex)
        {
            return NotFound(new { message = ex.Message });
        }
        catch (InvalidOperationException ex)
        {
            if (ex.Message.Contains("Multiple", StringComparison.OrdinalIgnoreCase) ||
                ex.Message.Contains("already checked in", StringComparison.OrdinalIgnoreCase))
            {
                return Conflict(new { message = ex.Message });
            }

            return BadRequest(new { message = ex.Message });
        }
        catch (ArgumentException ex)
        {
            return BadRequest(new { message = ex.Message });
        }
        catch (DbUpdateException ex)
        {
            _logger.LogError(ex, "Database update error in VisitorController.");
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                message = "A database constraint prevented completing this visitor operation. Verify database schema compatibility."
            });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Unhandled error in VisitorController.");
            return StatusCode(StatusCodes.Status500InternalServerError, new
            {
                message = "An unexpected error occurred while processing the visitor request."
            });
        }
    }
}
