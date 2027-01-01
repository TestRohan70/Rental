using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Persistence;
using System;
using System.Collections.Generic;

namespace Premisus.IntegrationTests.Postgres;

/// <summary>
/// Isolated <see cref="WebApplicationFactory{TEntryPoint}"/> for opt-in PostgreSQL integration tests.
/// Strictly requires a validated <c>PREMISUS_PG_TEST_CONNECTION</c> target pointing to
/// local <c>Premisus306_IntegrationTest</c>; never falls back to configuration files
/// and never executes destructive schema resets or blanket table wipes.
/// </summary>
public class PostgresWebApplicationFactory : WebApplicationFactory<Program>
{
    private PostgresTestTargetOptions? _validatedTarget;

    public PostgresTestTargetOptions TargetOptions =>
        _validatedTarget ?? throw new InvalidOperationException("Factory host has not validated the PostgreSQL test target yet.");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        var validated = PostgresTestTargetValidator.GetValidatedFromEnvironmentOrThrow();
        _validatedTarget = validated;

        builder.UseEnvironment("PostgresTesting");
        builder.UseSetting("DatabaseProvider", PostgresTestTargetValidator.ExpectedProvider);
        builder.UseSetting("ConnectionStrings:PostgreSqlConnection", validated.ConnectionString);
        builder.UseSetting("ConnectionStrings:SqlServerConnection", string.Empty);
        builder.UseSetting("Jwt:Key", $"PgIntegrationTestKey_{Guid.NewGuid():N}_{Guid.NewGuid():N}");
        builder.UseSetting("Jwt:Issuer", "RentalAPI");
        builder.UseSetting("Jwt:Audience", "RentalAPIUsers");
        builder.UseSetting("Jwt:DurationInMinutes", "60");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = PostgresTestTargetValidator.ExpectedProvider,
                ["ConnectionStrings:PostgreSqlConnection"] = validated.ConnectionString,
                ["ConnectionStrings:SqlServerConnection"] = null,
                ["Jwt:Key"] = $"PgIntegrationTestKey_{Guid.NewGuid():N}_{Guid.NewGuid():N}",
                ["Jwt:Issuer"] = "RentalAPI",
                ["Jwt:Audience"] = "RentalAPIUsers",
                ["Jwt:DurationInMinutes"] = "60"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<AppDbContext>();

            services.AddDbContext<AppDbContext>(options =>
                options.UseNpgsql(validated.ConnectionString));
        });
    }

    public string IssueToken(int userId, string roleCode, int? societyId = null, int? roleId = null)
    {
        using var scope = Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtService>();
        var user = new SysmUser
        {
            Id = userId,
            UserName = $"pgtest_{userId}",
            Email = $"pgtest_{userId}@test.local",
            RoleId = roleId ?? 1
        };
        return jwt.GenerateToken(user, roleCode, societyId);
    }
}
