using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using RentalAPI.Constants;
using RentalAPI.DTO;
using RentalAPI.Models;
using RentalAPI.Repository;

namespace RentalAPI.Controllers;

[Route("api/[controller]")]
[ApiController]
public class AuthController : ControllerBase
{
    private readonly AppDbContext _context;
    private readonly JwtService _jwt;

    public AuthController(AppDbContext context, JwtService jwt)
    {
        _context = context;
        _jwt = jwt;
    }

    [HttpPost("login")]
    public async Task<IActionResult> Login([FromBody] LoginDto dto)
    {
        if (string.IsNullOrWhiteSpace(dto.UserName) || string.IsNullOrWhiteSpace(dto.Password))
        {
            return BadRequest(new { Message = "UserName/Email and Password are required." });
        }

        var input = dto.UserName.Trim();

        var user = await _context.SysmUsers
            .Include(u => u.RoleNavigation)
            .Include(u => u.Resident)
            .FirstOrDefaultAsync(u =>
                (u.UserName != null && u.UserName.ToLower() == input.ToLower()) ||
                (u.Email != null && u.Email.ToLower() == input.ToLower()));

        if (user == null)
        {
            return Unauthorized(new { Message = "Invalid Username or Password." });
        }

        if (!user.IsActive)
        {
            return Unauthorized(new { Message = "User account is inactive." });
        }
        var roleCode = user.RoleNavigation?.Code ?? AppRoles.Resident;
        
        
        
        if(roleCode== "SOCIETYADMIN")
        {

            var account = await _context.PmAdminAccounts.FirstOrDefaultAsync(p => p.Email == user.Email && p.IsActive);
            bool isValidPassword = false;

            if (account != null &&
                !string.IsNullOrWhiteSpace(account.PasswordHash))
            {
                var hasher = new PasswordHasher<PmAdminAccount>();

                var result = hasher.VerifyHashedPassword(
                    account,
                    account.PasswordHash,
                    dto.Password
                );

                isValidPassword =
                    result != PasswordVerificationResult.Failed;
            }



            if (!isValidPassword)
            {
                return Unauthorized(new { Message = "Invalid Username or Password." });
            }



        }




        int? societyId = null;
        if (roleCode == AppRoles.SocietyAdmin)
        {
            societyId = await _context.PmAdminAccounts
                .Where(p => p.IsActive &&
                    ((user.AdminID.HasValue && p.ID == user.AdminID.Value) ||
                     (user.Email != null && p.Email == user.Email)))
                .Select(p => (int?)p.SocietyID)
                .FirstOrDefaultAsync();
        }
        else if (roleCode == AppRoles.Security)
        {
            societyId = await _context.SocietySecurityMappings
                .Where(m => m.UserID == user.Id && m.IsActive)
                .Select(m => (int?)m.SocietyID)
                .FirstOrDefaultAsync();

            if (!societyId.HasValue)
            {
                societyId = await _context.SocietyUserMappings
                    .Where(m => m.UserId == user.Id && m.IsActive)
                    .Select(m => (int?)m.SocietyId)
                    .FirstOrDefaultAsync();
            }
        }

        if (roleCode == "RESIDENT")
        {
            if (user.Resident == null)
            {
                return Unauthorized(new
                {
                    Message = "Resident profile not found."
                });
            }

            if (user.Resident.Status == "Pending")
            {
                return Unauthorized(new
                {
                    Message = "Your account is pending For approval."
                });
            }
        }

        int? residentId = user.Resident?.Id;

        var token = _jwt.GenerateToken(user, roleCode, societyId);

        return Ok(new
        {
            Token = token,
            UserId = user.Id,
            UserName = user.UserName ?? user.Email,
            Email = user.Email,
            RoleId = user.RoleId,
            Role = roleCode,
            SocietyId = societyId,
            ResidentId = residentId
        });
    }

    [HttpPost("resident-login")]
    public async Task<IActionResult> ResidentLogin([FromBody] LoginDto dto)
    {
        return await Login(dto);
    }
}