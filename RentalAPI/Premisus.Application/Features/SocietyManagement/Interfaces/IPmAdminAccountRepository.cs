using Premisus.Domain.Entities;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyManagement.Interfaces;

public interface IPmAdminAccountRepository
{
    Task<bool> SocietyExistsAsync(int societyId);
    Task<bool> HasActiveSocietyAdminAsync(int societyId);
    Task<int> CountActiveSocietyAdminsAsync(int societyId);
    Task<bool> EmailExistsAsync(string email);
    Task<bool> UsernameExistsAsync(string username);
    Task<Role?> GetRoleByCodeAsync(string roleCode);
    Task<PmAdminAccount> AddAccountAsync(PmAdminAccount account);
    Task AddUserAsync(SysmUser user);
    Task<List<PmAdminAccount>> GetAllAsync();
    Task<List<PmAdminAccount>> GetByIdAsync(int societyId);
}
