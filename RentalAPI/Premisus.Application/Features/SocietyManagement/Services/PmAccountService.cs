using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyManagement.Services;

public class PmAccountService : IPmAccountService
{
    private readonly IPmAccountRepository _repository;
    private readonly IUnitOfWork _unitOfWork;

    public PmAccountService(IPmAccountRepository repository, IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _unitOfWork = unitOfWork;
    }

    public async Task<List<PmAccountResponseDto>> GetAllAsync()
    {
        var accounts = await _repository.GetAllAsync();
        return accounts.Select(MapToDto).ToList();
    }

    public async Task<PmAccountResponseDto?> GetByIdAsync(int id)
    {
        var account = await _repository.GetByIdAsync(id);
        return account == null ? null : MapToDto(account);
    }

    public async Task<PmAccountResponseDto> CreateAsync(PmAccountSaveDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (string.IsNullOrWhiteSpace(dto.SocName))
        {
            throw new ArgumentException("Society name is required.", nameof(dto));
        }

        var account = new PmAccount
        {
            ID = 0,
            SocName = dto.SocName.Trim(),
            Code = $"TMP-{Guid.NewGuid():N}"[..20],
            Email = dto.Email?.Trim(),
            Phone = dto.Phone?.Trim(),
            IsActive = true,
            SpcDtl = dto.SpcDtl,
            CreatedDate = DateTime.UtcNow
        };

        var created = await _unitOfWork.ExecuteInTransactionAsync(async _ =>
        {
            var inserted = await _repository.CreateAsync(account);
            inserted.Code = $"PMSOC{inserted.ID}";
            await _repository.UpdateAsync(inserted.ID, inserted);
            return inserted;
        });

        return MapToDto(created);
    }

    public async Task<PmAccountResponseDto?> UpdateAsync(int id, PmAccountSaveDto dto)
    {
        ArgumentNullException.ThrowIfNull(dto);
        if (string.IsNullOrWhiteSpace(dto.SocName))
        {
            throw new ArgumentException("Society name is required.", nameof(dto));
        }

        // The edit form omits the generated signup code.
        var code = dto.Code?.Trim();
        if (string.IsNullOrEmpty(code))
        {
            var current = await _repository.GetByIdAsync(id);
            if (current == null) return null;
            code = current.Code;
        }

        var entity = new PmAccount
        {
            SocName = dto.SocName.Trim(),
            Code = code,
            Email = dto.Email?.Trim(),
            Phone = dto.Phone?.Trim(),
            IsActive = dto.IsActive,
            SpcDtl = dto.SpcDtl,
            ModifiedDate = DateTime.UtcNow
        };

        var updated = await _repository.UpdateAsync(id, entity);
        return updated == null ? null : MapToDto(updated);
    }

    public async Task<bool> DeleteAsync(int id)
    {
        return await _repository.DeleteAsync(id);
    }

    private static PmAccountResponseDto MapToDto(PmAccount account) => new()
    {
        ID = account.ID,
        SocName = account.SocName,
        Code = account.Code,
        Email = account.Email,
        Phone = account.Phone,
        IsActive = account.IsActive,
        SpcDtl = account.SpcDtl,
        CreatedDate = UtcDateTime.SpecifyUtc(account.CreatedDate),
        ModifiedDate = UtcDateTime.SpecifyUtc(account.ModifiedDate)
    };
}
