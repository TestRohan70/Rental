using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Infrastructure.Persistence;
using Premisus.Application.Features.VisitorManagement.DTOs;
using Premisus.Domain.Constants;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Premisus.IntegrationTests;

[Trait("Category", "Integration")]
public class VisitorEndpointsIntegrationTests : IClassFixture<PremisusWebApplicationFactory>
{
    private readonly PremisusWebApplicationFactory _factory;

    public VisitorEndpointsIntegrationTests(PremisusWebApplicationFactory factory)
    {
        _factory = factory;
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("  12  ", "12")]
    [InlineData("12345678901234567890", "12345678901234567890")]
    [InlineData("123456789012345678901", null)]
    public async Task PhoneValidation_AppliesToJsonAndMultipart(string? input, string? expected)
    {
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        using var resident = CreateClient(_factory.IssueToken(6, AppRoles.Resident, 1, 3));
        using var gate = CreateClient(_factory.IssueToken(4, AppRoles.Security, 1, 4));
        var before = await db.VisitorRequests.CountAsync();
        var notifications = await db.Notifications.CountAsync();
        var name = Guid.NewGuid().ToString();
        var json = new Dictionary<string, string> { ["visitorName"] = name };
        using var form = new MultipartFormDataContent();
        form.Add(new StringContent(name), "VisitorName");
        form.Add(new StringContent("1"), "SocietyWingFlatConfigId");
        if (input != null)
        {
            json["visitorPhone"] = input;
            form.Add(new StringContent(input), "VisitorPhone");
        }
        using var planned = await resident.PostAsJsonAsync("/api/Visitor/planned", json);
        using var unplanned = await gate.PostAsync("/api/Visitor/unplanned", form);
        if (input?.Length > 20)
        {
            Assert.Equal(HttpStatusCode.BadRequest, planned.StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, unplanned.StatusCode);
            Assert.Equal(before, await db.VisitorRequests.CountAsync());
            Assert.Equal(notifications, await db.Notifications.CountAsync());
            return;
        }
        Assert.Equal(HttpStatusCode.OK, planned.StatusCode);
        Assert.Equal(HttpStatusCode.OK, unplanned.StatusCode);
        var rows = await db.VisitorRequests.Where(r => r.VisitorName == name).ToListAsync();
        Assert.Equal(2, rows.Count);
        Assert.All(rows, r => Assert.Equal(expected, r.VisitorPhone));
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
    public async Task PlannedPass_RejectsExpiredOtpWrongTenantAndUnverifiedEntry()
    {
        using var resident = CreateClient(_factory.IssueToken(6, AppRoles.Resident, 1, 3));
        using var gate = CreateClient(_factory.IssueToken(4, AppRoles.Security, 1, 4));
        using var otherGate = CreateClient(_factory.IssueToken(5, AppRoles.Security, 2, 4));
        var response = await resident.PostAsJsonAsync("/api/Visitor/planned",
            new CreatePlannedVisitorRequestDto { VisitorName = "Expiry Test" });
        response.EnsureSuccessStatusCode();
        var pass = (await response.Content.ReadFromJsonAsync<PlannedVisitorResponseDto>())!;
        var id = pass.VisitorRequestId;
        var otp = new VerifyOtpDto { VisitorRequestId = id, Otp = pass.Otp };
        var path = $"/api/Visitor/{id}";

        (await otherGate.PostAsJsonAsync("/api/Visitor/verify-otp", otp)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await otherGate.PostAsJsonAsync($"{path}/check-in", new CheckInDto())).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await gate.PostAsJsonAsync($"{path}/check-in", new CheckInDto())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await gate.PostAsJsonAsync($"{path}/check-out", new CheckOutDto())).StatusCode.Should().Be(HttpStatusCode.BadRequest);

        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var request = await db.VisitorRequests.SingleAsync(r => r.Id == id);
        request.OTPExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        (await gate.PostAsJsonAsync("/api/Visitor/verify-otp", otp)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        (await db.VisitorVisits.AnyAsync(v => v.VisitorRequestId == id)).Should().BeFalse();
    }

    [Fact]
    public async Task PlannedVisitorLifecycle_OtpVerificationCheckInCheckOutAndHistory_WorkEndToEnd()
    {
        var residentToken = _factory.IssueToken(6, AppRoles.Resident, societyId: 1, roleId: 3);
        var securityToken = _factory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);
        using var residentClient = CreateClient(residentToken);
        using var securityClient = CreateClient(securityToken);

        // 1. Resident creates planned pass
        var createResp = await residentClient.PostAsJsonAsync("/api/Visitor/planned", new CreatePlannedVisitorRequestDto
        {
            VisitorName = "Planned Guest",
            VisitorPhone = "9990001112",
            Purpose = "Family Visit"
        });
        createResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var created = await createResp.Content.ReadFromJsonAsync<PlannedVisitorResponseDto>();
        created.Should().NotBeNull();
        created!.Otp.Should().MatchRegex("^[0-9]{6}$");

        // 2. Wrong OTP fails -> 400
        var badOtpResp = await securityClient.PostAsJsonAsync("/api/Visitor/verify-otp", new VerifyOtpDto
        {
            VisitorRequestId = created.VisitorRequestId,
            Otp = "000000"
        });
        badOtpResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 3. Valid OTP verifies -> 200
        var verifyResp = await securityClient.PostAsJsonAsync("/api/Visitor/verify-otp", new VerifyOtpDto
        {
            VisitorRequestId = created.VisitorRequestId,
            Otp = created.Otp
        });
        verifyResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 4. Replay fails -> 400
        var replayResp = await securityClient.PostAsJsonAsync("/api/Visitor/verify-otp", new VerifyOtpDto
        {
            VisitorRequestId = created.VisitorRequestId,
            Otp = created.Otp
        });
        replayResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 5. Check-in -> appears in inside
        var checkInResp = await securityClient.PostAsJsonAsync($"/api/Visitor/{created.VisitorRequestId}/check-in", new CheckInDto { Gate = "East Gate" });
        checkInResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var checkIn = await checkInResp.Content.ReadFromJsonAsync<VisitorVisitResponseDto>();
        checkIn!.StatusCode.Should().Be(VisitorStatusConstants.CheckedIn);

        (await securityClient.PostAsJsonAsync($"/api/Visitor/{created.VisitorRequestId}/check-in",
            new CheckInDto())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        var inside = await securityClient.GetFromJsonAsync<List<VisitorRequestResponseDto>>("/api/Visitor/inside");
        inside!.Should().Contain(v => v.Id == created.VisitorRequestId);

        // 6. Check-out -> moves to society history CHECKED_OUT
        var checkOutResp = await securityClient.PostAsJsonAsync($"/api/Visitor/{created.VisitorRequestId}/check-out", new CheckOutDto());
        checkOutResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var checkOut = await checkOutResp.Content.ReadFromJsonAsync<VisitorVisitResponseDto>();
        checkOut!.StatusCode.Should().Be(VisitorStatusConstants.CheckedOut);

        (await securityClient.PostAsJsonAsync($"/api/Visitor/{created.VisitorRequestId}/check-out",
            new CheckOutDto())).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        using var scope = _factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var visit = await db.VisitorVisits.SingleAsync(v => v.VisitorRequestId == created.VisitorRequestId);
        visit.CheckInDateTime.Should().NotBeNull();
        visit.CheckOutDateTime.Should().BeOnOrAfter(visit.CheckInDateTime!.Value);

        var history = await securityClient.GetFromJsonAsync<List<VisitorRequestResponseDto>>("/api/Visitor/society/history?status=CHECKED_OUT&visitType=PLANNED");
        history!.Should().Contain(v => v.Id == created.VisitorRequestId);
    }

    [Fact]
    public async Task UnplannedVisitor_PhotoMagicBytesSignedPhotoAccessAndTenantIsolation_WorkEndToEnd()
    {
        var securityToken = _factory.IssueToken(4, AppRoles.Security, societyId: 1, roleId: 4);
        var resident1Token = _factory.IssueToken(6, AppRoles.Resident, societyId: 1, roleId: 3);
        var resident2Token = _factory.IssueToken(7, AppRoles.Resident, societyId: 2, roleId: 3);

        using var securityClient = CreateClient(securityToken);
        using var resident1Client = CreateClient(resident1Token);
        using var resident2Client = CreateClient(resident2Token);
        using var anonClient = CreateClient();

        // 1. Lookup unit & resident via hierarchy endpoints
        var wings = await securityClient.GetFromJsonAsync<List<WingDto>>("/api/Visitor/wings");
        wings.Should().ContainSingle(w => w.Code == "A");

        var floors = await securityClient.GetFromJsonAsync<List<FloorDto>>("/api/Visitor/floors?wingId=1");
        floors.Should().ContainSingle(f => f.Name == "Floor 1");

        var flats = await securityClient.GetFromJsonAsync<List<FlatDto>>("/api/Visitor/flats?wingId=1&floorId=1");
        flats.Should().ContainSingle(f => f.Id == 1);

        var lookupResp = await securityClient.GetAsync("/api/Visitor/lookup?wingId=1&floorId=1&flatId=1");
        lookupResp.StatusCode.Should().Be(HttpStatusCode.OK);
        using (var lookupDoc = JsonDocument.Parse(await lookupResp.Content.ReadAsStringAsync()))
        {
            lookupDoc.RootElement.GetProperty("name").GetString().Should().Be("Resident One");
        }

        // 2. Spoofed non-image photo rejected with 400
        using (var spoofForm = new MultipartFormDataContent())
        {
            spoofForm.Add(new StringContent("Spoofed Visitor"), "VisitorName");
            spoofForm.Add(new StringContent("1"), "SocietyWingFlatConfigId");
            var fakeContent = new ByteArrayContent(Encoding.UTF8.GetBytes("not-a-png"));
            fakeContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
            spoofForm.Add(fakeContent, "VisitorPhoto", "spoof.png");

            var spoofResp = await securityClient.PostAsync("/api/Visitor/unplanned", spoofForm);
            spoofResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        using (var emptyForm = new MultipartFormDataContent())
        {
            emptyForm.Add(new StringContent("Empty upload"), "VisitorName");
            emptyForm.Add(new StringContent("1"), "SocietyWingFlatConfigId");
            emptyForm.Add(new ByteArrayContent(Array.Empty<byte>()), "VisitorPhoto", "empty.png");
            (await securityClient.PostAsync("/api/Visitor/unplanned", emptyForm)).StatusCode.Should().Be(HttpStatusCode.BadRequest);
        }

        // 3. Valid PNG header upload creates unplanned request and returns signed photo URL
        var validPngHeader = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D };
        VisitorRequestResponseDto createdUnplanned;
        using (var validForm = new MultipartFormDataContent())
        {
            validForm.Add(new StringContent("Delivery Visitor"), "VisitorName");
            validForm.Add(new StringContent("8887776665"), "VisitorPhone");
            validForm.Add(new StringContent("Parcel"), "Purpose");
            validForm.Add(new StringContent("1"), "SocietyWingFlatConfigId");
            var pngContent = new ByteArrayContent(validPngHeader);
            pngContent.Headers.ContentType = MediaTypeHeaderValue.Parse("image/png");
            validForm.Add(pngContent, "VisitorPhoto", "parcel.png");

            var createResp = await securityClient.PostAsync("/api/Visitor/unplanned", validForm);
            createResp.StatusCode.Should().Be(HttpStatusCode.OK);
            createdUnplanned = (await createResp.Content.ReadFromJsonAsync<VisitorRequestResponseDto>())!;
        }

        createdUnplanned.StatusCode.Should().Be(VisitorStatusConstants.Pending);
        createdUnplanned.VisitorPhotoUrl.Should().StartWith("/api/Visitor/photos/");
        createdUnplanned.VisitorPhotoUrl.Should().Contain("sig=");

        // 4. Signed photo URL serves PNG anonymously; tampered signature returns 401
        var signedPhotoResp = await anonClient.GetAsync(createdUnplanned.VisitorPhotoUrl);
        signedPhotoResp.StatusCode.Should().Be(HttpStatusCode.OK);
        signedPhotoResp.Content.Headers.ContentType!.MediaType.Should().Be("image/png");

        var unsigned = createdUnplanned.VisitorPhotoUrl!.Split('?')[0];
        (await anonClient.GetAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        (await resident1Client.GetAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await securityClient.GetAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.OK);
        (await resident2Client.GetAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await resident2Client.GetAsync(createdUnplanned.VisitorPhotoUrl)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        using var otherSecurity = CreateClient(_factory.IssueToken(5, AppRoles.Security, societyId: 2, roleId: 4));
        (await otherSecurity.GetAsync(unsigned)).StatusCode.Should().Be(HttpStatusCode.NotFound);
        (await securityClient.GetAsync(createdUnplanned.VisitorPhotoUrl + "tamper")).StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        var tamperedResp = await anonClient.GetAsync(createdUnplanned.VisitorPhotoUrl + "tamper");
        tamperedResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 5. Cross-resident approve returns 404; owning resident approves -> 200
        (await resident2Client.PostAsync($"/api/Visitor/{createdUnplanned.Id}/approve", null)).StatusCode.Should().Be(HttpStatusCode.NotFound);

        var approveResp = await resident1Client.PostAsync($"/api/Visitor/{createdUnplanned.Id}/approve", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approveResp.Content.ReadFromJsonAsync<VisitorRequestResponseDto>();
        approved!.StatusCode.Should().Be(VisitorStatusConstants.Approved);

        using var cleanup = _factory.Services.CreateScope();
        await cleanup.ServiceProvider.GetRequiredService<Premisus.Application.Features.VisitorManagement.Interfaces.IPhotoStorageService>()
            .DeleteAsync(unsigned);
    }
}
