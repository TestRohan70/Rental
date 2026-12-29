using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Premisus.Application.Features.SecurityManagement.Services;

/// <summary>
/// Application orchestration service for SocietyAdmin gate security staff provisioning and queries.
/// </summary>
public sealed class SecurityStaffService : ISecurityStaffService
{
    private readonly IAdminRepository _adminRepository;
    private readonly IUnitOfWork _unitOfWork;
    private readonly IPasswordHasherService _passwordHasher;

    public SecurityStaffService(
        IAdminRepository adminRepository,
        IUnitOfWork unitOfWork,
        IPasswordHasherService passwordHasher)
    {
        _adminRepository = adminRepository;
        _unitOfWork = unitOfWork;
        _passwordHasher = passwordHasher;
    }

    public async Task<GateStaffCreatedDto> RegisterGateStaffAsync(
        string adminUsername,
        CreateSecurityUserDto dto,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(dto);

        if (string.IsNullOrWhiteSpace(adminUsername))
        {
            throw new UnauthorizedAccessException("User is not authenticated.");
        }

        var adminAccountId = await _adminRepository.GetActiveAdminAccountIdByUsernameAsync(adminUsername, cancellationToken)
            ?? throw new UnauthorizedAccessException("Admin account not found.");

        var societyId = await _adminRepository.GetActiveAdminSocietyIdByAccountIdAsync(adminAccountId, cancellationToken)
            ?? throw new InvalidOperationException("Only an active SocietyAdmin can register gate security staff.");

        if (await _adminRepository.UserExistsByEmailOrUserNameAsync(dto.Email, dto.Name, cancellationToken))
        {
            throw new InvalidOperationException("UserName or Email already exists.");
        }

        var securityRoleId = await _adminRepository.GetRoleIdByCodeAsync(AppRoles.Security, cancellationToken)
            ?? throw new InvalidOperationException("SECURITY role not found in system.");

        var passwordHash = _passwordHasher.HashPassword(dto.Password);
        var userName = string.IsNullOrWhiteSpace(dto.Name) ? dto.Email.Trim() : dto.Name.Trim();

        var securityUser = await _unitOfWork.ExecuteInTransactionAsync(async innerCt =>
        {
            var user = new SysmUser
            {
                UserName = userName,
                Email = dto.Email.Trim(),
                Password = passwordHash,
                RoleId = securityRoleId,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };

            await _adminRepository.AddUserAsync(user, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            var mapping = new SocietySecurityMapping
            {
                SocietyID = societyId,
                UserID = user.Id,
                CreatedDate = DateTime.UtcNow,
                IsActive = true
            };

            await _adminRepository.AddSocietySecurityMappingAsync(mapping, innerCt);
            await _unitOfWork.SaveChangesAsync(innerCt);

            return user;
        }, cancellationToken);

        return new GateStaffCreatedDto(
            "Gate security staff created successfully.",
            securityUser.Id,
            securityUser.UserName,
            securityUser.Email);
    }

    public async Task<List<GateStaffResponseDto>> GetGateSecurityStaffAsync(
        int adminUserId,
        CancellationToken cancellationToken = default)
    {
        var staff = await _adminRepository.GetGateSecurityStaff(adminUserId);

        return staff.Select(u => new GateStaffResponseDto
        {
            Id = u.Id,
            UserName = u.UserName,
            Email = u.Email,
            Role = "Security",
            IsActive = u.IsActive,
            CreatedDate = UtcDateTime.SpecifyUtc(u.CreatedDate)
        }).ToList();
    }
}
