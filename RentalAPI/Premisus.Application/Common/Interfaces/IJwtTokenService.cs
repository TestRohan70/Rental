using Premisus.Domain.Entities;

namespace Premisus.Application.Common.Interfaces;

public interface IJwtTokenService
{
    string GenerateToken(SysmUser user, string roleCode, int? societyId = null);
    string GenerateToken(int id, string name, string role);
}
