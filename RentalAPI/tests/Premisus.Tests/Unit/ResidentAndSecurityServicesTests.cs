using FluentAssertions;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.Services;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.Services;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.SocietyManagement.Services;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class ResidentAndSecurityServicesTests
{
    private sealed class FakeCurrentUser : ICurrentUser
    {
        public int? UserId { get; set; } = 99;
        public string? UserName { get; set; } = "admin";
        public string? Email { get; set; } = "admin@test.local";
        public string? Role { get; set; } = AppRoles.SocietyAdmin;
        public int? RoleId { get; set; } = 2;
        public bool IsAuthenticated => UserId.HasValue;

        public int GetRequiredUserId() =>
            UserId ?? throw new UnauthorizedAccessException("User ID claim is missing.");
    }

    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int SaveChangesCount { get; private set; }
        public int TransactionCount { get; private set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveChangesCount++;
            return Task.FromResult(1);
        }

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            await operation(cancellationToken);
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
        {
            TransactionCount++;
            return await operation(cancellationToken);
        }
    }

    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public string HashPassword(string password) => $"HASH({password})";
        public string HashIdentityPassword(string password) => $"IDHASH({password})";
        public bool VerifyPassword(string hashedPassword, string providedPassword) => hashedPassword == $"HASH({providedPassword})";
        public bool VerifyStrictHash(string hashedPassword, string providedPassword) => hashedPassword == $"HASH({providedPassword})";
        public bool RequiresBcryptUpgrade(string? hashedPassword) => false;
    }

    private sealed class FakeNotificationService : INotificationService
    {
        public readonly List<Resident> ResidentNotifications = new();

        public Task CreateResidentRegistrationNotification(Resident resident)
        {
            ResidentNotifications.Add(resident);
            return Task.CompletedTask;
        }

        public Task CreateUnplannedVisitorNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateUnplannedVisitorApprovedNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateUnplannedVisitorRejectedNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreatePlannedVisitorCreatedNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateVisitorCheckedInNotification(VisitorRequest request) => Task.CompletedTask;
        public Task CreateVisitorCheckedOutNotification(VisitorRequest request) => Task.CompletedTask;
    }

    private sealed class FakeResidentRepository : IResidentRepository
    {
        public readonly List<SysmUser> Users = new();
        public readonly List<Resident> Residents = new();
        public readonly List<ResidentFlatMapping> Mappings = new();
        public readonly Dictionary<int, FlatConfigSummary> FlatConfigs = new();
        public readonly Dictionary<int, int> AdminSocietyByUserId = new();
        public bool HasApprovedPrimary { get; set; }
        public int? ResidentRoleId { get; set; } = 3;

        private int _nextUserId = 100;
        private int _nextResidentId = 200;
        private int _nextMappingId = 300;

        public Task<List<ResidentResponseDto>> GetAllScopedAsync(int? societyId, int? onlyResidentUserId = null) =>
            Task.FromResult(Residents
                .Where(r => r.Status != "Inactive" &&
                    (Users.FirstOrDefault(u => u.Id == r.UserId)?.IsActive ?? true))
                .Select(r => new ResidentResponseDto { Id = r.Id, Name = r.Name, Status = r.Status })
                .ToList());

        public Task<ResidentResponseDto?> GetByIdScopedAsync(int id, int? societyId, int? onlyResidentUserId = null) =>
            Task.FromResult<ResidentResponseDto?>(null);

        public Task<bool> EmailExistsAsync(string email, CancellationToken cancellationToken = default) =>
            Task.FromResult(Users.Any(u => u.Email == email));

        public Task<int?> GetRoleIdByCodeAsync(string roleCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(roleCode == AppRoles.Resident ? ResidentRoleId : null);

        public Task<int?> ResolveSocietyAdminSocietyIdAsync(int adminUserId, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminSocietyByUserId.TryGetValue(adminUserId, out var socId) ? socId : (int?)null);

        public Task<FlatConfigSummary?> GetActiveFlatConfigSummaryAsync(int configId, CancellationToken cancellationToken = default) =>
            Task.FromResult(FlatConfigs.TryGetValue(configId, out var cfg) ? cfg : null);

        public Task<bool> HasApprovedPrimaryForUpdateAsync(int societyId, int configId, CancellationToken cancellationToken = default) =>
            Task.FromResult(HasApprovedPrimary);

        public Task LockFlatConfigForUpdateAsync(int societyId, int configId, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<List<ResidentFlatMapping>> GetActiveApprovedFlatPeersForUpdateAsync(
            int societyId,
            int configId,
            int? excludeResidentId = null,
            CancellationToken cancellationToken = default)
        {
            var peers = Mappings.Where(m =>
                m.SocietyWingFlatConfigId == configId &&
                m.IsActive &&
                (!excludeResidentId.HasValue || m.ResidentId != excludeResidentId.Value) &&
                Residents.Any(r => r.Id == m.ResidentId &&
                                   string.Equals(r.Status, "Approved", StringComparison.OrdinalIgnoreCase) &&
                                   (!r.UserId.HasValue || (Users.FirstOrDefault(u => u.Id == r.UserId.Value)?.IsActive ?? true))))
                .ToList();

            if (peers.Count == 0 && HasApprovedPrimary)
            {
                peers.Add(new ResidentFlatMapping
                {
                    SocietyWingFlatConfigId = configId,
                    ResidentId = -1,
                    OwnershipType = "Owner",
                    IsPrimary = true,
                    IsActive = true
                });
            }

            return Task.FromResult(peers);
        }

        public Task AddUserAsync(SysmUser user, CancellationToken cancellationToken = default)
        {
            if (user.Id == 0) user.Id = _nextUserId++;
            Users.Add(user);
            return Task.CompletedTask;
        }

        public Task AddResidentAsync(Resident resident, CancellationToken cancellationToken = default)
        {
            if (resident.Id == 0) resident.Id = _nextResidentId++;
            Residents.Add(resident);
            return Task.CompletedTask;
        }

        public Task AddResidentFlatMappingAsync(ResidentFlatMapping mapping, CancellationToken cancellationToken = default)
        {
            if (mapping.Id == 0) mapping.Id = _nextMappingId++;
            Mappings.Add(mapping);
            return Task.CompletedTask;
        }

        public Task<Resident?> GetResidentForUpdateScopedAsync(int id, int? societyId, int? onlyResidentUserId = null, CancellationToken cancellationToken = default)
        {
            var r = Residents.FirstOrDefault(x => x.Id == id && x.Status != "Inactive");
            if (r != null && onlyResidentUserId.HasValue && r.UserId != onlyResidentUserId.Value) r = null;
            return Task.FromResult(r);
        }

        public Task<Resident?> GetResidentForDeleteScopedAsync(int id, int? societyId, CancellationToken cancellationToken = default)
        {
            var r = Residents.FirstOrDefault(x => x.Id == id && x.Status != "Inactive");
            if (r != null)
            {
                r.User = Users.FirstOrDefault(u => u.Id == r.UserId);
                if (r.User is { IsActive: false })
                {
                    return Task.FromResult<Resident?>(null);
                }

                r.FlatMappings = Mappings.Where(m => m.ResidentId == r.Id).ToList();
                if (societyId.HasValue && !r.FlatMappings.Any(m => m.IsActive))
                {
                    return Task.FromResult<Resident?>(null);
                }
            }
            return Task.FromResult(r);
        }
    }

    private sealed class FakePmAdminAccountRepository : IPmAdminAccountRepository
    {
        public readonly HashSet<int> Societies = new() { 1 };
        public readonly List<PmAdminAccount> Accounts = new();
        public readonly List<SysmUser> Users;
        public Role? AdminRole { get; set; } = new() { Id = 2, Code = AppRoles.SocietyAdmin, Name = "Society Admin" };
        private int _nextAccountId = 700;
        private int _nextUserId = 800;

        public FakePmAdminAccountRepository(List<SysmUser> users)
        {
            Users = users;
        }

        public Task<bool> SocietyExistsAsync(int societyId) =>
            Task.FromResult(Societies.Contains(societyId));

        public Task<bool> HasActiveSocietyAdminAsync(int societyId) =>
            Task.FromResult(Accounts.Any(a => a.SocietyID == societyId && a.IsActive));

        public Task<int> CountActiveSocietyAdminsAsync(int societyId) =>
            Task.FromResult(Accounts.Count(a => a.SocietyID == societyId && a.IsActive));

        public Task<bool> EmailExistsAsync(string email)
        {
            var normalized = email.Trim().ToLowerInvariant();
            return Task.FromResult(
                Users.Any(u => u.Email != null && u.Email.ToLowerInvariant() == normalized) ||
                Accounts.Any(a => a.Email.ToLowerInvariant() == normalized));
        }

        public Task<bool> UsernameExistsAsync(string username)
        {
            var normalized = username.Trim().ToLowerInvariant();
            return Task.FromResult(
                Users.Any(u => u.UserName != null && u.UserName.ToLowerInvariant() == normalized) ||
                Accounts.Any(a => a.Username.ToLowerInvariant() == normalized));
        }

        public Task<Role?> GetRoleByCodeAsync(string roleCode) =>
            Task.FromResult(AdminRole != null && AdminRole.Code == roleCode ? AdminRole : null);

        public Task<PmAdminAccount> AddAccountAsync(PmAdminAccount account)
        {
            account.ID = _nextAccountId++;
            Accounts.Add(account);
            return Task.FromResult(account);
        }

        public Task AddUserAsync(SysmUser user)
        {
            if (user.Id == 0) user.Id = _nextUserId++;
            Users.Add(user);
            return Task.CompletedTask;
        }

        public Task<List<PmAdminAccount>> GetAllAsync() => Task.FromResult(Accounts.ToList());

        public Task<List<PmAdminAccount>> GetByIdAsync(int societyId) =>
            Task.FromResult(Accounts.Where(a => a.SocietyID == societyId).ToList());
    }

    private sealed class FakeAdminRepository : IAdminRepository
    {
        public readonly List<SysmUser> Users = new();
        public readonly List<SocietySecurityMapping> SecurityMappings = new();
        public readonly List<SocietyUserMapping> SocietyUserMappings = new();
        public readonly List<Resident> Residents = new();
        public readonly HashSet<int> ExistingSocieties = new() { 1 };
        public readonly HashSet<int> SocietiesWithAdmin = new();
        public readonly Dictionary<string, int> AdminAccountByUsername = new(StringComparer.Ordinal);
        public readonly Dictionary<int, int> SocietyByAdminAccountId = new();
        public readonly Dictionary<string, int> RolesByCode = new()
        {
            [AppRoles.SocietyAdmin] = 2,
            [AppRoles.Security] = 4
        };

        private int _nextUserId = 500;
        private int _nextMapId = 600;

        public Task<List<PendingResidentDto>> GetPendingResidents(int societyId) =>
            Task.FromResult(new List<PendingResidentDto> { new() { Id = 1, Name = "Pending One", Status = "Pending" } });

        public Task<List<PendingResidentDto>> GetApprovedResidents(int societyId) =>
            Task.FromResult(new List<PendingResidentDto> { new() { Id = 2, Name = "Approved One", Status = "Approved" } });

        public Task<Resident?> GetResidentForStatusUpdateAsync(int residentId, int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(Residents.FirstOrDefault(r => r.Id == residentId && r.FlatMappings.Any(fm => fm.IsActive && fm.SocietyWingFlatConfig.SocietyId == societyId)));

        public Task<List<SysmUser>> GetGateSecurityStaff(int adminUserId) =>
            Task.FromResult(Users.Where(u => u.RoleId == 4).ToList());

        public Task<int?> GetActiveAdminAccountIdByUsernameAsync(string username, CancellationToken cancellationToken = default) =>
            Task.FromResult(AdminAccountByUsername.TryGetValue(username, out var id) ? id : (int?)null);

        public Task<int?> GetActiveAdminSocietyIdByAccountIdAsync(int adminAccountId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SocietyByAdminAccountId.TryGetValue(adminAccountId, out var sId) ? sId : (int?)null);

        public Task<bool> SocietyExistsAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(ExistingSocieties.Contains(societyId));

        public Task<bool> SocietyHasActiveSocietyAdminAsync(int societyId, CancellationToken cancellationToken = default) =>
            Task.FromResult(SocietiesWithAdmin.Contains(societyId));

        public Task<bool> UserExistsByEmailOrUserNameAsync(string email, string userName, CancellationToken cancellationToken = default) =>
            Task.FromResult(Users.Any(u => u.Email == email || u.UserName == userName));

        public Task<int?> GetRoleIdByCodeAsync(string roleCode, CancellationToken cancellationToken = default) =>
            Task.FromResult(RolesByCode.TryGetValue(roleCode, out var id) ? id : (int?)null);

        public Task AddUserAsync(SysmUser user, CancellationToken cancellationToken = default)
        {
            if (user.Id == 0) user.Id = _nextUserId++;
            Users.Add(user);
            return Task.CompletedTask;
        }

        public Task AddSocietySecurityMappingAsync(SocietySecurityMapping mapping, CancellationToken cancellationToken = default)
        {
            mapping.ID = _nextMapId++;
            SecurityMappings.Add(mapping);
            return Task.CompletedTask;
        }

        public Task AddAndSaveSocietyUserMappingAsync(SocietyUserMapping mapping, CancellationToken cancellationToken = default)
        {
            mapping.Id = _nextMapId++;
            SocietyUserMappings.Add(mapping);
            return Task.CompletedTask;
        }
    }

    private sealed class FakeSocietyAlertRepository : ISocietyAlertRepository
    {
        public readonly List<SocietyAlert> Alerts = new();

        public Task<SocietyAlert> CreateAsync(int createdBySecurityId, CreateSocietyAlertDto dto) =>
            throw new NotSupportedException("SocietyAlert functionality is not present in the current database schema.");

        public Task<List<SocietyAlert>> GetAllAsync() => Task.FromResult(Alerts);

        public Task<List<SocietyAlert>> GetBySecurityIdAsync(int securityId) =>
            Task.FromResult(Alerts.Where(a => a.CreatedBySecurityId == securityId).ToList());
    }

    [Fact]
    public async Task ResidentService_SelfRegisterAsync_ValidatesOwnershipHashesPasswordCommitsTransactionAndNotifies()
    {
        var repo = new FakeResidentRepository();
        repo.FlatConfigs[1] = new FlatConfigSummary(1, 1, 10, 20, 30);
        var uow = new FakeUnitOfWork();
        var notifications = new FakeNotificationService();
        var sut = new ResidentService(repo, uow, new FakePasswordHasher(), notifications);

        await FluentActions.Invoking(() => sut.SelfRegisterAsync(new SelfRegisterResidentDto
        {
            Name = "Bad Type",
            Email = "bad@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 1,
            OwnershipType = "Guest"
        })).Should().ThrowAsync<ArgumentException>().WithMessage("*Allowed values: Owner, Tenant*");

        var created = await sut.SelfRegisterAsync(new SelfRegisterResidentDto
        {
            Name = "  Alice Owner  ",
            Email = "  alice@test.local  ",
            Password = "Password@123",
            SocietyWingFlatConfigId = 1,
            OwnershipType = "owner"
        });

        created.Name.Should().Be("Alice Owner");
        created.Status.Should().Be("Pending");
        uow.TransactionCount.Should().Be(1);
        uow.SaveChangesCount.Should().Be(3);
        repo.Users.Should().ContainSingle(u => u.Email == "alice@test.local" && u.Password == "HASH(Password@123)");
        repo.Mappings.Should().ContainSingle(m => m.OwnershipType == "Owner" && !m.IsPrimary);
        notifications.ResidentNotifications.Should().ContainSingle(r => r.Id == created.Id);

        repo.HasApprovedPrimary = true;
        var second = await sut.SelfRegisterAsync(new SelfRegisterResidentDto
        {
            Name = "Second Owner",
            Email = "alice2@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 1,
            OwnershipType = "Owner"
        });
        second.Status.Should().Be("Pending");
        repo.Mappings.Should().OnlyContain(m => !m.IsPrimary);
    }

    [Fact]
    public async Task ResidentService_RegisterByAdminUpdateAndDelete_EnforceSocietyIsolationAndTransactions()
    {
        var repo = new FakeResidentRepository();
        repo.AdminSocietyByUserId[2] = 1;
        repo.FlatConfigs[1] = new FlatConfigSummary(1, 1, 10, 20, 30);
        repo.FlatConfigs[2] = new FlatConfigSummary(2, 2, 11, 21, 31);
        var uow = new FakeUnitOfWork();
        var notifications = new FakeNotificationService();
        var sut = new ResidentService(repo, uow, new FakePasswordHasher(), notifications);

        await FluentActions.Invoking(() => sut.RegisterResidentByAdminAsync(2, new CreateResidentUserDto
        {
            Name = "Cross Society",
            Email = "cross@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 2
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("You can only register residents in your assigned society.");

        var approved = await sut.RegisterResidentByAdminAsync(2, new CreateResidentUserDto
        {
            Name = "  Bob Resident  ",
            Email = "bob@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 1
        });

        approved.Status.Should().Be("Approved");
        approved.ApprovedBy.Should().Be(2);
        notifications.ResidentNotifications.Should().BeEmpty();

        var updated = await sut.UpdateScopedAsync(approved.Id, new UpdateResidentDto
        {
            Name = "  Bob Updated  ",
            Address = "  Flat 101  ",
            Parking = true,
            NoofParking = 1
        }, societyId: 1);

        updated.Should().NotBeNull();
        updated!.Name.Should().Be("Bob Updated");
        updated.Address.Should().Be("Flat 101");

        var deleted = await sut.DeleteScopedAsync(approved.Id, societyId: 1);
        deleted.Should().BeTrue();
        repo.Residents.Should().ContainSingle();
        repo.Residents.Single().Status.Should().Be("Inactive");
        repo.Users.Should().ContainSingle();
        repo.Users.Single().IsActive.Should().BeFalse();
        repo.Mappings.Should().ContainSingle();
        repo.Mappings.Single().IsActive.Should().BeFalse();
        repo.Mappings.Single().EndDate.Should().NotBeNull();

        var repeatedDelete = await sut.DeleteScopedAsync(approved.Id, societyId: 1);
        repeatedDelete.Should().BeFalse();
    }

    [Fact]
    public async Task ResidentService_DeleteScopedAsync_DeactivatesAllActiveMappings_InSingleTransaction()
    {
        var repo = new FakeResidentRepository();
        var user = new SysmUser { Id = 101, Email = "multi@test.local", IsActive = true };
        var resident = new Resident { Id = 201, UserId = 101, Name = "Multi Flat", Status = "Approved" };
        repo.Users.Add(user);
        repo.Residents.Add(resident);
        repo.Mappings.AddRange(new[]
        {
            new ResidentFlatMapping { Id = 1, ResidentId = 201, SocietyWingFlatConfigId = 1, IsActive = true, IsPrimary = true },
            new ResidentFlatMapping { Id = 2, ResidentId = 201, SocietyWingFlatConfigId = 2, IsActive = true, IsPrimary = false }
        });
        var uow = new FakeUnitOfWork();
        var sut = new ResidentService(repo, uow, new FakePasswordHasher(), new FakeNotificationService());

        var result = await sut.DeleteScopedAsync(201, societyId: null);

        result.Should().BeTrue();
        uow.TransactionCount.Should().Be(1);
        uow.SaveChangesCount.Should().Be(1);
        resident.Status.Should().Be("Inactive");
        user.IsActive.Should().BeFalse();
        repo.Mappings.Should().OnlyContain(m => !m.IsActive && m.EndDate.HasValue);
        (await repo.GetAllScopedAsync(null)).Should().BeEmpty();
        (await sut.DeleteScopedAsync(201, societyId: null)).Should().BeFalse();
    }

    [Fact]
    public async Task ResidentApprovalService_ApprovesAndRejectsWithinSocietyScopeOnly()
    {
        var repo = new FakeAdminRepository();
        repo.Residents.Add(new Resident
        {
            Id = 10,
            Name = "Target",
            Status = "Pending",
            FlatMappings = new List<ResidentFlatMapping>
            {
                new() { IsActive = true, SocietyWingFlatConfig = new PmSocietyWingFlatConfig { SocietyId = 1 } }
            }
        });
        var uow = new FakeUnitOfWork();
        var currentUser = new FakeCurrentUser { UserId = 777 };
        var sut = new ResidentApprovalService(repo, uow, currentUser, new FakeResidentRepository());

        (await sut.GetPendingResidentsAsync(1)).Should().ContainSingle();
        (await sut.GetApprovedResidentsAsync(1)).Should().ContainSingle();

        (await sut.ApproveResidentAsync(10, societyId: 2)).Should().BeFalse();
        repo.Residents.Single().ApprovedBy.Should().BeNull();
        uow.SaveChangesCount.Should().Be(0);

        (await sut.ApproveResidentAsync(10, societyId: 1)).Should().BeTrue();
        repo.Residents.Single().Status.Should().Be("Approved");
        repo.Residents.Single().ApprovedBy.Should().Be(777);
        uow.SaveChangesCount.Should().Be(1);

        currentUser.UserId = 888;
        (await sut.RejectResidentAsync(10, societyId: 1)).Should().BeTrue();
        repo.Residents.Single().Status.Should().Be("Rejected");
        repo.Residents.Single().ApprovedBy.Should().Be(888);
        uow.SaveChangesCount.Should().Be(2);
    }

    [Fact]
    public async Task SocietyAdminProvisioningService_ValidatesPreconditionsAndDelegatesToCanonicalPmAdminAccountService()
    {
        var adminRepo = new FakeAdminRepository();
        var pmAdminRepo = new FakePmAdminAccountRepository(adminRepo.Users);
        var uow = new FakeUnitOfWork();
        var hasher = new FakePasswordHasher();
        var canonicalService = new PmAdminAccountService(pmAdminRepo, hasher, uow);
        var sut = new SocietyAdminProvisioningService(canonicalService);

        await FluentActions.Invoking(() => sut.CreateSocietyAdminAsync(new CreateSocietyAdminDto
        {
            SocietyId = 0,
            UserName = "sa0",
            Email = "sa0@test.local",
            Password = "Password@123"
        })).Should().ThrowAsync<ArgumentException>();

        await FluentActions.Invoking(() => sut.CreateSocietyAdminAsync(new CreateSocietyAdminDto
        {
            SocietyId = 99,
            UserName = "sa99",
            Email = "sa99@test.local",
            Password = "Password@123"
        })).Should().ThrowAsync<KeyNotFoundException>();

        var result = await sut.CreateSocietyAdminAsync(new CreateSocietyAdminDto
        {
            SocietyId = 1,
            UserName = "  admin_one  ",
            Email = "  admin1@test.local  ",
            Password = "Password@123"
        });

        result.SocietyId.Should().Be(1);
        uow.TransactionCount.Should().Be(1);
        pmAdminRepo.Accounts.Should().ContainSingle(a =>
            a.ID == result.Id &&
            a.SocietyID == 1 &&
            a.Username == "admin_one" &&
            a.Email == "admin1@test.local" &&
            a.PasswordHash == "IDHASH(Password@123)" &&
            a.IsActive);
        adminRepo.Users.Should().ContainSingle(u =>
            u.Id == result.UserId &&
            u.AdminID == result.Id &&
            u.RoleId == 2 &&
            u.UserName == "admin_one" &&
            u.Password == "IDHASH(Password@123)" &&
            u.IsActive);
        adminRepo.SocietyUserMappings.Should().BeEmpty();

        var secondResult = await sut.CreateSocietyAdminAsync(new CreateSocietyAdminDto
        {
            SocietyId = 1,
            UserName = "admin_two",
            Email = "admin2@test.local",
            Password = "Password@123"
        });
        secondResult.SocietyId.Should().Be(1);
        pmAdminRepo.Accounts.Should().HaveCount(2);

        await FluentActions.Invoking(() => sut.CreateSocietyAdminAsync(new CreateSocietyAdminDto
        {
            SocietyId = 1,
            UserName = "admin_three",
            Email = "admin3@test.local",
            Password = "Password@123"
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2 active Society Admins*");
    }

    [Fact]
    public async Task SecurityStaffAndAlertServices_EnforceAuthGuardsProvisionStaffAndMapDtos()
    {
        var adminRepo = new FakeAdminRepository();
        adminRepo.AdminAccountByUsername["admin1"] = 7;
        adminRepo.SocietyByAdminAccountId[7] = 1;
        var uow = new FakeUnitOfWork();
        var staffSut = new SecurityStaffService(adminRepo, uow, new FakePasswordHasher());

        await FluentActions.Invoking(() => staffSut.RegisterGateStaffAsync("", new CreateSecurityUserDto()))
            .Should().ThrowAsync<UnauthorizedAccessException>();

        var created = await staffSut.RegisterGateStaffAsync("admin1", new CreateSecurityUserDto
        {
            Name = "Gate Guard",
            Email = "guard@test.local",
            Password = "Password@123"
        });

        created.Id.Should().BeGreaterThan(0);
        created.UserName.Should().Be("Gate Guard");
        adminRepo.Users.Single().Password.Should().Be("HASH(Password@123)");
        adminRepo.SecurityMappings.Should().ContainSingle(m => m.SocietyID == 1 && m.UserID == created.Id);

        var list = await staffSut.GetGateSecurityStaffAsync(2);
        list.Should().ContainSingle(g => g.Email == "guard@test.local" && g.Role == "Security");

        var alertRepo = new FakeSocietyAlertRepository();
        alertRepo.Alerts.Add(new SocietyAlert
        {
            Id = 5,
            Title = "Gate Alert",
            Message = "Main gate check",
            AlertType = "General",
            CreatedBySecurityId = 4,
            CreatedDate = DateTime.UtcNow
        });
        var alertSut = new SocietyAlertService(alertRepo);
        var alerts = await alertSut.GetBySecurityIdAsync(4);
        alerts.Should().ContainSingle(a => a.Title == "Gate Alert");

        await FluentActions.Invoking(() => alertSut.CreateAsync(4, new CreateSocietyAlertDto()))
            .Should().ThrowAsync<NotSupportedException>();
    }

    [Fact]
    public async Task ResidentApprovalService_RequiresAuthenticatedUser_AndNormalizesUtcTimestamps()
    {
        var repo = new FakeAdminRepository();
        repo.Residents.Add(new Resident
        {
            Id = 55,
            Name = "Unreviewed",
            Status = "Pending",
            ApprovedBy = null,
            FlatMappings = new List<ResidentFlatMapping>
            {
                new() { IsActive = true, SocietyWingFlatConfig = new PmSocietyWingFlatConfig { SocietyId = 1 } }
            }
        });
        var sut = new ResidentApprovalService(repo, new FakeUnitOfWork(), new FakeCurrentUser { UserId = null }, new FakeResidentRepository());

        await FluentActions.Invoking(() => sut.ApproveResidentAsync(55, societyId: 1))
            .Should().ThrowAsync<UnauthorizedAccessException>();
        await FluentActions.Invoking(() => sut.RejectResidentAsync(55, societyId: 1))
            .Should().ThrowAsync<UnauthorizedAccessException>();

        repo.Residents.Single().Status.Should().Be("Pending");
        repo.Residents.Single().ApprovedBy.Should().BeNull();
    }

    [Fact]
    public async Task ResidentService_OwnerSupersedesPrimaryTenant_AndMultiOwnerDeactivationRequiresExplicitSuccessor()
    {
        var repo = new FakeResidentRepository();
        repo.AdminSocietyByUserId[2] = 1;
        repo.FlatConfigs[10] = new FlatConfigSummary(10, 1, 10, 20, 30);
        repo.Users.Add(new SysmUser { Id = 1, Email = "tenant@test.local", IsActive = true });

        var cfg = new PmSocietyWingFlatConfig { Id = 10, SocietyId = 1 };
        var tenant = new Resident { Id = 10, UserId = 1, Name = "Sole Tenant", Status = "Approved" };
        repo.Residents.Add(tenant);

        var tenantMap = new ResidentFlatMapping
        {
            Id = 100,
            ResidentId = 10,
            SocietyWingFlatConfigId = 10,
            SocietyWingFlatConfig = cfg,
            OwnershipType = "Tenant",
            IsPrimary = true,
            IsActive = true
        };
        repo.Mappings.Add(tenantMap);

        var uow = new FakeUnitOfWork();
        var sut = new ResidentService(repo, uow, new FakePasswordHasher(), new FakeNotificationService());

        // Activating Owner One on a flat where Tenant is primary promotes Owner One and demotes Tenant (D3.2).
        var owner1 = await sut.RegisterResidentByAdminAsync(2, new CreateResidentUserDto
        {
            Name = "Owner One",
            Email = "owner1@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 10,
            OwnershipType = "Owner"
        });
        var owner1Map = repo.Mappings.Single(m => m.ResidentId == owner1.Id);
        owner1Map.SocietyWingFlatConfig = cfg;
        owner1Map.IsPrimary.Should().BeTrue();
        tenantMap.IsPrimary.Should().BeFalse();

        var owner2 = await sut.RegisterResidentByAdminAsync(2, new CreateResidentUserDto
        {
            Name = "Owner Two",
            Email = "owner2@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 10,
            OwnershipType = "Owner"
        });
        var owner2Map = repo.Mappings.Single(m => m.ResidentId == owner2.Id);
        owner2Map.SocietyWingFlatConfig = cfg;
        owner2Map.IsPrimary.Should().BeFalse();

        // Deactivating primary Owner One when Tenant + Owner Two remain: Owner Two is the sole Owner (D3.2),
        // so Owner Two is auto-promoted without needing successorResidentId and Tenant remains non-primary.
        (await sut.DeleteScopedAsync(owner1.Id, societyId: 1)).Should().BeTrue();
        owner1Map.IsPrimary.Should().BeFalse();
        owner1Map.IsActive.Should().BeFalse();
        owner2Map.IsPrimary.Should().BeTrue();
        tenantMap.IsPrimary.Should().BeFalse();

        // Add two more approved Owners so >=2 approved Owners remain after deactivating Owner Two -> requires explicit successorResidentId (D3.1).
        var owner3 = await sut.RegisterResidentByAdminAsync(2, new CreateResidentUserDto
        {
            Name = "Owner Three",
            Email = "owner3@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 10,
            OwnershipType = "Owner"
        });
        var owner3Map = repo.Mappings.Single(m => m.ResidentId == owner3.Id);
        owner3Map.SocietyWingFlatConfig = cfg;

        var owner4 = await sut.RegisterResidentByAdminAsync(2, new CreateResidentUserDto
        {
            Name = "Owner Four",
            Email = "owner4@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 10,
            OwnershipType = "Owner"
        });
        var owner4Map = repo.Mappings.Single(m => m.ResidentId == owner4.Id);
        owner4Map.SocietyWingFlatConfig = cfg;

        await FluentActions.Invoking(() => sut.DeleteScopedAsync(owner2.Id, societyId: 1))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("*Multiple*");
        repo.Residents.Single(r => r.Id == owner2.Id).Status.Should().Be("Approved");
        repo.Users.Single(u => u.Id == owner2.UserId).IsActive.Should().BeTrue();

        (await sut.DeleteScopedAsync(owner2.Id, societyId: 1, successorResidentId: owner4.Id)).Should().BeTrue();
        owner2Map.IsPrimary.Should().BeFalse();
        owner2Map.IsActive.Should().BeFalse();
        owner4Map.IsPrimary.Should().BeTrue();
        owner3Map.IsPrimary.Should().BeFalse();
    }

    [Fact]
    public async Task ResidentService_RegisterAsyncWithTenantContext_EnforcesSocietyIsolationAndGlobalAdminAccess()
    {
        var repo = new FakeResidentRepository();
        repo.FlatConfigs[1] = new FlatConfigSummary(1, 1, 10, 20, 30);
        repo.FlatConfigs[2] = new FlatConfigSummary(2, 2, 11, 21, 31);
        var uow = new FakeUnitOfWork();
        var sut = new ResidentService(repo, uow, new FakePasswordHasher(), new FakeNotificationService());

        var adminSoc1 = new Premisus.Application.Common.Interfaces.TenantResolution(false, 1, AppRoles.SocietyAdmin, 2);
        var missingTenant = new Premisus.Application.Common.Interfaces.TenantResolution(false, null, AppRoles.SocietyAdmin, 2);
        var superAdmin = new Premisus.Application.Common.Interfaces.TenantResolution(true, null, AppRoles.SuperAdmin, 1);

        // Missing tenant context blocked
        await FluentActions.Invoking(() => sut.RegisterAsync(new CreateResidentDto
        {
            Name = "NoSoc", Email = "nosoc@test.local", Role = "Resident", Password = "Password@1"
        }, missingTenant)).Should().ThrowAsync<Premisus.Domain.Exceptions.ForbiddenDomainException>();

        // Cross-society SocietyId rejected
        await FluentActions.Invoking(() => sut.RegisterAsync(new CreateResidentDto
        {
            Name = "CrossSoc", Email = "cross1@test.local", Role = "Resident", Password = "Password@1", SocietyId = 2
        }, adminSoc1)).Should().ThrowAsync<Premisus.Domain.Exceptions.ForbiddenDomainException>();

        // Cross-society FlatConfig rejected
        await FluentActions.Invoking(() => sut.RegisterAsync(new CreateResidentDto
        {
            Name = "CrossFlat", Email = "cross2@test.local", Role = "Resident", Password = "Password@1", SocietyWingFlatConfigId = 2
        }, adminSoc1)).Should().ThrowAsync<Premisus.Domain.Exceptions.ForbiddenDomainException>();

        // Same-society flat config creates resident + flat mapping in Society 1
        var sameSociety = await sut.RegisterAsync(new CreateResidentDto
        {
            Name = "SameSoc", Email = "same1@test.local", Role = "Resident", Password = "Password@1", SocietyWingFlatConfigId = 1
        }, adminSoc1);
        sameSociety.SocietyId.Should().Be(1);
        repo.Mappings.Should().ContainSingle(m => m.ResidentId == sameSociety.Id && m.SocietyWingFlatConfigId == 1);

        // SuperAdmin can register globally (any society)
        var globalRes = await sut.RegisterAsync(new CreateResidentDto
        {
            Name = "GlobalSoc2", Email = "global2@test.local", Role = "Resident", Password = "Password@1", SocietyWingFlatConfigId = 2
        }, superAdmin);
        globalRes.SocietyId.Should().Be(2);
    }
}
