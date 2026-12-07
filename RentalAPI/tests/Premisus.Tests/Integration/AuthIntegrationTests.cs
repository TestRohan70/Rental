using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Xunit;

namespace Premisus.IntegrationTests;

[Trait("Category", "Integration")]
public class AuthIntegrationTests
{
    [Fact]
    public async Task Login_SupportsAllFourRoles_PreservesExactJwtClaims_AndResponseFields()
    {
        using var factory = new PremisusWebApplicationFactory();
        using var client = factory.CreateClient();

        // 1. SuperAdmin
        var saResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "superadmin", password = "Super@123" });
        saResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var saJson = await saResp.Content.ReadAsStringAsync();
        using (var doc = JsonDocument.Parse(saJson))
        {
            var root = doc.RootElement;
            root.GetProperty("userId").GetInt32().Should().Be(1);
            root.GetProperty("userName").GetString().Should().Be("superadmin");
            root.GetProperty("email").GetString().Should().Be("sa@test.local");
            root.GetProperty("roleId").GetInt32().Should().Be(1);
            root.GetProperty("role").GetString().Should().Be(AppRoles.SuperAdmin);
            root.TryGetProperty("societyId", out _).Should().BeFalse(); // WhenWritingNull omits null SocietyId
            root.TryGetProperty("residentId", out _).Should().BeFalse();

            var jwt = new JwtSecurityTokenHandler().ReadJwtToken(root.GetProperty("token").GetString());
            jwt.Claims.Single(c => c.Type == ClaimTypes.NameIdentifier).Value.Should().Be("1");
            jwt.Claims.Single(c => c.Type == ClaimTypes.Role).Value.Should().Be(AppRoles.SuperAdmin);
            jwt.Claims.Single(c => c.Type == "RoleId").Value.Should().Be("1");
            jwt.Claims.Should().NotContain(c => c.Type == "SocietyId");
        }

        // 2. SocietyAdmin (Identity v3 hash)
        var adminResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "admin1@test.local", password = "Admin@123" });
        adminResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminBody = await adminResp.Content.ReadFromJsonAsync<JsonElement>();
        adminBody.GetProperty("societyId").GetInt32().Should().Be(1);
        adminBody.GetProperty("role").GetString().Should().Be(AppRoles.SocietyAdmin);
        var adminJwt = new JwtSecurityTokenHandler().ReadJwtToken(adminBody.GetProperty("token").GetString());
        adminJwt.Claims.Single(c => c.Type == "SocietyId").Value.Should().Be("1");

        // 3. Security (BCrypt hash)
        var secResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "sec2", password = "Sec@123" });
        secResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var secBody = await secResp.Content.ReadFromJsonAsync<JsonElement>();
        secBody.GetProperty("societyId").GetInt32().Should().Be(2);
        secBody.GetProperty("role").GetString().Should().Be(AppRoles.Security);

        // 4. Resident via /api/Auth/resident-login
        var resResp = await client.PostAsJsonAsync("/api/Auth/resident-login", new { userName = "res1", password = "Res@123" });
        resResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var resBody = await resResp.Content.ReadFromJsonAsync<JsonElement>();
        resBody.GetProperty("societyId").GetInt32().Should().Be(1);
        resBody.GetProperty("residentId").GetInt32().Should().Be(1);
        resBody.GetProperty("role").GetString().Should().Be(AppRoles.Resident);
    }

    [Fact]
    public async Task Login_RejectsInvalidCredentials_InactiveUsers_PendingAndUnapprovedResidents()
    {
        using var factory = new PremisusWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SysmUsers.AddRange(
                new SysmUser { Id = 80, UserName = "inactive_u", Password = BCrypt.Net.BCrypt.HashPassword("Pass@123"), RoleId = 1, IsActive = false },
                new SysmUser { Id = 81, UserName = "pending_res", Password = BCrypt.Net.BCrypt.HashPassword("Pass@123"), RoleId = 3, IsActive = true },
                new SysmUser { Id = 82, UserName = "rejected_res", Password = BCrypt.Net.BCrypt.HashPassword("Pass@123"), RoleId = 3, IsActive = true },
                new SysmUser { Id = 83, UserName = "sec_nomap", Password = BCrypt.Net.BCrypt.HashPassword("Pass@123"), RoleId = 4, IsActive = true }
            );
            db.Residents.AddRange(
                new Resident { Id = 81, UserId = 81, Name = "Pending R", Status = "Pending" },
                new Resident { Id = 82, UserId = 82, Name = "Rejected R", Status = "Rejected" }
            );
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();

        var emptyResp = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "", password = "x" });
        emptyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        var wrongPass = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "superadmin", password = "wrong" });
        wrongPass.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await wrongPass.Content.ReadAsStringAsync()).Should().Contain("Invalid Username or Password.");

        var inactive = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "inactive_u", password = "Pass@123" });
        inactive.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await inactive.Content.ReadAsStringAsync()).Should().Contain("User account is inactive.");

        var pending = await client.PostAsJsonAsync("/api/Auth/resident-login", new { userName = "pending_res", password = "Pass@123" });
        pending.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await pending.Content.ReadAsStringAsync()).Should().Contain("pending approval");

        var rejected = await client.PostAsJsonAsync("/api/Auth/resident-login", new { userName = "rejected_res", password = "Pass@123" });
        rejected.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await rejected.Content.ReadAsStringAsync()).Should().Contain("not approved");

        var unmappedSec = await client.PostAsJsonAsync("/api/Auth/login", new { userName = "sec_nomap", password = "Pass@123" });
        unmappedSec.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await unmappedSec.Content.ReadAsStringAsync()).Should().Contain("not associated with an active society");
    }

    [Fact]
    public async Task Login_UpgradesLegacyPlaintextPasswordToBcryptSafely()
    {
        using var factory = new PremisusWebApplicationFactory();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            db.SysmUsers.Add(new SysmUser
            {
                Id = 90,
                UserName = "legacy_user",
                Email = "legacy90@test.local",
                Password = "PlainTextLegacyPassword",
                RoleId = 1,
                IsActive = true
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();

        // Wrong password must NOT upgrade stored hash
        (await client.PostAsJsonAsync("/api/Auth/login", new { userName = "legacy_user", password = "Wrong" }))
            .StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Correct password logs in and persists BCrypt upgrade
        (await client.PostAsJsonAsync("/api/Auth/login", new { userName = "legacy_user", password = "PlainTextLegacyPassword" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        using (var verifyScope = factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var upgraded = await db.SysmUsers.AsNoTracking().SingleAsync(u => u.Id == 90);
            upgraded.Password.Should().StartWith("$2");
            BCrypt.Net.BCrypt.Verify("PlainTextLegacyPassword", upgraded.Password).Should().BeTrue();
        }

        // Subsequent login continues succeeding with upgraded BCrypt hash
        (await client.PostAsJsonAsync("/api/Auth/login", new { userName = "legacy_user", password = "PlainTextLegacyPassword" }))
            .StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
