using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Premisus.Domain.Constants;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Persistence.Repositories;

namespace Premisus.IntegrationTests;

public class PremisusWebApplicationFactory : WebApplicationFactory<Program>
{
    private readonly string _dbName = $"PremisusIntegrationTests_{Guid.NewGuid():N}";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("DatabaseProvider", "InMemory");
        builder.UseSetting("ConnectionStrings:PostgreSqlConnection", "Host=localhost;Database=unused_in_tests");
        builder.UseSetting("ConnectionStrings:SqlServerConnection", "Server=localhost;Database=unused_in_tests");
        builder.UseSetting("Jwt:Key", "IntegrationTestSuperSecretKeyForJwtValidation2026!");
        builder.UseSetting("Jwt:Issuer", "RentalAPI");
        builder.UseSetting("Jwt:Audience", "RentalAPIUsers");
        builder.UseSetting("Jwt:DurationInMinutes", "60");
        builder.UseSetting("PhotoStorage:SigningKey", "IntegrationTestDedicatedPhotoSigningSecretKey2026!");

        builder.ConfigureAppConfiguration((_, config) =>
        {
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "InMemory",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=localhost;Database=unused_in_tests",
                ["ConnectionStrings:SqlServerConnection"] = "Server=localhost;Database=unused_in_tests",
                ["Jwt:Key"] = "IntegrationTestSuperSecretKeyForJwtValidation2026!",
                ["Jwt:Issuer"] = "RentalAPI",
                ["Jwt:Audience"] = "RentalAPIUsers",
                ["Jwt:DurationInMinutes"] = "60",
                ["PhotoStorage:SigningKey"] = "IntegrationTestDedicatedPhotoSigningSecretKey2026!"
            });
        });

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AppDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<AppDbContext>();

            services.AddDbContext<AppDbContext>(options =>
                options.UseInMemoryDatabase(_dbName)
                    .ConfigureWarnings(w => w.Ignore(InMemoryEventId.TransactionIgnoredWarning)));

            using var sp = services.BuildServiceProvider();
            using var scope = sp.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            if (!db.Database.IsInMemory())
                throw new InvalidOperationException("This fixture requires the EF InMemory provider.");
            SeedTestData(db);
        });
    }

    public string IssueToken(int userId, string roleCode, int? societyId = null, int? roleId = null)
    {
        using var scope = Services.CreateScope();
        var jwt = scope.ServiceProvider.GetRequiredService<JwtService>();
        var user = new SysmUser
        {
            Id = userId,
            UserName = $"user{userId}",
            Email = $"user{userId}@test.local",
            RoleId = roleId ?? 1
        };
        return jwt.GenerateToken(user, roleCode, societyId);
    }

    private static void SeedTestData(AppDbContext db)
    {
        if (db.Roles.Any()) return;

        db.Roles.AddRange(
            new Role { Id = 1, Code = AppRoles.SuperAdmin, Name = "Super Admin", IsActive = true },
            new Role { Id = 2, Code = AppRoles.SocietyAdmin, Name = "Society Admin", IsActive = true },
            new Role { Id = 3, Code = AppRoles.Resident, Name = "Resident", IsActive = true },
            new Role { Id = 4, Code = AppRoles.Security, Name = "Security", IsActive = true }
        );

        db.VisitorStatuses.AddRange(
            new VisitorStatus { Id = 1, Code = VisitorStatusConstants.Pending, Name = "Pending", IsActive = true },
            new VisitorStatus { Id = 2, Code = VisitorStatusConstants.Approved, Name = "Approved", IsActive = true },
            new VisitorStatus { Id = 3, Code = VisitorStatusConstants.Rejected, Name = "Rejected", IsActive = true },
            new VisitorStatus { Id = 4, Code = VisitorStatusConstants.Expired, Name = "Expired", IsActive = true },
            new VisitorStatus { Id = 5, Code = VisitorStatusConstants.CheckedIn, Name = "Checked In", IsActive = true },
            new VisitorStatus { Id = 6, Code = VisitorStatusConstants.CheckedOut, Name = "Checked Out", IsActive = true },
            new VisitorStatus { Id = 7, Code = VisitorStatusConstants.Cancelled, Name = "Cancelled", IsActive = true }
        );

        db.PmAccounts.AddRange(
            new PmAccount { ID = 1, SocName = "Society One", Code = "PMSOC1", Email = "s1@test.local", IsActive = true },
            new PmAccount { ID = 2, SocName = "Society Two", Code = "PMSOC2", Email = "s2@test.local", IsActive = true }
        );

        var hasher = new PasswordHasher<PmAdminAccount>();
        var admin1 = new PmAdminAccount
        {
            ID = 1, SocietyID = 1, Name = "Admin One", Email = "admin1@test.local", Username = "admin1", IsActive = true, CreatedDate = DateTime.UtcNow
        };
        admin1.PasswordHash = hasher.HashPassword(admin1, "Admin@123");

        var admin2 = new PmAdminAccount
        {
            ID = 2, SocietyID = 2, Name = "Admin Two", Email = "admin2@test.local", Username = "admin2", IsActive = true, CreatedDate = DateTime.UtcNow
        };
        admin2.PasswordHash = hasher.HashPassword(admin2, "Admin@123");
        db.PmAdminAccounts.AddRange(admin1, admin2);

        db.SysmUsers.AddRange(
            new SysmUser { Id = 1, UserName = "superadmin", Email = "sa@test.local", Password = BCrypt.Net.BCrypt.HashPassword("Super@123"), RoleId = 1, IsActive = true },
            new SysmUser { Id = 2, UserName = "admin1", Email = "admin1@test.local", Password = admin1.PasswordHash, RoleId = 2, AdminID = 1, IsActive = true },
            new SysmUser { Id = 3, UserName = "admin2", Email = "admin2@test.local", Password = admin2.PasswordHash, RoleId = 2, AdminID = 2, IsActive = true },
            new SysmUser { Id = 4, UserName = "sec1", Email = "sec1@test.local", Password = BCrypt.Net.BCrypt.HashPassword("Sec@123"), RoleId = 4, IsActive = true },
            new SysmUser { Id = 5, UserName = "sec2", Email = "sec2@test.local", Password = BCrypt.Net.BCrypt.HashPassword("Sec@123"), RoleId = 4, IsActive = true },
            new SysmUser { Id = 6, UserName = "res1", Email = "res1@test.local", Password = BCrypt.Net.BCrypt.HashPassword("Res@123"), RoleId = 3, IsActive = true },
            new SysmUser { Id = 7, UserName = "res2", Email = "res2@test.local", Password = BCrypt.Net.BCrypt.HashPassword("Res@123"), RoleId = 3, IsActive = true }
        );

        db.SocietySecurityMappings.AddRange(
            new SocietySecurityMapping { ID = 1, SocietyID = 1, UserID = 4, IsActive = true, CreatedDate = DateTime.UtcNow },
            new SocietySecurityMapping { ID = 2, SocietyID = 2, UserID = 5, IsActive = true, CreatedDate = DateTime.UtcNow }
        );

        db.WingMasters.AddRange(
            new WingMaster { Id = 1, SocietyID = 1, Code = "A", Name = "Wing A", IsActive = true },
            new WingMaster { Id = 2, SocietyID = 2, Code = "B", Name = "Wing B", IsActive = true }
        );
        db.FloorMasters.AddRange(
            new FloorMaster { Id = 1, SocietyID = 1, WingID = 1, Code = "1", Name = "Floor 1", FloorNumber = 1, IsActive = true },
            new FloorMaster { Id = 2, SocietyID = 2, WingID = 2, Code = "1", Name = "Floor 1", FloorNumber = 1, IsActive = true }
        );
        db.FlatCategoryMasters.Add(new FlatCategoryMaster { Id = 1, Type = "2BHK" });
        db.PmSocietyWingFlatConfigs.AddRange(
            new PmSocietyWingFlatConfig { Id = 1, SocietyId = 1, WingId = 1, FloorId = 1, FlatTypeId = 1, FlatID = 1, FlatNumber = "A-101", IsActive = true },
            new PmSocietyWingFlatConfig { Id = 2, SocietyId = 2, WingId = 2, FloorId = 2, FlatTypeId = 1, FlatID = 2, FlatNumber = "B-201", IsActive = true }
        );

        db.Residents.AddRange(
            new Resident { Id = 1, UserId = 6, Name = "Resident One", Status = "Approved", CreatedDate = DateTime.UtcNow },
            new Resident { Id = 2, UserId = 7, Name = "Resident Two", Status = "Approved", CreatedDate = DateTime.UtcNow }
        );

        db.ResidentFlatMappings.AddRange(
            new ResidentFlatMapping { Id = 1, ResidentId = 1, SocietyWingFlatConfigId = 1, IsPrimary = true, IsActive = true },
            new ResidentFlatMapping { Id = 2, ResidentId = 2, SocietyWingFlatConfigId = 2, IsPrimary = true, IsActive = true }
        );

        db.SaveChanges();
    }
}
