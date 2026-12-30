using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Persistence.Services;
using Xunit;

namespace Premisus.IntegrationTests;

/// <summary>
/// Phase 1 read-only risk reproduction tests verifying existing defects and policy boundaries
/// against isolated EF Core InMemory fixtures (zero live database connections).
/// </summary>
[Trait("Category", "Integration")]
public class Phase1RiskReproductionTests
{
    private sealed class CapturePublisher : INotificationRealtimePublisher
    {
        public List<int> PushedUserIds { get; } = new();

        public Task PublishToUserAsync(int userId, object payload, CancellationToken cancellationToken = default)
        {
            PushedUserIds.Add(userId);
            return Task.CompletedTask;
        }
    }

    private static HttpClient CreateAuthorizedClient(PremisusWebApplicationFactory factory, int userId, string role, int? societyId, int roleId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.IssueToken(userId, role, societyId, roleId));
        return client;
    }

    private static async Task<Resident> CreateSignupAndApproveAsync(
        PremisusWebApplicationFactory factory,
        HttpClient guestClient,
        HttpClient adminClient,
        string name,
        string email,
        string ownershipType,
        int configId = 1)
    {
        var signup = await guestClient.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = name,
            Email = email,
            Password = "Owner@12345",
            SocietyWingFlatConfigId = configId,
            OwnershipType = ownershipType
        });
        signup.StatusCode.Should().Be(HttpStatusCode.Created);

        int residentId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            residentId = await db.Residents.Where(r => r.Name == name).Select(r => r.Id).SingleAsync();
        }

        var approve = await adminClient.PutAsync($"/api/Admin/approve/{residentId}", null);
        approve.StatusCode.Should().Be(HttpStatusCode.OK);

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        return await verifyDb.Residents
            .Include(r => r.FlatMappings)
            .SingleAsync(r => r.Id == residentId);
    }

    // ────────────────────────────────────────────────────────────────────────
    // 1.1 Resident ownership, additional owners & primary succession (A14/A16/A24/A34)
    // ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Area1_1_AdditionalOwnersAndNonPrimaryRemoval_PreservePrimary_WhilePrimaryDepartureWithMultipleOwnersBreaksLookupAt409()
    {
        await using var factory = new PremisusWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var originalMapping = await db.ResidentFlatMappings.SingleAsync(m => m.ResidentId == 1);
            originalMapping.OwnershipType = "Owner";

            // Seed Pending, Inactive, and Rejected residents on Flat 1 to ensure non-approved/inactive occupants do not block primary logic.
            db.SysmUsers.AddRange(
                new SysmUser { Id = 101, UserName = "pend101", Email = "pend101@test.local", Password = "x", RoleId = 3, IsActive = true },
                new SysmUser { Id = 102, UserName = "inact102", Email = "inact102@test.local", Password = "x", RoleId = 3, IsActive = false },
                new SysmUser { Id = 103, UserName = "rej103", Email = "rej103@test.local", Password = "x", RoleId = 3, IsActive = true });
            db.Residents.AddRange(
                new Resident { Id = 101, UserId = 101, Name = "Pending Owner", Status = "Pending", CreatedDate = DateTime.UtcNow },
                new Resident { Id = 102, UserId = 102, Name = "Inactive Owner", Status = "Inactive", CreatedDate = DateTime.UtcNow },
                new Resident { Id = 103, UserId = 103, Name = "Rejected Owner", Status = "Rejected", CreatedDate = DateTime.UtcNow });
            db.ResidentFlatMappings.AddRange(
                new ResidentFlatMapping { Id = 101, ResidentId = 101, SocietyWingFlatConfigId = 1, OwnershipType = "Owner", IsPrimary = false, IsActive = true },
                new ResidentFlatMapping { Id = 102, ResidentId = 102, SocietyWingFlatConfigId = 1, OwnershipType = "Owner", IsPrimary = false, IsActive = false },
                new ResidentFlatMapping { Id = 103, ResidentId = 103, SocietyWingFlatConfigId = 1, OwnershipType = "Owner", IsPrimary = false, IsActive = true });
            await db.SaveChangesAsync();
        }

        using var guest = factory.CreateClient();
        using var admin = CreateAuthorizedClient(factory, 2, AppRoles.SocietyAdmin, 1, 2);
        using var security = CreateAuthorizedClient(factory, 4, AppRoles.Security, 1, 4);

        // Approve two additional owners and an approved tenant on the same flat
        var owner2 = await CreateSignupAndApproveAsync(factory, guest, admin, "Owner Two", "owner2@test.local", "Owner");
        var owner3 = await CreateSignupAndApproveAsync(factory, guest, admin, "Owner Three", "owner3@test.local", "Owner");
        var tenant = await CreateSignupAndApproveAsync(factory, guest, admin, "Approved Tenant", "tenant@test.local", "Tenant");

        // Current primary (Resident 1) survives additional approvals; new occupants remain non-primary
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var activeApproved = await db.ResidentFlatMappings
                .Include(m => m.Resident)
                .Where(m => m.SocietyWingFlatConfigId == 1 && m.IsActive && m.Resident.Status == "Approved")
                .ToListAsync();

            activeApproved.Where(m => m.IsPrimary).Should().ContainSingle(m => m.ResidentId == 1);
            activeApproved.Single(m => m.ResidentId == owner2.Id).IsPrimary.Should().BeFalse();
            activeApproved.Single(m => m.ResidentId == owner3.Id).IsPrimary.Should().BeFalse();
            activeApproved.Single(m => m.ResidentId == tenant.Id).IsPrimary.Should().BeFalse();
        }

        // Remove non-primary Owner Three -> lookup and unplanned creation stay targeting Primary Resident 1
        (await admin.DeleteAsync($"/api/Resident/{owner3.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var lookupAfterNonPrimary = await security.GetAsync("/api/Visitor/lookup?wingId=1&floorId=1&flatId=1");
        lookupAfterNonPrimary.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lookupAfterNonPrimary.Content.ReadAsStringAsync()).Should().Contain("Resident One");

        // Approve another Owner Four so multiple approved owners remain after Resident 1 departs
        var owner4 = await CreateSignupAndApproveAsync(factory, guest, admin, "Owner Four", "owner4@test.local", "Owner");

        // Primary departs without successorResidentId while Owner Two and Owner Four remain -> 409 Conflict + full rollback!
        var blockedDelete = await admin.DeleteAsync("/api/Resident/1");
        blockedDelete.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await blockedDelete.Content.ReadAsStringAsync())
            .Should().Contain("Specify a valid successorResidentId");

        // Confirm atomic rollback on blocked delete: Resident 1 remains active primary
        using (var rollbackScope = factory.Services.CreateScope())
        {
            var rollbackDb = rollbackScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var r1 = await rollbackDb.Residents.Include(r => r.User).Include(r => r.FlatMappings).SingleAsync(r => r.Id == 1);
            r1.Status.Should().Be("Approved");
            r1.User!.IsActive.Should().BeTrue();
            r1.FlatMappings.Single().IsActive.Should().BeTrue();
            r1.FlatMappings.Single().IsPrimary.Should().BeTrue();
        }

        // Passing an ineligible successor (e.g. Tenant, Pending, or Resident 2 from Society 2) rejects cleanly without partial writes
        var tenantSuccessorAttempt = await admin.DeleteAsync($"/api/Resident/1?successorResidentId={tenant.Id}");
        tenantSuccessorAttempt.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var foreignSuccessorAttempt = await admin.DeleteAsync("/api/Resident/1?successorResidentId=2");
        foreignSuccessorAttempt.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Explicit SocietyAdmin selection of Owner Four promotes Owner Four atomically and keeps gate operations working
        var explicitDelete = await admin.DeleteAsync($"/api/Resident/1?successorResidentId={owner4.Id}");
        explicitDelete.StatusCode.Should().Be(HttpStatusCode.OK);

        var lookupAfterSuccession = await security.GetAsync("/api/Visitor/lookup?wingId=1&floorId=1&flatId=1");
        lookupAfterSuccession.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lookupAfterSuccession.Content.ReadAsStringAsync()).Should().Contain("Owner Four");

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mappings = await db.ResidentFlatMappings.AsNoTracking()
                .Where(m => m.SocietyWingFlatConfigId == 1).ToListAsync();
            var departed = mappings.Single(m => m.ResidentId == 1);
            departed.IsActive.Should().BeFalse();
            departed.IsPrimary.Should().BeFalse();
            mappings.Single(m => m.ResidentId == owner2.Id).IsPrimary.Should().BeFalse();
            mappings.Single(m => m.ResidentId == owner4.Id).IsPrimary.Should().BeTrue();
            mappings.Single(m => m.ResidentId == tenant.Id).IsPrimary.Should().BeFalse();
        }

        // Remove non-primary Owner Two, then Tenant becomes sole candidate ONLY after Owner Four departs
        (await admin.DeleteAsync($"/api/Resident/{owner2.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await admin.DeleteAsync($"/api/Resident/{owner4.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        using (var tenantScope = factory.Services.CreateScope())
        {
            var db = tenantScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var soleTenant = await db.ResidentFlatMappings.AsNoTracking()
                .SingleAsync(m => m.ResidentId == tenant.Id && m.IsActive);
            soleTenant.IsPrimary.Should().BeTrue();
        }

        // Later Owner Five approved supersedes the sole primary Tenant per D3.2 Owner-first precedence
        var owner5 = await CreateSignupAndApproveAsync(factory, guest, admin, "Owner Five", "owner5@test.local", "Owner");
        using (var ownerSupersedeScope = factory.Services.CreateScope())
        {
            var db = ownerSupersedeScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var active = await db.ResidentFlatMappings.AsNoTracking()
                .Where(m => m.SocietyWingFlatConfigId == 1 && m.IsActive).ToListAsync();
            active.Single(m => m.ResidentId == owner5.Id).IsPrimary.Should().BeTrue();
            active.Single(m => m.ResidentId == tenant.Id).IsPrimary.Should().BeFalse();
        }
    }

    [Fact]
    public async Task Area1_1_PrimaryDepartureWithOneRemainingApprovedOwner_AutoPromotesSoleOwner_PreventingLaterPrimaryTakeover()
    {
        await using var factory = new PremisusWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.ResidentFlatMappings.SingleAsync(m => m.ResidentId == 1)).OwnershipType = "Owner";
            await db.SaveChangesAsync();
        }

        using var guest = factory.CreateClient();
        using var admin = CreateAuthorizedClient(factory, 2, AppRoles.SocietyAdmin, 1, 2);
        using var security = CreateAuthorizedClient(factory, 4, AppRoles.Security, 1, 4);

        var owner2 = await CreateSignupAndApproveAsync(factory, guest, admin, "Sole Remaining Owner", "sole2@test.local", "Owner");
        (await admin.DeleteAsync("/api/Resident/1")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Sole remaining Owner was auto-promoted to IsPrimary == true; lookup resolves cleanly
        var lookup = await security.GetAsync("/api/Visitor/lookup?wingId=1&floorId=1&flatId=1");
        lookup.StatusCode.Should().Be(HttpStatusCode.OK);
        (await lookup.Content.ReadAsStringAsync()).Should().Contain("Sole Remaining Owner");

        // Later approved Owner 3 stays IsPrimary == false; Sole Remaining Owner retains primary status
        var owner3 = await CreateSignupAndApproveAsync(factory, guest, admin, "Latecomer Owner", "late3@test.local", "Owner");

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var remaining = await verifyDb.ResidentFlatMappings.AsNoTracking()
            .Where(m => m.SocietyWingFlatConfigId == 1).ToListAsync();

        remaining.Single(m => m.ResidentId == 1).IsPrimary.Should().BeFalse();
        remaining.Single(m => m.ResidentId == 1).IsActive.Should().BeFalse();
        remaining.Single(m => m.ResidentId == owner2.Id).IsPrimary.Should().BeTrue();
        remaining.Single(m => m.ResidentId == owner3.Id).IsPrimary.Should().BeFalse();
    }

    [Fact]
    public async Task Area1_1_PrimaryDepartureWithZeroRemainingApproved_FailsLookup404AndUnplanned400_WithNoNotifications()
    {
        await using var factory = new PremisusWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SysmUsers.Add(new SysmUser { Id = 110, UserName = "pend110", Email = "pend110@test.local", Password = "x", RoleId = 3, IsActive = true });
            db.Residents.Add(new Resident { Id = 110, UserId = 110, Name = "Pending Only", Status = "Pending", CreatedDate = DateTime.UtcNow });
            db.ResidentFlatMappings.Add(new ResidentFlatMapping { Id = 110, ResidentId = 110, SocietyWingFlatConfigId = 1, OwnershipType = "Owner", IsPrimary = false, IsActive = true });
            await db.SaveChangesAsync();
        }

        using var admin = CreateAuthorizedClient(factory, 2, AppRoles.SocietyAdmin, 1, 2);
        using var security = CreateAuthorizedClient(factory, 4, AppRoles.Security, 1, 4);

        (await admin.DeleteAsync("/api/Resident/1")).StatusCode.Should().Be(HttpStatusCode.OK);

        var lookup = await security.GetAsync("/api/Visitor/lookup?wingId=1&floorId=1&flatId=1");
        lookup.StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var form = new MultipartFormDataContent();
        form.Add(new StringContent("Zero Resident Visitor"), "VisitorName");
        form.Add(new StringContent("1"), "SocietyWingFlatConfigId");
        var unplanned = await security.PostAsync("/api/Visitor/unplanned", form);
        unplanned.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await unplanned.Content.ReadAsStringAsync()).Should().Contain("No approved resident found for this flat.");

        using var verifyScope = factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        verifyDb.VisitorRequests.Should().BeEmpty();
        verifyDb.Notifications.Should().BeEmpty();
    }

    // ────────────────────────────────────────────────────────────────────────
    // 1.2 Flat-number uniqueness (A10)
    // ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Area1_2_FlatNumberUniqueness_ReproducesWingWideFloorBlock_CaseSensitivity_AndAddMappingBypass()
    {
        await using var factory = new PremisusWebApplicationFactory();
        int floor2Soc1Wing1Id;
        int wing2Soc1Id;
        int floor3Soc1Wing2Id;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.FlatCategoryMasters.AddRange(
                new FlatCategoryMaster { Id = 2, Type = "3BHK" },
                new FlatCategoryMaster { Id = 3, Type = "1BHK" });

            var floor2 = new FloorMaster { Id = 10, SocietyID = 1, WingID = 1, Code = "2", Name = "Floor 2", FloorNumber = 2, IsActive = true };
            var wing2Soc1 = new WingMaster { Id = 10, SocietyID = 1, Code = "S1B", Name = "Society1 WingB", IsActive = true };
            var floor3 = new FloorMaster { Id = 11, SocietyID = 1, WingID = 10, Code = "3", Name = "Floor 3", FloorNumber = 3, IsActive = true };
            db.FloorMasters.AddRange(floor2, floor3);
            db.WingMasters.Add(wing2Soc1);

            // Legacy null FlatNumber config referencing active PmFlatConfig("L-901") on Soc1 Wing1 Floor1
            var legacyFlat = new PmFlatConfig { Id = 50, FlatNumber = "L-901", FlatTypeID = 3, IsActive = true, CreatedDate = DateTime.UtcNow };
            db.PmFlatConfigs.Add(legacyFlat);
            db.PmSocietyWingFlatConfigs.Add(new PmSocietyWingFlatConfig
            {
                Id = 50,
                SocietyId = 1,
                WingId = 1,
                FloorId = 1,
                FlatID = 50,
                FlatTypeId = 3,
                FlatNumber = null,
                IsActive = true
            });
            await db.SaveChangesAsync();

            floor2Soc1Wing1Id = floor2.Id;
            wing2Soc1Id = wing2Soc1.Id;
            floor3Soc1Wing2Id = floor3.Id;
        }

        using var padmin = CreateAuthorizedClient(factory, 1, AppRoles.SuperAdmin, null, 1);

        // 0. Orphan/legacy config Id=1 ("A-101", FlatID=1 with no PmFlatConfig row) IS now detected cleanly without join omission -> 409 Conflict
        var orphanDup = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = 1, Code = "A-101", TypeId = 1
        });
        orphanDup.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Create "A-201" cleanly via CreateFlat and verify display casing is preserved (trimmed)
        var createA201 = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = 1, Code = "  A-201  ", TypeId = 1
        });
        createA201.StatusCode.Should().Be(HttpStatusCode.OK);
        (await createA201.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("code").GetString().Should().Be("A-201");

        // 1. Same floor + identical number ("A-201") -> blocked with 409 Conflict
        var sameFloorDup = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = 1, Code = "A-201", TypeId = 1
        });
        sameFloorDup.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2. Case-varied & whitespace-padded (" a-201 ") on same floor -> blocked with 409 Conflict (D3.3 case-insensitive & trimmed)
        var caseVariant = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = 1, Code = " a-201 ", TypeId = 2
        });
        caseVariant.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. Another floor in same wing ("A-201" on Floor 2, Wing 1) -> allowed 200 OK per SocietyID + WingID + FloorID + NormalizedFlatNumber
        var otherFloorSameWing = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = floor2Soc1Wing1Id, Code = "A-201", TypeId = 1
        });
        otherFloorSameWing.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Another wing in same society ("A-201" on Wing 10, Floor 11) -> allowed 200 OK
        var otherWing = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = wing2Soc1Id, FloorId = floor3Soc1Wing2Id, Code = "A-201", TypeId = 1
        });
        otherWing.StatusCode.Should().Be(HttpStatusCode.OK);

        // 5. Another society ("A-201" in Society 2, Wing 2, Floor 2) -> allowed 200 OK
        var otherSociety = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 2, WingId = 2, FloorId = 2, Code = "A-201", TypeId = 1
        });
        otherSociety.StatusCode.Should().Be(HttpStatusCode.OK);

        // 6. Deactivated flat reuse ("D-105") -> create, deactivate, re-create succeeds 200 OK
        var createD105 = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = floor2Soc1Wing1Id, Code = "D-105", TypeId = 2
        });
        createD105.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdD105Json = await createD105.Content.ReadFromJsonAsync<JsonElement>();
        var flatIdD105 = createdD105Json.GetProperty("id").GetInt32();

        int mappingIdD105;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            mappingIdD105 = await db.PmSocietyWingFlatConfigs
                .Where(m => m.FlatID == flatIdD105 && m.IsActive)
                .Select(m => m.Id)
                .SingleAsync();
        }
        (await padmin.DeleteAsync($"/api/padmin/societies/1/wings/1/floors/{floor2Soc1Wing1Id}/flats/{mappingIdD105}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var reuseD105 = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = floor2Soc1Wing1Id, Code = "D-105", TypeId = 2
        });
        reuseD105.StatusCode.Should().Be(HttpStatusCode.OK);

        // 7. Legacy null FlatNumber fallback ("L-901") -> blocked 409 Conflict
        var legacyCollision = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = 1, FloorId = 1, Code = "L-901", TypeId = 3
        });
        legacyCollision.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 8. AddMappingAsync enforces the exact same uniqueness rule (case-insensitive & trimmed) -> 409 Conflict on same floor
        var mappingConflict = await padmin.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = 1,
            FloorId = floor2Soc1Wing1Id,
            FlatId = 50,
            FlatTypeId = 3,
            FlatNumber = " a-201 "
        });
        mappingConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Reactivation uniqueness check: create mapping -> deactivate -> another flat takes the same number -> reactivation is blocked at 409
        var m1 = await padmin.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wing2Soc1Id,
            FloorId = floor3Soc1Wing2Id,
            FlatId = 50,
            FlatTypeId = 3,
            FlatNumber = "R-301"
        });
        m1.StatusCode.Should().Be(HttpStatusCode.OK);
        var m1Id = (await m1.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetInt32();
        (await padmin.DeleteAsync($"/api/padmin/societies/1/wings/{wing2Soc1Id}/floors/{floor3Soc1Wing2Id}/flats/{m1Id}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        // Another flat on the same floor claims "r-301" while m1 is inactive -> allowed
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1, WingId = wing2Soc1Id, FloorId = floor3Soc1Wing2Id, Code = "r-301", TypeId = 2
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Attempting to reactivate m1 with colliding "R-301" is blocked (409)
        var reactivateConflict = await padmin.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wing2Soc1Id,
            FloorId = floor3Soc1Wing2Id,
            FlatTypeId = 3
        });
        reactivateConflict.StatusCode.Should().Be(HttpStatusCode.Conflict);
    }

    [Fact]
    public async Task Area1_2_VisitorTextLookup_SupportsFloorDisambiguation_AndRejectsCrossFloorAmbiguityWith409()
    {
        await using var factory = new PremisusWebApplicationFactory();
        int floor2Id;
        int floor3Id;

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.FlatCategoryMasters.Add(new FlatCategoryMaster { Id = 2, Type = "3BHK" });
            var floor2 = new FloorMaster { Id = 20, SocietyID = 1, WingID = 1, Code = "2", Name = "Floor 2", FloorNumber = 2, IsActive = true };
            var floor3 = new FloorMaster { Id = 21, SocietyID = 1, WingID = 1, Code = "3", Name = "Floor 3", FloorNumber = 3, IsActive = true };
            db.FloorMasters.AddRange(floor2, floor3);
            await db.SaveChangesAsync();
            floor2Id = floor2.Id;
            floor3Id = floor3.Id;
        }

        using var padmin = CreateAuthorizedClient(factory, 1, AppRoles.SuperAdmin, null, 1);
        using var admin = CreateAuthorizedClient(factory, 2, AppRoles.SocietyAdmin, 1, 2);
        using var guest = factory.CreateClient();
        using var security = CreateAuthorizedClient(factory, 4, AppRoles.Security, 1, 4);

        // Create "101" AND "B-201" on Floor 1 & Floor 2 of Wing A (allowed per D3.3), plus unique "505" & "C-305" on Floor 3
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = 1, FloorId = 1, Code = "101", TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = 1, FloorId = floor2Id, Code = "101", TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = 1, FloorId = 1, Code = "B-201", TypeId = 2 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = 1, FloorId = floor2Id, Code = "b-201", TypeId = 2 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = 1, FloorId = floor3Id, Code = "505", TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = 1, FloorId = floor3Id, Code = "C-305", TypeId = 2 })).StatusCode.Should().Be(HttpStatusCode.OK);

        int cfgF1Id;
        int cfgF2Id;
        int cfgAlphaF1Id;
        int cfgAlphaF2Id;
        int cfg505Id;
        int cfgC305Id;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            cfgF1Id = await db.PmSocietyWingFlatConfigs.Where(c => c.FloorId == 1 && c.FlatNumber == "101").Select(c => c.Id).SingleAsync();
            cfgF2Id = await db.PmSocietyWingFlatConfigs.Where(c => c.FloorId == floor2Id && c.FlatNumber == "101").Select(c => c.Id).SingleAsync();
            cfgAlphaF1Id = await db.PmSocietyWingFlatConfigs.Where(c => c.FloorId == 1 && c.FlatNumber == "B-201").Select(c => c.Id).SingleAsync();
            cfgAlphaF2Id = await db.PmSocietyWingFlatConfigs.Where(c => c.FloorId == floor2Id && c.FlatNumber == "b-201").Select(c => c.Id).SingleAsync();
            cfg505Id = await db.PmSocietyWingFlatConfigs.Where(c => c.FloorId == floor3Id && c.FlatNumber == "505").Select(c => c.Id).SingleAsync();
            cfgC305Id = await db.PmSocietyWingFlatConfigs.Where(c => c.FloorId == floor3Id && c.FlatNumber == "C-305").Select(c => c.Id).SingleAsync();
        }

        await CreateSignupAndApproveAsync(factory, guest, admin, "Floor One Alice", "f1alice@test.local", "Owner", cfgF1Id);
        await CreateSignupAndApproveAsync(factory, guest, admin, "Floor Two Bob", "f2bob@test.local", "Owner", cfgF2Id);
        await CreateSignupAndApproveAsync(factory, guest, admin, "Alpha One Dana", "a1dana@test.local", "Owner", cfgAlphaF1Id);
        await CreateSignupAndApproveAsync(factory, guest, admin, "Alpha Two Evan", "a2evan@test.local", "Owner", cfgAlphaF2Id);
        await CreateSignupAndApproveAsync(factory, guest, admin, "Unique Floor Five", "f3uniq@test.local", "Owner", cfg505Id);
        await CreateSignupAndApproveAsync(factory, guest, admin, "Alphanumeric Gina", "c305gina@test.local", "Owner", cfgC305Id);

        // Text lookup without floorId when multiple floors have "101" or "B-201" -> explicit 409 Conflict (never arbitrary)
        var ambiguous = await security.GetAsync("/api/Visitor/lookup?wing=A&flatNo=101");
        ambiguous.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await ambiguous.Content.ReadAsStringAsync()).Should().Contain("Specify floorId");

        var alphaAmbiguous = await security.GetAsync("/api/Visitor/lookup?wing=A&flatNo=b-201");
        alphaAmbiguous.StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await alphaAmbiguous.Content.ReadAsStringAsync()).Should().Contain("Specify floorId");

        // Disambiguating by floorId returns exact occupant cleanly (numeric & alphanumeric)
        var f1Lookup = await security.GetAsync("/api/Visitor/lookup?wing=A&flatNo=101&floorId=1");
        f1Lookup.StatusCode.Should().Be(HttpStatusCode.OK);
        (await f1Lookup.Content.ReadAsStringAsync()).Should().Contain("Floor One Alice");

        var f2Lookup = await security.GetAsync($"/api/Visitor/lookup?wing=A&flatNo=101&floorId={floor2Id}");
        f2Lookup.StatusCode.Should().Be(HttpStatusCode.OK);
        (await f2Lookup.Content.ReadAsStringAsync()).Should().Contain("Floor Two Bob");

        var alphaF2Lookup = await security.GetAsync($"/api/Visitor/lookup?wing=A&flatNo=B-201&floorId={floor2Id}");
        alphaF2Lookup.StatusCode.Should().Be(HttpStatusCode.OK);
        (await alphaF2Lookup.Content.ReadAsStringAsync()).Should().Contain("Alpha Two Evan");

        // Unique flats without floorId preserve compatibility for both numeric and alphanumeric (exact, case-insensitive, trimmed)
        var uniqLookup = await security.GetAsync("/api/Visitor/lookup?wing=A&flatNo=505");
        uniqLookup.StatusCode.Should().Be(HttpStatusCode.OK);
        (await uniqLookup.Content.ReadAsStringAsync()).Should().Contain("Unique Floor Five");

        foreach (var candidate in new[] { "C-305", "c-305", "%20C-305%20" })
        {
            var alphaUniqLookup = await security.GetAsync($"/api/Visitor/lookup?wing=A&flatNo={candidate}");
            alphaUniqLookup.StatusCode.Should().Be(HttpStatusCode.OK);
            (await alphaUniqLookup.Content.ReadAsStringAsync()).Should().Contain("Alphanumeric Gina");
        }

        // Validation errors (missing, whitespace-only, 0, negative) -> 400 Bad Request; unknown flat -> 404 NotFound
        foreach (var badQuery in new[]
        {
            "/api/Visitor/lookup?wing=A",
            "/api/Visitor/lookup?wing=A&flatNo=%20%20",
            "/api/Visitor/lookup?wing=A&flatNo=0",
            "/api/Visitor/lookup?wing=A&flatNo=-5"
        })
        {
            (await security.GetAsync(badQuery)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        (await security.GetAsync("/api/Visitor/lookup?wing=A&flatNo=Z-999")).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    // ────────────────────────────────────────────────────────────────────────
    // 1.3 Notification recipient isolation (A27)
    // ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Area1_3_NotificationRecipients_StrictlyRequireActiveLinkedSocietyAdmin_AndPreserveSuperAdmin_ExcludingLegacyEmailOnlyAndForeign()
    {
        await using var factory = new PremisusWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var publisher = new CapturePublisher();
        var service = new NotificationService(db, NullLogger<NotificationService>.Instance, publisher);

        // Seed diverse recipient candidates across Society 1 and Society 2:
        //  - 30: Active second SocietyAdmin linked via PmAdminAccounts for Soc 1 -> MUST RECEIVE
        //  - 31: Active SocietyAdmin in SysmUsers, inactive PmAdminAccount (Soc 1) -> EXCLUDED
        //  - 32: Inactive SysmUser, active PmAdminAccount (Soc 1) -> EXCLUDED
        //  - 33: Security role even with AdminID pointing to active Soc 1 PmAdminAccount -> EXCLUDED
        //  - 34: Active SocietyAdmin without AdminID (legacy email/SocietyUserMapping only, Soc 1) -> EXCLUDED
        //  - 35: Active SuperAdmin -> INCLUDED globally
        db.PmAdminAccounts.AddRange(
            new PmAdminAccount { ID = 300, SocietyID = 1, Username = "a30", Email = "a30@test.local", Name = "A30", PasswordHash = "h", IsActive = true },
            new PmAdminAccount { ID = 301, SocietyID = 1, Username = "a31", Email = "a31@test.local", Name = "A31", PasswordHash = "h", IsActive = false },
            new PmAdminAccount { ID = 302, SocietyID = 1, Username = "a32", Email = "a32@test.local", Name = "A32", PasswordHash = "h", IsActive = true },
            new PmAdminAccount { ID = 303, SocietyID = 1, Username = "a33", Email = "a33@test.local", Name = "A33", PasswordHash = "h", IsActive = true });

        db.SysmUsers.AddRange(
            new SysmUser { Id = 30, AdminID = 300, UserName = "a30", Email = "a30@test.local", Password = "h", RoleId = 2, IsActive = true },
            new SysmUser { Id = 31, AdminID = 301, UserName = "a31", Email = "a31@test.local", Password = "h", RoleId = 2, IsActive = true },
            new SysmUser { Id = 32, AdminID = 302, UserName = "a32", Email = "a32@test.local", Password = "h", RoleId = 2, IsActive = false },
            new SysmUser { Id = 33, AdminID = 303, UserName = "a33", Email = "a33@test.local", Password = "h", RoleId = 4, IsActive = true },
            new SysmUser { Id = 34, AdminID = null, UserName = "legacy_admin", Email = "admin1@test.local", Password = "h", RoleId = 2, IsActive = true },
            new SysmUser { Id = 35, UserName = "sa2", Email = "sa2@test.local", Password = "h", RoleId = 1, IsActive = true });

        db.SocietyUserMappings.Add(new SocietyUserMapping { Id = 300, UserId = 34, SocietyId = 1, IsActive = true });
        await db.SaveChangesAsync();

        var soc1Resident = await db.Residents.SingleAsync(r => r.Id == 1);
        await service.CreateResidentRegistrationNotification(soc1Resident);

        // Expected: SuperAdmins (1, 35) + Active linked Soc 1 SocietyAdmins (2, 30); foreign Soc 2 admin (3) & 31,32,33,34 excluded
        var expectedSoc1Recipients = new[] { 1, 2, 30, 35 };
        var actualUserIds = await db.Notifications
            .Where(n => n.ResidentId == 1)
            .OrderBy(n => n.UserId)
            .Select(n => n.UserId)
            .ToListAsync();

        actualUserIds.Should().Equal(expectedSoc1Recipients);
        publisher.PushedUserIds.OrderBy(x => x).Should().Equal(expectedSoc1Recipients);
        db.SocietyUserMappings.AsNoTracking().Count().Should().Be(1); // zero writes to legacy SocietyUserMappings

        // Absent & ambiguous resident scopes emit zero notifications
        var unmappedResident = new Resident { Id = 500, UserId = 6, Name = "NoFlat", Status = "Pending" };
        db.Residents.Add(unmappedResident);
        await db.SaveChangesAsync();
        await service.CreateResidentRegistrationNotification(unmappedResident);
        (await db.Notifications.CountAsync(n => n.ResidentId == 500)).Should().Be(0);
    }

    // ────────────────────────────────────────────────────────────────────────
    // 1.5 Authentication & legacy password compatibility (A01-A03)
    // ────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Area1_5_Authentication_EnforcesStrictPmAdminHashVerification_AndDedicatedSecurityMapping()
    {
        await using var factory = new PremisusWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            // 1. Canonical SocietyAdmin whose PmAdminAccount holds non-hash plaintext -> MUST FAIL VerifyStrictHash
            db.PmAdminAccounts.Add(new PmAdminAccount
            {
                ID = 401, SocietyID = 1, Name = "Plaintext PM", Username = "pm_plain", Email = "pm_plain@test.local",
                PasswordHash = "PlainAdmin@1", IsActive = true, CreatedDate = DateTime.UtcNow
            });
            db.SysmUsers.Add(new SysmUser
            {
                Id = 401, AdminID = 401, UserName = "pm_plain", Email = "pm_plain@test.local",
                Password = "PlainAdmin@1", RoleId = 2, IsActive = true
            });

            // 2. SocietyAdmin whose PmAdminAccount has blank hash falls back to SysmUser plaintext & upgrades SysmUser
            db.PmAdminAccounts.Add(new PmAdminAccount
            {
                ID = 402, SocietyID = 2, Name = "Fallback PM", Username = "pm_fallback", Email = "pm_fallback@test.local",
                PasswordHash = "", IsActive = true, CreatedDate = DateTime.UtcNow
            });
            db.SysmUsers.Add(new SysmUser
            {
                Id = 402, AdminID = 402, UserName = "pm_fallback", Email = "pm_fallback@test.local",
                Password = "FallbackPlain@1", RoleId = 2, IsActive = true
            });

            // 3. SocietyAdmin without any PmAdminAccount (only SocietyUserMapping) -> rejected
            db.SysmUsers.Add(new SysmUser
            {
                Id = 403, AdminID = null, UserName = "pm_nomap", Email = "pm_nomap@test.local",
                Password = BCrypt.Net.BCrypt.HashPassword("Pass@123"), RoleId = 2, IsActive = true
            });
            db.SocietyUserMappings.Add(new SocietyUserMapping { Id = 403, UserId = 403, SocietyId = 1, IsActive = true });

            // 4. Security guard lacking dedicated SocietySecurityMapping (even with SocietyUserMapping) -> rejected
            db.SysmUsers.Add(new SysmUser
            {
                Id = 404, UserName = "sec_legacyonly", Email = "sec_legacyonly@test.local",
                Password = BCrypt.Net.BCrypt.HashPassword("Sec@123"), RoleId = 4, IsActive = true
            });
            db.SocietyUserMappings.Add(new SocietyUserMapping { Id = 404, UserId = 404, SocietyId = 1, IsActive = true });

            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();

        // Plaintext in PmAdminAccount.PasswordHash is strictly rejected
        var plainPmResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "pm_plain", password = "PlainAdmin@1" });
        plainPmResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Blank PmAdminAccount.PasswordHash falls back to SysmUser plaintext and upgrades SysmUser.Password to BCrypt
        var fallbackResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "pm_fallback", password = "FallbackPlain@1" });
        fallbackResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var verifyScope = factory.Services.CreateScope())
        {
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var upgraded = await verifyDb.SysmUsers.AsNoTracking().SingleAsync(u => u.Id == 402);
            upgraded.Password.Should().StartWith("$2");
        }

        // Legacy-only SocietyAdmin & Security (only SocietyUserMapping) are rejected with 401
        var noMapAdminResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "pm_nomap", password = "Pass@123" });
        noMapAdminResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var legacySecResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "sec_legacyonly", password = "Sec@123" });
        legacySecResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
