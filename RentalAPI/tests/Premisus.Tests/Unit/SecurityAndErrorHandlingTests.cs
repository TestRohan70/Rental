using FluentAssertions;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Npgsql;
using Premisus.Application.Common.Models;
using Premisus.Domain.Common;
using Premisus.Domain.Exceptions;
using Premisus.Infrastructure.Options;
using Premisus.Infrastructure.Storage;
using RentalAPI.BuildingBlocks.Infrastructure;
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
        var opts = Options.Create(new JwtSettings { Key = "UnitTestSecretKeyForPhotoSigningAtLeast32Bytes!" });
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
    public async Task VisitorPhotoStorageService_ValidatesMagicBytes_AndDeletesSafely()
    {
        var contentRoot = Path.Combine(Path.GetTempPath(), $"c_{Guid.NewGuid():N}");
        var options = Options.Create(new PhotoStorageOptions
        {
            ContentRootPath = contentRoot,
            WebRootPath = Path.Combine(Path.GetTempPath(), $"w_{Guid.NewGuid():N}")
        });
        var service = new VisitorPhotoStorageService(options);

        try
        {
            var fakeBytes = Encoding.UTF8.GetBytes("this is not a jpeg image");
            var payload = new FileUploadPayload(new MemoryStream(fakeBytes), "evil.jpg", "image/jpeg", fakeBytes.Length);
            Func<Task> actCore = () => service.SaveAsync(payload);
            await actCore.Should().ThrowAsync<InvalidOperationException>().WithMessage("*valid JPG, PNG, or WEBP*");

            var validPng = new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x01, 0x02, 0x03, 0x04 };
            var pngPayload = new FileUploadPayload(new MemoryStream(validPng), "ok.png", "image/png", validPng.Length);
            var storedPath = await service.SaveAsync(pngPayload);
            storedPath.Should().StartWith("/uploads/visitors/");

            var fileName = Path.GetFileName(storedPath!);
            using (var opened = service.OpenRead(fileName)!.Value.Stream)
            {
                opened.Length.Should().Be(validPng.Length);
            }

            await service.DeleteAsync(storedPath);
            service.OpenRead(fileName).Should().BeNull();
        }
        finally
        {
            if (Directory.Exists(contentRoot))
            {
                Directory.Delete(contentRoot, recursive: true);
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
}
