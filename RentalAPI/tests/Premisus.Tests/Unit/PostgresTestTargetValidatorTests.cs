using FluentAssertions;
using Premisus.IntegrationTests.Postgres;
using Xunit;

namespace Premisus.UnitTests;

[Trait("Category", "Unit")]
public class PostgresTestTargetValidatorTests
{
    [Fact]
    public void Validate_WhenMissingOrWhitespace_ReturnsNotConfiguredAndNeverFallsBack()
    {
        PostgresTestTargetValidator.Validate(null).Status.Should().Be(PostgresTargetValidationStatus.NotConfigured);
        PostgresTestTargetValidator.Validate("").Status.Should().Be(PostgresTargetValidationStatus.NotConfigured);
        PostgresTestTargetValidator.Validate("   ").Status.Should().Be(PostgresTargetValidationStatus.NotConfigured);

        if (!PostgresTestTargetValidator.IsEnvironmentConfigured())
        {
            var envResult = PostgresTestTargetValidator.ValidateFromEnvironment();
            envResult.Status.Should().Be(PostgresTargetValidationStatus.NotConfigured);
            envResult.IsValid.Should().BeFalse();

            FluentActions.Invoking(() => PostgresTestTargetValidator.GetValidatedFromEnvironmentOrThrow())
                .Should().Throw<InvalidOperationException>()
                .WithMessage($"*{PostgresTestTargetValidator.EnvVarName}*");
        }
    }

    [Theory]
    [InlineData("localhost")]
    [InlineData("127.0.0.1")]
    [InlineData("::1")]
    public void Validate_AcceptsOnlyLocalLoopbackTargetForPremisus306IntegrationTest_AndRedactsSecrets(string host)
    {
        const string fakeSecret = "NeverLeakThisFakeSecretValue99!";
        var cs = $"Host={host};Port=5432;Database=Premisus306_IntegrationTest;Username=pg_test_user;Password={fakeSecret};SSL Mode=Disable";

        var result = PostgresTestTargetValidator.Validate(cs);

        result.IsValid.Should().BeTrue();
        result.Status.Should().Be(PostgresTargetValidationStatus.Valid);
        result.Options!.Host.Should().Be(host);
        result.Options.Port.Should().Be(5432);
        result.Options.Database.Should().Be("Premisus306_IntegrationTest");
        result.Options.Provider.Should().Be("PostgreSQL");

        var summary = result.Options.ToRedactedSummary();
        summary.Should().Contain("Host=" + host);
        summary.Should().Contain("Database=Premisus306_IntegrationTest");
        summary.Should().NotContain(fakeSecret);
        summary.Should().NotContain("pg_test_user");
    }

    [Theory]
    [InlineData("Host=localhost;Port=5432;Database=Premisus306;Username=u;Password=Secret!")]
    [InlineData("Host=localhost;Port=5432;Database=postgres;Username=u;Password=Secret!")]
    [InlineData("Host=localhost;Port=5432;Database=Premisus306_IntegrationTest2;Username=u;Password=Secret!")]
    [InlineData("Host=db.vdrjxkfcavrogfmnvyhp.supabase.co;Port=5432;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!")]
    [InlineData("Host=aws-0-ap-south-1.pooler.supabase.com;Port=5432;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!")]
    [InlineData("Host=192.168.1.50;Port=5432;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!")]
    [InlineData("Host=localhost,10.0.0.5;Port=5432;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!")]
    [InlineData("Host=localhost;Port=5433;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!")]
    [InlineData("Host=localhost;Port=5432;Database=Premisus306_IntegrationTest;Password=Secret!")]
    [InlineData("not a valid === connection string;Password=Secret!")]
    public void Validate_RejectsDevRemoteSupabaseWrongPortAndMalformedTargets_WithoutExposingSecrets(string connectionString)
    {
        var result = PostgresTestTargetValidator.Validate(connectionString);

        result.IsValid.Should().BeFalse();
        result.Status.Should().Be(PostgresTargetValidationStatus.Rejected);
        result.Options.Should().BeNull();
        result.ErrorMessage.Should().NotBeNullOrWhiteSpace();
        result.ErrorMessage.Should().NotContain("Secret!");
        result.ErrorMessage.Should().NotContain("vdrjxkfcavrogfmnvyhp");
    }

    [Theory]
    [InlineData("SqlServer")]
    [InlineData("InMemory")]
    [InlineData("")]
    public void Validate_RejectsNonPostgreSqlProviders(string provider)
    {
        var cs = "Host=localhost;Port=5432;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!";
        var result = PostgresTestTargetValidator.Validate(cs, provider);

        result.IsValid.Should().BeFalse();
        result.Status.Should().Be(PostgresTargetValidationStatus.Rejected);
        result.ErrorMessage.Should().Contain("PostgreSQL");
    }

    [Fact]
    public void Validate_SupportsExplicitlyApprovedPortOverrideOnlyWhenSpecified()
    {
        var cs = "Host=localhost;Port=5433;Database=Premisus306_IntegrationTest;Username=u;Password=Secret!";

        PostgresTestTargetValidator.Validate(cs).IsValid.Should().BeFalse();
        PostgresTestTargetValidator.Validate(cs, approvedPortOverride: 5433).IsValid.Should().BeTrue();
    }

    [Fact]
    public void PostgresIntegrationFactAttribute_SkipsByDefaultWhenEnvUnset_AndSkipsBlockedTests()
    {
        if (!PostgresTestTargetValidator.IsEnvironmentConfigured())
        {
            var defaultAttr = new PostgresIntegrationFactAttribute();
            defaultAttr.Skip.Should().Contain(PostgresTestTargetValidator.EnvVarName);
        }

        var blockedAttr = new PostgresIntegrationFactAttribute("Pending unique constraint approval");
        blockedAttr.Skip.Should().Contain("Deferred/Blocked");
        blockedAttr.Skip.Should().Contain("Pending unique constraint approval");
    }
}
