using FluentAssertions;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.SocietyManagement.Services;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using System.Text.Json;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class SocietyManagementServiceTests
{
    private sealed class FakeUnitOfWork : IUnitOfWork
    {
        public int TransactionExecutions { get; private set; }

        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(1);

        public async Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default)
        {
            TransactionExecutions++;
            await operation(cancellationToken);
        }

        public async Task<T> ExecuteInTransactionAsync<T>(Func<CancellationToken, Task<T>> operation, CancellationToken cancellationToken = default)
        {
            TransactionExecutions++;
            return await operation(cancellationToken);
        }
    }

    private sealed class FakePasswordHasher : IPasswordHasherService
    {
        public int IdentityHashCalls { get; private set; }

        public string HashPassword(string password) => $"$2a$11$fakebcrypt:{password}";

        public string HashIdentityPassword(string password)
        {
            IdentityHashCalls++;
            return $"AQAAAAIAAYagFake:{password}";
        }

        public bool VerifyPassword(string hashedPassword, string providedPassword) =>
            hashedPassword == HashPassword(providedPassword) ||
            hashedPassword == $"AQAAAAIAAYagFake:{providedPassword}";

        public bool VerifyStrictHash(string hashedPassword, string providedPassword) =>
            VerifyPassword(hashedPassword, providedPassword);

        public bool RequiresBcryptUpgrade(string? storedPassword) => false;
    }

    private sealed class FakePmAccountRepository : IPmAccountRepository
    {
        public readonly List<PmAccount> Store = new();
        private int _nextId = 10;

        public Task<List<PmAccount>> GetAllAsync() => Task.FromResult(Store.ToList());

        public Task<PmAccount?> GetByIdAsync(int id) => Task.FromResult(Store.FirstOrDefault(x => x.ID == id));

        public Task<int> GetMaxIdAsync() => Task.FromResult(Store.Count == 0 ? 0 : Store.Max(x => x.ID));

        public Task<PmAccount> CreateAsync(PmAccount account)
        {
            account.ID = _nextId++;
            Store.Add(account);
            return Task.FromResult(account);
        }

        public Task<PmAccount?> UpdateAsync(int id, PmAccount account)
        {
            var existing = Store.FirstOrDefault(x => x.ID == id);
            if (existing == null) return Task.FromResult<PmAccount?>(null);

            existing.SocName = account.SocName;
            existing.Code = account.Code;
            existing.Email = account.Email;
            existing.Phone = account.Phone;
            existing.IsActive = account.IsActive;
            existing.SpcDtl = account.SpcDtl;
            existing.ModifiedDate = account.ModifiedDate;
            return Task.FromResult<PmAccount?>(existing);
        }

        public Task<bool> DeleteAsync(int id)
        {
            var existing = Store.FirstOrDefault(x => x.ID == id);
            if (existing == null) return Task.FromResult(false);
            existing.IsActive = false;
            return Task.FromResult(true);
        }
    }

    private sealed class FakePmAdminAccountRepository : IPmAdminAccountRepository
    {
        public readonly HashSet<int> Societies = new() { 1, 2, 5 };
        public readonly List<PmAdminAccount> Accounts = new();
        public readonly List<SysmUser> Users = new();
        public readonly List<SocietyUserMapping> SocietyUserMappings = new();
        public Role? AdminRole { get; set; } = new() { Id = 2, Code = AppRoles.SocietyAdmin, Name = "Society Admin" };
        public bool ThrowOnAddUser { get; set; }
        private int _nextId = 1;

        public Task<bool> SocietyExistsAsync(int societyId) =>
            Task.FromResult(Societies.Contains(societyId));

        public Task<bool> HasActiveSocietyAdminAsync(int societyId) =>
            Task.FromResult(CountActiveSocietyAdmins(societyId) > 0);

        public Task<int> CountActiveSocietyAdminsAsync(int societyId) =>
            Task.FromResult(CountActiveSocietyAdmins(societyId));

        private int CountActiveSocietyAdmins(int societyId)
        {
            var canonicalCount = Accounts.Count(a => a.SocietyID == societyId && a.IsActive);
            var legacyUnlinkedCount = SocietyUserMappings
                .Where(m =>
                    m.SocietyId == societyId &&
                    m.IsActive &&
                    m.User != null &&
                    m.User.IsActive &&
                    m.User.AdminID == null &&
                    m.User.RoleNavigation != null &&
                    m.User.RoleNavigation.Code == AppRoles.SocietyAdmin)
                .Select(m => m.UserId)
                .Distinct()
                .Count();

            return canonicalCount + legacyUnlinkedCount;
        }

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
            account.ID = _nextId++;
            Accounts.Add(account);
            return Task.FromResult(account);
        }

        public Task AddUserAsync(SysmUser user)
        {
            if (ThrowOnAddUser)
            {
                throw new InvalidOperationException("Simulated SysmUser persistence failure.");
            }

            Users.Add(user);
            return Task.CompletedTask;
        }

        public Task<List<PmAdminAccount>> GetAllAsync() => Task.FromResult(Accounts.ToList());

        public Task<List<PmAdminAccount>> GetByIdAsync(int societyId) =>
            Task.FromResult(Accounts.Where(a => a.SocietyID == societyId).ToList());
    }

    [Fact]
    public async Task PmAccountService_Create_AssignsFinalCodeInTransaction_AndMapsDto()
    {
        var repo = new FakePmAccountRepository();
        var uow = new FakeUnitOfWork();
        var sut = new PmAccountService(repo, uow);

        using var spcDoc = JsonDocument.Parse("""{"wings":2}""");
        var created = await sut.CreateAsync(new PmAccountSaveDto
        {
            SocName = "  Green Meadows  ",
            Email = "  green@test.local ",
            Phone = " 9999999999 ",
            IsActive = false,
            SpcDtl = spcDoc
        });

        uow.TransactionExecutions.Should().Be(1);
        created.ID.Should().Be(10);
        created.Code.Should().Be("PMSOC10");
        created.SocName.Should().Be("Green Meadows");
        created.Email.Should().Be("green@test.local");
        created.IsActive.Should().BeTrue();
        created.SpcDtl!.RootElement.GetProperty("wings").GetInt32().Should().Be(2);
    }

    [Fact]
    public async Task PmAccountService_Create_ThrowsWhenSocNameBlank()
    {
        var sut = new PmAccountService(new FakePmAccountRepository(), new FakeUnitOfWork());
        Func<Task> act = () => sut.CreateAsync(new PmAccountSaveDto { SocName = "   " });
        await act.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task PmAccountService_GetUpdateDelete_PreserveExpectedContracts()
    {
        var repo = new FakePmAccountRepository();
        var sut = new PmAccountService(repo, new FakeUnitOfWork());

        (await sut.GetByIdAsync(999)).Should().BeNull();
        (await sut.UpdateAsync(999, new PmAccountSaveDto { SocName = "X" })).Should().BeNull();
        (await sut.DeleteAsync(999)).Should().BeFalse();

        var created = await sut.CreateAsync(new PmAccountSaveDto { SocName = "Alpha Society" });
        (await sut.GetAllAsync()).Should().ContainSingle(x => x.ID == created.ID);
        (await sut.GetByIdAsync(created.ID))!.SocName.Should().Be("Alpha Society");

        var updated = await sut.UpdateAsync(created.ID, new PmAccountSaveDto
        {
            SocName = "  Beta Society ",
            Code = " PMSOC10 ",
            Email = " beta@test.local ",
            Phone = " 12345 ",
            IsActive = true
        });
        updated!.SocName.Should().Be("Beta Society");
        updated.ModifiedDate.Should().NotBeNull();

        (await sut.DeleteAsync(created.ID)).Should().BeTrue();
        repo.Store.Single().IsActive.Should().BeFalse();
    }

    [Fact]
    public async Task PmAdminAccountService_Create_OrchestratesRoleLookupHashingAndUserCreationInTransaction()
    {
        var repo = new FakePmAdminAccountRepository();
        var hasher = new FakePasswordHasher();
        var uow = new FakeUnitOfWork();
        var sut = new PmAdminAccountService(repo, hasher, uow);

        var result = await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 5,
            Name = "Admin Five",
            Email = " admin5@test.local ",
            Phone = "9876543210",
            Username = " admin5 ",
            Password = "Secret@123"
        });

        uow.TransactionExecutions.Should().Be(1);
        hasher.IdentityHashCalls.Should().Be(1);
        result.SocietyID.Should().Be(5);
        result.Email.Should().Be(" admin5@test.local ");

        repo.Accounts.Should().ContainSingle();
        repo.Accounts[0].PasswordHash.Should().StartWith("AQAAAA");

        repo.Users.Should().ContainSingle();
        var linkedUser = repo.Users[0];
        linkedUser.Email.Should().Be("admin5@test.local");
        linkedUser.UserName.Should().Be("admin5");
        linkedUser.RoleId.Should().Be(2);
        linkedUser.AdminID.Should().Be(repo.Accounts[0].ID);
        linkedUser.Password.Should().Be(repo.Accounts[0].PasswordHash);
    }

    [Fact]
    public async Task PmAdminAccountService_Create_RejectsDuplicateEmailCaseInsensitively()
    {
        var repo = new FakePmAdminAccountRepository();
        repo.Users.Add(new SysmUser { Id = 1, Email = "Admin@Test.Local", IsActive = true });
        var sut = new PmAdminAccountService(repo, new FakePasswordHasher(), new FakeUnitOfWork());

        Func<Task> act = () => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Dup",
            Email = "  admin@test.local ",
            Username = "dup",
            Password = "Password@123"
        });

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("Email already exists.");
        repo.Accounts.Should().BeEmpty();
    }

    [Fact]
    public async Task PmAdminAccountService_Create_ThrowsWhenSocietyAdminRoleMissing_OrInvalidInput()
    {
        var repo = new FakePmAdminAccountRepository { AdminRole = null };
        var sut = new PmAdminAccountService(repo, new FakePasswordHasher(), new FakeUnitOfWork());

        Func<Task> missingRole = () => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Admin",
            Email = "a@test.local",
            Username = "a",
            Password = "Password@123"
        });
        await missingRole.Should().ThrowAsync<InvalidOperationException>().WithMessage("Admin role not found.");

        Func<Task> invalidInput = () => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Admin",
            Email = "",
            Username = "a",
            Password = "Password@123"
        });
        await invalidInput.Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task PmAdminAccountService_GetAllAndBySociety_FilterAndMapCleanly()
    {
        var repo = new FakePmAdminAccountRepository();
        var sut = new PmAdminAccountService(repo, new FakePasswordHasher(), new FakeUnitOfWork());

        await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "A1",
            Email = "a1@test.local",
            Username = "a1",
            Password = "Password@1"
        });
        await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 2,
            Name = "A2",
            Email = "a2@test.local",
            Username = "a2",
            Password = "Password@2"
        });

        (await sut.GetAllAsync()).Should().HaveCount(2);
        var soc2 = await sut.GetByIdAsync(2);
        soc2.Should().ContainSingle();
        soc2[0].Username.Should().Be("a2");
    }

    [Fact]
    public async Task PmAdminAccountService_EnforcesSocietyExistsDuplicateAdminUsernameConflict_AndNoPartialWriteOnPreconditionFailure()
    {
        var repo = new FakePmAdminAccountRepository();
        var sut = new PmAdminAccountService(repo, new FakePasswordHasher(), new FakeUnitOfWork());

        await FluentActions.Invoking(() => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 999,
            Name = "Missing",
            Email = "m@test.local",
            Username = "missing",
            Password = "Password@1"
        })).Should().ThrowAsync<KeyNotFoundException>();

        await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Admin One",
            Email = "admin1@test.local",
            Username = "AdminOne",
            Password = "Password@1"
        });

        await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Second Admin",
            Email = "second@test.local",
            Username = "second",
            Password = "Password@1"
        });

        await FluentActions.Invoking(() => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Third Admin",
            Email = "third@test.local",
            Username = "third",
            Password = "Password@1"
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2 active Society Admins*");

        // Duplicate username on another society is rejected cleanly without partial records
        await FluentActions.Invoking(() => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 2,
            Name = "Dup Username",
            Email = "unique2@test.local",
            Username = " adminone ",
            Password = "Password@1"
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("Username already exists.");

        repo.Accounts.Should().HaveCount(2);
        repo.Users.Should().HaveCount(2);
    }

    [Fact]
    public async Task PmAdminAccountService_InactiveAdminAccountDoesNotCountAgainstTwoAdminLimit()
    {
        var repo = new FakePmAdminAccountRepository();
        repo.Accounts.Add(new PmAdminAccount
        {
            ID = 50,
            SocietyID = 1,
            Name = "Inactive Admin",
            Email = "inactive@test.local",
            Username = "inactive_admin",
            PasswordHash = "h",
            IsActive = false
        });
        var sut = new PmAdminAccountService(repo, new FakePasswordHasher(), new FakeUnitOfWork());

        await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Active One",
            Email = "active1@test.local",
            Username = "active1",
            Password = "Password@1"
        });

        await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Active Two",
            Email = "active2@test.local",
            Username = "active2",
            Password = "Password@1"
        });

        await FluentActions.Invoking(() => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 1,
            Name = "Active Three",
            Email = "active3@test.local",
            Username = "active3",
            Password = "Password@1"
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2 active Society Admins*");
    }

    [Fact]
    public async Task PmAdminAccountService_LegacyGuard_CountsActiveSocietyAdminMappingTowardLimitOfTwo_AndIgnoresInactiveOrNonAdminMappings()
    {
        var repo = new FakePmAdminAccountRepository();
        repo.Societies.UnionWith(new[] { 10, 11, 12, 13, 14 });
        var sut = new PmAdminAccountService(repo, new FakePasswordHasher(), new FakeUnitOfWork());

        var adminRole = new Role { Id = 2, Code = AppRoles.SocietyAdmin, Name = "Society Admin" };
        var residentRole = new Role { Id = 3, Code = AppRoles.Resident, Name = "Resident" };

        repo.SocietyUserMappings.AddRange(new[]
        {
            new SocietyUserMapping
            {
                Id = 1, SocietyId = 10, UserId = 100, IsActive = true,
                User = new SysmUser { Id = 100, IsActive = true, RoleNavigation = adminRole }
            },
            new SocietyUserMapping
            {
                Id = 2, SocietyId = 11, UserId = 101, IsActive = false,
                User = new SysmUser { Id = 101, IsActive = true, RoleNavigation = adminRole }
            },
            new SocietyUserMapping
            {
                Id = 3, SocietyId = 12, UserId = 102, IsActive = true,
                User = new SysmUser { Id = 102, IsActive = false, RoleNavigation = adminRole }
            },
            new SocietyUserMapping
            {
                Id = 4, SocietyId = 13, UserId = 103, IsActive = true,
                User = new SysmUser { Id = 103, IsActive = true, RoleNavigation = residentRole }
            },
            new SocietyUserMapping
            {
                Id = 5, SocietyId = 14, UserId = 999, IsActive = true,
                User = null!
            }
        });

        // Society 10 already has 1 active legacy SocietyAdmin mapping, so 1 additional canonical admin is allowed and a 2nd is blocked.
        (await sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 10, Name = "Second10", Email = "s10@test.local", Username = "s10", Password = "Password@1"
        })).SocietyID.Should().Be(10);

        await FluentActions.Invoking(() => sut.CreateAsync(new PmAdminAccountCreateDto
        {
            SocietyID = 10, Name = "Blocked", Email = "b10@test.local", Username = "b10", Password = "Password@1"
        })).Should().ThrowAsync<InvalidOperationException>().WithMessage("*maximum of 2 active Society Admins*");

        (await sut.CreateAsync(new PmAdminAccountCreateDto { SocietyID = 11, Name = "Ok11", Email = "o11@test.local", Username = "o11", Password = "Password@1" })).SocietyID.Should().Be(11);
        (await sut.CreateAsync(new PmAdminAccountCreateDto { SocietyID = 11, Name = "Ok11b", Email = "o11b@test.local", Username = "o11b", Password = "Password@1" })).SocietyID.Should().Be(11);
        (await sut.CreateAsync(new PmAdminAccountCreateDto { SocietyID = 12, Name = "Ok12", Email = "o12@test.local", Username = "o12", Password = "Password@1" })).SocietyID.Should().Be(12);
        (await sut.CreateAsync(new PmAdminAccountCreateDto { SocietyID = 13, Name = "Ok13", Email = "o13@test.local", Username = "o13", Password = "Password@1" })).SocietyID.Should().Be(13);
        (await sut.CreateAsync(new PmAdminAccountCreateDto { SocietyID = 14, Name = "Ok14", Email = "o14@test.local", Username = "o14", Password = "Password@1" })).SocietyID.Should().Be(14);
    }
}
