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
    public async Task FlatCategories_UseStoredIdsAndLabels_AndRequireSuperAdmin()
    {
        const string path = "/api/padmin/masters/flat-categories";
        using var guest = CreateClient();
        (await guest.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        using var admin = CreateClient(_factory.IssueToken(2, AppRoles.SocietyAdmin, 1, 2));
        (await admin.GetAsync(path)).StatusCode.Should().Be(HttpStatusCode.Forbidden);
        using var platform = CreateClient(_factory.IssueToken(1, AppRoles.SuperAdmin));
        var categories = await platform.GetFromJsonAsync<JsonElement[]>(path);
        categories.Should().Contain(c => c.GetProperty("id").GetInt32() == 1 &&
            c.GetProperty("type").GetString() == "2BHK");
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
        var createdMapping = await validResp.Content.ReadFromJsonAsync<FlatResponseDto>();

        // Duplicate active mapping -> 409 Conflict
        (await client.PostAsJsonAsync("/api/padmin/societies/1/mappings", new CreateSocietyMappingDto
        {
            WingId = wingId,
            FloorId = floorId,
            FlatId = seededFlatConfigId
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // Deactivate flat mapping and reactivate preserves existing FlatID
        (await client.DeleteAsync($"/api/padmin/societies/1/wings/{wingId}/floors/{floorId}/flats/{createdMapping!.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);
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

    [Fact]
    public async Task GlobalFloorTemplates_AndNullableFlatTypeMappings_CoexistSafelyAcrossEndpoints()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var superClient = CreateClient(superToken);
        using var publicClient = CreateClient();

        int soc2WingId;
        int soc2FloorId;
        int globalTemplateFloorId;
        int nullableFlatConfigId;

        using (var scope = _factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

            var globalFloor = new FloorMaster
            {
                Code = "FLR-GLB",
                Name = "Global Template Ground",
                FloorNumber = 0,
                IsActive = true,
                SocietyID = null,
                WingID = null
            };
            db.FloorMasters.Add(globalFloor);

            var wing2 = new WingMaster { SocietyID = 2, Code = $"WNT{Guid.NewGuid():N}"[..8], Name = "Nullable Test Wing", IsActive = true };
            db.WingMasters.Add(wing2);
            await db.SaveChangesAsync();

            var floor2 = new FloorMaster { SocietyID = 2, WingID = wing2.Id, Name = "Nullable Test Floor", FloorNumber = 1, IsActive = true };
            db.FloorMasters.Add(floor2);

            var flatCfg = new PmFlatConfig { FlatNumber = "901-NT", FlatTypeID = 1, IsActive = true, CreatedDate = DateTime.UtcNow };
            db.PmFlatConfigs.Add(flatCfg);
            await db.SaveChangesAsync();

            var swfc = new PmSocietyWingFlatConfig
            {
                SocietyId = 2,
                WingId = wing2.Id,
                FloorId = floor2.Id,
                FlatID = flatCfg.Id,
                FlatTypeId = null,
                FlatNumber = "901-NT",
                IsActive = true
            };
            db.PmSocietyWingFlatConfigs.Add(swfc);
            await db.SaveChangesAsync();

            globalTemplateFloorId = globalFloor.Id;
            soc2WingId = wing2.Id;
            soc2FloorId = floor2.Id;
            nullableFlatConfigId = swfc.Id;
        }

        // Unfiltered FloorMasters materialization keeps global templates intact
        using (var verifyScope = _factory.Services.CreateScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var allFloors = await db.FloorMasters.AsNoTracking().ToListAsync();
            allFloors.Should().Contain(f => f.Id == globalTemplateFloorId && f.SocietyID == null && f.WingID == null && f.IsActive);
        }

        // Society-scoped floor queries return Society 2 floor without exposing or altering global templates
        var adminFloorsResp = await superClient.GetAsync($"/api/padmin/masters/floors?societyId=2&wingId={soc2WingId}");
        adminFloorsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var adminFloors = await adminFloorsResp.Content.ReadFromJsonAsync<List<FloorResponseDto>>();
        adminFloors.Should().ContainSingle(f => f.Id == soc2FloorId && f.SocietyID == 2 && f.WingID == soc2WingId);

        var publicFloorsResp = await publicClient.GetAsync($"/api/public/societies/2/wings/{soc2WingId}/floors");
        publicFloorsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await publicFloorsResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetArrayLength().Should().Be(1);
            doc.RootElement[0].GetProperty("floorId").GetInt32().Should().Be(soc2FloorId);
        }

        // Mappings with NULL FlatTypeId serialize cleanly without exceptions
        var societyFlatsResp = await superClient.GetAsync("/api/padmin/societies/2/flats");
        societyFlatsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var societyFlats = await societyFlatsResp.Content.ReadFromJsonAsync<List<SocietyFlatConfigResponseDto>>();
        societyFlats.Should().Contain(f => f.Id == nullableFlatConfigId && f.TypeId == null && f.TypeName == null && f.Code == "901-NT");

        var publicFlatsResp = await publicClient.GetAsync($"/api/public/societies/2/wings/{soc2WingId}/floors/{soc2FloorId}/flats");
        publicFlatsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var doc = JsonDocument.Parse(await publicFlatsResp.Content.ReadAsStringAsync()))
        {
            doc.RootElement.GetArrayLength().Should().Be(1);
            doc.RootElement[0].GetProperty("societyWingFlatConfigId").GetInt32().Should().Be(nullableFlatConfigId);
            doc.RootElement[0].GetProperty("flatNumber").GetString().Should().Be("901-NT");
            doc.RootElement[0].TryGetProperty("flatTypeId", out _).Should().BeFalse(); // WhenWritingNull
        }
    }

    [Fact]
    public async Task PAdminWings_EnforcesSocietyScopedCodeAndActiveNameUniqueness_AcrossSocietiesAndUpdateLifecycle()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClient(superToken);

        // Seed dedicated Societies 11, 12, and 13 cleanly in isolated InMemory DB if not yet present
        using (var setupScope = _factory.Services.CreateScope())
        {
            var db = setupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            foreach (var socId in new[] { 11, 12, 13 })
            {
                if (!await db.PmAccounts.AnyAsync(a => a.ID == socId))
                {
                    db.PmAccounts.Add(new PmAccount
                    {
                        ID = socId,
                        SocName = $"Wing Test Society {socId}",
                        Code = $"WTS{socId}",
                        IsActive = true,
                        CreatedDate = DateTime.UtcNow
                    });
                }
            }
            await db.SaveChangesAsync();
        }

        // 1. Society 11 creates Wing Code "A", Name "Wing A" -> 200 OK
        var s11CreateResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 11,
            Code = "A",
            Name = "Wing A",
            IsActive = true
        });
        s11CreateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var s11Wing = await s11CreateResp.Content.ReadFromJsonAsync<WingListDto>();
        s11Wing.Should().NotBeNull();
        s11Wing!.Code.Should().Be("A");
        s11Wing.Name.Should().Be("Wing A");
        s11Wing.IsActive.Should().BeTrue();

        // 2. Society 11 creates duplicate Code "A" (case-insensitive "a") -> 409 Conflict ProblemDetails
        var s11DupCodeResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 11,
            Code = "a",
            Name = "Wing Another",
            IsActive = true
        });
        s11DupCodeResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using (var errDoc = JsonDocument.Parse(await s11DupCodeResp.Content.ReadAsStringAsync()))
        {
            errDoc.RootElement.GetProperty("status").GetInt32().Should().Be(409);
            errDoc.RootElement.GetProperty("detail").GetString().Should().Be("A wing with this code already exists.");
            errDoc.RootElement.TryGetProperty("correlationId", out var corr).Should().BeTrue();
            corr.GetString().Should().NotBeNullOrWhiteSpace();
        }

        // 3. Society 12 & Society 13 can BOTH create Code "A", Name "Wing A" -> 200 OK
        var s12CreateResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 12,
            Code = "A",
            Name = "Wing A",
            IsActive = true
        });
        s12CreateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var s12Wing = (await s12CreateResp.Content.ReadFromJsonAsync<WingListDto>())!;

        var s13CreateResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 13,
            Code = "A",
            Name = "Wing A",
            IsActive = true
        });
        s13CreateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Society 11 creates another active wing with Name "Wing A" and different Code "B" -> 409 Conflict
        var s11DupNameResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 11,
            Code = "B",
            Name = "Wing A",
            IsActive = true
        });
        s11DupNameResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
        using (var errDoc = JsonDocument.Parse(await s11DupNameResp.Content.ReadAsStringAsync()))
        {
            errDoc.RootElement.GetProperty("status").GetInt32().Should().Be(409);
            errDoc.RootElement.GetProperty("detail").GetString().Should().Be("An active wing with this name already exists.");
            errDoc.RootElement.TryGetProperty("correlationId", out _).Should().BeTrue();
        }

        // 5. Deactivate Society 11 Wing "A": Name "Wing A" is reusable with Code "C", and re-adding Code "A" reactivates the inactive wing without creating duplicates
        (await client.DeleteAsync($"/api/padmin/wings/{s11Wing.Id}")).StatusCode.Should().Be(HttpStatusCode.OK);

        var reuseNameResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 11,
            Code = "C",
            Name = "Wing A",
            IsActive = true
        });
        reuseNameResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var s11WingC = (await reuseNameResp.Content.ReadFromJsonAsync<WingListDto>())!;

        var reactivateCodeAResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 11,
            Code = "A",
            Name = "Wing A Reactivated",
            IsActive = true
        });
        reactivateCodeAResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var reactivatedWingA = (await reactivateCodeAResp.Content.ReadFromJsonAsync<WingListDto>())!;
        reactivatedWingA.Id.Should().Be(s11Wing.Id);
        reactivatedWingA.IsActive.Should().BeTrue();

        // Adding another active Code "A" while reactivated wing is active returns 409 Conflict
        (await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 11,
            Code = "A",
            Name = "Wing Duplicate Attempt",
            IsActive = true
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        // 6. Updating a wing excludes its own ID and enforces same-society duplicate protection; Society 12 retains Code "A" / Name "Wing A"
        (await client.PutAsJsonAsync($"/api/padmin/wings/{s12Wing.Id}", new UpdateWingDto
        {
            Code = "A",
            Name = "Wing A",
            IsActive = true
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.PutAsJsonAsync($"/api/padmin/wings/{s11WingC.Id}", new UpdateWingDto
        {
            Code = "A",
            Name = "Wing C Updated",
            IsActive = true
        })).StatusCode.Should().Be(HttpStatusCode.Conflict);

        var s12List = await client.GetFromJsonAsync<List<WingListDto>>("/api/padmin/wings?societyId=12");
        s12List.Should().ContainSingle(w => w.Id == s12Wing.Id && w.Code == "A" && w.Name == "Wing A" && w.IsActive);
    }

    [Fact]
    public async Task PAdminFloors_DeactivateEmptyFloorAndMappedFloor_SucceedsAndExcludesFromActiveFloors()
    {
        var superToken = _factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = CreateClient(superToken);
        var suffix = Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        var wingResp = await client.PostAsJsonAsync("/api/padmin/wings", new CreateWingDto
        {
            SocietyID = 1,
            Code = $"FD{suffix}",
            Name = $"FloorDel Wing {suffix}",
            IsActive = true
        });
        wingResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var wingId = (await wingResp.Content.ReadFromJsonAsync<WingListDto>())!.Id;

        // Create an empty floor (0 flats configured)
        var floor1Resp = await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto
        {
            SocietyId = 1,
            WingId = wingId,
            Name = $"Empty Floor {suffix}",
            FloorNumber = 1,
            IsActive = true
        });
        floor1Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var emptyFloorId = (await floor1Resp.Content.ReadFromJsonAsync<FloorListDto>())!.Id;

        // Deleting an empty floor returns 200 OK instead of 400 "Floor is not configured for this society wing."
        (await client.DeleteAsync($"/api/padmin/societies/1/wings/{wingId}/floors/{emptyFloorId}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var activeFloorsAfterFirstDelete = await client.GetFromJsonAsync<List<FloorResponseDto>>(
            $"/api/padmin/masters/floors?societyId=1&wingId={wingId}");
        activeFloorsAfterFirstDelete.Should().NotContain(f => f.Id == emptyFloorId);

        // Deleting again returns 400 because floor is no longer active/configured
        (await client.DeleteAsync($"/api/padmin/societies/1/wings/{wingId}/floors/{emptyFloorId}"))
            .StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // Floor with configured flat deactivates both the flat mapping and the FloorMaster record
        var floor2Resp = await client.PostAsJsonAsync("/api/padmin/masters/floors", new CreateFloorDto
        {
            SocietyId = 1,
            WingId = wingId,
            Name = $"Mapped Floor {suffix}",
            FloorNumber = 2,
            IsActive = true
        });
        floor2Resp.StatusCode.Should().Be(HttpStatusCode.OK);
        var mappedFloorId = (await floor2Resp.Content.ReadFromJsonAsync<FloorListDto>())!.Id;

        (await client.PostAsJsonAsync("/api/padmin/masters/flats", new CreateFlatDto
        {
            SocietyId = 1,
            WingId = wingId,
            FloorId = mappedFloorId,
            Code = $"F2-{suffix}",
            TypeId = 1
        })).StatusCode.Should().Be(HttpStatusCode.OK);

        (await client.DeleteAsync($"/api/padmin/societies/1/wings/{wingId}/floors/{mappedFloorId}"))
            .StatusCode.Should().Be(HttpStatusCode.OK);

        var activeFloorsAfterSecondDelete = await client.GetFromJsonAsync<List<FloorResponseDto>>(
            $"/api/padmin/masters/floors?societyId=1&wingId={wingId}");
        activeFloorsAfterSecondDelete.Should().NotContain(f => f.Id == mappedFloorId);
    }
}
