using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Domain.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Persistence.Services;
using Xunit;

namespace Premisus.IntegrationTests;

[Trait("Category", "Integration")]
public class RegistrationNotificationTests : IClassFixture<PremisusWebApplicationFactory>
{
    private readonly PremisusWebApplicationFactory _factory;
    public RegistrationNotificationTests(PremisusWebApplicationFactory factory) => _factory = factory;

    private sealed class Publisher(AppDbContext db) : INotificationRealtimePublisher
    {
        public List<int> Sent { get; } = new();
        public async Task PublishToUserAsync(int userId, object payload, CancellationToken cancellationToken = default)
        {
            if (await db.Notifications.AsNoTracking().AnyAsync(n => n.UserId == userId, cancellationToken))
                Sent.Add(userId);
        }
    }

    [Fact]
    public async Task AdditionalOwnerApproval_PreservesFirstApprovedOwnerAndGateRecipient()
    {
        // Use a separate seed so the publisher capture test remains independent.
        await using var factory = new PremisusWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var original = await db.ResidentFlatMappings.SingleAsync(m => m.ResidentId == 1);
        original.OwnershipType = "Owner";
        await db.SaveChangesAsync();
        using var guest = factory.CreateClient();
        using var admin = factory.CreateClient();
        admin.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            factory.IssueToken(2, AppRoles.SocietyAdmin, 1, 2));
        var signup = await guest.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = "Second owner", Email = "second@test.local", Password = "Owner@12345",
            SocietyWingFlatConfigId = 1, OwnershipType = "Owner"
        });
        Assert.Equal(HttpStatusCode.Created, signup.StatusCode);
        var candidate = await db.Residents.AsNoTracking().SingleAsync(r => r.Name == "Second owner");
        Assert.Equal("Pending", candidate.Status);
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.OK, (await admin.PutAsync($"/api/Admin/approve/{candidate.Id}", null)).StatusCode);

        var mappings = await db.ResidentFlatMappings.AsNoTracking()
            .Where(m => m.SocietyWingFlatConfigId == 1 && m.IsActive).ToListAsync();
        Assert.Equal(1, Assert.Single(mappings, m => m.IsPrimary).ResidentId);
        Assert.Contains(mappings, m => m.ResidentId == candidate.Id && m.OwnershipType == "Owner" && !m.IsPrimary);
        using var gate = factory.CreateClient();
        gate.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer",
            factory.IssueToken(4, AppRoles.Security, 1, 4));
        var lookup = await gate.GetStringAsync("/api/Visitor/lookup?wingId=1&floorId=1&flatId=1");
        Assert.Contains("Resident One", lookup);
    }

    [Fact]
    public async Task Registration_PublishesOnlyPersistedActiveRecipients_AndFailsClosedWithoutUniqueSociety()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var publisher = new Publisher(db);
        var service = new NotificationService(db, NullLogger<NotificationService>.Instance, publisher);
        var resident = await db.Residents.SingleAsync(r => r.Id == 1);
        // Seeded users 1, 2 and 3 are platform, society one and society two respectively.
        foreach (var id in new[] { 20, 21, 22, 23, 24 })
        {
            db.PmAdminAccounts.Add(new PmAdminAccount { ID = id + 100, SocietyID = 1,
                Username = $"admin{id}", Email = $"{id}@test.local", Name = "Admin",
                PasswordHash = "unused", IsActive = id != 22 });
            db.SysmUsers.Add(new SysmUser { Id = id, AdminID = id + 100, UserName = $"admin{id}",
                Email = $"{id}@test.local", Password = "unused", RoleId = id == 23 ? 4 : id == 24 ? 1 : 2,
                IsActive = id != 21 && id != 24 });
        }
        db.SocietyUserMappings.AddRange(
            new SocietyUserMapping { UserId = 20, SocietyId = 1 },
            new SocietyUserMapping { UserId = 20, SocietyId = 1 },
            new SocietyUserMapping { UserId = 3, SocietyId = 1 });
        await db.SaveChangesAsync();
        await service.CreateResidentRegistrationNotification(resident);
        var expected = new[] { 1, 2, 20 };
        Assert.Equal(expected, publisher.Sent.OrderBy(x => x));
        Assert.Equal(expected, await db.Notifications.Where(n => n.ResidentId == resident.Id)
            .OrderBy(n => n.UserId).Select(n => n.UserId).ToListAsync());

        var extra = new ResidentFlatMapping { ResidentId = 1, SocietyWingFlatConfigId = 2 };
        db.ResidentFlatMappings.Add(extra);
        await db.SaveChangesAsync();
        await service.CreateResidentRegistrationNotification(resident);
        foreach (var mapping in db.ResidentFlatMappings.Where(m => m.ResidentId == 1))
            mapping.IsActive = false;
        await db.SaveChangesAsync();
        await service.CreateResidentRegistrationNotification(resident);
        Assert.Equal(expected, publisher.Sent.OrderBy(x => x));
        Assert.Equal(3, await db.Notifications.CountAsync(n => n.ResidentId == resident.Id));
    }
}
