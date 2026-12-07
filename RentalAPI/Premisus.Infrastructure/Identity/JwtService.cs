using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using Premisus.Application.Common.Interfaces;
using Premisus.Infrastructure.Options;
using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace Premisus.Infrastructure.Identity
{
    public class JwtService : IJwtTokenService
    {
        private readonly JwtSettings _jwtSettings;

        public JwtService(IOptions<JwtSettings> jwtOptions)
        {
            _jwtSettings = jwtOptions?.Value
                ?? throw new InvalidOperationException("JwtSettings configuration is missing.");

            if (string.IsNullOrWhiteSpace(_jwtSettings.Key) || Encoding.UTF8.GetByteCount(_jwtSettings.Key) < 32)
            {
                throw new InvalidOperationException("Jwt:Key must be configured and at least 32 bytes long.");
            }

            if (string.IsNullOrWhiteSpace(_jwtSettings.Issuer) || string.IsNullOrWhiteSpace(_jwtSettings.Audience))
            {
                throw new InvalidOperationException("Jwt:Issuer and Jwt:Audience must be configured.");
            }
        }

        public string GenerateToken(SysmUser user, string roleCode, int? societyId = null)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Id.ToString()),
                new Claim(ClaimTypes.Name, user.UserName ?? user.Email ?? user.Id.ToString()),
                new Claim(ClaimTypes.Email, user.Email ?? string.Empty),
                new Claim(ClaimTypes.Role, roleCode),
                new Claim("RoleId", user.RoleId?.ToString() ?? "0")
            };

            if (societyId.HasValue)
            {
                claims.Add(new Claim("SocietyId", societyId.Value.ToString()));
            }

            return WriteJwt(claims);
        }

        public string GenerateToken(int id, string name, string role)
        {
            var claims = new[]
            {
                new Claim(ClaimTypes.NameIdentifier, id.ToString()),
                new Claim(ClaimTypes.Name, name),
                new Claim(ClaimTypes.Role, role)
            };

            return WriteJwt(claims);
        }

        private string WriteJwt(IEnumerable<Claim> claims)
        {
            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_jwtSettings.Key));
            var creds = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
            var durationMinutes = _jwtSettings.DurationInMinutes > 0 ? _jwtSettings.DurationInMinutes : 60;

            var token = new JwtSecurityToken(
                issuer: _jwtSettings.Issuer,
                audience: _jwtSettings.Audience,
                claims: claims,
                expires: DateTime.UtcNow.AddMinutes(durationMinutes),
                signingCredentials: creds
            );

            return new JwtSecurityTokenHandler().WriteToken(token);
        }
    }
}
