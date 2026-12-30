using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Application.Features.Authentication.DTOs;
using Premisus.Application.Features.NotificationManagement.DTOs;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Premisus.IntegrationTests;

[Trait("Category", "Integration")]
public class ResidentAndSecurityIntegrationTests : IClassFixture<PremisusWebApplicationFactory>
{
    private readonly PremisusWebApplicationFactory _factory;

    public ResidentAndSecurityIntegrationTests(PremisusWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClient(string? token = null)
    {
        var client = _factory.CreateClient();
        if (!string.IsNullOrWhiteSpace(token))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }

    [Fact]
    public async Task AdminController_GateStaffAndResidentWorkflows_PreserveContractsAndIsolation()
    {
        using var anonClient = CreateClient();
        var adminLoginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto
        {
            UserName = "admin1",
            Password = "Admin@123"
        });
        adminLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var loginDoc = JsonDocument.Parse(await adminLoginResp.Content.ReadAsStringAsync());
        var admin1Token = loginDoc.RootElement.GetProperty("token").GetString()!;
        using var admin1Client = CreateClient(admin1Token);

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var guardEmail = $"guard_{suffix}@test.local";
        var guardName = $"Guard_{suffix}";

        // 1. Register gate security staff
        var createGuardResp = await admin1Client.PostAsJsonAsync("/api/Admin/gate-staff", new CreateSecurityUserDto
        {
            Name = guardName,
            Email = guardEmail,
            Password = "GuardPassword@123"
        });
        createGuardResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createGuardJson = await createGuardResp.Content.ReadAsStringAsync();
        createGuardJson.Should().Contain("Gate security staff created successfully.");
        createGuardJson.Should().Contain(guardEmail);

        // 2. Get gate security staff list
        var staffList = await admin1Client.GetFromJsonAsync<List<GateStaffResponseDto>>("/api/Admin/gate-staff");
        staffList.Should().NotBeNull();
        staffList!.Should().Contain(g => g.Email == guardEmail && g.Role == "Security" && g.IsActive);

        // 3. Newly created gate security staff can log in via /api/Auth/login
        var guardLoginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto
        {
            UserName = guardEmail,
            Password = "GuardPassword@123"
        });
        guardLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var guardLoginJson = await guardLoginResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(guardLoginJson))
        {
            doc.RootElement.GetProperty("role").GetString().Should().Be(AppRoles.Security);
            doc.RootElement.GetProperty("societyId").GetInt32().Should().Be(1);
        }

        // 4. Register resident by SocietyAdmin in own society -> Approved; cross-society flat rejected
        var crossResidentResp = await admin1Client.PostAsJsonAsync("/api/Admin/resident", new CreateResidentUserDto
        {
            Name = "Cross Society",
            Email = $"cross_{suffix}@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 2 // Belongs to Society 2
        });
        crossResidentResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var ownResidentResp = await admin1Client.PostAsJsonAsync("/api/Admin/resident", new CreateResidentUserDto
        {
            Name = $"ApprovedByAdmin {suffix}",
            Email = $"adminres_{suffix}@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 1
        });
        ownResidentResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdResident = await ownResidentResp.Content.ReadFromJsonAsync<ResidentResponseDto>();
        createdResident.Should().NotBeNull();
        createdResident!.Status.Should().Be("Approved");

        // 5. Public resident signup -> appears in pendingResidents -> SocietyAdmin approves -> appears in ApprovedResidents
        var pendingEmail = $"pending_{suffix}@test.local";
        var signupResp = await anonClient.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = $"Pending {suffix}",
            Email = pendingEmail,
            Password = "Password@123",
            SocietyWingFlatConfigId = 1,
            OwnershipType = "Tenant"
        });
        signupResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var pendingList = await admin1Client.GetFromJsonAsync<List<PendingResidentDto>>("/api/Admin/pendingResidents");
        var pendingTarget = pendingList!.Single(p => p.Name == $"Pending {suffix}");

        // Society 2 Admin cannot approve Society 1's pending resident
        var admin2Token = _factory.IssueToken(3, AppRoles.SocietyAdmin, societyId: 2, roleId: 2);
        using var admin2Client = CreateClient(admin2Token);
        (await admin2Client.PutAsync($"/api/Admin/approve/{pendingTarget.Id}", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Society 1 Admin approves pending resident
        var approveResp = await admin1Client.PutAsync($"/api/Admin/approve/{pendingTarget.Id}", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await approveResp.Content.ReadAsStringAsync()).Should().Contain("Resident approved successfully.");

        var approvedList = await admin1Client.GetFromJsonAsync<List<PendingResidentDto>>("/api/Admin/ApprovedResidents");
        approvedList!.Should().Contain(p => p.Id == pendingTarget.Id && p.Status == "Approved");
    }

    [Fact]
    public async Task ResidentController_AndSecurityController_PreserveCrudAndAlertContracts()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var superClient = CreateClient(superToken);

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var addResp = await superClient.PostAsJsonAsync("/api/Resident", new CreateResidentDto
        {
            Name = $"Direct {suffix}",
            Email = $"direct_{suffix}@test.local",
            Wing = "A",
            FlatNo = 101,
            Role = AppRoles.Resident,
            Password = "Password@123"
        });
        addResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var added = await addResp.Content.ReadFromJsonAsync<ResidentResponseDto>();
        added.Should().NotBeNull();
        added!.Status.Should().Be("Pending");

        var updateResp = await superClient.PutAsJsonAsync($"/api/Resident/{added.Id}", new UpdateResidentDto
        {
            Name = $"Updated {suffix}",
            Address = "Unit 10",
            Parking = true,
            NoofParking = 2
        });
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<ResidentResponseDto>();
        updated!.Name.Should().Be($"Updated {suffix}");

        var deleteResp = await superClient.DeleteAsync($"/api/Resident/{added.Id}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await deleteResp.Content.ReadAsStringAsync()).Should().Contain("Deleted Successfully");

        // SecurityController alert endpoints
        var securityToken = _factory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);
        using var secClient = CreateClient(securityToken);
        var alertsGetResp = await secClient.GetAsync("/api/Security/alerts");
        alertsGetResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await alertsGetResp.Content.ReadAsStringAsync()).Should().Be("[]");

        var alertPostResp = await secClient.PostAsJsonAsync("/api/Security/alerts", new CreateSocietyAlertDto
        {
            Title = "Test",
            Message = "Alert",
            AlertType = "General"
        });
        alertPostResp.StatusCode.Should().Be(HttpStatusCode.NotImplemented);
    }

    [Fact]
    public async Task PAdminController_CreateSocietyAdmin_ProvisionsCanonicalAdminLoginTenantAndDetectsConflicts()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClient(superToken);
        using var anonClient = CreateClient();

        // Fresh societies verify canonical provisioning (up to 2 active admins) and legacy route validation

        // Legacy route without societyId rejects rather than binding societyId = 0
        var missingSocResp = await client.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            userName = "nosoc",
            email = "nosoc@test.local",
            password = "Password@123"
        });
        missingSocResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Create two fresh societies to verify both routes canonically
        var socResp1 = await client.PostAsJsonAsync("/api/PmAccount", new { socName = $"Canon Soc 1 {Guid.NewGuid():N}"[..20], isActive = true });
        socResp1.StatusCode.Should().Be(HttpStatusCode.OK);
        var soc1Id = JsonDocument.Parse(await socResp1.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var routeAdminEmail = $"socadmin_{suffix}@test.local";
        var createResp = await client.PostAsJsonAsync($"/api/padmin/societies/{soc1Id}/admin", new
        {
            userName = $"socadmin_{suffix}",
            email = routeAdminEmail,
            password = "Password@123"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Resulting SocietyAdmin authenticates via AuthService and resolves TenantContext
        var loginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto
        {
            UserName = routeAdminEmail,
            Password = "Password@123"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var loginDoc = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync());
        var token = loginDoc.RootElement.GetProperty("token").GetString()!;
        loginDoc.RootElement.GetProperty("role").GetString().Should().Be(AppRoles.SocietyAdmin);
        loginDoc.RootElement.GetProperty("societyId").GetInt32().Should().Be(soc1Id);

        using var newAdminClient = CreateClient(token);
        var pendingResp = await newAdminClient.GetAsync("/api/Admin/pendingResidents");
        pendingResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Second admin on same society succeeds (max 2 active admins allowed), and third is rejected with 409 Conflict
        var secondAdminResp = await client.PostAsJsonAsync($"/api/padmin/societies/{soc1Id}/admin", new
        {
            userName = $"socadmin2_{suffix}",
            email = $"socadmin2_{suffix}@test.local",
            password = "Password@123"
        });
        secondAdminResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var conflictResp = await client.PostAsJsonAsync($"/api/padmin/societies/{soc1Id}/admin", new
        {
            userName = $"socadmin3_{suffix}",
            email = $"socadmin3_{suffix}@test.local",
            password = "Password@123"
        });
        conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Legacy /api/padmin/society-admin route with valid body societyId delegates canonically
        var socResp2 = await client.PostAsJsonAsync("/api/PmAccount", new { socName = $"Canon Soc 2 {Guid.NewGuid():N}"[..20], isActive = true });
        var soc2Id = JsonDocument.Parse(await socResp2.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
        var legacyEmail = $"legadmin_{suffix}@test.local";
        var legacyResp = await client.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = soc2Id,
            userName = $"legadmin_{suffix}",
            email = legacyEmail,
            password = "Password@123"
        });
        legacyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var legacyLoginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto
        {
            UserName = legacyEmail,
            Password = "Password@123"
        });
        legacyLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        JsonDocument.Parse(await legacyLoginResp.Content.ReadAsStringAsync()).RootElement.GetProperty("societyId").GetInt32().Should().Be(soc2Id);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.SocietyUserMappings.Should().BeEmpty();
        db.PmAdminAccounts.Any(a => a.SocietyID == soc1Id && a.Email == routeAdminEmail).Should().BeTrue();
        db.PmAdminAccounts.Any(a => a.SocietyID == soc2Id && a.Email == legacyEmail).Should().BeTrue();
    }

    [Fact]
    public async Task ResidentSoftDeactivation_PreservesHistoryBlocksAccessAndLogin_AndEnforcesTenantScope()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        var admin1Token = _factory.IssueToken(2, AppRoles.SocietyAdmin, societyId: 1, roleId: 2);
        var admin2Token = _factory.IssueToken(3, AppRoles.SocietyAdmin, societyId: 2, roleId: 2);
        using var superClient = CreateClient(superToken);
        using var admin1Client = CreateClient(admin1Token);
        using var admin2Client = CreateClient(admin2Token);
        using var anonClient = CreateClient();

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var resEmail = $"softdel_{suffix}@test.local";
        var securityToken = _factory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);
        using var securityClient = CreateClient(securityToken);

        // Create a dedicated flat config in Society 1 so Visitor/lookup exclusively resolves this resident
        using var configScope = _factory.Services.CreateScope();
        var configDb = configScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var flatCfg = new PmFlatConfig { FlatNumber = $"SD-{suffix}", FlatTypeID = 1, IsActive = true, CreatedDate = DateTime.UtcNow };
        configDb.PmFlatConfigs.Add(flatCfg);
        await configDb.SaveChangesAsync();
        var dedicatedMapping = new PmSocietyWingFlatConfig
        {
            SocietyId = 1,
            WingId = 1,
            FloorId = 1,
            FlatTypeId = 1,
            FlatID = flatCfg.Id,
            FlatNumber = $"SD-{suffix}",
            IsActive = true
        };
        configDb.PmSocietyWingFlatConfigs.Add(dedicatedMapping);
        await configDb.SaveChangesAsync();
        var dedicatedConfigId = dedicatedMapping.Id;

        // 1. Self-register resident (writes Notification), approve, create visitor history + second active mapping
        var signupResp = await anonClient.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = $"Soft Delete Target {suffix}",
            Email = resEmail,
            Password = "Password@123",
            SocietyWingFlatConfigId = dedicatedConfigId,
            OwnershipType = "Owner"
        });
        signupResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var pendingBefore = await admin1Client.GetFromJsonAsync<List<PendingResidentDto>>("/api/Admin/pendingResidents");
        var residentId = pendingBefore!.Single(p => p.Name == $"Soft Delete Target {suffix}").Id;

        var approveResp = await admin1Client.PutAsync($"/api/Admin/approve/{residentId}", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Security lookup resolves the approved resident prior to deactivation
        (await securityClient.GetAsync($"/api/Visitor/lookup?wingId=1&floorId=1&flatId={dedicatedConfigId}")).StatusCode.Should().Be(HttpStatusCode.OK);

        // Resident logs in before deactivation and creates a planned visitor request + multi-flat mapping
        var beforeLogin = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto { UserName = resEmail, Password = "Password@123" });
        beforeLogin.StatusCode.Should().Be(HttpStatusCode.OK);
        var residentToken = JsonDocument.Parse(await beforeLogin.Content.ReadAsStringAsync()).RootElement.GetProperty("token").GetString()!;
        using var residentClient = CreateClient(residentToken);

        var plannedResp = await residentClient.PostAsJsonAsync("/api/Visitor/planned", new CreatePlannedVisitorRequestDto
        {
            VisitorName = $"Historic Guest {suffix}"
        });
        plannedResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.ResidentFlatMappings.Add(new ResidentFlatMapping
            {
                ResidentId = residentId,
                SocietyWingFlatConfigId = 1,
                OwnershipType = "Tenant",
                IsPrimary = false,
                StartDate = DateTime.UtcNow,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        // Cross-society delete is rejected with 404
        (await admin2Client.DeleteAsync($"/api/Resident/{residentId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 2. Soft-deactivate resident via DELETE /api/Resident/{id}
        var deleteResp = await admin1Client.DeleteAsync($"/api/Resident/{residentId}");
        deleteResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await deleteResp.Content.ReadAsStringAsync()).Should().Contain("Deleted Successfully");

        // Repeated delete behaves consistently (404 NotFound)
        (await admin1Client.DeleteAsync($"/api/Resident/{residentId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // 3. Deactivated resident cannot log in, use old JWT, appear in active listings, or resolve in visitor lookup
        var afterLogin = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto { UserName = resEmail, Password = "Password@123" });
        afterLogin.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        (await residentClient.GetAsync("/api/Resident")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.GetAsync("/api/Visitor/resident")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.GetAsync("/api/Notification")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.GetAsync("/api/Notification/unread-count")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.PostAsync("/api/Notification/1/read", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.PostAsync("/api/Notification/read-all", null)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await admin1Client.GetAsync($"/api/Resident/{residentId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await superClient.GetAsync($"/api/Resident/{residentId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await securityClient.GetAsync($"/api/Visitor/lookup?wingId=1&floorId=1&flatId={dedicatedConfigId}")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var pendingAfter = await admin1Client.GetFromJsonAsync<List<PendingResidentDto>>("/api/Admin/pendingResidents");
        pendingAfter!.Should().NotContain(r => r.Id == residentId);
        var approvedList = await admin1Client.GetFromJsonAsync<List<PendingResidentDto>>("/api/Admin/ApprovedResidents");
        approvedList!.Should().NotContain(r => r.Id == residentId);

        // 4. Historical visitor & notification records remain intact and readable
        var history = await admin1Client.GetFromJsonAsync<List<VisitorRequestResponseDto>>("/api/Visitor/society/history");
        history!.Should().Contain(v => v.ResidentId == residentId && v.VisitorName == $"Historic Guest {suffix}");

        var adminNotifs = await admin1Client.GetFromJsonAsync<List<NotificationItemDto>>("/api/Notification");
        adminNotifs!.Should().Contain(n => n.ResidentId == residentId);

        // Verify persisted DB state directly (zero deleted records)
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var residentEntity = await db.Residents.Include(r => r.User).Include(r => r.FlatMappings).FirstAsync(r => r.Id == residentId);
            residentEntity.Status.Should().Be("Inactive");
            residentEntity.User!.IsActive.Should().BeFalse();
            residentEntity.FlatMappings.Should().HaveCountGreaterOrEqualTo(2);
            residentEntity.FlatMappings.Should().OnlyContain(m => !m.IsActive && m.EndDate.HasValue);
            db.VisitorRequests.Any(v => v.ResidentId == residentId).Should().BeTrue();
            db.Notifications.Any(n => n.ResidentId == residentId).Should().BeTrue();
        }
    }

    [Fact]
    public async Task UnifiedSocietyAdmin_EnforcesCrossEndpointDuplicateProtectionConflictsAuthAndIsolation()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var superClient = CreateClient(superToken);
        using var anonClient = CreateClient();

        async Task<int> CreateFreshSocietyAsync(string label)
        {
            var resp = await superClient.PostAsJsonAsync("/api/PmAccount", new { socName = label, isActive = true });
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
        }

        var suffix = Guid.NewGuid().ToString("N")[..6];
        var socA = await CreateFreshSocietyAsync($"UnifiedA {suffix}");
        var socB = await CreateFreshSocietyAsync($"UnifiedB {suffix}");
        var socC = await CreateFreshSocietyAsync($"UnifiedC {suffix}");

        // 1. Order A: First via POST /api/PmAdminAccount -> subsequent PAdmin routes return 409
        var adminAEmail = $"ua_{suffix}@test.local";
        var adminAUser = $"ua_{suffix}";
        var firstAResp = await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socA,
            name = "Admin A",
            email = adminAEmail,
            phone = "9990001111",
            username = adminAUser,
            password = "Password@123"
        });
        firstAResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstAJson = await firstAResp.Content.ReadAsStringAsync();
        firstAJson.Should().Contain($"\"societyID\":{socA}");
        firstAJson.Should().Contain($"\"username\":\"{adminAUser}\"");
        firstAJson.Should().NotContainEquivalentOf("passwordHash");

        // Second active admin via /api/padmin/societies/{id}/admin succeeds (2 total); third via /api/padmin/society-admin returns 409
        (await superClient.PostAsJsonAsync($"/api/padmin/societies/{socA}/admin", new
        {
            userName = $"ua2_{suffix}",
            email = $"ua2_{suffix}@test.local",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = socA,
            userName = $"ua3_{suffix}",
            email = $"ua3_{suffix}@test.local",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 2. Order B: First via POST /api/padmin/societies/{id}/admin -> second via legacy succeeds (2 total) -> third via PmAdminAccount returns 409
        var adminBEmail = $"ub_{suffix}@test.local";
        var firstBResp = await superClient.PostAsJsonAsync($"/api/padmin/societies/{socB}/admin", new
        {
            userName = $"ub_{suffix}",
            email = adminBEmail,
            password = "Password@123"
        });
        firstBResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var firstBBody = await firstBResp.Content.ReadAsStringAsync();
        firstBBody.Should().Contain("\"message\":\"SocietyAdmin created and assigned successfully.\"");
        firstBBody.Should().Contain($"\"societyId\":{socB}");

        (await superClient.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = socB,
            userName = $"ub2_{suffix}",
            email = $"ub2_{suffix}@test.local",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socB,
            name = "Admin B3",
            email = $"ub3_{suffix}@test.local",
            username = $"ub3_{suffix}",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await superClient.PostAsJsonAsync($"/api/padmin/societies/{socB}/admin", new
        {
            userName = $"ub4_{suffix}",
            email = $"ub4_{suffix}@test.local",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 3. Society scoping & duplicate email / username checks leave zero partial records on failure
        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socC,
            name = "DupEmail",
            email = adminAEmail.ToUpperInvariant(),
            username = $"uc_unique_{suffix}",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await superClient.PostAsJsonAsync($"/api/padmin/societies/{socC}/admin", new
        {
            userName = adminAUser.ToUpperInvariant(),
            email = $"uc_unique_{suffix}@test.local",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Nonexistent society -> 404 NotFound across endpoints
        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = 999999,
            name = "Missing",
            email = $"missing_{suffix}@test.local",
            username = $"missing_{suffix}",
            password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Society C remains unblocked and can provision via /api/padmin/society-admin
        var socCResp = await superClient.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = socC,
            userName = $"uc_{suffix}",
            email = $"uc_{suffix}@test.local",
            password = "Password@123"
        });
        socCResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Verify failed conflicts left zero partial rows for Society C before final valid call, and Auth + TenantContext + isolation work for Admin A
        var loginA = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto { UserName = adminAEmail, Password = "Password@123" });
        loginA.StatusCode.Should().Be(HttpStatusCode.OK);
        var loginDoc = JsonDocument.Parse(await loginA.Content.ReadAsStringAsync()).RootElement;
        loginDoc.GetProperty("role").GetString().Should().Be(AppRoles.SocietyAdmin);
        loginDoc.GetProperty("societyId").GetInt32().Should().Be(socA);

        var adminAToken = loginDoc.GetProperty("token").GetString()!;
        using var adminAClient = CreateClient(adminAToken);
        (await adminAClient.GetAsync("/api/Admin/pendingResidents")).StatusCode.Should().Be(HttpStatusCode.OK);
        // Cross-society resident 2 (Society 2) is inaccessible
        (await adminAClient.GetAsync("/api/Resident/2")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await adminAClient.PutAsync("/api/Admin/approve/2", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using var verifyScope = _factory.Services.CreateScope();
        var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.PmAdminAccounts.Count(a => a.SocietyID == socC).Should().Be(1);
        db.SysmUsers.Count(u => u.Email == $"uc_{suffix}@test.local").Should().Be(1);
        db.SysmUsers.Any(u => u.Email == $"uc_unique_{suffix}@test.local").Should().BeFalse();
        db.SysmUsers.Any(u => u.UserName == $"uc_unique_{suffix}").Should().BeFalse();
    }

    [Fact]
    public async Task UnifiedSocietyAdmin_LegacyFallbackGuard_AppliesConsistentlyAcrossAllThreeEndpoints()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var superClient = CreateClient(superToken);
        var suffix = Guid.NewGuid().ToString("N")[..6];

        async Task<int> CreateFreshSocietyAsync(string label)
        {
            var resp = await superClient.PostAsJsonAsync("/api/PmAccount", new { socName = label, isActive = true });
            resp.StatusCode.Should().Be(HttpStatusCode.OK);
            return JsonDocument.Parse(await resp.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
        }

        var socBlocked = await CreateFreshSocietyAsync($"LegBlock {suffix}");
        var socInactiveMap = await CreateFreshSocietyAsync($"LegInMap {suffix}");
        var socInactiveUser = await CreateFreshSocietyAsync($"LegInUsr {suffix}");
        var socResidentRole = await CreateFreshSocietyAsync($"LegRes {suffix}");
        var socOrphan = await CreateFreshSocietyAsync($"LegOrph {suffix}");

        using (var seedScope = _factory.Services.CreateScope())
        {
            var db = seedScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var activeAdminUser = new SysmUser { UserName = $"leg_a_{suffix}", Email = $"leg_a_{suffix}@test.local", Password = "h", RoleId = 2, IsActive = true };
            var inactiveUser = new SysmUser { UserName = $"leg_iu_{suffix}", Email = $"leg_iu_{suffix}@test.local", Password = "h", RoleId = 2, IsActive = false };
            var residentRoleUser = new SysmUser { UserName = $"leg_r_{suffix}", Email = $"leg_r_{suffix}@test.local", Password = "h", RoleId = 3, IsActive = true };
            var inactiveMapUser = new SysmUser { UserName = $"leg_im_{suffix}", Email = $"leg_im_{suffix}@test.local", Password = "h", RoleId = 2, IsActive = true };
            db.SysmUsers.AddRange(activeAdminUser, inactiveUser, residentRoleUser, inactiveMapUser);
            await db.SaveChangesAsync();

            db.SocietyUserMappings.AddRange(
                new SocietyUserMapping { SocietyId = socBlocked, UserId = activeAdminUser.Id, IsActive = true },
                new SocietyUserMapping { SocietyId = socInactiveMap, UserId = inactiveMapUser.Id, IsActive = false },
                new SocietyUserMapping { SocietyId = socInactiveUser, UserId = inactiveUser.Id, IsActive = true },
                new SocietyUserMapping { SocietyId = socResidentRole, UserId = residentRoleUser.Id, IsActive = true },
                new SocietyUserMapping { SocietyId = socOrphan, UserId = 999999, IsActive = true }
            );
            await db.SaveChangesAsync();
        }

        // Active legacy-only mapping counts as 1 active admin: 1 additional canonical admin succeeds (2 total), and the 3rd is blocked across all 3 routes with 409 Conflict
        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socBlocked, name = "SecondCanonical", email = $"blk_ok_{suffix}@test.local", username = $"blk_ok_{suffix}", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socBlocked, name = "X", email = $"blk1_{suffix}@test.local", username = $"blk1_{suffix}", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await superClient.PostAsJsonAsync($"/api/padmin/societies/{socBlocked}/admin", new
        {
            userName = $"blk2_{suffix}", email = $"blk2_{suffix}@test.local", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await superClient.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = socBlocked, userName = $"blk3_{suffix}", email = $"blk3_{suffix}@test.local", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Inactive mapping, inactive user, non-SOCIETYADMIN role, and orphaned mapping do NOT count toward the limit of 2
        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socInactiveMap, name = "IM", email = $"ok_im_{suffix}@test.local", username = $"ok_im_{suffix}", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync($"/api/padmin/societies/{socInactiveMap}/admin", new
        {
            userName = $"ok_im2_{suffix}", email = $"ok_im2_{suffix}@test.local", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = socInactiveMap, userName = $"ok_im3_{suffix}", email = $"ok_im3_{suffix}@test.local", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        (await superClient.PostAsJsonAsync($"/api/padmin/societies/{socInactiveUser}/admin", new
        {
            userName = $"ok_iu_{suffix}", email = $"ok_iu_{suffix}@test.local", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync("/api/padmin/society-admin", new
        {
            societyId = socResidentRole, userName = $"ok_r_{suffix}", email = $"ok_r_{suffix}@test.local", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = socOrphan, name = "Orph", email = $"ok_o_{suffix}@test.local", username = $"ok_o_{suffix}", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task AdminController_ApproveAndReject_SetAuthenticatedApprovedBy_AndApiDtosSerializeUtcWithZ()
    {
        var suffix = Guid.NewGuid().ToString("N")[..6];
        using var anonClient = CreateClient();

        // Register a pending resident in Society 1
        var signupResp = await anonClient.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = $"ReviewTarget {suffix}",
            Email = $"review_{suffix}@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 1,
            OwnershipType = "Tenant"
        });
        signupResp.StatusCode.Should().Be(HttpStatusCode.Created);

        // Login as Society 1 admin (UserId = 2)
        var loginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new LoginDto
        {
            UserName = "admin1",
            Password = "Admin@123"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using var loginDoc = JsonDocument.Parse(await loginResp.Content.ReadAsStringAsync());
        var admin1UserId = loginDoc.RootElement.GetProperty("userId").GetInt32();
        var admin1Token = loginDoc.RootElement.GetProperty("token").GetString()!;
        using var admin1Client = CreateClient(admin1Token);

        var pendingJson = await admin1Client.GetStringAsync("/api/Admin/pendingResidents");
        using (var doc = JsonDocument.Parse(pendingJson))
        {
            var match = doc.RootElement.EnumerateArray()
                .Single(e => e.GetProperty("name").GetString() == $"ReviewTarget {suffix}");
            var createdStr = match.GetProperty("createdDate").GetString()!;
            createdStr.Should().EndWith("Z");
        }

        var pendingList = JsonSerializer.Deserialize<List<PendingResidentDto>>(pendingJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        var targetId = pendingList.Single(p => p.Name == $"ReviewTarget {suffix}").Id;

        // Unreviewed resident still has ApprovedBy == null
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Residents.AsNoTracking().SingleAsync(r => r.Id == targetId)).ApprovedBy.Should().BeNull();
        }

        // Cross-society admin (UserId = 3, Society 2) gets 404 and cannot modify ApprovedBy
        var admin2Token = _factory.IssueToken(3, AppRoles.SocietyAdmin, societyId: 2, roleId: 2);
        using var admin2Client = CreateClient(admin2Token);
        (await admin2Client.PutAsync($"/api/Admin/approve/{targetId}", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.Residents.AsNoTracking().SingleAsync(r => r.Id == targetId)).ApprovedBy.Should().BeNull();
        }

        // Society 1 Admin approves -> ApprovedBy = admin1UserId
        (await admin1Client.PutAsync($"/api/Admin/approve/{targetId}", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var r = await db.Residents.AsNoTracking().SingleAsync(x => x.Id == targetId);
            r.Status.Should().Be("Approved");
            r.ApprovedBy.Should().Be(admin1UserId);
        }

        // Society 1 Admin rejects -> ApprovedBy = admin1UserId
        (await admin1Client.PutAsync($"/api/Admin/reject/{targetId}", null)).StatusCode.Should().Be(HttpStatusCode.OK);
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var r = await db.Residents.AsNoTracking().SingleAsync(x => x.Id == targetId);
            r.Status.Should().Be("Rejected");
            r.ApprovedBy.Should().Be(admin1UserId);
        }

        // Verify UTC 'Z' serialization across PmAccount, PmAdminAccount, GateStaff, and Resident endpoints
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var superClient = CreateClient(superToken);

        var accountsJson = await superClient.GetStringAsync("/api/PmAccount");
        using (var doc = JsonDocument.Parse(accountsJson))
        {
            var first = doc.RootElement[0];
            if (first.TryGetProperty("createdDate", out var cd))
            {
                cd.GetString()!.Should().EndWith("Z");
            }
        }

        var adminAccountsJson = await superClient.GetStringAsync("/api/PmAdminAccount/society/1");
        using (var doc = JsonDocument.Parse(adminAccountsJson))
        {
            doc.RootElement[0].GetProperty("createdDate").GetString()!.Should().EndWith("Z");
        }

        var gateStaffJson = await admin1Client.GetStringAsync("/api/Admin/gate-staff");
        using (var doc = JsonDocument.Parse(gateStaffJson))
        {
            doc.RootElement[0].GetProperty("createdDate").GetString()!.Should().EndWith("Z");
        }

        var residentJson = await admin1Client.GetStringAsync($"/api/Resident/{targetId}");
        using (var doc = JsonDocument.Parse(residentJson))
        {
            doc.RootElement.GetProperty("createdDate").GetString()!.Should().EndWith("Z");
            doc.RootElement.GetProperty("updatedDate").GetString()!.Should().EndWith("Z");
        }
    }
}
