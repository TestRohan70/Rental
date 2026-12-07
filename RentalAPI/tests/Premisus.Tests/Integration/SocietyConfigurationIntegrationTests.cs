using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Application.Features.SocietyConfiguration.DTOs;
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
public class SocietyConfigurationIntegrationTests : IClassFixture<PremisusWebApplicationFactory>
{
    private readonly PremisusWebApplicationFactory _factory;

    public SocietyConfigurationIntegrationTests(PremisusWebApplicationFactory factory)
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
    public async Task PAdminConfigurationEndpoints_RequireSuperAdminRole()
    {
        using var anonClient = CreateClient();
        (await anonClient.GetAsync("/api/padmin/masters/wings")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var societyAdminToken = _factory.IssueToken(2, AppRoles.SocietyAdmin, societyId: 1, roleId: 2);
        using var adminClient = CreateClient(societyAdminToken);
        (await adminClient.GetAsync("/api/padmin/masters/wings")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        (await adminClient.GetAsync("/api/padmin/wings?societyId=1")).StatusCode.Should().Be(HttpStatusCode.Forbidden);
    }

    [Fact]
    public async Task SuperAdmin_ConfigurationWorkflow_CreatesWingFloorFlat_AndPreservesPublicVisibility()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClient(superToken);

        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var wingResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 1,
            Code = $"W{suffix}",
            Name = $"Wing {suffix}",
            IsActive = true
        });
        wingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdWing = await wingResp.Content.ReadFromJsonAsync<WingListDto>();
        createdWing.Should().NotBeNull();
        var wingId = createdWing!.Id;

        var floorResp = await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto
        {
            SocietyId = 1,
            WingId = wingId,
            Name = $"Floor {suffix}",
            FloorNumber = 5,
            IsActive = true
        });
        floorResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdFloor = await floorResp.Content.ReadFromJsonAsync<FloorListDto>();
        createdFloor.Should().NotBeNull();
        var floorId = createdFloor!.Id;

        var flatResp = await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1,
            WingId = wingId,
            FloorId = floorId,
            Code = $"F-{suffix}",
            TypeId = 1
        });
        flatResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var createdFlat = await flatResp.Content.ReadFromJsonAsync<PmFlatConfigResponseDto>();
        createdFlat.Should().NotBeNull();
        createdFlat!.Code.Should().Be($"F-{suffix}");
        createdFlat.TypeName.Should().Be("2BHK");

        // Duplicate flat number triggers 409 Conflict via GlobalExceptionHandler
        var dupResp = await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1,
            WingId = wingId,
            FloorId = floorId,
            Code = $"F-{suffix}",
            TypeId = 1
        });
        dupResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        var dupJson = await dupResp.Content.ReadAsStringAsync();
        dupJson.Should().Contain("\"message\"");
        dupJson.Should().Contain("\"correlationId\"");

        // Public flats endpoint returns the newly configured flat
        using var publicClient = CreateClient();
        var publicFlatsResp = await publicClient.GetAsync($"/api/public/societies/1/wings/{wingId}/floors/{floorId}/flats");
        publicFlatsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await publicFlatsResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetArrayLength().Should().Be(1);
            doc.RootElement[0].GetProperty("flatNumber").GetString().Should().Be($"F-{suffix}");
        }

        // Cannot delete wing while active config exists
        var deleteBlockedResp = await client.DeleteAsync($"/api/padmin/wings/{wingId}");
        deleteBlockedResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Deactivate wing config for society, then wing soft-deletes cleanly
        var deactivateConfigResp = await client.DeleteAsync($"/api/padmin/societies/1/wings/{wingId}");
        deactivateConfigResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var deleteWingResp = await client.DeleteAsync($"/api/padmin/wings/{wingId}");
        deleteWingResp.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task PAdminController_AddMapping_EnforcesValidFlatIdCompatibilityAndPreservesReactivation()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClient(superToken);

        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var wingResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 1,
            Code = $"MW{suffix}",
            Name = $"Map Wing {suffix}",
            IsActive = true
        });
        var wingId = (await wingResp.Content.ReadFromJsonAsync<WingListDto>())!.Id;

        var floorResp = await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto
        {
            SocietyId = 1,
            WingId = wingId,
            Name = $"Floor {suffix}",
            FloorNumber = 2,
            IsActive = true
        });
        var floorId = (await floorResp.Content.ReadFromJsonAsync<FloorListDto>())!.Id;

        int seededFlatConfigId;
        int flatType2Id;
        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var flatCategory2 = new FlatCategoryMaster { Type = $"3BHK-{suffix}" };
            db.FlatCategoryMasters.Add(flatCategory2);
            await db.SaveChangesAsync();
            flatType2Id = flatCategory2.Id;

            var flatCfg = new PmFlatConfig
            {
                FlatNumber = $"M-{suffix}",
                FlatTypeID = 1,
                IsActive = true,
                CreatedDate = DateTime.UtcNow
            };
            db.PmFlatConfigs.Add(flatCfg);
            await db.SaveChangesAsync();
            seededFlatConfigId = flatCfg.Id;
        }

        // Missing FlatId rejected (400)
        (await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatTypeId = 1
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Nonexistent FlatId rejected (400)
        (await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatId = 999999
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Incompatible FlatTypeId rejected (400)
        (await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatId = seededFlatConfigId,
            FlatTypeId = flatType2Id
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Cross-society wing rejected (400)
        (await client.PostAsJsonAsync("/api/padmin/societies/2/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatId = seededFlatConfigId
        })).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Valid FlatId succeeds (200) with real FlatID
        var validResp = await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatId = seededFlatConfigId
        });
        validResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Duplicate active mapping -> 409 Conflict
        (await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatId = seededFlatConfigId
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Deactivate and reactivate preserves existing FlatID
        (await client.DeleteAsync($"/api/padmin/societies/1/wings/{wingId}/floors/{floorId}")).StatusCode.Should().Be(HttpStatusCode.OK);
        var reactivateResp = await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatTypeId = 1
        });
        reactivateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        using var verifyScope = _factory.Services.CreateScope();
        var verifyDb = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
        var saved = await verifyDb.PmSocietyWingFlatConfigs.SingleAsync(c => c.SocietyId == 1 && c.WingId == wingId && c.FloorId == floorId);
        saved.FlatID.Should().Be(seededFlatConfigId);
        saved.IsActive.Should().BeTrue();
    }

    [Fact]
    public async Task PAdminController_CreateFlat_EnforcesSocietyAndWingUniqueness_AcrossWingsAndSocieties()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClient(superToken);

        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var sharedFlatCode = $"101-{suffix}";

        var w1 = (await (await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto { SocietyID = 1, Code = $"W1{suffix}", Name = $"Wing1 {suffix}", IsActive = true })).Content.ReadFromJsonAsync<WingListDto>())!.Id;
        var f1 = (await (await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto { SocietyId = 1, WingId = w1, Name = "F1", FloorNumber = 1, IsActive = true })).Content.ReadFromJsonAsync<FloorListDto>())!.Id;

        var w2 = (await (await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto { SocietyID = 1, Code = $"W2{suffix}", Name = $"Wing2 {suffix}", IsActive = true })).Content.ReadFromJsonAsync<WingListDto>())!.Id;
        var f2 = (await (await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto { SocietyId = 1, WingId = w2, Name = "F1", FloorNumber = 1, IsActive = true })).Content.ReadFromJsonAsync<FloorListDto>())!.Id;

        var w3 = (await (await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto { SocietyID = 2, Code = $"W3{suffix}", Name = $"Wing3 {suffix}", IsActive = true })).Content.ReadFromJsonAsync<WingListDto>())!.Id;
        var f3 = (await (await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto { SocietyId = 2, WingId = w3, Name = "F1", FloorNumber = 1, IsActive = true })).Content.ReadFromJsonAsync<FloorListDto>())!.Id;

        (await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = w1, FloorId = f1, Code = sharedFlatCode, TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = w1, FloorId = f1, Code = sharedFlatCode, TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.Conflict);
        (await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = w2, FloorId = f2, Code = sharedFlatCode, TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 2, WingId = w3, FloorId = f3, Code = sharedFlatCode, TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);

        // Deactivate and recreate in Society 1 / Wing 1
        (await client.DeleteAsync($"/api/padmin/societies/1/wings/{w1}")).StatusCode.Should().Be(HttpStatusCode.OK);
        (await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto { SocietyId = 1, WingId = w1, FloorId = f1, Code = sharedFlatCode, TypeId = 1 })).StatusCode.Should().Be(HttpStatusCode.OK);
    }
}
