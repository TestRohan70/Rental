using FluentAssertions;
using Microsoft.Extensions.Options;
using Premisus.Infrastructure.Options;
using Premisus.Domain.Entities;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Persistence.Repositories;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class JwtServiceTests
{
    [Theory]
    [InlineData("")]
    [InlineData("too-short-secret")]
    public void Constructor_Throws_WhenSigningKeyMissingOrTooShort(string key)
    {
        var opts = Options.Create(new JwtSettings
        {
            Key = key,
            Issuer = "RentalAPI",
            Audience = "RentalAPIUsers",
            DurationInMinutes = 60
        });

        Action act = () => _ = new JwtService(opts);
        act.Should().Throw<InvalidOperationException>()
            .WithMessage("*32 bytes*");
    }

    [Fact]
    public void Constructor_Throws_WhenIssuerOrAudienceMissing()
    {
        var opts = Options.Create(new JwtSettings
        {
            Key = "ThisIsAValidTestSecretKeyAtLeast32BytesLong!",
            Issuer = "",
            Audience = "RentalAPIUsers",
            DurationInMinutes = 60
        });

        Action act = () => _ = new JwtService(opts);
        act.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void GenerateToken_RespectsConfiguredDurationAndIncludesRequiredClaims()
    {
        var opts = Options.Create(new JwtSettings
        {
            Key = "ThisIsAValidTestSecretKeyAtLeast32BytesLong!",
            Issuer = "RentalAPI",
            Audience = "RentalAPIUsers",
            DurationInMinutes = 45
        });
        var sut = new JwtService(opts);
        var user = new SysmUser { Id = 42, UserName = "guard1", Email = "guard1@test.com", RoleId = 4 };

        var before = DateTime.UtcNow;
        var jwt = sut.GenerateToken(user, "SECURITY", societyId: 9);
        var parsed = new JwtSecurityTokenHandler().ReadJwtToken(jwt);

        parsed.ValidTo.Should().BeAfter(before.AddMinutes(43));
        parsed.ValidTo.Should().BeBefore(before.AddMinutes(47));
        parsed.Claims.First(c => c.Type == ClaimTypes.NameIdentifier).Value.Should().Be("42");
        parsed.Claims.First(c => c.Type == ClaimTypes.Role).Value.Should().Be("SECURITY");
        parsed.Claims.First(c => c.Type == "SocietyId").Value.Should().Be("9");
    }
}
