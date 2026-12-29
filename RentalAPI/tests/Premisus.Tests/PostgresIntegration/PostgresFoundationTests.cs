using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Domain.Common;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Premisus.IntegrationTests.Postgres;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace Premisus.IntegrationTests;

/// <summary>
/// Opt-in live PostgreSQL integration tests targeting ONLY a separately provisioned local
/// <c>Premisus306_IntegrationTest</c> database via <c>PREMISUS_PG_TEST_CONNECTION</c>.
/// All tests are skipped automatically when the environment variable is absent.
/// </summary>
[Trait("Category", "PostgresIntegration")]
public class PostgresFoundationTests
{
    [PostgresIntegrationFact]
    public async Task ModelAndSeed_FloorTemplatesAndNullableFlatType_LoadWithoutCastErrors()
    {
        using var factory = new PostgresWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        db.Database.IsNpgsql().Should().BeTrue();
        db.Database.GetDbConnection().Database.Should().Be(PostgresTestTargetValidator.ExpectedDatabaseName);

        await using var rollback = await PostgresTestIsolationHelper.BeginRollbackScopeAsync(db);

        var floors = await db.FloorMasters.AsNoTracking().ToListAsync();
        floors.Should().Contain(f => f.SocietyID == null && f.WingID == null);

        var tag = PostgresTestIsolationHelper.CreateUniqueTag("NF");
        var society = new PmAccount { SocName = $"NullableTest {tag}", Code = $"NT_{tag}", IsActive = true, CreatedDate = DateTime.UtcNow };
        db.PmAccounts.Add(society);
        await db.SaveChangesAsync();

        var wing = new WingMaster { SocietyID = society.ID, Code = $"W_{tag}", Name = $"Wing {tag}", IsActive = true };
        db.WingMasters.Add(wing);
        await db.SaveChangesAsync();

        var floor = new FloorMaster { SocietyID = society.ID, WingID = wing.Id, Name = $"Floor {tag}", FloorNumber = 1, IsActive = true };
        var flatCfg = new PmFlatConfig { FlatNumber = $"101-{tag}", FlatTypeID = 1, IsActive = true, CreatedDate = DateTime.UtcNow };
        db.FloorMasters.Add(floor);
        db.PmFlatConfigs.Add(flatCfg);
        await db.SaveChangesAsync();

        var swfc = new PmSocietyWingFlatConfig
        {
            SocietyId = society.ID,
            WingId = wing.Id,
            FloorId = floor.Id,
            FlatID = flatCfg.Id,
            FlatTypeId = null,
            FlatNumber = $"101-{tag}",
            IsActive = true
        };
        db.PmSocietyWingFlatConfigs.Add(swfc);
        await db.SaveChangesAsync();

        db.ChangeTracker.Clear();

        var reloaded = await db.PmSocietyWingFlatConfigs.AsNoTracking()
            .Include(x => x.FlatType)
            .SingleAsync(x => x.Id == swfc.Id);

        reloaded.FlatTypeId.Should().BeNull();
        reloaded.FlatType.Should().BeNull();
        reloaded.FlatNumber.Should().Be($"101-{tag}");
    }

    [PostgresIntegrationFact]
    public async Task PmAccount_CreateAndRead_RoundTripsJsonbObjectArrayAndTimestampsWithinRollback()
    {
        using var factory = new PostgresWebApplicationFactory();
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        db.Database.IsNpgsql().Should().BeTrue();
        db.Database.GetDbConnection().Database.Should().Be(PostgresTestTargetValidator.ExpectedDatabaseName);

        await using var rollback = await PostgresTestIsolationHelper.BeginRollbackScopeAsync(db);

        var tag = PostgresTestIsolationHelper.CreateUniqueTag("SOC");
        using var jsonObj = JsonDocument.Parse("{\"Name\":\"Desk\",\"Contact\":\"123\"}");
        using var jsonArr = JsonDocument.Parse("[{\"wing\":\"A\"}]");

        var acctObj = new PmAccount
        {
            SocName = $"PgTest {tag}",
            Code = $"PG_{tag}",
            IsActive = true,
            SpcDtl = jsonObj,
            CreatedDate = new DateTime(2026, 12, 28, 10, 15, 30, DateTimeKind.Utc)
        };
        var acctArr = new PmAccount
        {
            SocName = $"PgTestArr {tag}",
            Code = $"PGA_{tag}",
            IsActive = true,
            SpcDtl = jsonArr,
            CreatedDate = new DateTime(2026, 12, 28, 11, 20, 45, DateTimeKind.Utc)
        };

        db.PmAccounts.AddRange(acctObj, acctArr);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var loaded = await db.PmAccounts.AsNoTracking()
            .Where(a => a.Code == $"PG_{tag}" || a.Code == $"PGA_{tag}")
            .OrderBy(a => a.ID)
            .ToListAsync();

        loaded.Should().HaveCount(2);
        loaded[0].SpcDtl!.RootElement.ValueKind.Should().Be(JsonValueKind.Object);
        loaded[0].SpcDtl!.RootElement.GetProperty("Name").GetString().Should().Be("Desk");
        loaded[1].SpcDtl!.RootElement.ValueKind.Should().Be(JsonValueKind.Array);
        loaded[1].SpcDtl!.RootElement.GetArrayLength().Should().Be(1);
        UtcDateTime.SpecifyUtc(loaded[0].CreatedDate)!.Value.Should().Be(new DateTime(2026, 12, 28, 10, 15, 30, DateTimeKind.Utc));
    }

    [PostgresIntegrationFact]
    public async Task GlobalExceptionHandler_LivePostgres23505_Returns409WithCorrelationId()
    {
        using var factory = new PostgresWebApplicationFactory();
        var token = factory.IssueToken(1, AppRoles.SuperAdmin, roleId: 1);
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);

        var tracker = new PostgresCreatedRecordTracker();
        var tag = PostgresTestIsolationHelper.CreateUniqueTag("DUP");

        try
        {
            var firstResp = await client.PostAsJsonAsync("/api/PmAccount", new PmAccountSaveDto
            {
                SocName = $"First {tag}",
                Email = $"first_{tag}@test.local",
                IsActive = true
            });
            firstResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var first = await firstResp.Content.ReadFromJsonAsync<PmAccountResponseDto>();
            first.Should().NotBeNull();
            tracker.PmAccountIds.Add(first!.ID);

            var secondResp = await client.PostAsJsonAsync("/api/PmAccount", new PmAccountSaveDto
            {
                SocName = $"Second {tag}",
                Email = $"second_{tag}@test.local",
                IsActive = true
            });
            secondResp.StatusCode.Should().Be(HttpStatusCode.OK);
            var second = await secondResp.Content.ReadFromJsonAsync<PmAccountResponseDto>();
            second.Should().NotBeNull();
            tracker.PmAccountIds.Add(second!.ID);

            // Force live PostgreSQL unique constraint UX_Account_Code violation (SQLSTATE 23505)
            var conflictResp = await client.PutAsJsonAsync($"/api/PmAccount/{second.ID}", new PmAccountSaveDto
            {
                SocName = $"Second {tag}",
                Code = first.Code,
                Email = $"second_{tag}@test.local",
                IsActive = true
            });

            conflictResp.StatusCode.Should().Be(HttpStatusCode.Conflict);
            var body = await conflictResp.Content.ReadAsStringAsync();
            body.Should().Contain("\"message\"");
            body.Should().Contain("\"correlationId\"");
            body.Should().Contain("A record with the same unique value already exists.");
            body.Should().NotContain("UX_Account_Code");
            body.Should().NotContain("23505");
        }
        finally
        {
            using var cleanupScope = factory.Services.CreateScope();
            var cleanupDb = cleanupScope.ServiceProvider.GetRequiredService<AppDbContext>();
            cleanupDb.Database.GetDbConnection().Database.Should().Be(PostgresTestTargetValidator.ExpectedDatabaseName);
            await tracker.CleanupTrackedRecordsAsync(cleanupDb);
        }
    }

    [PostgresIntegrationFact(blockedReason: "Requires Phase 7D/Stage 4 partial unique index UX_PmAdminAccounts_OneActiveAdminPerSociety after historical duplicate cleanup.")]
    public Task SocietyAdminProvisioning_ConcurrentRequests_EnforceDbPartialUniqueIndex() =>
        Task.CompletedTask;

    [PostgresIntegrationFact(blockedReason: "Requires Phase 7D/Stage 2 partial unique index UX_pmSocietyWingFlatConfig_ActiveFlatPerWing on Premisus306_IntegrationTest.")]
    public Task SocietyFlatMapping_DuplicateActiveFlatNumber_TriggersPostgres23505As409() =>
        Task.CompletedTask;

    [PostgresIntegrationFact(blockedReason: "Requires owner policy decision and reconciled SysmUser global email/username unique index.")]
    public Task AuthLogin_GlobalEmailAndUsernamePolicy_RejectsCrossRoleDuplicates() =>
        Task.CompletedTask;
}
