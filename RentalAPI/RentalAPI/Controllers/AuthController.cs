using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.Authentication.Services;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace RentalAPI.Controllers;

[Route("api/[controller]")]
[ApiController]
[AllowAnonymous]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }

    [HttpPost("login")]
    [EnableRateLimiting("auth-login")]
    public async Task<IActionResult> Login([FromBody] LoginDto dto, CancellationToken cancellationToken = default)
    {
        var result = await _authService.LoginAsync(dto, cancellationToken);
        if (result.IsFailure)
        {
            if (string.Equals(result.ErrorCode, AuthService.ValidationErrorCode, StringComparison.Ordinal))
            {
                return BadRequest(new { Message = result.Error });
            }

            return Unauthorized(new { Message = result.Error });
        }

        return Ok(result.Value);
    }

    [HttpPost("resident-login")]
    [EnableRateLimiting("auth-login")]
    public async Task<IActionResult> ResidentLogin([FromBody] LoginDto dto, CancellationToken cancellationToken = default)
    {
        return await Login(dto, cancellationToken);
    }
}
