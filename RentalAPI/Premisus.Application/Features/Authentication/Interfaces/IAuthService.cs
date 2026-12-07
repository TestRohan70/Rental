using System.Threading;
using System.Threading.Tasks;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;

namespace Premisus.Application.Features.Authentication.Interfaces;

public interface IAuthService
{
    Task<Result<AuthLoginResponseDto>> LoginAsync(LoginDto dto, CancellationToken cancellationToken = default);
}
