using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Application.Features.NotificationManagement.Interfaces;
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
public class SecurityAndMultiTenantIntegrationTests : IClassFixture<PremisusWebApplicationFactory>
{
    private readonly PremisusWebApplicationFactory _factory;

    public SecurityAndMultiTenantIntegrationTests(PremisusWebApplicationFactory factory)
    {
        _factory = factory;
    }

    private HttpClient CreateClientWithToken(string? token = null)
    {
        var client = _factory.CreateClient();
        if (!string.IsNullOrWhiteSpace(token))
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }
        return client;
    }

    [Theory]
    [InlineData("/api/PmAccount")]
    [InlineData("/api/PmAdminAccount")]
    [InlineData("/api/PmAdminAccount/society/1")]
    [InlineData("/api/Admin/pendingResidents")]
    [InlineData("/api/Admin/gate-staff")]
    [InlineData("/api/Resident")]
    [InlineData("/api/Resident/1")]
    [InlineData("/api/Security/alerts")]
    [InlineData("/api/Visitor/gate")]
    [InlineData("/api/Visitor/resident")]
    [InlineData("/api/Notification")]
    [InlineData("/uploads/visitors/sample.jpg")]
    [InlineData("/api/Visitor/photos/sample.jpg")]
    public async Task AnonymousRequests_ToProtectedEndpoints_Return401(string path)
    {
        using var client = CreateClientWithToken();
        var response = await client.GetAsync(path);
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task InvalidJwt_IsRejectedWith401()
    {
        using var client = CreateClientWithToken("invalid.jwt.token");
        var response = await client.GetAsync("/api/Visitor/gate");
        response.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task SuperAdminOnlyEndpoints_RejectSocietyAdminWith403()
    {
        var adminToken = _factory.IssueToken(2, AppRoles.SocietyAdmin, societyId: 1, roleId: 2);
        using var client = CreateClientWithToken(adminToken);

        (await client.GetAsync("/api/PmAccount")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await client.GetAsync("/api/PmAdminAccount")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task WrongRoleEndpoints_Return403()
    {
        var residentToken = _factory.IssueToken(6, AppRoles.Resident, societyId: 1, roleId: 3);
        using var residentClient = CreateClientWithToken(residentToken);
        (await residentClient.GetAsync("/api/Admin/pendingResidents")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.GetAsync("/api/Visitor/gate")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await residentClient.GetAsync("/api/Visitor/society/history")).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        var securityToken = _factory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);
        using var securityClient = CreateClientWithToken(securityToken);
        (await securityClient.PostAsJsonAsync("/api/Visitor/planned", new { visitorName = "Test" })).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task PmAdminAccountEndpoints_NeverExposePasswordHash()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClientWithToken(superToken);

        var resp = await client.GetAsync("/api/PmAdminAccount");
        resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var body = await resp.Content.ReadAsStringAsync();
        body.Should().NotContainEquivalentOf("passwordHash");
        body.Should().NotContain("AQAAAA");
    }

    [Fact]
    public async Task SocietyManagement_EndToEnd_CreateAndLoginCompatibility_PreservesContracts()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var superClient = CreateClientWithToken(superToken);

        var createSocietyResp = await superClient.PostAsJsonAsync("/api/PmAccount", new
        {
            socName = "  Phase4a Heights  ",
            email = "phase4a@test.local",
            phone = "9998887776",
            isActive = true,
            spcDtl = new { totalWings = 3 }
        });
        createSocietyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var societyJson = await createSocietyResp.Content.ReadAsStringAsync();
        societyJson.Should().Contain("\"socName\":\"Phase4a Heights\"");
        societyJson.Should().Contain("\"code\":\"PMSOC");
        societyJson.Should().Contain("\"totalWings\":3");

        using var doc = System.Text.Json.JsonDocument.Parse(societyJson);
        var createdSocietyId = doc.RootElement.GetProperty("id").GetInt32();
        var originalCode = doc.RootElement.GetProperty("code").GetString();
        var detailUrl = $"/api/PmAccount/{createdSocietyId}";
        (await superClient.DeleteAsync(detailUrl)).StatusCode.Should().Be(HttpStatusCode.OK);
        var inactive = await superClient.GetFromJsonAsync<JsonElement>(detailUrl);
        inactive.GetProperty("isActive").GetBoolean().Should().BeFalse();
        foreach (var name in new[] { "First edit", "Second edit" })
        {
            var edit = await superClient.PutAsJsonAsync($"/api/PmAccount/{createdSocietyId}",
                new { socName = name, isActive = true, spcDtl = new[] { new { Name = "Test contact" } } });
            edit.StatusCode.Should().Be(HttpStatusCode.OK);
            var saved = await superClient.GetFromJsonAsync<JsonElement>($"/api/PmAccount/{createdSocietyId}");
            saved.GetProperty("isActive").GetBoolean().Should().BeTrue();
            saved.GetProperty("code").GetString().Should().Be(originalCode);
            saved.GetProperty("socName").GetString().Should().Be(name);
        }

        var createAdminResp = await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = createdSocietyId,
            name = "Phase4a Admin",
            email = "phase4a.admin@test.local",
            phone = "9998887770",
            username = "phase4a_admin",
            password = "AdminPassword@2026"
        });
        createAdminResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminJson = await createAdminResp.Content.ReadAsStringAsync();
        adminJson.Should().Contain("\"username\":\"phase4a_admin\"");
        adminJson.Should().NotContainEquivalentOf("passwordHash");
        adminJson.Should().NotContain("AQAAAA");

        var duplicateEmailResp = await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = createdSocietyId,
            name = "Duplicate Email Admin",
            email = "PHASE4A.ADMIN@test.local",
            username = "dup_admin",
            password = "AdminPassword@2026"
        });
        duplicateEmailResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        var secondAdminResp = await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = createdSocietyId,
            name = "Phase4a Second Admin",
            email = "phase4a.admin2@test.local",
            phone = "9998887771",
            username = "phase4a_admin2",
            password = "AdminPassword@2026"
        });
        secondAdminResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var thirdAdminResp = await superClient.PostAsJsonAsync("/api/PmAdminAccount", new
        {
            societyID = createdSocietyId,
            name = "Third Admin",
            email = "phase4a.admin3@test.local",
            username = "phase4a_admin3",
            password = "AdminPassword@2026"
        });
        thirdAdminResp.StatusCode.Should().Be(HttpStatusCode.Conflict);

        using var anonClient = CreateClientWithToken();
        var loginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new
        {
            userName = "phase4a.admin@test.local",
            password = "AdminPassword@2026"
        });
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var secondLoginResp = await anonClient.PostAsJsonAsync("/api/Auth/login", new
        {
            userName = "phase4a.admin2@test.local",
            password = "AdminPassword@2026"
        });
        secondLoginResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task CrossSocietyIsolation_PreventsSocietyAdmin1FromAccessingOrApprovingSociety2Resident()
    {
        var admin1Token = _factory.IssueToken(2, AppRoles.SocietyAdmin, societyId: 1, roleId: 2);
        using var client = CreateClientWithToken(admin1Token);

        // Resident 2 belongs to Society 2
        var getOther = await client.GetAsync("/api/Resident/2");
        getOther.StatusCode.Should().Be(HttpStatusCode.NotFound);

        var approveOther = await client.PutAsync("/api/Admin/approve/2", null);
        approveOther.StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task CrossUserIsolation_PreventsResident1FromReadingOrUpdatingResident2()
    {
        var res1Token = _factory.IssueToken(6, AppRoles.Resident, societyId: 1, roleId: 3);
        using var client = CreateClientWithToken(res1Token);

        (await client.GetAsync("/api/Resident/2")).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await client.PutAsJsonAsync("/api/Resident/2", new { name = "Hacked" })).StatusCode.Should().Be(HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task Login_RateLimiting_Returns429AfterLimitExceeded()
    {
        await using var isolatedFactory = new PremisusWebApplicationFactory();
        using var client = isolatedFactory.CreateClient();
        HttpResponseMessage? lastResponse = null;

        for (int i = 0; i < 12; i++)
        {
            lastResponse = await client.PostAsJsonAsync("/api/Auth/login", new
            {
                userName = "nonexistent@test.local",
                password = "wrong"
            });
        }

        lastResponse!.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task VerifyOtp_RateLimiting_Returns429AfterLimitExceeded()
    {
        await using var isolatedFactory = new PremisusWebApplicationFactory();
        var securityToken = isolatedFactory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);
        using var client = isolatedFactory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", securityToken);
        HttpResponseMessage? lastResponse = null;

        for (int i = 0; i < 17; i++)
        {
            lastResponse = await client.PostAsJsonAsync("/api/Visitor/verify-otp", new
            {
                visitorRequestId = 99999,
                otp = "123456"
            });
        }

        lastResponse!.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }

    [Fact]
    public async Task Notifications_Endpoints_EnforceUserIsolation_AndPreserveJsonContracts()
    {
        int n1Id;
        int n2Id;
        int otherUserNotifId;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var n1 = new Notification
            {
                UserId = 50,
                ResidentId = 1,
                Title = "First",
                Message = "Visitor waiting",
                IsRead = false,
                CreatedDate = new DateTime(2026, 12, 1, 8, 30, 0, DateTimeKind.Unspecified)
            };
            var n2 = new Notification
            {
                UserId = 50,
                ResidentId = null,
                Title = "Second",
                Message = "Gate update",
                IsRead = false,
                CreatedDate = new DateTime(2026, 12, 2, 9, 45, 0, DateTimeKind.Unspecified)
            };
            var other = new Notification
            {
                UserId = 51,
                ResidentId = 2,
                Title = "Private",
                Message = "Belongs to user 51",
                IsRead = false,
                CreatedDate = new DateTime(2026, 12, 3, 11, 0, 0, DateTimeKind.Unspecified)
            };

            // Notification access requires an active account for each token subject.
            db.SysmUsers.AddRange(
                new SysmUser { Id = 50, UserName = "notice50", Email = "notice50@test.local", Password = "unused", RoleId = 3, IsActive = true },
                new SysmUser { Id = 51, UserName = "notice51", Email = "notice51@test.local", Password = "unused", RoleId = 3, IsActive = true });
            db.Notifications.AddRange(n1, n2, other);
            await db.SaveChangesAsync();

            n1Id = n1.Id;
            n2Id = n2.Id;
            otherUserNotifId = other.Id;
        }

        var tokenUser50 = _factory.IssueToken(50, AppRoles.Resident, societyId: 1, roleId: 3);
        var tokenUser51 = _factory.IssueToken(51, AppRoles.Resident, societyId: 2, roleId: 3);
        using var client50 = CreateClientWithToken(tokenUser50);
        using var client51 = CreateClientWithToken(tokenUser51);

        var listResp = await client50.GetAsync("/api/Notification");
        listResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var listJson = await listResp.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(listJson);
        doc.RootElement.GetArrayLength().Should().Be(2);
        doc.RootElement[0].GetProperty("id").GetInt32().Should().Be(n2Id);
        doc.RootElement[0].GetProperty("title").GetString().Should().Be("Second");
        doc.RootElement[0].GetProperty("createdDate").GetString().Should().EndWith("Z");
        doc.RootElement[1].GetProperty("id").GetInt32().Should().Be(n1Id);

        var unreadBefore = await client50.GetFromJsonAsync<JsonElement>("/api/Notification/unread-count");
        unreadBefore.GetProperty("unreadCount").GetInt32().Should().Be(2);

        var crossUserResp = await client50.PostAsync($"/api/Notification/{otherUserNotifId}/read", null);
        crossUserResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await crossUserResp.Content.ReadAsStringAsync()).Should().Contain("\"success\":true");

        var user51UnreadAfterAttempt = await client51.GetFromJsonAsync<JsonElement>("/api/Notification/unread-count");
        user51UnreadAfterAttempt.GetProperty("unreadCount").GetInt32().Should().Be(1);

        var ownReadResp = await client50.PostAsync($"/api/Notification/{n1Id}/read", null);
        ownReadResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var unreadAfterOne = await client50.GetFromJsonAsync<JsonElement>("/api/Notification/unread-count");
        unreadAfterOne.GetProperty("unreadCount").GetInt32().Should().Be(1);

        var readAllResp = await client50.PostAsync("/api/Notification/read-all", null);
        readAllResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await readAllResp.Content.ReadAsStringAsync()).Should().Contain("\"success\":true");

        var unreadAfterAll50 = await client50.GetFromJsonAsync<JsonElement>("/api/Notification/unread-count");
        unreadAfterAll50.GetProperty("unreadCount").GetInt32().Should().Be(0);

        var unreadAfterAll51 = await client51.GetFromJsonAsync<JsonElement>("/api/Notification/unread-count");
        unreadAfterAll51.GetProperty("unreadCount").GetInt32().Should().Be(1);
    }

    [Fact]
    public async Task HealthChecks_ReturnSanitizedStatusAnonymouslyWithoutSecrets()
    {
        using var client = CreateClientWithToken();

        var liveResp = await client.GetAsync("/health/live");
        liveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var liveBody = await liveResp.Content.ReadAsStringAsync();
        liveBody.Should().Contain("\"status\":\"Healthy\"");
        liveBody.Should().NotContain("Password");
        liveBody.Should().NotContain("ConnectionStrings");

        var readyResp = await client.GetAsync("/health/ready");
        readyResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var readyBody = await readyResp.Content.ReadAsStringAsync();
        readyBody.Should().Contain("\"status\":\"Healthy\"");
        readyBody.Should().Contain("\"database\"");
        readyBody.Should().NotContain("PostgreSqlConnection");
    }

    [Fact]
    public async Task ConfigurableCors_AndForwardedHeaders_EnforceConfiguredOriginsAndProxyClientIps()
    {
        await using var configuredFactory = _factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Cors:AllowedOrigins:0", "https://app.prmisus360.com");
            builder.UseSetting("ForwardedHeaders:KnownNetworks:0", "127.0.0.0/8");
        });

        using var client = configuredFactory.CreateClient();

        // Allowed origin receives Access-Control-Allow-Origin + credentials
        var allowedPreflight = new HttpRequestMessage(HttpMethod.Options, "/api/public/societies/lookup");
        allowedPreflight.Headers.Add("Origin", "https://app.prmisus360.com");
        allowedPreflight.Headers.Add("Access-Control-Request-Method", "GET");
        var allowedResp = await client.SendAsync(allowedPreflight);
        allowedResp.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowedHeaders).Should().BeTrue();
        allowedHeaders.Should().Contain("https://app.prmisus360.com");
        allowedHeaders.Should().NotContain("*");

        // Disallowed origin does not receive Access-Control-Allow-Origin
        var blockedReq = new HttpRequestMessage(HttpMethod.Get, "/health/live");
        blockedReq.Headers.Add("Origin", "https://evil.example.com");
        var blockedResp = await client.SendAsync(blockedReq);
        blockedResp.Headers.Contains("Access-Control-Allow-Origin").Should().BeFalse();

        // Forwarded X-Forwarded-For separates rate-limit partitions cleanly behind trusted proxy
        for (int i = 0; i < 10; i++)
        {
            var reqIp1 = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login")
            {
                Content = JsonContent.Create(new { userName = "noone@test.local", password = "wrong" })
            };
            reqIp1.Headers.Add("X-Forwarded-For", "198.51.100.10");
            reqIp1.Headers.Add("X-Forwarded-Proto", "https");
            await client.SendAsync(reqIp1);
        }

        // 11th request from 198.51.100.10 is rate-limited (429), whereas 198.51.100.11 is NOT locked out by shared proxy IP
        var eleventhIp1 = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login")
        {
            Content = JsonContent.Create(new { userName = "noone@test.local", password = "wrong" })
        };
        eleventhIp1.Headers.Add("X-Forwarded-For", "198.51.100.10");
        (await client.SendAsync(eleventhIp1)).StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        var firstIp2 = new HttpRequestMessage(HttpMethod.Post, "/api/Auth/login")
        {
            Content = JsonContent.Create(new { userName = "noone@test.local", password = "wrong" })
        };
        firstIp2.Headers.Add("X-Forwarded-For", "198.51.100.11");
        (await client.SendAsync(firstIp2)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task PostResident_EnforcesTenantContextSocietyIsolationRoleAuthorizationAndPasswordLength()
    {
        var admin1Token = _factory.IssueToken(2, AppRoles.SocietyAdmin, societyId: 1, roleId: 2);
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        var residentToken = _factory.IssueToken(6, AppRoles.Resident, societyId: 1, roleId: 3);
        var securityToken = _factory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);

        using var admin1Client = CreateClientWithToken(admin1Token);
        using var superClient = CreateClientWithToken(superToken);
        using var residentClient = CreateClientWithToken(residentToken);
        using var securityClient = CreateClientWithToken(securityToken);

        // Unauthorized roles rejected with 403
        (await residentClient.PostAsJsonAsync("/api/Resident", new
        {
            name = "Unauth", email = "unauth_r@test.local", role = "Resident", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await securityClient.PostAsJsonAsync("/api/Resident", new
        {
            name = "Unauth", email = "unauth_s@test.local", role = "Resident", password = "Password@123"
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Password < 6 chars rejected with 400
        (await admin1Client.PostAsJsonAsync("/api/Resident", new
        {
            name = "Short", email = "short@test.local", role = "Resident", password = "123"
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // SocietyAdmin attempting cross-society SocietyId or SocietyWingFlatConfigId=2 (Society 2) -> 403 Forbidden
        (await admin1Client.PostAsJsonAsync("/api/Resident", new
        {
            name = "CrossSoc", email = "cross_soc@test.local", role = "Resident", password = "Password@123", societyId = 2
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        (await admin1Client.PostAsJsonAsync("/api/Resident", new
        {
            name = "CrossCfg", email = "cross_cfg@test.local", role = "Resident", password = "Password@123", societyWingFlatConfigId = 2
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // SocietyAdmin with missing active society mapping -> 403 Forbidden
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SysmUsers.Add(new SysmUser { Id = 888, UserName = "orphan_admin", Email = "orphan_admin@test.local", Password = "h", RoleId = 2, IsActive = true });
            await db.SaveChangesAsync();
        }
        var orphanAdminToken = _factory.IssueToken(888, AppRoles.SocietyAdmin, societyId: 1, roleId: 2);
        using var orphanAdminClient = CreateClientWithToken(orphanAdminToken);
        (await orphanAdminClient.PostAsJsonAsync("/api/Resident", new
        {
            name = "Orphan", email = "orphan_res@test.local", role = "Resident", password = "Password@123", societyWingFlatConfigId = 1
        })).StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // Same-society SocietyAdmin succeeds (200 OK) with flat mapping
        var sameSocResp = await admin1Client.PostAsJsonAsync("/api/Resident", new
        {
            name = "Scoped Same Society", email = $"same_{Guid.NewGuid():N}@test.local", role = "Resident", password = "Password@123", societyWingFlatConfigId = 1
        });
        sameSocResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await sameSocResp.Content.ReadAsStringAsync()).Should().Contain("\"societyId\":1");

        // Legacy payload (no flat config ID) still succeeds for authorized SocietyAdmin
        var legacyResp = await admin1Client.PostAsJsonAsync("/api/Resident", new
        {
            name = "Legacy Payload", email = $"legacy_{Guid.NewGuid():N}@test.local", wing = "A", flatNo = 101, role = "Resident", password = "Password@123"
        });
        legacyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // SuperAdmin (PMAdmin) can create resident globally or for Society 2
        var superResp = await superClient.PostAsJsonAsync("/api/Resident", new
        {
            name = "Super Created", email = $"super_{Guid.NewGuid():N}@test.local", role = "Resident", password = "Password@123", societyWingFlatConfigId = 2
        });
        superResp.StatusCode.Should().Be(HttpStatusCode.OK);
        (await superResp.Content.ReadAsStringAsync()).Should().Contain("\"societyId\":2");
    }

    [Fact]
    public async Task VerifyOtp_ConsecutiveInvalidAttempts_Returns429Lockout_AndRejectsValidOtpDuringLockout()
    {
        await using var isolatedFactory = new PremisusWebApplicationFactory();
        var residentToken = isolatedFactory.IssueToken(6, AppRoles.Resident, societyId: 1, roleId: 3);
        var securityToken = isolatedFactory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);

        using var residentClient = isolatedFactory.CreateClient();
        residentClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", residentToken);
        using var securityClient = isolatedFactory.CreateClient();
        securityClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", securityToken);

        var createResp = await residentClient.PostAsJsonAsync("/api/Visitor/planned", new { visitorName = "OTP Lock Target" });
        createResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var created = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync()).RootElement;
        var requestId = created.GetProperty("visitorRequestId").GetInt32();
        var validOtp = created.GetProperty("otp").GetString()!;
        var wrongOtp = validOtp == "000000" ? "111111" : "000000";

        // Default MaxFailedAttempts = 5: first 4 return 400 Invalid OTP, 5th returns 429 Lockout
        for (int i = 0; i < 4; i++)
        {
            var attempt = await securityClient.PostAsJsonAsync("/api/Visitor/verify-otp", new { visitorRequestId = requestId, otp = wrongOtp });
            attempt.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        var fifth = await securityClient.PostAsJsonAsync("/api/Visitor/verify-otp", new { visitorRequestId = requestId, otp = wrongOtp });
        fifth.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);

        // Even valid OTP is rejected during lockout
        var validDuringLock = await securityClient.PostAsJsonAsync("/api/Visitor/verify-otp", new { visitorRequestId = requestId, otp = validOtp });
        validDuringLock.StatusCode.Should().Be(HttpStatusCode.TooManyRequests);
    }
}
