using Premisus.Application.Features.SocietyManagement.DTOs;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyManagement.Interfaces;

public interface IPmAccountService
{
    Task<List<PmAccountResponseDto>> GetAllAsync();
    Task<PmAccountResponseDto?> GetByIdAsync(int id);
    Task<PmAccountResponseDto> CreateAsync(PmAccountSaveDto dto);
    Task<PmAccountResponseDto?> UpdateAsync(int id, PmAccountSaveDto dto);
    Task<bool> DeleteAsync(int id);
}
