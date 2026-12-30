using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Premisus.IntegrationTests.Postgres;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Threading.Tasks;
using Xunit;

namespace Premisus.IntegrationTests;

/// <summary>
/// Phase A34 opt-in live PostgreSQL integration verification covering Phase 3 concurrency,
/// row locking, flat-number normalization & lookup, atomic rollback, and notification isolation.
/// Targets ONLY local <c>Premisus306_IntegrationTest</c> when <c>PREMISUS_PG_TEST_CONNECTION</c> is set.
/// </summary>
[Trait("Category", "PostgresIntegration")]
public class Phase3PostgresVerificationTests
{
    private sealed class SyntheticSocietyFixture
    {
        public PmAccount Society { get; init; } = null!;
        public WingMaster Wing { get; init; } = null!;
        public FloorMaster Floor1 { get; init; } = null!;
        public FloorMaster Floor2 { get; init; } = null!;
        public PmFlatConfig FlatConfig { get; init; } = null!;
        public PmSocietyWingFlatConfig WingFlatConfig { get; init; } = null!;
        public SysmUser SocietyAdminUser { get; init; } = null!;
        public PmAdminAccount SocietyAdminAccount { get; init; } = null!;
        public SysmUser SecurityUser { get; init; } = null!;
    }

    private sealed class NotificationFailingPostgresWebApplicationFactory : PostgresWebApplicationFactory
    {
        protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<INotificationService>();
                services.AddScoped<INotificationService, ThrowingNotificationService>();
            });
        }
    }

    private sealed class ThrowingNotificationService : INotificationService
    {
        public Task CreateResidentRegistrationNotification(Resident resident) =>
            throw new InvalidOperationException("Simulated notification channel failure.");

        public Task CreatePlannedVisitorCreatedNotification(VisitorRequest request) =>
            throw new InvalidOperationException("Simulated notification channel failure.");

        public Task CreateUnplannedVisitorNotification(VisitorRequest request) =>
            throw new InvalidOperationException("Simulated notification channel failure.");

        public Task CreateUnplannedVisitorApprovedNotification(VisitorRequest request) =>
            throw new InvalidOperationException("Simulated notification channel failure.");

        public Task CreateUnplannedVisitorRejectedNotification(VisitorRequest request) =>
            throw new InvalidOperationException("Simulated notification channel failure.");

        public Task CreateVisitorCheckedInNotification(VisitorRequest request) =>
            throw new InvalidOperationException("Simulated notification channel failure.");

        public Task CreateVisitorCheckedOutNotification(VisitorRequest request) =>
            throw new InvalidOperationException("Simulated notification channel failure.");
    }

    private static HttpClient CreateAuthorizedClient(
        PostgresWebApplicationFactory factory,
        int userId,
        string roleCode,
        int? societyId,
        int roleId)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", factory.IssueToken(userId, roleCode, societyId, roleId));
        return client;
    }

    private static async Task AssertConnectedToAuthorizedPostgresAsync(AppDbContext db)
    {
        db.Database.IsNpgsql().Should().BeTrue();
        var conn = db.Database.GetDbConnection();
        conn.Database.Should().Be(PostgresTestTargetValidator.ExpectedDatabaseName);
        if (conn.State != System.Data.ConnectionState.Open)
        {
            await conn.OpenAsync();
        }
    }

    private static async Task<SyntheticSocietyFixture> CreateSyntheticSocietyFixtureAsync(
        AppDbContext db,
        PostgresCreatedRecordTracker tracker,
        string prefix)
    {
        await AssertConnectedToAuthorizedPostgresAsync(db);
        var tag = PostgresTestIsolationHelper.CreateUniqueTag(prefix);

        var society = new PmAccount
        {
            SocName = $"PgTest Society {tag}",
            Code = $"PGT_{tag}",
            Email = $"soc_{tag}@pgtest.local",
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        db.PmAccounts.Add(society);
        await db.SaveChangesAsync();
        tracker.PmAccountIds.Add(society.ID);

        var wing = new WingMaster
        {
            SocietyID = society.ID,
            Code = $"W_{tag[..6]}",
            Name = $"Wing {tag}",
            IsActive = true
        };
        db.WingMasters.Add(wing);
        await db.SaveChangesAsync();
        tracker.WingIds.Add(wing.Id);

        var floor1 = new FloorMaster
        {
            SocietyID = society.ID,
            WingID = wing.Id,
            Code = "1",
            Name = $"Floor 1 {tag}",
            FloorNumber = 1,
            IsActive = true
        };
        var floor2 = new FloorMaster
        {
            SocietyID = society.ID,
            WingID = wing.Id,
            Code = "2",
            Name = $"Floor 2 {tag}",
            FloorNumber = 2,
            IsActive = true
        };
        var flatCfg = new PmFlatConfig
        {
            FlatNumber = $"101_{tag[..6]}",
            FlatTypeID = 1,
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        db.FloorMasters.AddRange(floor1, floor2);
        db.PmFlatConfigs.Add(flatCfg);
        await db.SaveChangesAsync();
        tracker.FloorIds.Add(floor1.Id);
        tracker.FloorIds.Add(floor2.Id);
        tracker.FlatConfigIds.Add(flatCfg.Id);

        var swfc = new PmSocietyWingFlatConfig
        {
            SocietyId = society.ID,
            WingId = wing.Id,
            FloorId = floor1.Id,
            FlatID = flatCfg.Id,
            FlatTypeId = 1,
            FlatNumber = flatCfg.FlatNumber,
            IsActive = true
        };
        db.PmSocietyWingFlatConfigs.Add(swfc);
        await db.SaveChangesAsync();
        tracker.SocietyWingFlatConfigIds.Add(swfc.Id);

        var pmAdmin = new PmAdminAccount
        {
            SocietyID = society.ID,
            Name = $"Admin {tag}",
            Username = $"adm_{tag}",
            Email = $"adm_{tag}@pgtest.local",
            PasswordHash = BCrypt.Net.BCrypt.HashPassword("PgTest@123"),
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        db.PmAdminAccounts.Add(pmAdmin);
        await db.SaveChangesAsync();
        tracker.PmAdminAccountIds.Add(pmAdmin.ID);

        var adminUser = new SysmUser
        {
            AdminID = pmAdmin.ID,
            UserName = pmAdmin.Username,
            Email = pmAdmin.Email,
            Password = pmAdmin.PasswordHash,
            RoleId = 2,
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        var secUser = new SysmUser
        {
            UserName = $"sec_{tag}",
            Email = $"sec_{tag}@pgtest.local",
            Password = BCrypt.Net.BCrypt.HashPassword("PgTest@123"),
            RoleId = 4,
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        db.SysmUsers.AddRange(adminUser, secUser);
        await db.SaveChangesAsync();
        tracker.SysmUserIds.Add(adminUser.Id);
        tracker.SysmUserIds.Add(secUser.Id);

        var secMap = new SocietySecurityMapping
        {
            SocietyID = society.ID,
            UserID = secUser.Id,
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        db.SocietySecurityMappings.Add(secMap);
        await db.SaveChangesAsync();
        tracker.SocietySecurityMappingIds.Add(secMap.ID);

        return new SyntheticSocietyFixture
        {
            Society = society,
            Wing = wing,
            Floor1 = floor1,
            Floor2 = floor2,
            FlatConfig = flatCfg,
            WingFlatConfig = swfc,
            SocietyAdminUser = adminUser,
            SocietyAdminAccount = pmAdmin,
            SecurityUser = secUser
        };
    }

    private static async Task<(Resident Resident, ResidentFlatMapping Mapping)> AddSyntheticResidentAsync(
        AppDbContext db,
        PostgresCreatedRecordTracker tracker,
        int configId,
        string name,
        string emailTag,
        string ownershipType,
        string status,
        bool isPrimary)
    {
        var user = new SysmUser
        {
            UserName = emailTag,
            Email = $"{emailTag}@pgtest.local",
            Password = BCrypt.Net.BCrypt.HashPassword("PgTest@123"),
            RoleId = 3,
            IsActive = true,
            CreatedDate = DateTime.UtcNow
        };
        db.SysmUsers.Add(user);
        await db.SaveChangesAsync();
        tracker.SysmUserIds.Add(user.Id);

        var resident = new Resident
        {
            UserId = user.Id,
            Name = name,
            Status = status,
            ApprovedBy = status == "Approved" ? 1 : null,
            CreatedDate = DateTime.UtcNow
        };
        db.Residents.Add(resident);
        await db.SaveChangesAsync();
        tracker.ResidentIds.Add(resident.Id);

        var mapping = new ResidentFlatMapping
        {
            ResidentId = resident.Id,
            SocietyWingFlatConfigId = configId,
            OwnershipType = ownershipType,
            IsPrimary = isPrimary,
            StartDate = DateTime.UtcNow,
            IsActive = true
        };
        db.ResidentFlatMappings.Add(mapping);
        await db.SaveChangesAsync();
        tracker.ResidentFlatMappingIds.Add(mapping.Id);

        return (resident, mapping);
    }

    private static async Task TrackAndCleanupSocietyArtifactsAsync(
        AppDbContext db,
        PostgresCreatedRecordTracker tracker,
        int societyId)
    {
        await AssertConnectedToAuthorizedPostgresAsync(db);

        var swfcIds = await db.PmSocietyWingFlatConfigs
            .Where(c => c.SocietyId == societyId)
            .Select(c => c.Id)
            .ToListAsync();
        tracker.SocietyWingFlatConfigIds.AddRange(swfcIds);

        var flatIds = await db.PmSocietyWingFlatConfigs
            .Where(c => c.SocietyId == societyId && c.FlatID > 0)
            .Select(c => c.FlatID)
            .ToListAsync();
        tracker.FlatConfigIds.AddRange(flatIds);

        var floorIds = await db.FloorMasters
            .Where(f => f.SocietyID == societyId)
            .Select(f => f.Id)
            .ToListAsync();
        tracker.FloorIds.AddRange(floorIds);

        var wingIds = await db.WingMasters
            .Where(w => w.SocietyID == societyId)
            .Select(w => w.Id)
            .ToListAsync();
        tracker.WingIds.AddRange(wingIds);

        var visitReqIds = await db.VisitorRequests
            .Where(r => r.SocietyId == societyId)
            .Select(r => r.Id)
            .ToListAsync();
        tracker.VisitorRequestIds.AddRange(visitReqIds);

        var visitIds = await db.VisitorVisits
            .Where(v => tracker.VisitorRequestIds.Contains(v.VisitorRequestId))
            .Select(v => v.Id)
            .ToListAsync();
        tracker.VisitorVisitIds.AddRange(visitIds);

        var notifIds = await db.Notifications
            .Where(n => (n.ResidentId.HasValue && tracker.ResidentIds.Contains(n.ResidentId.Value)) ||
                        tracker.SysmUserIds.Contains(n.UserId))
            .Select(n => n.Id)
            .ToListAsync();
        tracker.NotificationIds.AddRange(notifIds);

        await tracker.CleanupTrackedRecordsAsync(db);
    }

    // ────────────────────────────────────────────────────────────────────────
    // Test Group B — Resident Primary Concurrency (PostgreSQL Row Locking)
    // ────────────────────────────────────────────────────────────────────────

    [PostgresIntegrationFact]
    public async Task ResidentPrimary_ConcurrentApprovals_SerializeViaPostgresForUpdate_AssigningSinglePrimaryOwner()
    {
        using var factory = new PostgresWebApplicationFactory();
        var tracker = new PostgresCreatedRecordTracker();

        try
        {
            SyntheticSocietyFixture soc;
            int ownerAId;
            int ownerBId;

            using (var setupScope = factory.Services.CreateScope())
            {
                var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
                soc = await CreateSyntheticSocietyFixtureAsync(db, tracker, "CA");
                var tag = PostgresTestIsolationHelper.CreateUniqueTag("O");
                var (ownerA, _) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Owner A {tag}", $"oa_{tag}", "Owner", "Pending", isPrimary: false);
                var (ownerB, _) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Owner B {tag}", $"ob_{tag}", "Owner", "Pending", isPrimary: false);
                ownerAId = ownerA.Id;
                ownerBId = ownerB.Id;
            }

            using var admin1 = CreateAuthorizedClient(factory, soc.SocietyAdminUser.Id, AppRoles.SocietyAdmin, soc.Society.ID, 2);
            using var admin2 = CreateAuthorizedClient(factory, soc.SocietyAdminUser.Id, AppRoles.SocietyAdmin, soc.Society.ID, 2);

            var responses = await Task.WhenAll(
                admin1.PutAsync($"/api/Admin/approve/{ownerAId}", null),
                admin2.PutAsync($"/api/Admin/approve/{ownerBId}", null));

            responses[0].StatusCode.Should().Be(HttpStatusCode.OK);
            responses[1].StatusCode.Should().Be(HttpStatusCode.OK);

            using var verifyScope = factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var activeMappings = await verifyDb.ResidentFlatMappings.AsNoTracking()
                .Include(m => m.Resident)
                .Where(m => m.SocietyWingFlatConfigId == soc.WingFlatConfig.Id && m.IsActive)
                .ToListAsync();

            activeMappings.Should().HaveCount(2);
            activeMappings.Should().OnlyContain(m => m.Resident.Status == "Approved");
            activeMappings.Count(m => m.IsPrimary).Should().Be(1);
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (tracker.PmAccountIds.Count > 0)
            {
                await TrackAndCleanupSocietyArtifactsAsync(cleanupDb, tracker, tracker.PmAccountIds[0]);
            }
        }
    }

    [PostgresIntegrationFact]
    public async Task ResidentPrimary_ConcurrentDeactivationAndApproval_SerializeWithoutDeadlock_AndResolveValidPrimary()
    {
        using var factory = new PostgresWebApplicationFactory();
        var tracker = new PostgresCreatedRecordTracker();

        try
        {
            SyntheticSocietyFixture soc;
            int ownerAId;
            int ownerBId;
            int ownerCId;

            using (var setupScope = factory.Services.CreateScope())
            {
                var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
                soc = await CreateSyntheticSocietyFixtureAsync(db, tracker, "CD");
                var tag = PostgresTestIsolationHelper.CreateUniqueTag("D");
                var (ownerA, _) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Primary A {tag}", $"da_{tag}", "Owner", "Approved", isPrimary: true);
                var (ownerB, _) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Owner B {tag}", $"db_{tag}", "Owner", "Approved", isPrimary: false);
                var (ownerC, _) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Pending C {tag}", $"dc_{tag}", "Owner", "Pending", isPrimary: false);
                ownerAId = ownerA.Id;
                ownerBId = ownerB.Id;
                ownerCId = ownerC.Id;
            }

            using var admin1 = CreateAuthorizedClient(factory, soc.SocietyAdminUser.Id, AppRoles.SocietyAdmin, soc.Society.ID, 2);
            using var admin2 = CreateAuthorizedClient(factory, soc.SocietyAdminUser.Id, AppRoles.SocietyAdmin, soc.Society.ID, 2);

            // Passing successorResidentId=ownerBId is valid in both PostgreSQL lock orderings:
            // - Delete first -> B is sole candidate and equals successorResidentId -> B becomes primary; C approves non-primary.
            // - Approve first -> B & C remain -> Delete chooses B -> B becomes primary cleanly with zero deadlocks.
            var results = await Task.WhenAll(
                admin1.DeleteAsync($"/api/Resident/{ownerAId}?successorResidentId={ownerBId}"),
                admin2.PutAsync($"/api/Admin/approve/{ownerCId}", null));

            results[0].StatusCode.Should().Be(HttpStatusCode.OK);
            results[1].StatusCode.Should().Be(HttpStatusCode.OK);

            using var verifyScope = factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var mappings = await verifyDb.ResidentFlatMappings.AsNoTracking()
                .Include(m => m.Resident)
                .Where(m => m.SocietyWingFlatConfigId == soc.WingFlatConfig.Id)
                .ToListAsync();

            var departed = mappings.Single(m => m.ResidentId == ownerAId);
            departed.IsActive.Should().BeFalse();
            departed.IsPrimary.Should().BeFalse();
            departed.Resident.Status.Should().Be("Inactive");

            var active = mappings.Where(m => m.IsActive).ToList();
            active.Should().HaveCount(2);
            active.Single(m => m.ResidentId == ownerBId).IsPrimary.Should().BeTrue();
            active.Single(m => m.ResidentId == ownerCId).IsPrimary.Should().BeFalse();
            active.Single(m => m.ResidentId == ownerCId).Resident.Status.Should().Be("Approved");
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (tracker.PmAccountIds.Count > 0)
            {
                await TrackAndCleanupSocietyArtifactsAsync(cleanupDb, tracker, tracker.PmAccountIds[0]);
            }
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Test Group C — Flat-Number Uniqueness & Floor-Disambiguated Lookup
    // ────────────────────────────────────────────────────────────────────────

    [PostgresIntegrationFact]
    public async Task FlatNumberUniqueness_LivePostgresCollation_EnforcesNormalizedFloorKey_AndDisambiguatesVisitorLookup()
    {
        using var factory = new PostgresWebApplicationFactory();
        var tracker = new PostgresCreatedRecordTracker();

        try
        {
            SyntheticSocietyFixture soc;
            int reusableFlatId;

            using (var setupScope = factory.Services.CreateScope())
            {
                var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
                soc = await CreateSyntheticSocietyFixtureAsync(db, tracker, "FU");
                var extraFlat = new PmFlatConfig
                {
                    FlatNumber = "A-201",
                    FlatTypeID = 2,
                    IsActive = true,
                    CreatedDate = DateTime.UtcNow
                };
                db.PmFlatConfigs.Add(extraFlat);
                await db.SaveChangesAsync();
                tracker.FlatConfigIds.Add(extraFlat.Id);
                reusableFlatId = extraFlat.Id;
            }

            using var padmin = CreateAuthorizedClient(factory, 1, AppRoles.SuperAdmin, null, 1);
            using var security = CreateAuthorizedClient(factory, soc.SecurityUser.Id, AppRoles.Security, soc.Society.ID, 4);

            // 1. Create "A-201" on Floor 1
            var createF1 = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
            {
                SocietyId = soc.Society.ID,
                WingId = soc.Wing.Id,
                FloorId = soc.Floor1.Id,
                Code = "A-201",
                TypeId = 2
            });
            createF1.StatusCode.Should().Be(HttpStatusCode.OK);

            // 2. Duplicate "a-201" and " a-201 " via CreateFlatAsync -> 409 Conflict under live PostgreSQL collation
            (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
            {
                SocietyId = soc.Society.ID,
                WingId = soc.Wing.Id,
                FloorId = soc.Floor1.Id,
                Code = "a-201",
                TypeId = 3
            })).StatusCode.Should().Be(HttpStatusCode.Conflict);

            (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
            {
                SocietyId = soc.Society.ID,
                WingId = soc.Wing.Id,
                FloorId = soc.Floor1.Id,
                Code = " a-201 ",
                TypeId = 4
            })).StatusCode.Should().Be(HttpStatusCode.Conflict);

            // 3. Duplicate via AddMappingAsync -> 409 Conflict
            (await padmin.PostAsJsonAsync($"/api/padmin/societies/{soc.Society.ID}/mappings", new CreateSocietyMappingDto
            {
                WingId = soc.Wing.Id,
                FloorId = soc.Floor1.Id,
                FlatId = reusableFlatId,
                FlatTypeId = 2,
                FlatNumber = " a-201 "
            })).StatusCode.Should().Be(HttpStatusCode.Conflict);

            // 4. Same flat number "a-201" allowed on Floor 2 in same Society + Wing
            var createF2 = await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
            {
                SocietyId = soc.Society.ID,
                WingId = soc.Wing.Id,
                FloorId = soc.Floor2.Id,
                Code = "a-201",
                TypeId = 2
            });
            createF2.StatusCode.Should().Be(HttpStatusCode.OK);

            // 5. Reactivation of inactive mapping is allowed cleanly on free floor and blocked when colliding
            int f1A201ConfigId;
            int f2A201ConfigId;
            using (var lookupScope = factory.Services.CreateScope())
            {
                var db = lookupScope.ServiceProvider.GetRequiredService<AppDbContext>();
                f1A201ConfigId = await db.PmSocietyWingFlatConfigs
                    .Where(c => c.SocietyId == soc.Society.ID && c.FloorId == soc.Floor1.Id && c.FlatNumber == "A-201")
                    .Select(c => c.Id)
                    .SingleAsync();
                f2A201ConfigId = await db.PmSocietyWingFlatConfigs
                    .Where(c => c.SocietyId == soc.Society.ID && c.FloorId == soc.Floor2.Id && c.FlatNumber == "a-201")
                    .Select(c => c.Id)
                    .SingleAsync();

                var rTag = PostgresTestIsolationHelper.CreateUniqueTag("LU");
                await AddSyntheticResidentAsync(db, tracker, f1A201ConfigId, $"F1 Resident {rTag}", $"f1_{rTag}", "Owner", "Approved", isPrimary: true);
                await AddSyntheticResidentAsync(db, tracker, f2A201ConfigId, $"F2 Resident {rTag}", $"f2_{rTag}", "Owner", "Approved", isPrimary: true);
            }

            // Text lookup without floorId returns 409 Conflict across multiple floors
            var ambiguousLookup = await security.GetAsync($"/api/Visitor/lookup?wing={Uri.EscapeDataString(soc.Wing.Code)}&flatNo=a-201");
            ambiguousLookup.StatusCode.Should().Be(HttpStatusCode.Conflict);

            // Disambiguating with floorId returns exact Floor 2 resident and flat config
            var floor2Lookup = await security.GetAsync($"/api/Visitor/lookup?wing={Uri.EscapeDataString(soc.Wing.Code)}&flatNo=a-201&floorId={soc.Floor2.Id}");
            floor2Lookup.StatusCode.Should().Be(HttpStatusCode.OK);
            var floor2Resident = await floor2Lookup.Content.ReadFromJsonAsync<ResidentLookupResponseDto>();
            floor2Resident.Should().NotBeNull();
            floor2Resident!.Name.Should().Contain("F2 Resident");
            floor2Resident.SocietyWingFlatConfigId.Should().Be(f2A201ConfigId);
            floor2Resident.FlatNo.Should().Be("a-201");

            // Deactivate Floor 2 config -> reactivate cleanly -> create second flat on Floor 2 with type 3 -> test reactivation block
            (await padmin.DeleteAsync($"/api/padmin/societies/{soc.Society.ID}/wings/{soc.Wing.Id}/floors/{soc.Floor2.Id}/flats/{f2A201ConfigId}"))
                .StatusCode.Should().Be(HttpStatusCode.OK);

            // Reactivate via AddMappingAsync (no collision present -> succeeds 200 OK)
            var reactivated = await padmin.PostAsJsonAsync($"/api/padmin/societies/{soc.Society.ID}/mappings", new CreateSocietyMappingDto
            {
                WingId = soc.Wing.Id,
                FloorId = soc.Floor2.Id,
                FlatTypeId = 2
            });
            reactivated.StatusCode.Should().Be(HttpStatusCode.OK);

            // Deactivate again, claim "A-201" under FlatTypeId = 3, then reactivation of FlatTypeId = 2 must return 409 Conflict
            (await padmin.DeleteAsync($"/api/padmin/societies/{soc.Society.ID}/wings/{soc.Wing.Id}/floors/{soc.Floor2.Id}/flats/{f2A201ConfigId}"))
                .StatusCode.Should().Be(HttpStatusCode.OK);
            (await padmin.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
            {
                SocietyId = soc.Society.ID,
                WingId = soc.Wing.Id,
                FloorId = soc.Floor2.Id,
                Code = "A-201",
                TypeId = 3
            })).StatusCode.Should().Be(HttpStatusCode.OK);

            var reactivateBlocked = await padmin.PostAsJsonAsync($"/api/padmin/societies/{soc.Society.ID}/mappings", new CreateSocietyMappingDto
            {
                WingId = soc.Wing.Id,
                FloorId = soc.Floor2.Id,
                FlatTypeId = 2
            });
            reactivateBlocked.StatusCode.Should().Be(HttpStatusCode.Conflict);
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (tracker.PmAccountIds.Count > 0)
            {
                await TrackAndCleanupSocietyArtifactsAsync(cleanupDb, tracker, tracker.PmAccountIds[0]);
            }
        }
    }

    // ────────────────────────────────────────────────────────────────────────
    // Test Group D — Transaction Rollback & Notification Isolation
    // ────────────────────────────────────────────────────────────────────────

    [PostgresIntegrationFact]
    public async Task ResidentSuccession_RejectedDeactivation_RollsBackCompletelyInLivePostgres()
    {
        using var factory = new PostgresWebApplicationFactory();
        var tracker = new PostgresCreatedRecordTracker();

        try
        {
            SyntheticSocietyFixture soc;
            int owner1Id;
            int owner1UserId;
            int owner1MapId;

            using (var setupScope = factory.Services.CreateScope())
            {
                var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
                soc = await CreateSyntheticSocietyFixtureAsync(db, tracker, "RB");
                var tag = PostgresTestIsolationHelper.CreateUniqueTag("R");
                var (o1, o1Map) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Owner 1 {tag}", $"r1_{tag}", "Owner", "Approved", isPrimary: true);
                await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Owner 2 {tag}", $"r2_{tag}", "Owner", "Approved", isPrimary: false);
                await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Owner 3 {tag}", $"r3_{tag}", "Owner", "Approved", isPrimary: false);
                owner1Id = o1.Id;
                owner1UserId = o1.UserId!.Value;
                owner1MapId = o1Map.Id;
            }

            using var admin = CreateAuthorizedClient(factory, soc.SocietyAdminUser.Id, AppRoles.SocietyAdmin, soc.Society.ID, 2);

            (await admin.DeleteAsync($"/api/Resident/{owner1Id}")).StatusCode.Should().Be(HttpStatusCode.Conflict);
            (await admin.DeleteAsync($"/api/Resident/{owner1Id}?successorResidentId=99999999")).StatusCode.Should().Be(HttpStatusCode.BadRequest);

            using var verifyScope = factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var r1 = await verifyDb.Residents.AsNoTracking().SingleAsync(r => r.Id == owner1Id);
            var u1 = await verifyDb.SysmUsers.AsNoTracking().SingleAsync(u => u.Id == owner1UserId);
            var m1 = await verifyDb.ResidentFlatMappings.AsNoTracking().SingleAsync(m => m.Id == owner1MapId);

            r1.Status.Should().Be("Approved");
            u1.IsActive.Should().BeTrue();
            m1.IsActive.Should().BeTrue();
            m1.IsPrimary.Should().BeTrue();
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (tracker.PmAccountIds.Count > 0)
            {
                await TrackAndCleanupSocietyArtifactsAsync(cleanupDb, tracker, tracker.PmAccountIds[0]);
            }
        }
    }

    [PostgresIntegrationFact]
    public async Task VisitorWorkflow_PostCommitNotificationFailure_PreservesCommittedPostgresRecord()
    {
        using var factory = new NotificationFailingPostgresWebApplicationFactory();
        var tracker = new PostgresCreatedRecordTracker();

        try
        {
            SyntheticSocietyFixture soc;
            int residentUserId;

            using (var setupScope = factory.Services.CreateScope())
            {
                var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
                soc = await CreateSyntheticSocietyFixtureAsync(db, tracker, "NI");
                var tag = PostgresTestIsolationHelper.CreateUniqueTag("V");
                var (resident, _) = await AddSyntheticResidentAsync(
                    db, tracker, soc.WingFlatConfig.Id, $"Planner {tag}", $"p_{tag}", "Owner", "Approved", isPrimary: true);
                residentUserId = resident.UserId!.Value;
            }

            using var client = CreateAuthorizedClient(factory, residentUserId, AppRoles.Resident, soc.Society.ID, roleId: 3);

            var resp = await client.PostAsJsonAsync("/api/Visitor/planned", new CreatePlannedVisitorRequestDto
            {
                VisitorName = "Planned PG Guest",
                VisitorPhone = "9876543210",
                Purpose = "PostgreSQL notification isolation verification"
            });

            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            var payload = await resp.Content.ReadFromJsonAsync<PlannedVisitorResponseDto>();
            payload.Should().NotBeNull();
            payload!.VisitorRequestId.Should().BeGreaterThan(0);

            using var verifyScope = factory.Services.CreateScope();
            var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var saved = await verifyDb.VisitorRequests.AsNoTracking()
                .SingleOrDefaultAsync(r => r.Id == payload.VisitorRequestId);
            saved.Should().NotBeNull();
            saved!.SocietyId.Should().Be(soc.Society.ID);
            saved.VisitorName.Should().Be("Planned PG Guest");
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (tracker.PmAccountIds.Count > 0)
            {
                await TrackAndCleanupSocietyArtifactsAsync(cleanupDb, tracker, tracker.PmAccountIds[0]);
            }
        }
    }
}
