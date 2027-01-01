using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Infrastructure.Persistence;
using Premisus.Application.Features.ResidentManagement.DTOs;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Premisus.IntegrationTests;

[Trait("Category", "Integration")]
public class PublicLookupAndSignupIntegrationTests : IClassFixture<PremisusWebApplicationFactory>
{
    private readonly PremisusWebApplicationFactory _factory;

    public PublicLookupAndSignupIntegrationTests(PremisusWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Fact]
    public async Task PublicLookupHierarchy_ReturnsExpectedContractsAnonymously()
    {
        using var client = _factory.CreateClient();

        // Missing or blank code returns 400
        var emptyResp = await client.GetAsync("/api/public/societies/lookup?code=%20%20");
        emptyResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Unknown code returns 404
        var notFoundResp = await client.GetAsync("/api/public/societies/lookup?code=UNKNOWN99");
        notFoundResp.StatusCode.Should().Be(HttpStatusCode.NotFound);

        // Valid code (with surrounding whitespace) returns 200 with exact contract
        var lookupResp = await client.GetAsync("/api/public/societies/lookup?code=%20PMSOC1%20");
        lookupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await lookupResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetProperty("societyId").GetInt32().Should().Be(1);
            doc.RootElement.GetProperty("code").GetString().Should().Be("PMSOC1");
            doc.RootElement.GetProperty("name").GetString().Should().Be("Society One");
        }

        // Wings for Society 1
        var wingsResp = await client.GetAsync("/api/public/societies/1/wings");
        wingsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await wingsResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetArrayLength().Should().Be(1);
            var wing = doc.RootElement[0];
            wing.GetProperty("id").GetInt32().Should().Be(1);
            wing.GetProperty("code").GetString().Should().Be("A");
            wing.GetProperty("name").GetString().Should().Be("Wing A");
        }

        // Floors for Society 1, Wing 1
        var floorsResp = await client.GetAsync("/api/public/societies/1/wings/1/floors");
        floorsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await floorsResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetArrayLength().Should().Be(1);
            var floor = doc.RootElement[0];
            floor.GetProperty("floorId").GetInt32().Should().Be(1);
            floor.GetProperty("floorName").GetString().Should().Be("Floor 1");
            floor.GetProperty("societyId").GetInt32().Should().Be(1);
        }

        // Flats for Society 1, Wing 1, Floor 1
        var flatsResp = await client.GetAsync("/api/public/societies/1/wings/1/floors/1/flats");
        flatsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await flatsResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetArrayLength().Should().Be(1);
            var flat = doc.RootElement[0];
            flat.GetProperty("societyWingFlatConfigId").GetInt32().Should().Be(1);
            flat.GetProperty("flatId").GetInt32().Should().Be(1);
            flat.GetProperty("flatTypeId").GetInt32().Should().Be(1);
            flat.GetProperty("flatNumber").GetString().Should().Be("A-101");
            flat.GetProperty("flatTypeName").GetString().Should().Be("2BHK");
            flat.GetProperty("floorId").GetInt32().Should().Be(1);
            flat.GetProperty("floorName").GetString().Should().Be("Floor 1");
            flat.GetProperty("wingId").GetInt32().Should().Be(1);
            flat.GetProperty("wingName").GetString().Should().Be("Wing A");
        }
    }

    [Fact]
    public async Task PublicResidentSignup_StillWorksEndToEnd()
    {
        using var client = _factory.CreateClient();
        var uniqueEmail = $"newres_{Guid.NewGuid():N}@test.local";

        var resp = await client.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = "Public Signup Resident",
            Email = uniqueEmail,
            Password = "Password@123",
            SocietyWingFlatConfigId = 1,
            OwnershipType = "Tenant"
        });

        resp.StatusCode.Should().Be(HttpStatusCode.Created);
        var body = await resp.Content.ReadAsStringAsync();
        body.Should().Contain("pending approval");

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var userId = await db.SysmUsers.Where(u => u.Email == uniqueEmail).Select(u => u.Id).SingleAsync();
        var residentId = await db.Residents.Where(r => r.UserId == userId).Select(r => r.Id).SingleAsync();
        var recipients = await db.Notifications.Where(n => n.ResidentId == residentId)
            .OrderBy(n => n.UserId).Select(n => n.UserId).ToArrayAsync();
        Assert.Equal(new[] { 1, 2 }, recipients);
    }

    [Fact]
    public async Task PublicEndpoints_ExcludeInactiveSocietiesWingsAndFloors_WithoutAffectingAdminQueries()
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var inactiveSoc = new Premisus.Domain.Entities.PmAccount
        {
            ID = 900,
            SocName = "Inactive Public Society",
            Code = "INACT900",
            Email = "inact900@test.local",
            IsActive = false
        };
        var inactiveWing = new Premisus.Domain.Entities.WingMaster
        {
            Id = 900, SocietyID = 900, Code = "IW", Name = "Inactive Soc Wing", IsActive = true
        };
        var inactiveFloor = new Premisus.Domain.Entities.FloorMaster
        {
            Id = 900, SocietyID = 900, WingID = 900, Code = "1", Name = "Floor 1", FloorNumber = 1, IsActive = true
        };
        var inactiveCfg = new Premisus.Domain.Entities.PmSocietyWingFlatConfig
        {
            Id = 900, SocietyId = 900, WingId = 900, FloorId = 900, FlatTypeId = 1, FlatID = 900, FlatNumber = "Z-900", IsActive = true
        };
        db.PmAccounts.Add(inactiveSoc);
        db.WingMasters.Add(inactiveWing);
        db.FloorMasters.Add(inactiveFloor);
        db.PmSocietyWingFlatConfigs.Add(inactiveCfg);
        await db.SaveChangesAsync();

        using var publicClient = _factory.CreateClient();
        (await publicClient.GetAsync("/api/public/societies/lookup?code=INACT900")).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var wings = await publicClient.GetFromJsonAsync<JsonElement[]>("/api/public/societies/900/wings");
        wings.Should().BeEmpty();
        var floors = await publicClient.GetFromJsonAsync<JsonElement[]>("/api/public/societies/900/wings/900/floors");
        floors.Should().BeEmpty();
        var flats = await publicClient.GetFromJsonAsync<JsonElement[]>("/api/public/societies/900/wings/900/floors/900/flats");
        flats.Should().BeEmpty();

        // Public self-signup into an inactive society configuration must be rejected
        var signupResp = await publicClient.PostAsJsonAsync("/api/public/resident/signup", new SelfRegisterResidentDto
        {
            Name = "Blocked Inactive Soc",
            Email = $"inactsoc_{Guid.NewGuid():N}@test.local",
            Password = "Password@123",
            SocietyWingFlatConfigId = 900,
            OwnershipType = "Owner"
        });
        signupResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Administrative endpoint still sees inactive society
        var superToken = _factory.IssueToken(1, Premisus.Domain.Constants.AppRoles.SuperAdmin, roleId: 1);
        using var adminClient = _factory.CreateClient();
        adminClient.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", superToken);
        var adminSocieties = await adminClient.GetStringAsync("/api/PmAccount");
        adminSocieties.Should().Contain("INACT900");
    }
}
