using Microsoft.EntityFrameworkCore;
using RentalAPI.Models;
using RentalAPI.Repository.IRepository;

namespace RentalAPI.Services
{
    public class PmAccountService : IPmAccountService
    {
        private readonly IPmAccountRepository _repository;

        public PmAccountService(IPmAccountRepository repository)
        {
            _repository = repository;
        }

        public async Task<List<PmAccount>> GetAllAsync()
        {
            return await _repository.GetAllAsync();
        }

        public async Task<PmAccount?> GetByIdAsync(int id)
        {
            return await _repository.GetByIdAsync(id);
        }

        public async Task<PmAccount> CreateAsync(PmAccount account)
        {
            account.ID = 0;
            account.CreatedDate = DateTime.UtcNow;
            account.IsActive = true;
            account.Code = $"TMP-{Guid.NewGuid():N}"[..20];

            var created = await _repository.CreateAsync(account);
            created.Code = $"PMSOC{created.ID}";
            await _repository.UpdateAsync(created.ID, created);

            return created;
        }

        

        public async Task<PmAccount?> UpdateAsync(
            int id,
            PmAccount account)
        {
            account.ModifiedDate = DateTime.UtcNow;

            return await _repository.UpdateAsync(id, account);
        }

        public async Task<bool> DeleteAsync(int id)
        {
            return await _repository.DeleteAsync(id);
        }
    }
}
