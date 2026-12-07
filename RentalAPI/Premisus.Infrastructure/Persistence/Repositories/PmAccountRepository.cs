using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Microsoft.EntityFrameworkCore;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;

namespace Premisus.Infrastructure.Persistence.Repositories
{
    public class PmAccountRepository : IPmAccountRepository
    {
        private readonly AppDbContext _context;

        public PmAccountRepository(AppDbContext context)
        {
            _context = context;
        }

        public async Task<List<PmAccount>> GetAllAsync()
        {
            return await _context.PmAccounts.AsNoTracking().ToListAsync();
        }

        public async Task<PmAccount?> GetByIdAsync(int id)
        {
            return await _context.PmAccounts.FirstOrDefaultAsync(x => x.ID == id);
        }

        public async Task<PmAccount> CreateAsync(PmAccount account)
        {
            _context.PmAccounts.Add(account);
            await _context.SaveChangesAsync();
            return account;
        }
        public async Task<int> GetMaxIdAsync()
        {
            return await _context.PmAccounts.Select(x => (int?)x.ID).MaxAsync() ?? 0;

        }

        public async Task<PmAccount?> UpdateAsync(int id, PmAccount account)
        {
            var existing = await _context.PmAccounts.FirstOrDefaultAsync(x => x.ID == id);
            if (existing == null)
                return null;

            existing.SocName = account.SocName;
            existing.Code = account.Code;
            existing.Email = account.Email;
            existing.Phone = account.Phone;
            existing.IsActive = account.IsActive;
            existing.SpcDtl = account.SpcDtl;
            existing.ModifiedDate = account.ModifiedDate;

            await _context.SaveChangesAsync();
            return existing;
        }

        public async Task<bool> DeleteAsync(int id)
        {
            var existing = await _context.PmAccounts.FirstOrDefaultAsync(x => x.ID == id);
            if (existing == null)
                return false;

            existing.IsActive = false;
            existing.ModifiedDate = DateTime.UtcNow;
            await _context.SaveChangesAsync();
            return true;
        }
    }
}
