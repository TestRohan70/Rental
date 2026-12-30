using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SocietyManagement.Services;

public class PmAdminAccountService : IPmAdminAccountService
{
    private readonly IPmAdminAccountRepository _repository;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly IUnitOfWork _unitOfWork;

    public PmAdminAccountService(
        IPmAdminAccountRepository repository,
        IPasswordHasherService passwordHasher,
        IUnitOfWork unitOfWork)
    {
        _repository = repository;
        _passwordHasher = passwordHasher;
        _unitOfWork = unitOfWork;
    }

    public async Task<PmAdminAccountResponseDto> CreateAsync(PmAdminAccountCreateDto dto)
    {
        var (persistedAccount, _) = await CreateAccountWithUserCoreAsync(dto, trimAccountFields: false, CancellationToken.None);
        return MapToDto(persistedAccount);
    }

    public async Task<ProvisionedPmAdminResult> ProvisionAccountAsync(
        PmAdminAccountCreateDto dto,
        CancellationToken cancellationToken = default)
    {
        var (persistedAccount, user) = await CreateAccountWithUserCoreAsync(dto, trimAccountFields: true, cancellationToken);
        return new ProvisionedPmAdminResult(persistedAccount.ID, persistedAccount.SocietyID, user.Id);
    }

    private async Task<(PmAdminAccount Account, SysmUser User)> CreateAccountWithUserCoreAsync(
        PmAdminAccountCreateDto dto,
        bool trimAccountFields,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (dto.SocietyID <= 0)
        {
            throw new ArgumentException("A valid societyId is required.", nameof(dto));
        }

        if (string.IsNullOrWhiteSpace(dto.Email))
        {
            throw new ArgumentException("Email is required.", nameof(dto));
        }

        if (string.IsNullOrWhiteSpace(dto.Username))
        {
            throw new ArgumentException("Username is required.", nameof(dto));
        }

        if (string.IsNullOrWhiteSpace(dto.Password))
        {
            throw new ArgumentException("Password is required.", nameof(dto));
        }

        if (!await _repository.SocietyExistsAsync(dto.SocietyID))
        {
            throw new KeyNotFoundException("Specified society does not exist.");
        }

        var normalizedEmail = dto.Email.Trim();
        var trimmedUsername = dto.Username.Trim();
        var passwordHash = _passwordHasher.HashIdentityPassword(dto.Password);

        const int maxActiveSocietyAdminsPerSociety = 2;

        return await _unitOfWork.ExecuteInTransactionAsync(async _ =>
        {
            if (await _repository.CountActiveSocietyAdminsAsync(dto.SocietyID) >= maxActiveSocietyAdminsPerSociety)
            {
                throw new InvalidOperationException(
                    $"This society already has the maximum of {maxActiveSocietyAdminsPerSociety} active Society Admins.");
            }

            if (await _repository.EmailExistsAsync(normalizedEmail))
            {
                throw new InvalidOperationException("Email already exists.");
            }

            if (await _repository.UsernameExistsAsync(trimmedUsername))
            {
                throw new InvalidOperationException("Username already exists.");
            }

            var adminRole = await _repository.GetRoleByCodeAsync(AppRoles.SocietyAdmin);
            if (adminRole == null)
            {
                throw new InvalidOperationException("Admin role not found.");
            }

            var account = new PmAdminAccount
            {
                SocietyID = dto.SocietyID,
                Name = trimAccountFields ? (string.IsNullOrWhiteSpace(dto.Name) ? trimmedUsername : dto.Name.Trim()) : dto.Name,
                Email = trimAccountFields ? normalizedEmail : dto.Email,
                Phone = dto.Phone,
                Username = trimAccountFields ? trimmedUsername : dto.Username,
                PasswordHash = passwordHash,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };

            var persistedAccount = await _repository.AddAccountAsync(account);

            var user = new SysmUser
            {
                UserName = persistedAccount.Username.Trim(),
                Email = normalizedEmail,
                Password = persistedAccount.PasswordHash,
                RoleId = adminRole.Id,
                AdminID = persistedAccount.ID,
                IsActive = persistedAccount.IsActive,
                CreatedDate = DateTime.UtcNow,
                UpdatedDate = null
            };

            await _repository.AddUserAsync(user);
            return (persistedAccount, user);
        }, cancellationToken);
    }

    public async Task<List<PmAdminAccountResponseDto>> GetAllAsync()
    {
        var accounts = await _repository.GetAllAsync();
        return accounts.Select(MapToDto).ToList();
    }

    public async Task<List<PmAdminAccountResponseDto>> GetByIdAsync(int societyId)
    {
        var accounts = await _repository.GetByIdAsync(societyId);
        return accounts.Select(MapToDto).ToList();
    }

    private static PmAdminAccountResponseDto MapToDto(PmAdminAccount account) => new()
    {
        ID = account.ID,
        SocietyID = account.SocietyID,
        Name = account.Name,
        Email = account.Email,
        Phone = account.Phone,
        Username = account.Username,
        IsActive = account.IsActive,
        CreatedDate = UtcDateTime.SpecifyUtc(account.CreatedDate)
    };
}
