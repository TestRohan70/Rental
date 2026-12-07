using FluentAssertions;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.Authentication.Services;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class AuthServiceTests
{
    private sealed class FakeAuthUserRepository : IAuthUserRepository
    {
        public readonly List<SysmUser> Users = new();
        public readonly List<PmAdminAccount> AdminAccounts = new();
        public readonly Dictionary<int, int> SecuritySocieties = new();
        public readonly Dictionary<int, int> ResidentSocieties = new();
        public int UpgradeCallCount { get; private set; }
        public string? LastUpgradedHash { get; private set; }
        public bool SimulateConcurrentPasswordChange { get; set; }

        public Task<SysmUser?> FindUserByUserNameOrEmailAsync(string userNameOrEmail, CancellationToken cancellationToken = default)
        {
            var normalized = userNameOrEmail.Trim().ToLowerInvariant();
            var match = Users.FirstOrDefault(u =>
                (u.UserName != null && u.UserName.ToLowerInvariant() == normalized) ||
                (u.Email != null && u.Email.ToLowerInvariant() == normalized));
            return Task.FromResult(match);
        }

        public Task<PmAdminAccount?> FindActiveSocietyAdminAccountAsync(int? adminId, string? email, CancellationToken cancellationToken = default)
        {
            var normalized = email?.ToLowerInvariant();
            var match = AdminAccounts.FirstOrDefault(a =>
                a.IsActive &&
                ((adminId.HasValue && a.ID == adminId.Value) ||
                 (normalized != null && a.Email.ToLowerInvariant() == normalized)));
            return Task.FromResult(match);
        }

        public Task<int?> GetActiveSecuritySocietyIdAsync(int userId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SecuritySocieties.TryGetValue(userId, out var socId) ? socId : (int?)null);

        public Task<int?> GetPrimaryActiveResidentSocietyIdAsync(int residentId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ResidentSocieties.TryGetValue(residentId, out var socId) ? socId : (int?)null);

        public Task<bool> UpgradePasswordHashIfUnchangedAsync(
            int userId,
            string expectedPreviousPassword,
            string newPasswordHash,
            DateTime updatedAtUtc,
            CancellationToken cancellationToken = default)
        {
            UpgradeCallCount++;
            if (SimulateConcurrentPasswordChange)
            {
                return Task.FromResult(false);
            }

            var user = Users.FirstOrDefault(u => u.Id == userId && u.Password == expectedPreviousPassword);
            if (user is null)
            {
                return Task.FromResult(false);
            }

            user.Password = newPasswordHash;
            user.UpdatedDate = updatedAtUtc;
            LastUpgradedHash = newPasswordHash;
            return Task.FromResult(true);
        }
    }

    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public string HashPassword(string password) => $"$2a$11$upgraded:{password}";
        public string HashIdentityPassword(string password) => $"AQAAAAFake:{password}";

        public bool VerifyPassword(string hashedPassword, string providedPassword)
        {
            if (hashedPassword.StartsWith("$2", StringComparison.Ordinal))
                return hashedPassword == $"$2a$11$hash:{providedPassword}";
            if (hashedPassword.StartsWith("AQAAAA", StringComparison.Ordinal))
                return hashedPassword == $"AQAAAAFake:{providedPassword}";
            return string.Equals(hashedPassword, providedPassword, StringComparison.Ordinal);
        }

        public bool VerifyStrictHash(string hashedPassword, string providedPassword)
        {
            if (hashedPassword.StartsWith("$2", StringComparison.Ordinal))
                return hashedPassword == $"$2a$11$hash:{providedPassword}";
            if (hashedPassword.StartsWith("AQAAAA", StringComparison.Ordinal))
                return hashedPassword == $"AQAAAAFake:{providedPassword}";
            return false;
        }

        public bool RequiresBcryptUpgrade(string? storedPassword) =>
            !string.IsNullOrWhiteSpace(storedPassword) &&
            !storedPassword.StartsWith("$2", StringComparison.Ordinal) &&
            !storedPassword.StartsWith("AQAAAA", StringComparison.Ordinal);
    }

    private sealed class FakeJwtTokenService : IJwtTokenService
    {
        public SysmUser? LastUser { get; private set; }
        public string? LastRoleCode { get; private set; }
        public int? LastSocietyId { get; private set; }

        public string GenerateToken(SysmUser user, string roleCode, int? societyId = null)
        {
            LastUser = user;
            LastRoleCode = roleCode;
            LastSocietyId = societyId;
            return $"jwt.{user.Id}.{roleCode}.{societyId}";
        }

        public string GenerateToken(int id, string name, string role) => $"jwt.{id}.{role}";
    }

    [Theory]
    [InlineData("", "Secret")]
    [InlineData("user", "   ")]
    public async Task LoginAsync_ReturnsValidationError_WhenCredentialsMissing(string userName, string password)
    {
        var sut = new AuthService(new FakeAuthUserRepository(), new FakePasswordHasher(), new FakeJwtTokenService());
        var result = await sut.LoginAsync(new LoginDto { UserName = userName, Password = password });

        result.IsFailure.Should().BeTrue();
        result.ErrorCode.Should().Be(AuthService.ValidationErrorCode);
        result.Error.Should().Be("UserName/Email and Password are required.");
    }

    [Fact]
    public async Task LoginAsync_ReturnsUnauthorized_WhenUserMissingOrInactive()
    {
        var repo = new FakeAuthUserRepository();
        repo.Users.Add(new SysmUser { Id = 1, UserName = "inactive", Password = "$2a$11$hash:Pass", IsActive = false });
        var sut = new AuthService(repo, new FakePasswordHasher(), new FakeJwtTokenService());

        var missing = await sut.LoginAsync(new LoginDto { UserName = "ghost", Password = "Pass" });
        missing.IsFailure.Should().BeTrue();
        missing.ErrorCode.Should().Be(AuthService.UnauthorizedErrorCode);
        missing.Error.Should().Be("Invalid Username or Password.");

        var inactive = await sut.LoginAsync(new LoginDto { UserName = "inactive", Password = "Pass" });
        inactive.IsFailure.Should().BeTrue();
        inactive.ErrorCode.Should().Be(AuthService.UnauthorizedErrorCode);
        inactive.Error.Should().Be("User account is inactive.");
    }

    [Fact]
    public async Task LoginAsync_SuperAdmin_BcryptAndIdentityHashesSucceedWithoutUpgrade_AndSocietyIdIsNull()
    {
        var repo = new FakeAuthUserRepository();
        repo.Users.Add(new SysmUser
        {
            Id = 1, UserName = "sa_bcrypt", Email = "sa1@test.local", Password = "$2a$11$hash:Super@1",
            RoleId = 1, IsActive = true, RoleNavigation = new Role { Id = 1, Code = AppRoles.SuperAdmin }
        });
        repo.Users.Add(new SysmUser
        {
            Id = 2, UserName = "sa_id", Email = "sa2@test.local", Password = "AQAAAAFake:Super@2",
            RoleId = 1, IsActive = true, RoleNavigation = new Role { Id = 1, Code = AppRoles.SuperAdmin }
        });
        var jwt = new FakeJwtTokenService();
        var sut = new AuthService(repo, new FakePasswordHasher(), jwt);

        var r1 = await sut.LoginAsync(new LoginDto { UserName = " SA_BCRYPT ", Password = "Super@1" });
        r1.IsSuccess.Should().BeTrue();
        r1.Value!.Role.Should().Be(AppRoles.SuperAdmin);
        r1.Value.SocietyId.Should().BeNull();
        r1.Value.ResidentId.Should().BeNull();
        r1.Value.Token.Should().Be("jwt.1.SUPERADMIN.");

        var r2 = await sut.LoginAsync(new LoginDto { UserName = "sa2@test.local", Password = "Super@2" });
        r2.IsSuccess.Should().BeTrue();
        repo.UpgradeCallCount.Should().Be(0);
    }

    [Fact]
    public async Task LoginAsync_LegacyPlaintextPassword_VerifiesAndUpgradesToBcrypt_OnlyOnSuccess()
    {
        var repo = new FakeAuthUserRepository();
        repo.Users.Add(new SysmUser
        {
            Id = 10, UserName = "legacy_sa", Email = "legacy@test.local", Password = "OldPlainPassword",
            RoleId = 1, IsActive = true, RoleNavigation = new Role { Id = 1, Code = AppRoles.SuperAdmin }
        });
        var sut = new AuthService(repo, new FakePasswordHasher(), new FakeJwtTokenService());

        var bad = await sut.LoginAsync(new LoginDto { UserName = "legacy_sa", Password = "WrongPassword" });
        bad.IsFailure.Should().BeTrue();
        repo.UpgradeCallCount.Should().Be(0);
        repo.Users[0].Password.Should().Be("OldPlainPassword");

        var ok = await sut.LoginAsync(new LoginDto { UserName = "legacy_sa", Password = "OldPlainPassword" });
        ok.IsSuccess.Should().BeTrue();
        repo.UpgradeCallCount.Should().Be(1);
        repo.LastUpgradedHash.Should().Be("$2a$11$upgraded:OldPlainPassword");
        repo.Users[0].Password.Should().Be("$2a$11$upgraded:OldPlainPassword");
    }

    [Fact]
    public async Task LoginAsync_SocietyAdmin_ResolvesPmAdminAccountSocietyId_AndRejectsWhenMissing()
    {
        var repo = new FakeAuthUserRepository();
        repo.Users.Add(new SysmUser
        {
            Id = 20, UserName = "admin1", Email = "admin1@test.local", AdminID = 5, Password = "AQAAAAFake:Admin@1",
            RoleId = 2, IsActive = true, RoleNavigation = new Role { Id = 2, Code = AppRoles.SocietyAdmin }
        });
        repo.Users.Add(new SysmUser
        {
            Id = 21, UserName = "orphan_admin", Email = "orphan@test.local", AdminID = 999, Password = "$2a$11$hash:Admin@1",
            RoleId = 2, IsActive = true, RoleNavigation = new Role { Id = 2, Code = AppRoles.SocietyAdmin }
        });
        repo.AdminAccounts.Add(new PmAdminAccount
        {
            ID = 5, SocietyID = 77, Email = "admin1@test.local", PasswordHash = "AQAAAAFake:Admin@1", IsActive = true
        });
        var jwt = new FakeJwtTokenService();
        var sut = new AuthService(repo, new FakePasswordHasher(), jwt);

        var ok = await sut.LoginAsync(new LoginDto { UserName = "admin1", Password = "Admin@1" });
        ok.IsSuccess.Should().BeTrue();
        ok.Value!.SocietyId.Should().Be(77);
        jwt.LastSocietyId.Should().Be(77);

        var orphan = await sut.LoginAsync(new LoginDto { UserName = "orphan_admin", Password = "Admin@1" });
        orphan.IsFailure.Should().BeTrue();
        orphan.Error.Should().Be("SocietyAdmin is not associated with an active society.");
    }

    [Fact]
    public async Task LoginAsync_Security_EnforcesActiveMapping_WithoutCrossSocietyLeakage()
    {
        var repo = new FakeAuthUserRepository();
        repo.Users.Add(new SysmUser
        {
            Id = 30, UserName = "guard1", Password = "$2a$11$hash:Guard@1",
            RoleId = 4, IsActive = true, RoleNavigation = new Role { Id = 4, Code = AppRoles.Security }
        });
        repo.Users.Add(new SysmUser
        {
            Id = 31, UserName = "guard_unmapped", Password = "$2a$11$hash:Guard@1",
            RoleId = 4, IsActive = true, RoleNavigation = new Role { Id = 4, Code = AppRoles.Security }
        });
        repo.SecuritySocieties[30] = 44;

        var sut = new AuthService(repo, new FakePasswordHasher(), new FakeJwtTokenService());

        var ok = await sut.LoginAsync(new LoginDto { UserName = "guard1", Password = "Guard@1" });
        ok.IsSuccess.Should().BeTrue();
        ok.Value!.SocietyId.Should().Be(44);
        ok.Value.Role.Should().Be(AppRoles.Security);

        var missing = await sut.LoginAsync(new LoginDto { UserName = "guard_unmapped", Password = "Guard@1" });
        missing.IsFailure.Should().BeTrue();
        missing.Error.Should().Be("Security user is not associated with an active society.");
    }

    [Fact]
    public async Task LoginAsync_Resident_ValidatesProfileAndStatus_AndResolvesFlatSociety()
    {
        var repo = new FakeAuthUserRepository();
        repo.Users.Add(new SysmUser
        {
            Id = 40, UserName = "res_ok", Email = "res@test.local", Password = "$2a$11$hash:Res@1",
            RoleId = 3, IsActive = true, RoleNavigation = null, // preserves fallback to AppRoles.Resident
            Resident = new Resident { Id = 100, UserId = 40, Name = "Ok", Status = "Approved" }
        });
        repo.Users.Add(new SysmUser
        {
            Id = 41, UserName = "res_pending", Password = "$2a$11$hash:Res@1",
            RoleId = 3, IsActive = true, RoleNavigation = new Role { Id = 3, Code = AppRoles.Resident },
            Resident = new Resident { Id = 101, UserId = 41, Name = "Pending", Status = "Pending" }
        });
        repo.Users.Add(new SysmUser
        {
            Id = 42, UserName = "res_rejected", Password = "$2a$11$hash:Res@1",
            RoleId = 3, IsActive = true, RoleNavigation = new Role { Id = 3, Code = AppRoles.Resident },
            Resident = new Resident { Id = 102, UserId = 42, Name = "Rejected", Status = "Rejected" }
        });
        repo.Users.Add(new SysmUser
        {
            Id = 43, UserName = "res_noprofile", Password = "$2a$11$hash:Res@1",
            RoleId = 3, IsActive = true, RoleNavigation = new Role { Id = 3, Code = AppRoles.Resident },
            Resident = null
        });
        repo.Users.Add(new SysmUser
        {
            Id = 44, UserName = "res_noflat", Password = "$2a$11$hash:Res@1",
            RoleId = 3, IsActive = true, RoleNavigation = new Role { Id = 3, Code = AppRoles.Resident },
            Resident = new Resident { Id = 104, UserId = 44, Name = "NoFlat", Status = "Approved" }
        });
        repo.ResidentSocieties[100] = 88;

        var sut = new AuthService(repo, new FakePasswordHasher(), new FakeJwtTokenService());

        var ok = await sut.LoginAsync(new LoginDto { UserName = "res_ok", Password = "Res@1" });
        ok.IsSuccess.Should().BeTrue();
        ok.Value!.Role.Should().Be(AppRoles.Resident);
        ok.Value.SocietyId.Should().Be(88);
        ok.Value.ResidentId.Should().Be(100);

        var noFlat = await sut.LoginAsync(new LoginDto { UserName = "res_noflat", Password = "Res@1" });
        noFlat.IsSuccess.Should().BeTrue();
        noFlat.Value!.SocietyId.Should().BeNull();
        noFlat.Value.ResidentId.Should().Be(104);

        (await sut.LoginAsync(new LoginDto { UserName = "res_pending", Password = "Res@1" })).Error
            .Should().Be("Your account is pending approval.");
        (await sut.LoginAsync(new LoginDto { UserName = "res_rejected", Password = "Res@1" })).Error
            .Should().Be("Your resident account is not approved.");
        (await sut.LoginAsync(new LoginDto { UserName = "res_noprofile", Password = "Res@1" })).Error
            .Should().Be("Resident profile not found.");
    }
}
