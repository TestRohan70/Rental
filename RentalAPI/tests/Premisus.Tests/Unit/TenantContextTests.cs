using Premisus.Application.Common.Interfaces;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Premisus.Domain.Exceptions;
using Premisus.Infrastructure.Identity;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class TenantContextTests
{
    private sealed class StubCurrentUser : ICurrentUser
    {
        public int? UserId { get; init; }
        public string? UserName { get; init; }
        public string? Email { get; init; }
        public string? Role { get; init; }
        public int? RoleId { get; init; }
        public bool IsAuthenticated => UserId.HasValue;
        public int GetRequiredUserId() => UserId ?? throw new UnauthorizedAccessException("Missing user");
    }

    private static AppDbContext CreateInMemoryContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase($"TenantTests_{Guid.NewGuid():N}")
            .Options;
        return new AppDbContext(options);
    }

    [Fact]
    public async Task ResolveAsync_ResolvesSecurityViaSocietySecurityMapping_IgnoringSocietyUserMapping()
    {
        await using var db = CreateInMemoryContext();
        db.Roles.Add(new Role { Id = 4, Code = AppRoles.Security, Name = "Security", IsActive = true });
        db.SysmUsers.Add(new SysmUser { Id = 10, UserName = "sec1", Email = "sec1@test.com", RoleId = 4, IsActive = true });
        db.SocietySecurityMappings.Add(new SocietySecurityMapping { ID = 1, UserID = 10, SocietyID = 8, IsActive = true });
        await db.SaveChangesAsync();

        var sut = new TenantContext(new StubCurrentUser { UserId = 10, Role = AppRoles.Security }, db);
        var res = await sut.ResolveAsync();

        res.IsGlobalAdmin.Should().BeFalse();
        res.SocietyId.Should().Be(8);
    }

    [Fact]
    public async Task ResolveAsync_FailsClosed_WhenSecurityHasNoActiveMapping()
    {
        await using var db = CreateInMemoryContext();
        db.Roles.Add(new Role { Id = 4, Code = AppRoles.Security, Name = "Security", IsActive = true });
        db.SysmUsers.Add(new SysmUser { Id = 11, UserName = "sec2", Email = "sec2@test.com", RoleId = 4, IsActive = true });
        await db.SaveChangesAsync();

        var sut = new TenantContext(new StubCurrentUser { UserId = 11, Role = AppRoles.Security }, db);
        Func<Task> act = () => sut.GetRequiredSocietyIdAsync();

        await act.Should().ThrowAsync<ForbiddenDomainException>();
    }

    [Fact]
    public async Task ResolveAsync_ResolvesSocietyAdminViaPmAdminAccount()
    {
        await using var db = CreateInMemoryContext();
        db.Roles.Add(new Role { Id = 2, Code = AppRoles.SocietyAdmin, Name = "SocietyAdmin", IsActive = true });
        db.PmAdminAccounts.Add(new PmAdminAccount { ID = 5, SocietyID = 7, Name = "Admin", Email = "a@s7.com", Username = "a7", PasswordHash = "hash", IsActive = true });
        db.SysmUsers.Add(new SysmUser { Id = 20, UserName = "a7", Email = "a@s7.com", RoleId = 2, AdminID = 5, IsActive = true });
        await db.SaveChangesAsync();

        var sut = new TenantContext(new StubCurrentUser { UserId = 20, Role = AppRoles.SocietyAdmin }, db);
        var societyId = await sut.GetRequiredSocietyIdAsync();

        societyId.Should().Be(7);
    }

    [Fact]
    public async Task ResolveAsync_FailsClosed_ForUnapprovedResident()
    {
        await using var db = CreateInMemoryContext();
        db.Roles.Add(new Role { Id = 3, Code = AppRoles.Resident, Name = "Resident", IsActive = true });
        db.SysmUsers.Add(new SysmUser { Id = 30, UserName = "r1", Email = "r1@test.com", RoleId = 3, IsActive = true });
        db.Residents.Add(new Resident { Id = 100, UserId = 30, Name = "Rejected Resident", Status = "Rejected" });
        await db.SaveChangesAsync();

        var sut = new TenantContext(new StubCurrentUser { UserId = 30, Role = AppRoles.Resident }, db);
        Func<Task> act = () => sut.ResolveAsync();

        await act.Should().ThrowAsync<ForbiddenDomainException>();
    }
}
