using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using System;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.Authentication.Services;

public sealed class AuthService : IAuthService
{
    public const string ValidationErrorCode = "VALIDATION_ERROR";
    public const string UnauthorizedErrorCode = "UNAUTHORIZED";

    private readonly IAuthUserRepository _authUserRepository;
    private readonly IPasswordHasherService _passwordHasher;
    private readonly IJwtTokenService _jwtTokenService;

    public AuthService(
        IAuthUserRepository authUserRepository,
        IPasswordHasherService passwordHasher,
        IJwtTokenService jwtTokenService)
    {
        _authUserRepository = authUserRepository;
        _passwordHasher = passwordHasher;
        _jwtTokenService = jwtTokenService;
    }

    public async Task<Result<AuthLoginResponseDto>> LoginAsync(
        LoginDto dto,
        CancellationToken cancellationToken = default)
    {
        if (dto is null || string.IsNullOrWhiteSpace(dto.UserName) || string.IsNullOrWhiteSpace(dto.Password))
        {
            return Result.Failure<AuthLoginResponseDto>(
                "UserName/Email and Password are required.",
                ValidationErrorCode);
        }

        var input = dto.UserName.Trim();
        var user = await _authUserRepository.FindUserByUserNameOrEmailAsync(input, cancellationToken);

        if (user is null)
        {
            return Result.Failure<AuthLoginResponseDto>(
                "Invalid Username or Password.",
                UnauthorizedErrorCode);
        }

        if (!user.IsActive)
        {
            return Result.Failure<AuthLoginResponseDto>(
                "User account is inactive.",
                UnauthorizedErrorCode);
        }

        var roleCode = user.RoleNavigation?.Code ?? AppRoles.Resident;
        int? societyId = null;

        if (roleCode == AppRoles.SocietyAdmin)
        {
            var account = await _authUserRepository.FindActiveSocietyAdminAccountAsync(
                user.AdminID,
                user.Email,
                cancellationToken);

            bool isValidPassword;

            if (account != null && !string.IsNullOrWhiteSpace(account.PasswordHash))
            {
                isValidPassword = _passwordHasher.VerifyStrictHash(account.PasswordHash, dto.Password);
            }
            else
            {
                var (sysmValid, sysmNeedsUpgrade) = VerifySysmUserPassword(user, dto.Password);
                isValidPassword = sysmValid;

                if (sysmValid && sysmNeedsUpgrade && user.Password != null)
                {
                    var upgradedHash = _passwordHasher.HashPassword(dto.Password);
                    await _authUserRepository.UpgradePasswordHashIfUnchangedAsync(
                        user.Id,
                        user.Password,
                        upgradedHash,
                        DateTime.UtcNow,
                        cancellationToken);
                }
            }

            if (!isValidPassword)
            {
                return Result.Failure<AuthLoginResponseDto>(
                    "Invalid Username or Password.",
                    UnauthorizedErrorCode);
            }

            societyId = account?.SocietyID;
            if (!societyId.HasValue)
            {
                return Result.Failure<AuthLoginResponseDto>(
                    "SocietyAdmin is not associated with an active society.",
                    UnauthorizedErrorCode);
            }
        }
        else
        {
            var (isValid, needsUpgradeToBcrypt) = VerifySysmUserPassword(user, dto.Password);
            if (!isValid)
            {
                return Result.Failure<AuthLoginResponseDto>(
                    "Invalid Username or Password.",
                    UnauthorizedErrorCode);
            }

            if (needsUpgradeToBcrypt && user.Password != null)
            {
                var upgradedHash = _passwordHasher.HashPassword(dto.Password);
                await _authUserRepository.UpgradePasswordHashIfUnchangedAsync(
                    user.Id,
                    user.Password,
                    upgradedHash,
                    DateTime.UtcNow,
                    cancellationToken);
            }

            if (roleCode == AppRoles.Security)
            {
                societyId = await _authUserRepository.GetActiveSecuritySocietyIdAsync(user.Id, cancellationToken);
                if (!societyId.HasValue)
                {
                    return Result.Failure<AuthLoginResponseDto>(
                        "Security user is not associated with an active society.",
                        UnauthorizedErrorCode);
                }
            }
            else if (roleCode == AppRoles.Resident)
            {
                if (user.Resident is null)
                {
                    return Result.Failure<AuthLoginResponseDto>(
                        "Resident profile not found.",
                        UnauthorizedErrorCode);
                }

                if (string.Equals(user.Resident.Status, "Pending", StringComparison.OrdinalIgnoreCase))
                {
                    return Result.Failure<AuthLoginResponseDto>(
                        "Your account is pending approval.",
                        UnauthorizedErrorCode);
                }

                if (!string.Equals(user.Resident.Status, "Approved", StringComparison.OrdinalIgnoreCase))
                {
                    return Result.Failure<AuthLoginResponseDto>(
                        "Your resident account is not approved.",
                        UnauthorizedErrorCode);
                }

                societyId = await _authUserRepository.GetPrimaryActiveResidentSocietyIdAsync(
                    user.Resident.Id,
                    cancellationToken);
            }
        }

        int? residentId = user.Resident?.Id;
        var token = _jwtTokenService.GenerateToken(user, roleCode, societyId);

        return Result.Success(new AuthLoginResponseDto(
            token,
            user.Id,
            user.UserName ?? user.Email,
            user.Email,
            user.RoleId,
            roleCode,
            societyId,
            residentId));
    }

    private (bool IsValid, bool NeedsUpgradeToBcrypt) VerifySysmUserPassword(SysmUser user, string password)
    {
        if (string.IsNullOrWhiteSpace(user.Password) || string.IsNullOrEmpty(password))
        {
            return (false, false);
        }

        var isValid = _passwordHasher.VerifyPassword(user.Password, password);
        if (!isValid)
        {
            return (false, false);
        }

        var needsUpgrade = _passwordHasher.RequiresBcryptUpgrade(user.Password);
        return (true, needsUpgrade);
    }
}
