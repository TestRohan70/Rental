using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Premisus.Application.Common.Models;
using Premisus.Application.Features.ResidentManagement.DTOs;
using Premisus.Application.Features.SecurityManagement.DTOs;
using Premisus.Application.Features.SocietyManagement.DTOs;
using Premisus.Domain.Common;
using Premisus.Domain.Exceptions;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Options;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Storage;
using RentalAPI.BuildingBlocks.Infrastructure;
using RentalAPI.Extensions;
using System.ComponentModel.DataAnnotations;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class SecurityAndErrorHandlingTests
{
    private sealed class TestWebHostEnv : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";
        public string ApplicationName { get; set; } = "RentalAPI";
        public string WebRootPath { get; set; } = Path.Combine(Path.GetTempPath(), $"w_{Guid.NewGuid():N}");
        public Microsoft.Extensions.FileProviders.IFileProvider WebRootFileProvider { get; set; } = null!;
        public string ContentRootPath { get; set; } = Path.Combine(Path.GetTempPath(), $"c_{Guid.NewGuid():N}");
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = null!;
    }

    [Fact]
    public async Task GlobalExceptionHandler_MasksDbUpdateExceptionAndIncludesCorrelationId()
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);
        var context = new DefaultHttpContext();
        context.TraceIdentifier = "corr-123";
        context.Response.Body = new MemoryStream();

        var dbEx = new DbUpdateException("FATAL: password authentication failed for host secret-db");
        var handled = await handler.TryHandleAsync(context, dbEx, CancellationToken.None);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(500);

        context.Response.Body.Position = 0;
        var json = await new StreamReader(context.Response.Body).ReadToEndAsync();
        json.Should().NotContain("secret-db");
        json.Should().Contain("corr-123");
    }

    [Fact]
    public async Task GlobalExceptionHandler_MapsForbiddenDomainExceptionTo403()
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);
        var context = new DefaultHttpContext();
        context.Response.Body = new MemoryStream();

        await handler.TryHandleAsync(context, new ForbiddenDomainException("Cross-tenant denied"), CancellationToken.None);

        context.Response.StatusCode.Should().Be(403);
        context.Response.Body.Position = 0;
        var problem = await JsonSerializer.DeserializeAsync<ProblemDetails>(context.Response.Body);
        problem!.Detail.Should().Be("Cross-tenant denied");
    }

    [Theory]
    [InlineData("duplicate entry detected")]
    [InlineData("Flat Type 2BHK is already mapped to this floor.")]
    [InlineData("This society already has an assigned Society Admin.")]
    [InlineData("This society already has the maximum of 2 active Society Admins.")]
    public async Task GlobalExceptionHandler_MapsPAdminConflictMessagesTo409WithMessageExtension(string errorMessage)
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);
        var context = new DefaultHttpContext();
        context.TraceIdentifier = "corr-409";
        context.Response.Body = new MemoryStream();

        await handler.TryHandleAsync(context, new InvalidOperationException(errorMessage), CancellationToken.None);

        context.Response.StatusCode.Should().Be(409);
        context.Response.Body.Position = 0;
        var json = await new StreamReader(context.Response.Body).ReadToEndAsync();
        json.Should().Contain("corr-409");
        json.Should().Contain(errorMessage);
    }

    [Fact]
    public void HmacPhotoUrlSigner_ValidatesSignatureAndRejectsTamperingOrTraversal()
    {
        var opts = Options.Create(new PhotoStorageOptions { SigningKey = "UnitTestDedicatedPhotoSigningSecret32BytesLong!" });
        var signer = new HmacPhotoUrlSigner(opts);

        var signed = signer.SignPhotoPath("/uploads/visitors/abc123.jpg")!;
        var uri = new Uri("https://localhost" + signed);
        var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
        var exp = long.Parse(query["exp"]!);
        var sig = query["sig"]!;

        signer.ValidateSignedRequest("abc123.jpg", exp, sig).Should().BeTrue();
        signer.ValidateSignedRequest("other.jpg", exp, sig).Should().BeFalse();
        signer.ValidateSignedRequest("../abc123.jpg", exp, sig).Should().BeFalse();
        signer.ValidateSignedRequest("abc123.jpg", exp - 999999, sig).Should().BeFalse();
    }

    [Fact]
    public void PasswordHasherService_PreservesIdentityV3AndBcryptCompatibility()
    {
        var hasher = new Premisus.Infrastructure.Identity.PasswordHasherService();

        var identityHash = hasher.HashIdentityPassword("SocietyAdmin@123");
        identityHash.Should().StartWith("AQAAAA");
        hasher.VerifyPassword(identityHash, "SocietyAdmin@123").Should().BeTrue();
        hasher.VerifyPassword(identityHash, "WrongPassword").Should().BeFalse();

        var bcryptHash = hasher.HashPassword("Resident@123");
        bcryptHash.Should().StartWith("$2");
        hasher.VerifyPassword(bcryptHash, "Resident@123").Should().BeTrue();
        hasher.VerifyPassword(bcryptHash, "WrongPassword").Should().BeFalse();
    }

    [Fact]
    public async Task LocalPhotoStorageService_ValidatesMagicBytes_AndDeletesSafely()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"c_{Guid.NewGuid():N}");
        var localRoot = Path.Combine(Path.GetTempPath(), $"p_{Guid.NewGuid():N}");
        var photoOptions = Options.Create(new PhotoStorageOptions
        {
            SigningKey = "UnitTestDedicatedPhotoSigningSecret32BytesLong!",
            ContentRootPath = contentRoot,
            WebRootPath = Path.Combine(Path.GetTempPath(), $"w_{Guid.NewGuid():N}")
        });
        var localOptions = Options.Create(new LocalStorageOptions { RootPath = localRoot });
        var signer = new HmacPhotoUrlSigner(photoOptions);
        var fallback = new LegacyLocalPhotoFallback(photoOptions, localOptions, signer);
        var service = new LocalPhotoStorageService(photoOptions, localOptions, signer, fallback);

        try
        {
            var fakeBytes = Encoding.UTF8.GetBytes("this is not a jpeg image");
            var payload = new FileUploadPayload(new MemoryStream(fakeBytes), "evil.jpg", "image/jpeg", fakeBytes.Length);
            Func<Task> actCore = () => service.SaveAsync(new PhotoUploadRequest(payload, SocietyId: 8));
            await actCore.Should().ThrowAsync<InvalidOperationException>().WithMessage("*valid JPG, PNG, or WEBP*");

            var validPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03, 0x04 };
            var pngPayload = new FileUploadPayload(new MemoryStream(validPng), "ok.png", "image/png", validPng.Length);
            var storedResult = await service.SaveAsync(new PhotoUploadRequest(pngPayload, SocietyId: 8));
            storedResult.Should().NotBeNull();
            storedResult!.ObjectKey.Should().MatchRegex(@"^societies/8/visitors/\d{4}/\d{2}/[0-9a-f]{32}\.png$");

            using (var opened = await service.OpenReadAsync(storedResult.ObjectKey))
            {
                opened.Should().NotBeNull();
                opened!.ContentType.Should().Be("image/png");
                opened.Stream.Length.Should().Be(validPng.Length);
            }

            await service.DeleteAsync(storedResult.ObjectKey);
            (await service.OpenReadAsync(storedResult.ObjectKey)).Should().BeNull();
        }
        finally
        {
            if (Directory.Exists(contentRoot))
            {
                Directory.Delete(contentRoot, recursive: true);
            }
            if (Directory.Exists(localRoot))
            {
                Directory.Delete(localRoot, recursive: true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GlobalExceptionHandler_MapsPostgres23505UniqueViolationTo409WithoutLeakingSql(bool nestedInnerException)
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);
        var context = new DefaultHttpContext();
        context.TraceIdentifier = "corr-unique-conflict";
        context.Response.Body = new MemoryStream();

        var pgEx = new PostgresException(
            "duplicate key value violates unique constraint \"UX_Account_Code\" in table \"PmAccount\"",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.UniqueViolation);

        Exception inner = nestedInnerException ? new InvalidOperationException("wrapper", pgEx) : pgEx;
        var dbEx = new DbUpdateException("An error occurred while saving the entity changes.", inner);

        var handled = await handler.TryHandleAsync(context, dbEx, CancellationToken.None);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(409);

        context.Response.Body.Position = 0;
        var json = await new StreamReader(context.Response.Body).ReadToEndAsync();
        json.Should().Contain("A record with the same unique value already exists.");
        json.Should().Contain("corr-unique-conflict");
        json.Should().NotContain("UX_Account_Code");
        json.Should().NotContain("PmAccount");
        json.Should().NotContain("23505");
    }

    [Fact]
    public async Task GlobalExceptionHandler_MasksNonUniquePostgresDbUpdateExceptionAs500()
    {
        var handler = new GlobalExceptionHandler(NullLogger<GlobalExceptionHandler>.Instance);
        var context = new DefaultHttpContext();
        context.TraceIdentifier = "corr-23503";
        context.Response.Body = new MemoryStream();

        var pgEx = new PostgresException(
            "insert or update on table \"VisitorRequest\" violates foreign key constraint \"FK_VisitorRequest_Society\"",
            "ERROR",
            "ERROR",
            PostgresErrorCodes.ForeignKeyViolation);

        var dbEx = new DbUpdateException("FK error", pgEx);

        var handled = await handler.TryHandleAsync(context, dbEx, CancellationToken.None);

        handled.Should().BeTrue();
        context.Response.StatusCode.Should().Be(500);

        context.Response.Body.Position = 0;
        var json = await new StreamReader(context.Response.Body).ReadToEndAsync();
        json.Should().Contain("corr-23503");
        json.Should().NotContain("FK_VisitorRequest_Society");
    }

    [Fact]
    public void UtcDateTime_NormalizesUnspecifiedAndLocalWithoutShiftingClockTime_AndSerializesWithZ()
    {
        var unspecified = new DateTime(2026, 12, 28, 14, 30, 0, DateTimeKind.Unspecified);
        var local = new DateTime(2026, 12, 28, 14, 30, 0, DateTimeKind.Local);
        var utc = new DateTime(2026, 12, 28, 14, 30, 0, DateTimeKind.Utc);
        DateTime? nullableNull = null;
        DateTime? nullableUnspecified = unspecified;

        var fromUnspecified = UtcDateTime.SpecifyUtc(unspecified);
        var fromLocal = UtcDateTime.SpecifyUtc(local);
        var fromUtc = UtcDateTime.SpecifyUtc(utc);

        fromUnspecified.Kind.Should().Be(DateTimeKind.Utc);
        fromUnspecified.Should().Be(utc);
        fromLocal.Kind.Should().Be(DateTimeKind.Utc);
        fromLocal.Hour.Should().Be(14);
        fromLocal.Minute.Should().Be(30);
        fromUtc.Should().Be(utc);

        UtcDateTime.SpecifyUtc(nullableNull).Should().BeNull();
        UtcDateTime.SpecifyUtc(nullableUnspecified)!.Value.Kind.Should().Be(DateTimeKind.Utc);

        var json = JsonSerializer.Serialize(new { createdDate = fromUnspecified });
        json.Should().Contain("2026-12-28T14:30:00Z");
    }

    [Fact]
    public void ValidateRuntimeConfiguration_RejectsMissingConnectionStringAndProductionErrorDetail_AndAppDbContextRejectsUnconfiguredFallback()
    {
        var prodEnv = new TestWebHostEnv { EnvironmentName = Environments.Production };

        var missingConn = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = ""
            })
            .Build();

        FluentActions.Invoking(() => ServiceExtensions.ValidateRuntimeConfiguration(missingConn, prodEnv))
            .Should().Throw<InvalidOperationException>().WithMessage("*PostgreSqlConnection*");

        var errorDetailConn = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=localhost;Database=premisus;Username=app;Include Error Detail=true"
            })
            .Build();

        FluentActions.Invoking(() => ServiceExtensions.ValidateRuntimeConfiguration(errorDetailConn, prodEnv))
            .Should().Throw<InvalidOperationException>().WithMessage("*Include Error Detail*");

        var validProd = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=postgres;Database=premisus;Username=app;SSL Mode=Require",
                ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
                ["PhotoStorage:SigningKey"] = "ProductionDedicatedPhotoSigningKey32BytesMin!"
            })
            .Build();

        FluentActions.Invoking(() => ServiceExtensions.ValidateRuntimeConfiguration(validProd, prodEnv))
            .Should().NotThrow();

        var missingCorsProd = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=postgres;Database=premisus;Username=app;SSL Mode=Require"
            })
            .Build();

        FluentActions.Invoking(() => ServiceExtensions.ValidateRuntimeConfiguration(missingCorsProd, prodEnv))
            .Should().Throw<InvalidOperationException>().WithMessage("*Cors:AllowedOrigins*");

        var wildcardCorsProd = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=postgres;Database=premisus;Username=app;SSL Mode=Require",
                ["Cors:AllowedOrigins:0"] = "*"
            })
            .Build();

        FluentActions.Invoking(() => ServiceExtensions.ValidateRuntimeConfiguration(wildcardCorsProd, prodEnv))
            .Should().Throw<InvalidOperationException>().WithMessage("*wildcard*");

        var invalidOtpConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=postgres;Database=premisus;Username=app;SSL Mode=Require",
                ["Cors:AllowedOrigins:0"] = "https://app.prmisus360.com",
                ["VisitorOtp:MaxFailedAttempts"] = "0"
            })
            .Build();

        FluentActions.Invoking(() => ServiceExtensions.ValidateRuntimeConfiguration(invalidOtpConfig, prodEnv))
            .Should().Throw<InvalidOperationException>().WithMessage("*VisitorOtp*");

        using var unconfiguredDb = new AppDbContext();
        FluentActions.Invoking(() => _ = unconfiguredDb.Model)
            .Should().Throw<InvalidOperationException>().WithMessage("*not configured*");
    }

    [Fact]
    public void PasswordHasherService_StrictFlagControlsLegacyPlaintextCompatibility()
    {
        var strictHasher = new PasswordHasherService(Options.Create(new AuthenticationOptions { AllowLegacyPlaintextPasswordUpgrade = false }));
        var migrationHasher = new PasswordHasherService(Options.Create(new AuthenticationOptions { AllowLegacyPlaintextPasswordUpgrade = true }));

        strictHasher.VerifyPassword("PlainTextLegacyPassword", "PlainTextLegacyPassword").Should().BeFalse();
        migrationHasher.VerifyPassword("PlainTextLegacyPassword", "PlainTextLegacyPassword").Should().BeTrue();

        var bcrypt = strictHasher.HashPassword("StrongPass@1");
        strictHasher.VerifyPassword(bcrypt, "StrongPass@1").Should().BeTrue();
    }

    [Fact]
    public async Task InMemoryOtpAttemptTracker_LocksAfterMaxAttempts_ResetsAfterExpiryAndSuccess_AndHandlesConcurrency()
    {
        var tracker = new InMemoryOtpAttemptTracker(Options.Create(new VisitorOtpOptions { MaxFailedAttempts = 3, LockoutMinutes = 10 }));
        var now = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);

        tracker.IsLockedOut(42, now).Should().BeFalse();
        tracker.RecordFailedAttempt(42, now).Should().Be((false, 1));
        tracker.RecordFailedAttempt(42, now.AddSeconds(5)).Should().Be((false, 2));
        tracker.RecordFailedAttempt(42, now.AddSeconds(10)).Should().Be((true, 3));
        tracker.IsLockedOut(42, now.AddMinutes(5)).Should().BeTrue();

        // After lockout duration expires, counter resets cleanly
        tracker.IsLockedOut(42, now.AddMinutes(11)).Should().BeFalse();
        tracker.RecordFailedAttempt(42, now.AddMinutes(11)).Should().Be((false, 1));

        // Reset clears attempt counter
        tracker.Reset(42);
        tracker.RecordFailedAttempt(42, now.AddMinutes(11)).Should().Be((false, 1));

        // Concurrent failures serialize safely on the same request ID
        var concurrentTracker = new InMemoryOtpAttemptTracker(Options.Create(new VisitorOtpOptions { MaxFailedAttempts = 5, LockoutMinutes = 15 }));
        var results = await Task.WhenAll(Enumerable.Range(0, 8)
            .Select(_ => Task.Run(() => concurrentTracker.RecordFailedAttempt(99, now))));
        results.Count(r => r.IsLockedOut).Should().BeGreaterThanOrEqualTo(4);
        concurrentTracker.IsLockedOut(99, now.AddMinutes(1)).Should().BeTrue();
    }

    [Fact]
    public void UserCreationDtos_EnforceMinimumAndMaximumPasswordLength_AndValidEmail()
    {
        static IList<ValidationResult> Validate(object dto)
        {
            var results = new List<ValidationResult>();
            Validator.TryValidateObject(dto, new ValidationContext(dto), results, validateAllProperties: true);
            return results;
        }

        Validate(new CreateResidentDto { Name = "A", Email = "bad-email", Role = "Resident", Password = "123" })
            .Should().Contain(r => r.ErrorMessage!.Contains("at least 6"))
            .And.Contain(r => r.MemberNames.Contains(nameof(CreateResidentDto.Email)));

        Validate(new CreateResidentUserDto { Name = "A", Email = "a@test.local", Password = "short", SocietyWingFlatConfigId = 1 })
            .Should().ContainSingle(r => r.ErrorMessage!.Contains("at least 6"));

        Validate(new CreateSecurityUserDto { Name = "Guard", Email = "g@test.local", Password = new string('x', 129) })
            .Should().ContainSingle(r => r.ErrorMessage!.Contains("128"));

        Validate(new RegisterSecurityStaffDto { Name = "Guard", Email = "g@test.local", Password = "12345" })
            .Should().ContainSingle(r => r.ErrorMessage!.Contains("at least 6"));

        Validate(new PmAdminAccountCreateDto { SocietyID = 1, Name = "Adm", Email = "a@test.local", Username = "adm", Password = "123" })
            .Should().ContainSingle(r => r.ErrorMessage!.Contains("at least 6"));

        Validate(new CreateSocietyAdminDto { SocietyId = 1, UserName = "adm", Email = "a@test.local", Password = "123" })
            .Should().ContainSingle(r => r.ErrorMessage!.Contains("at least 6"));

        Validate(new CreateResidentUserDto { Name = "A", Email = "a@test.local", Password = "Password@1", SocietyWingFlatConfigId = 1 })
            .Should().BeEmpty();
    }
}
