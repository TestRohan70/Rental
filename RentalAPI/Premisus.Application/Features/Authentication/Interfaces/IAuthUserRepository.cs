using Premisus.Domain.Entities;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.Authentication.Interfaces;

public interface IAuthUserRepository
{
    Task<SysmUser?> FindUserByUserNameOrEmailAsync(
        string userNameOrEmail,
        CancellationToken cancellationToken = default);

    Task<PmAdminAccount?> FindActiveSocietyAdminAccountAsync(
        int? adminId,
        string? email,
        CancellationToken cancellationToken = default);

    Task<int?> GetActiveSecuritySocietyIdAsync(
        int userId,
        CancellationToken cancellationToken = default);

    Task<int?> GetPrimaryActiveResidentSocietyIdAsync(
        int residentId,
        CancellationToken cancellationToken = default);

    Task<bool> UpgradePasswordHashIfUnchangedAsync(
        int userId,
        string expectedPreviousPassword,
        string newPasswordHash,
        DateTime updatedAtUtc,
        CancellationToken cancellationToken = default);
}
