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

        int? societyId = null;

        if (roleCode == AppRoles.SocietyAdmin)
        {
            var account = await _context.PmAdminAccounts
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.IsActive &&
                    ((user.AdminID.HasValue && p.ID == user.AdminID.Value) ||
                     (user.Email != null && p.Email.ToLower() == user.Email.ToLower())));

            bool isValidPassword = false;

            if (account != null && !string.IsNullOrWhiteSpace(account.PasswordHash))
            {
                var hasher = new PasswordHasher<PmAdminAccount>();
                var result = hasher.VerifyHashedPassword(account, account.PasswordHash, dto.Password);
                isValidPassword = result != PasswordVerificationResult.Failed;
            }
            else
            {
                isValidPassword = VerifySysmUserPassword(user, dto.Password);
            }

            if (!isValidPassword)
            {
                return Unauthorized(new { Message = "Invalid Username or Password." });
            }

<<<<<<< HEAD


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
=======
            societyId = account?.SocietyID;
            if (!societyId.HasValue)
>>>>>>> d56be1c95a3dba84fe3d22ad80a8dbefef264a28
            {
                return Unauthorized(new { Message = "SocietyAdmin is not associated with an active society." });
            }
        }
        else
        {
            if (!VerifySysmUserPassword(user, dto.Password))
            {
                return Unauthorized(new { Message = "Invalid Username or Password." });
            }

            if (roleCode == AppRoles.Security)
            {
                societyId = await _context.SocietySecurityMappings
                    .AsNoTracking()
                    .Where(m => m.UserID == user.Id && m.IsActive)
                    .Select(m => (int?)m.SocietyID)
                    .FirstOrDefaultAsync();

                if (!societyId.HasValue)
                {
                    return Unauthorized(new { Message = "Security user is not associated with an active society." });
                }
            }
            else if (roleCode == AppRoles.Resident)
            {
                if (user.Resident == null)
                {
                    return Unauthorized(new
                    {
                        Message = "Resident profile not found."
                    });
                }

                if (string.Equals(user.Resident.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                {
                    return Unauthorized(new
                    {
                        Message = "Your account is pending approval."
                    });
                }

                if (!string.Equals(user.Resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
                {
                    return Unauthorized(new
                    {
                        Message = "Your resident account is not approved."
                    });
                }

                societyId = await _context.ResidentFlatMappings
                    .AsNoTracking()
                    .Where(m => m.ResidentId == user.Resident.Id && m.IsActive)
                    .OrderByDescending(m => m.IsPrimary)
                    .Select(m => (int?)m.SocietyWingFlatConfig.SocietyId)
                    .FirstOrDefaultAsync();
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

    private static bool VerifySysmUserPassword(SysmUser user, string password)
    {
        if (string.IsNullOrWhiteSpace(user.Password) || string.IsNullOrEmpty(password))
        {
            return false;
        }

        if (user.Password.StartsWith("$2", StringComparison.Ordinal))
        {
            try
            {
                return BCrypt.Net.BCrypt.Verify(password, user.Password);
            }
            catch
            {
                return false;
            }
        }

        if (user.Password.StartsWith("AQAAAA", StringComparison.Ordinal))
        {
            try
            {
                var hasher = new PasswordHasher<SysmUser>();
                var result = hasher.VerifyHashedPassword(user, user.Password, password);
                return result != PasswordVerificationResult.Failed;
            }
            catch
            {
                return false;
            }
        }

        return string.Equals(user.Password, password, StringComparison.Ordinal);
    }

    [HttpPost("resident-login")]
    public async Task<IActionResult> ResidentLogin([FromBody] LoginDto dto)
    {
        return await Login(dto);
    }
}