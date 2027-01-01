using FluentAssertions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Application;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.Authentication.Services;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.NotificationManagement.Services;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.Services;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.Services;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.Services;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.SocietyManagement.Services;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Services;
using Premisus.Domain.Common;
using Premisus.Domain.Entities;
using Premisus.Infrastructure;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Logging;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Persistence.Repositories;
using Premisus.Infrastructure.Persistence.Services;
using RentalAPI.Controllers;
using RentalAPI.Hubs;
using System.Reflection;
using Xunit;

namespace Premisus.ArchitectureTests;

[Trait("Category", "Architecture")]
public class ArchitectureBoundaryTests
{
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;
    private static readonly Assembly DomainAssembly = typeof(Entity).Assembly;
    private static readonly Assembly ApplicationAssembly = typeof(Premisus.Application.DependencyInjection).Assembly;
    private static readonly Assembly InfrastructureAssembly = typeof(Premisus.Infrastructure.DependencyInjection).Assembly;

    [Fact]
    public void BuildingBlocks_Domain_MustNotDependOnAspNetCoreOrEfCore()
    {
        var domainTypes = DomainAssembly.GetTypes()
            .Where(t => t.Namespace != null && t.Namespace.StartsWith("Premisus.Domain", StringComparison.Ordinal))
            .ToList();

        domainTypes.Should().NotBeEmpty();

        foreach (var type in domainTypes)
        {
            var referencedNamespaces = GetReferencedTypes(type)
                .Select(rt => rt.Namespace ?? string.Empty)
                .Distinct()
                .ToList();

            referencedNamespaces.Should().NotContain(ns =>
                ns.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                ns.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                ns.StartsWith("Npgsql", StringComparison.Ordinal) ||
                ns.StartsWith("RentalAPI", StringComparison.Ordinal) ||
                ns.StartsWith("Premisus.Application", StringComparison.Ordinal) ||
                ns.StartsWith("Premisus.Infrastructure", StringComparison.Ordinal),
                because: $"{type.FullName} is in Domain and must remain infrastructure-agnostic");
        }
    }

    [Fact]
    public void Domain_Assembly_MustNotReferenceExternalFrameworksOrOtherLayers()
    {
        var forbiddenPrefixes = new[]
        {
            "Microsoft.EntityFrameworkCore",
            "Microsoft.AspNetCore",
            "Npgsql",
            "RentalAPI",
            "Premisus.Application",
            "Premisus.Infrastructure"
        };

        var referencedAssemblies = DomainAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        foreach (var prefix in forbiddenPrefixes)
        {
            referencedAssemblies.Should().NotContain(name =>
                name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
                because: $"Premisus.Domain must have zero dependency on {prefix}");
        }
    }

    [Fact]
    public void BuildingBlocks_Application_MustNotDependOnControllersOrEfCore()
    {
        var appTypes = ApplicationAssembly.GetTypes()
            .Where(t => t.Namespace != null && t.Namespace.StartsWith("Premisus.Application", StringComparison.Ordinal))
            .ToList();

        appTypes.Should().NotBeEmpty();

        foreach (var type in appTypes)
        {
            var referencedNamespaces = GetReferencedTypes(type)
                .Select(rt => rt.Namespace ?? string.Empty)
                .Distinct()
                .ToList();

            referencedNamespaces.Should().NotContain(ns =>
                ns.StartsWith("RentalAPI.Controllers", StringComparison.Ordinal) ||
                ns.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal),
                because: $"{type.FullName} is in Application and must not depend on API or EF Core");
        }
    }

    [Fact]
    public void Application_Assembly_MustReferenceDomain_AndExcludeForbiddenFrameworksAndLayers()
    {
        var referencedAssemblies = ApplicationAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        referencedAssemblies.Should().Contain("Premisus.Domain");

        var forbiddenPrefixes = new[]
        {
            "Premisus.Infrastructure",
            "RentalAPI",
            "Microsoft.EntityFrameworkCore",
            "Npgsql",
            "Microsoft.AspNetCore.Http",
            "Microsoft.AspNetCore.Mvc",
            "Microsoft.AspNetCore.SignalR"
        };

        foreach (var prefix in forbiddenPrefixes)
        {
            referencedAssemblies.Should().NotContain(name =>
                name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase),
                because: $"Premisus.Application must not reference {prefix}");
        }
    }

    [Fact]
    public void Application_Interfaces_MustNotExposeDbContextOrInfrastructureImplementations()
    {
        var interfaces = ApplicationAssembly.GetTypes()
            .Where(t => t.IsInterface)
            .ToList();

        interfaces.Should().NotBeEmpty();

        foreach (var iface in interfaces)
        {
            var memberTypes = GetReferencedTypes(iface)
                .SelectMany(FlattenTypeTree)
                .ToList();

            memberTypes.Should().NotContain(t =>
                t == typeof(AppDbContext) ||
                (t.Namespace != null && (
                    t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("Premisus.Infrastructure", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("RentalAPI.Repository", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("RentalAPI.Services", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))),
                because: $"{iface.FullName} is an Application contract and must remain independent of EF Core, ASP.NET Core, and Infrastructure");
        }
    }

    [Fact]
    public void Application_Dtos_MustNotExposeIFormFileOrWebTypes()
    {
        var dtoTypes = ApplicationAssembly.GetTypes()
            .Where(t => t.Namespace != null && t.Namespace.Contains(".DTOs", StringComparison.Ordinal))
            .ToList();

        dtoTypes.Should().NotBeEmpty();

        foreach (var dto in dtoTypes)
        {
            var memberTypes = GetReferencedTypes(dto)
                .SelectMany(FlattenTypeTree)
                .ToList();

            memberTypes.Should().NotContain(t =>
                t == typeof(IFormFile) ||
                (t.Namespace != null && t.Namespace.StartsWith("Microsoft.AspNetCore.Http", StringComparison.Ordinal)),
                because: $"{dto.FullName} is an Application DTO and must not reference IFormFile or Microsoft.AspNetCore.Http");
        }
    }

    [Fact]
    public void Infrastructure_Assembly_MustReferenceApplicationAndDomain_AndExcludeRentalAPI()
    {
        var referencedAssemblies = InfrastructureAssembly.GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToList();

        referencedAssemblies.Should().Contain("Premisus.Application");
        referencedAssemblies.Should().Contain("Premisus.Domain");
        referencedAssemblies.Should().NotContain(name =>
            name.StartsWith("RentalAPI", StringComparison.OrdinalIgnoreCase) ||
            name.StartsWith("Microsoft.AspNetCore.SignalR", StringComparison.OrdinalIgnoreCase),
            because: "Premisus.Infrastructure must never reference Presentation (RentalAPI) or SignalR");
    }

    [Fact]
    public void Infrastructure_MustContainAppDbContext_AndRepositoryImplementations()
    {
        InfrastructureAssembly.GetTypes().Should().Contain(typeof(AppDbContext));

        var repoTypes = InfrastructureAssembly.GetTypes()
            .Where(t => !t.IsAbstract && t.Namespace != null && t.Namespace.Contains(".Repositories", StringComparison.Ordinal))
            .ToList();

        repoTypes.Select(t => t.Name).Should().Contain(new[]
        {
            "PmAccountRepository",
            "PmAdminAccountRepository",
            "AdminRepository",
            "ResidentRepository",
            "VisitorRepository",
            "SocietyConfigurationRepository",
            "SocietyAlertRepository"
        });
    }

    [Fact]
    public void Infrastructure_RepositoriesAndServices_MustNotDependOnControllersOrHubContext()
    {
        var infraTypes = InfrastructureAssembly.GetTypes()
            .Where(t => !t.IsAbstract && t.Namespace != null &&
                (t.Namespace.Contains(".Repositories", StringComparison.Ordinal) ||
                 t.Namespace.Contains(".Persistence.Services", StringComparison.Ordinal)))
            .ToList();

        infraTypes.Should().NotBeEmpty();

        foreach (var type in infraTypes)
        {
            var ctorTypes = type.GetConstructors()
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .Concat(GetReferencedTypes(type))
                .SelectMany(FlattenTypeTree)
                .ToList();

            ctorTypes.Should().NotContain(t =>
                typeof(ControllerBase).IsAssignableFrom(t) ||
                (t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IHubContext<>)) ||
                (t.Namespace != null && t.Namespace.StartsWith("Microsoft.AspNetCore.SignalR", StringComparison.Ordinal)),
                because: $"{type.FullName} in Infrastructure must not depend on Controllers or SignalR IHubContext");
        }
    }

    [Fact]
    public void SolutionProjects_MustHaveNoCircularReferences()
    {
        var projectGraph = new Dictionary<string, Assembly[]>
        {
            ["Premisus.Domain"] = Array.Empty<Assembly>(),
            ["Premisus.Application"] = new[] { DomainAssembly },
            ["Premisus.Infrastructure"] = new[] { ApplicationAssembly, DomainAssembly },
            ["RentalAPI"] = new[] { ApplicationAssembly, InfrastructureAssembly }
        };

        var domainRefs = DomainAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        domainRefs.Should().NotContain("Premisus.Application");
        domainRefs.Should().NotContain("Premisus.Infrastructure");
        domainRefs.Should().NotContain("RentalAPI");

        var appRefs = ApplicationAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        appRefs.Should().Contain("Premisus.Domain");
        appRefs.Should().NotContain("Premisus.Infrastructure");
        appRefs.Should().NotContain("RentalAPI");

        var infraRefs = InfrastructureAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        infraRefs.Should().Contain("Premisus.Application");
        infraRefs.Should().Contain("Premisus.Domain");
        infraRefs.Should().NotContain("RentalAPI");

        var apiRefs = ApiAssembly.GetReferencedAssemblies().Select(a => a.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        apiRefs.Should().Contain("Premisus.Application");
        apiRefs.Should().Contain("Premisus.Infrastructure");
        projectGraph.Should().HaveCount(4);
    }

    [Fact]
    public void RentalAPI_DependencyInjection_ResolvesAllInfrastructureServices()
    {
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["DatabaseProvider"] = "PostgreSQL",
                ["ConnectionStrings:PostgreSqlConnection"] = "Host=localhost;Database=di_test;Username=u;Password=p",
                ["Jwt:Key"] = "ArchitectureTestSuperSecretKeyForJwtValidation2026!",
                ["Jwt:Issuer"] = "RentalAPI",
                ["Jwt:Audience"] = "RentalAPIUsers",
                ["Jwt:DurationInMinutes"] = "60"
            })
            .Build();

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddOptions();
        services.AddHttpContextAccessor();
        services.AddSignalR();
        services.Configure<Premisus.Infrastructure.Options.JwtSettings>(config.GetSection("Jwt"));
        services.AddApplication();
        services.AddInfrastructure(config);
        services.AddSingleton<INotificationRealtimePublisher, SignalRNotificationPublisher>();
        services.AddScoped<ICurrentUser, RentalAPI.BuildingBlocks.Infrastructure.CurrentUser>();

        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();
        var sp = scope.ServiceProvider;

        sp.GetRequiredService<AppDbContext>().Should().NotBeNull();
        sp.GetRequiredService<IUnitOfWork>().Should().NotBeNull();
        sp.GetRequiredService<ITenantContext>().Should().NotBeNull();
        sp.GetRequiredService<IJwtTokenService>().Should().NotBeNull();
        sp.GetRequiredService<JwtService>().Should().NotBeNull();
        sp.GetRequiredService<IPasswordHasherService>().Should().NotBeNull();
        sp.GetRequiredService<IPhotoUrlSigner>().Should().NotBeNull();
        sp.GetRequiredService<IPhotoStorageService>().Should().NotBeNull();
        sp.GetRequiredService<IOtpAttemptTracker>().Should().BeOfType<InMemoryOtpAttemptTracker>();
        sp.GetRequiredService<IAppLogger<VisitorWorkflowService>>().Should().BeOfType<LoggerAdapter<VisitorWorkflowService>>();
        sp.GetRequiredService<IResidentRepository>().Should().NotBeNull();
        sp.GetRequiredService<IResidentService>().Should().BeOfType<ResidentService>();
        sp.GetRequiredService<IResidentApprovalService>().Should().BeOfType<ResidentApprovalService>();
        sp.GetRequiredService<ISocietyAdminProvisioningService>().Should().BeOfType<SocietyAdminProvisioningService>();
        sp.GetRequiredService<IAdminRepository>().Should().NotBeNull();
        sp.GetRequiredService<ISecurityStaffService>().Should().BeOfType<SecurityStaffService>();
        sp.GetRequiredService<ISocietyAlertService>().Should().BeOfType<SocietyAlertService>();
        sp.GetRequiredService<IVisitorRepository>().Should().NotBeNull();
        sp.GetRequiredService<IVisitorWorkflowService>().Should().BeOfType<VisitorWorkflowService>();
        sp.GetRequiredService<IVisitorQueryService>().Should().BeOfType<VisitorQueryService>();
        sp.GetRequiredService<INotificationService>().Should().NotBeNull();
        sp.GetRequiredService<INotificationQueryRepository>().Should().BeOfType<NotificationQueryRepository>();
        sp.GetRequiredService<INotificationQueryService>().Should().BeOfType<NotificationQueryService>();
        sp.GetRequiredService<INotificationRealtimePublisher>().Should().BeOfType<SignalRNotificationPublisher>();
        sp.GetRequiredService<IAuthUserRepository>().Should().BeOfType<AuthUserRepository>();
        sp.GetRequiredService<IAuthService>().Should().BeOfType<AuthService>();
        sp.GetRequiredService<ISocietyAlertRepository>().Should().NotBeNull();
        sp.GetRequiredService<ISocietyConfigurationRepository>().Should().NotBeNull();
        sp.GetRequiredService<ISocietyConfigurationService>().Should().BeOfType<SocietyConfigurationService>();
        sp.GetRequiredService<IPublicSocietyQueryRepository>().Should().BeOfType<PublicSocietyQueryRepository>();
        sp.GetRequiredService<IPublicSocietyQueryService>().Should().BeOfType<PublicSocietyQueryService>();
        sp.GetRequiredService<IPmAccountRepository>().Should().NotBeNull();
        sp.GetRequiredService<IPmAdminAccountRepository>().Should().NotBeNull();
        sp.GetRequiredService<IPmAccountService>().Should().BeOfType<PmAccountService>();
        sp.GetRequiredService<IPmAdminAccountService>().Should().BeOfType<PmAdminAccountService>();
    }

    [Fact]
    public void SocietyManagement_Services_MustLiveInApplication_AndNotDependOnInfrastructureOrWeb()
    {
        var serviceTypes = new[] { typeof(PmAccountService), typeof(PmAdminAccountService) };

        foreach (var serviceType in serviceTypes)
        {
            serviceType.Assembly.Should().BeSameAs(ApplicationAssembly);
            serviceType.Namespace.Should().Be("Premisus.Application.Features.SocietyManagement.Services");

            var referenced = serviceType.GetConstructors()
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .Concat(GetReferencedTypes(serviceType))
                .SelectMany(FlattenTypeTree)
                .ToList();

            referenced.Should().NotContain(t =>
                t.Assembly == InfrastructureAssembly ||
                t.Assembly == ApiAssembly ||
                (t.Namespace != null && (
                    t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
                because: $"{serviceType.Name} must reside in Premisus.Application without Infrastructure, EF Core, or Identity/BCrypt concrete dependencies");
        }

        ApiAssembly.GetTypes().Select(t => t.Name).Should()
            .NotContain(new[] { "PmAccountService", "PmAdminAccountService" });
    }

    [Fact]
    public void PmAdminAccountRepository_MustRemainPersistenceFocused_WithoutApplicationOrchestration()
    {
        var repoType = typeof(PmAdminAccountRepository);
        var ctorParams = repoType.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();

        ctorParams.Should().NotContain(typeof(IUnitOfWork));
        ctorParams.Should().NotContain(typeof(IPasswordHasherService));
        repoType.GetMethod("CreateAsync").Should().BeNull();
    }

    [Fact]
    public void NotificationManagement_Components_FollowCleanArchitectureBoundaries()
    {
        var queryServiceType = typeof(NotificationQueryService);
        queryServiceType.Assembly.Should().BeSameAs(ApplicationAssembly);
        queryServiceType.Namespace.Should().Be("Premisus.Application.Features.NotificationManagement.Services");

        var queryServiceRefs = queryServiceType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(queryServiceType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        queryServiceRefs.Should().NotContain(t =>
            t.Assembly == InfrastructureAssembly ||
            t.Assembly == ApiAssembly ||
            (t.Namespace != null && (
                t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))),
            because: "NotificationQueryService must remain inside Application without Infrastructure, EF Core, or ASP.NET Core dependencies");

        var controllerType = typeof(NotificationController);
        var controllerRefs = controllerType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(controllerType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        controllerRefs.Should().NotContain(t =>
            t == typeof(AppDbContext) ||
            (t.Namespace != null && t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)),
            because: "NotificationController must not depend on AppDbContext or EF Core");

        var queryRepoType = typeof(NotificationQueryRepository);
        queryRepoType.Assembly.Should().BeSameAs(InfrastructureAssembly);

        var publisherType = typeof(SignalRNotificationPublisher);
        publisherType.Assembly.Should().BeSameAs(ApiAssembly);
        publisherType.Should().Implement<INotificationRealtimePublisher>();

        var notifServiceCtorParams = typeof(NotificationService).GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .ToList();

        notifServiceCtorParams.Should().Contain(typeof(INotificationRealtimePublisher));
        notifServiceCtorParams.Should().NotContain(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IHubContext<>));
    }

    [Fact]
    public void Authentication_Components_FollowCleanArchitectureBoundaries()
    {
        var authServiceType = typeof(AuthService);
        authServiceType.Assembly.Should().BeSameAs(ApplicationAssembly);
        authServiceType.Namespace.Should().Be("Premisus.Application.Features.Authentication.Services");

        typeof(IAuthUserRepository).Assembly.Should().BeSameAs(ApplicationAssembly);
        typeof(AuthUserRepository).Assembly.Should().BeSameAs(InfrastructureAssembly);
        typeof(JwtService).Assembly.Should().BeSameAs(InfrastructureAssembly);
        typeof(PasswordHasherService).Assembly.Should().BeSameAs(InfrastructureAssembly);

        var authServiceRefs = authServiceType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(authServiceType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        authServiceRefs.Should().NotContain(t =>
            t.Assembly == InfrastructureAssembly ||
            t.Assembly == ApiAssembly ||
            (t.Namespace != null && (
                t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
            because: "AuthService must reside in Premisus.Application without Infrastructure, EF Core, BCrypt, or ASP.NET Core dependencies");

        var controllerType = typeof(AuthController);
        var controllerRefs = controllerType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(controllerType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        controllerRefs.Should().NotContain(t =>
            t == typeof(AppDbContext) ||
            t == typeof(JwtService) ||
            t == typeof(PasswordHasherService) ||
            (t.Namespace != null && (
                t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("Microsoft.AspNetCore.Identity", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
            because: "AuthController must delegate to IAuthService without AppDbContext, EF Core, BCrypt, or Identity hashing");
    }

    [Fact]
    public void PublicSocietyLookup_Components_FollowCleanArchitectureBoundaries()
    {
        var serviceType = typeof(PublicSocietyQueryService);
        serviceType.Assembly.Should().BeSameAs(ApplicationAssembly);
        serviceType.Namespace.Should().Be("Premisus.Application.Features.SocietyConfiguration.Services");

        typeof(IPublicSocietyQueryService).Assembly.Should().BeSameAs(ApplicationAssembly);
        typeof(IPublicSocietyQueryRepository).Assembly.Should().BeSameAs(ApplicationAssembly);
        typeof(PublicSocietyQueryRepository).Assembly.Should().BeSameAs(InfrastructureAssembly);

        var serviceRefs = serviceType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(serviceType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        serviceRefs.Should().NotContain(t =>
            t.Assembly == InfrastructureAssembly ||
            t.Assembly == ApiAssembly ||
            (t.Namespace != null && (
                t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))),
            because: "PublicSocietyQueryService must remain inside Application without Infrastructure, EF Core, or ASP.NET Core dependencies");

        var controllerType = typeof(PublicController);
        var controllerRefs = controllerType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(controllerType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        controllerRefs.Should().NotContain(t =>
            t == typeof(AppDbContext) ||
            (t.Namespace != null && t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)),
            because: "PublicController must delegate lookups to IPublicSocietyQueryService without AppDbContext or EF Core");
    }

    [Fact]
    public void SocietyConfiguration_Components_FollowCleanArchitectureBoundaries()
    {
        var serviceType = typeof(SocietyConfigurationService);
        serviceType.Assembly.Should().BeSameAs(ApplicationAssembly);
        serviceType.Namespace.Should().Be("Premisus.Application.Features.SocietyConfiguration.Services");

        typeof(ISocietyConfigurationService).Assembly.Should().BeSameAs(ApplicationAssembly);
        typeof(ISocietyConfigurationRepository).Assembly.Should().BeSameAs(ApplicationAssembly);
        typeof(SocietyConfigurationRepository).Assembly.Should().BeSameAs(InfrastructureAssembly);

        var serviceRefs = serviceType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(serviceType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        serviceRefs.Should().NotContain(t =>
            t.Assembly == InfrastructureAssembly ||
            t.Assembly == ApiAssembly ||
            (t.Namespace != null && (
                t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal))),
            because: "SocietyConfigurationService must remain inside Application without Infrastructure, EF Core, or ASP.NET Core dependencies");

        var controllerType = typeof(PAdminController);
        var controllerRefs = controllerType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(controllerType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        controllerRefs.Should().NotContain(t =>
            t == typeof(AppDbContext) ||
            t == typeof(ISocietyConfigurationRepository) ||
            (t.Namespace != null && t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal)),
            because: "PAdminController must delegate configuration operations to ISocietyConfigurationService without AppDbContext, EF Core, or ISocietyConfigurationRepository");

        var repoType = typeof(SocietyConfigurationRepository);
        var repoCtorParams = repoType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .ToList();

        repoCtorParams.Should().NotContain(typeof(IUnitOfWork));
        repoType.GetMethod("CreateFlatAsync").Should().BeNull();
        repoType.GetMethod("AddMappingAsync").Should().BeNull();
        repoType.GetMethod("DeleteSocietyAsync").Should().BeNull();
    }

    [Fact]
    public void ResidentAndSecurityManagement_Components_FollowCleanArchitectureBoundaries()
    {
        var serviceTypes = new[]
        {
            typeof(ResidentService),
            typeof(ResidentApprovalService),
            typeof(SocietyAdminProvisioningService),
            typeof(SecurityStaffService),
            typeof(SocietyAlertService)
        };

        foreach (var serviceType in serviceTypes)
        {
            serviceType.Assembly.Should().BeSameAs(ApplicationAssembly);

            var serviceRefs = serviceType.GetConstructors()
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .Concat(GetReferencedTypes(serviceType))
                .SelectMany(FlattenTypeTree)
                .ToList();

            serviceRefs.Should().NotContain(t =>
                t.Assembly == InfrastructureAssembly ||
                t.Assembly == ApiAssembly ||
                (t.Namespace != null && (
                    t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
                because: $"{serviceType.Name} must reside in Premisus.Application without Infrastructure, EF Core, BCrypt, or ASP.NET Core dependencies");
        }

        var refactoredControllers = new[]
        {
            typeof(AdminController),
            typeof(ResidentController),
            typeof(SecurityController),
            typeof(PublicController),
            typeof(PAdminController)
        };

        foreach (var controllerType in refactoredControllers)
        {
            var controllerRefs = controllerType.GetConstructors()
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .Concat(GetReferencedTypes(controllerType))
                .SelectMany(FlattenTypeTree)
                .ToList();

            controllerRefs.Should().NotContain(t =>
                t == typeof(AppDbContext) ||
                t == typeof(IAdminRepository) ||
                t == typeof(IResidentRepository) ||
                t == typeof(ISocietyAlertRepository) ||
                (t.Namespace != null && (
                    t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
                because: $"{controllerType.Name} must delegate to Application services instead of repositories, AppDbContext, or BCrypt");
        }

        var adminRepoParams = typeof(AdminRepository).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();
        adminRepoParams.Should().NotContain(typeof(IUnitOfWork));
        adminRepoParams.Should().NotContain(typeof(IPasswordHasherService));
        typeof(AdminRepository).GetMethod("Login").Should().BeNull();
        typeof(AdminRepository).GetMethod("RegisterSecurityStaff").Should().BeNull();
        typeof(AdminRepository).GetMethod("CreateSocietyAdmin").Should().BeNull();

        var residentRepoParams = typeof(ResidentRepository).GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();
        residentRepoParams.Should().NotContain(typeof(IUnitOfWork));
        residentRepoParams.Should().NotContain(typeof(IPasswordHasherService));
        residentRepoParams.Should().NotContain(typeof(INotificationService));
        typeof(ResidentRepository).GetMethod("SelfRegister").Should().BeNull();
        typeof(ResidentRepository).GetMethod("RegisterResidentByAdmin").Should().BeNull();
    }

    [Fact]
    public void VisitorManagement_Components_FollowCleanArchitectureBoundaries()
    {
        var serviceTypes = new[] { typeof(VisitorWorkflowService), typeof(VisitorQueryService) };
        foreach (var serviceType in serviceTypes)
        {
            serviceType.Assembly.Should().BeSameAs(ApplicationAssembly);
            serviceType.Namespace.Should().Be("Premisus.Application.Features.VisitorManagement.Services");

            var serviceRefs = serviceType.GetConstructors()
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .Concat(GetReferencedTypes(serviceType))
                .SelectMany(FlattenTypeTree)
                .ToList();

            serviceRefs.Should().NotContain(t =>
                t.Assembly == InfrastructureAssembly ||
                t.Assembly == ApiAssembly ||
                (t.Namespace != null && (
                    t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("Microsoft.AspNetCore", StringComparison.Ordinal) ||
                    t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
                because: $"{serviceType.Name} must reside in Premisus.Application without Infrastructure, EF Core, BCrypt, or ASP.NET Core dependencies");
        }

        var controllerType = typeof(VisitorController);
        var controllerRefs = controllerType.GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Concat(GetReferencedTypes(controllerType))
            .SelectMany(FlattenTypeTree)
            .ToList();

        controllerRefs.Should().NotContain(t =>
            t == typeof(AppDbContext) ||
            t == typeof(IVisitorRepository) ||
            (t.Namespace != null && (
                t.Namespace.StartsWith("Microsoft.EntityFrameworkCore", StringComparison.Ordinal) ||
                t.Namespace.StartsWith("BCrypt", StringComparison.Ordinal))),
            because: "VisitorController must delegate workflows/queries cleanly using Application services and FileUploadPayload");

        var repoType = typeof(VisitorRepository);
        var repoParams = repoType.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType).ToList();
        repoParams.Should().NotContain(typeof(IUnitOfWork));
        repoParams.Should().NotContain(typeof(IPasswordHasherService));
        repoParams.Should().NotContain(typeof(INotificationService));
        repoParams.Should().NotContain(typeof(IPhotoUrlSigner));
        repoType.GetMethod("CreatePlannedAsync").Should().BeNull();
        repoType.GetMethod("VerifyOtpAsync").Should().BeNull();
        repoType.GetMethod("CheckInAsync").Should().BeNull();
    }

    [Fact]
    public void Phase5_AllControllers_MustDelegateToApplicationServices_WithoutRepositoriesOrLocalExceptionWrappers()
    {
        var controllers = ApiAssembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();

        controllers.Should().HaveCount(10);

        foreach (var controller in controllers)
        {
            var ctorParams = controller.GetConstructors()
                .SelectMany(c => c.GetParameters())
                .Select(p => p.ParameterType)
                .ToList();

            ctorParams.Should().NotContain(t =>
                t == typeof(AppDbContext) ||
                t.Name.EndsWith("Repository", StringComparison.Ordinal),
                because: $"{controller.Name} must inject Application services instead of AppDbContext or repositories");
        }

        // Verify Phase 5 cleanup of local ExecuteAsync and manual claim parsing on VisitorController & PAdminController
        typeof(VisitorController).GetMethod("ExecuteAsync", BindingFlags.NonPublic | BindingFlags.Instance).Should().BeNull();
        typeof(VisitorController).GetMethod("GetCurrentUserId", BindingFlags.NonPublic | BindingFlags.Instance).Should().BeNull();
        typeof(PAdminController).GetMethod("ExecuteAsync", BindingFlags.NonPublic | BindingFlags.Instance).Should().BeNull();

        typeof(VisitorController).GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Should().Contain(typeof(ICurrentUser));

        // Verify obsolete VisitorPhotoStorageServiceAdapter was removed
        ApiAssembly.GetTypes().Select(t => t.Name).Should().NotContain("VisitorPhotoStorageServiceAdapter");
        ApiAssembly.GetTypes().Select(t => t.Name).Should().NotContain("IVisitorPhotoStorageService");

        // Verify Application logging abstraction is wired cleanly
        typeof(VisitorWorkflowService).GetConstructors()
            .SelectMany(c => c.GetParameters())
            .Select(p => p.ParameterType)
            .Should().Contain(typeof(IAppLogger<VisitorWorkflowService>));
    }

    [Fact]
    public void ProtectedControllers_MustDeclareAuthorizeAttribute()
    {
        var allowAnonymousControllers = new HashSet<string>(StringComparer.Ordinal)
        {
            "AuthController",
            "PublicController"
        };

        var controllers = ApiAssembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t))
            .ToList();

        controllers.Should().NotBeEmpty();

        foreach (var controller in controllers)
        {
            if (allowAnonymousControllers.Contains(controller.Name))
            {
                controller.GetCustomAttributes<AllowAnonymousAttribute>().Should().NotBeEmpty(
                    $"{controller.Name} is public and must explicitly opt in with [AllowAnonymous]");
                continue;
            }

            var hasAuthorize = controller.GetCustomAttributes<AuthorizeAttribute>().Any();
            hasAuthorize.Should().BeTrue($"{controller.Name} must declare [Authorize] at controller level");
        }
    }

    [Fact]
    public void NewlySecuredControllers_MustNotInjectAppDbContextDirectly()
    {
        var isolatedControllers = new[]
        {
            "AdminController",
            "AuthController",
            "NotificationController",
            "PAdminController",
            "PmAccountController",
            "PmAdminAccountController",
            "PublicController",
            "ResidentController",
            "SecurityController",
            "VisitorController"
        };

        foreach (var name in isolatedControllers)
        {
            var type = ApiAssembly.GetTypes().Single(t => t.Name == name);
            var ctorParams = type.GetConstructors().SelectMany(c => c.GetParameters()).Select(p => p.ParameterType);
            ctorParams.Should().NotContain(typeof(AppDbContext),
                $"{name} must not depend directly on AppDbContext");
        }
    }

    [Fact]
    public void SensitiveEntities_MustNeverAppearInControllerActionSignatures()
    {
        var sensitiveEntities = new[] { typeof(PmAdminAccount), typeof(SysmUser), typeof(PmAccount), typeof(Resident) };
        var controllers = ApiAssembly.GetTypes()
            .Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

        foreach (var controller in controllers)
        {
            var actions = controller.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly);
            foreach (var action in actions)
            {
                var paramTypes = action.GetParameters().Select(p => p.ParameterType);
                paramTypes.Should().NotContain(t => sensitiveEntities.Contains(t),
                    $"{controller.Name}.{action.Name} must bind DTOs, never raw EF entities");
            }
        }
    }

    [Fact]
    public void EfCoreNpgsqlModel_MatchesPhase7EPostgreSqlSchemaAlignment()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql("Host=localhost;Database=model_inspection_only;Username=u;Password=p")
            .Options;

        using var db = new AppDbContext(options);
        var model = db.Model;

        var floor = model.FindEntityType(typeof(FloorMaster))!;
        floor.FindProperty(nameof(FloorMaster.SocietyID))!.IsNullable.Should().BeTrue();
        floor.FindProperty(nameof(FloorMaster.WingID))!.IsNullable.Should().BeTrue();

        var swfc = model.FindEntityType(typeof(PmSocietyWingFlatConfig))!;
        swfc.FindProperty(nameof(PmSocietyWingFlatConfig.FlatTypeId))!.IsNullable.Should().BeTrue();
        swfc.GetForeignKeys().Should().OnlyContain(fk => fk.DeleteBehavior == DeleteBehavior.Restrict);
        swfc.GetIndexes().Should().Contain(idx => idx.IsUnique && idx.GetDatabaseName() == "UQ_SocietyWingFlatConfig");

        var vr = model.FindEntityType(typeof(VisitorRequest))!;
        vr.FindProperty(nameof(VisitorRequest.VisitType))!.GetMaxLength().Should().Be(30);
        vr.FindProperty(nameof(VisitorRequest.Wing))!.GetMaxLength().Should().Be(100);

        var pmAccount = model.FindEntityType(typeof(PmAccount))!;
        pmAccount.FindProperty(nameof(PmAccount.SocName))!.GetMaxLength().Should().Be(200);
        pmAccount.FindProperty(nameof(PmAccount.SocName))!.IsNullable.Should().BeFalse();
        pmAccount.FindProperty(nameof(PmAccount.Code))!.GetMaxLength().Should().Be(50);
        pmAccount.FindProperty(nameof(PmAccount.Code))!.IsNullable.Should().BeFalse();
        pmAccount.FindProperty(nameof(PmAccount.Email))!.GetMaxLength().Should().Be(150);
        pmAccount.FindProperty(nameof(PmAccount.Phone))!.GetMaxLength().Should().Be(20);
        pmAccount.GetIndexes().Should().Contain(idx => idx.IsUnique && idx.GetDatabaseName() == "UX_Account_Code");

        var pmAdmin = model.FindEntityType(typeof(PmAdminAccount))!;
        pmAdmin.GetForeignKeys().Should().Contain(fk =>
            fk.PrincipalEntityType.ClrType == typeof(PmAccount) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);

        var sysmUser = model.FindEntityType(typeof(SysmUser))!;
        sysmUser.GetForeignKeys().Should().Contain(fk =>
            fk.PrincipalEntityType.ClrType == typeof(PmAdminAccount) &&
            fk.DeleteBehavior == DeleteBehavior.Restrict);
        sysmUser.GetIndexes().Should().Contain(idx =>
            idx.IsUnique &&
            idx.GetDatabaseName() == "UX_SysmUser_AdminID" &&
            idx.GetFilter() == "\"AdminID\" IS NOT NULL");

        var timestampEntities = new[]
        {
            typeof(PmAccount),
            typeof(PmAdminAccount),
            typeof(PmFlatConfig),
            typeof(Resident),
            typeof(ResidentFlatMapping),
            typeof(Notification),
            typeof(SocietySecurityMapping),
            typeof(SocietyUserMapping),
            typeof(SysmUser),
            typeof(VisitorRequest),
            typeof(VisitorVisit)
        };

        foreach (var entityTypeClr in timestampEntities)
        {
            var entityType = model.FindEntityType(entityTypeClr)!;
            var dateProps = entityType.GetProperties()
                .Where(p => p.ClrType == typeof(DateTime) || p.ClrType == typeof(DateTime?))
                .ToList();

            dateProps.Should().NotBeEmpty();
            foreach (var prop in dateProps)
            {
                prop.GetColumnType().Should().Be("timestamp without time zone",
                    $"{entityTypeClr.Name}.{prop.Name} must map to PostgreSQL timestamp without time zone");
            }
        }
    }

    [Fact]
    public void PostgresTestFoundation_MustNotHardcodeCredentialsOrFallbackToAppSettings()
    {
        var testsProjectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", ".."));
        var pgFolders = new[]
        {
            Path.Combine(testsProjectDir, "Fixtures", "Postgres"),
            Path.Combine(testsProjectDir, "PostgresIntegration")
        };

        var csFiles = pgFolders
            .Where(Directory.Exists)
            .SelectMany(dir => Directory.GetFiles(dir, "*.cs", SearchOption.AllDirectories))
            .ToList();

        csFiles.Should().NotBeEmpty();

        var forbiddenLiterals = new[]
        {
            "Password=",
            "Pwd=",
            ".supabase.",
            "Premisus@360",
            "Database=Premisus306;",
            "Database=Premisus306\"",
            "appsettings.json",
            "appsettings.Development.json",
            "EnsureCreated(",
            "EnsureDeleted(",
            "TRUNCATE TABLE"
        };

        foreach (var file in csFiles)
        {
            var content = File.ReadAllText(file);
            foreach (var forbidden in forbiddenLiterals)
            {
                content.Should().NotContain(forbidden,
                    $"{Path.GetFileName(file)} must never contain hardcoded credentials, fallback config, or destructive DB operations ('{forbidden}')");
            }
        }
    }

    private static IEnumerable<Type> FlattenTypeTree(Type type)
    {
        yield return type;
        if (type.IsGenericType)
        {
            foreach (var arg in type.GetGenericArguments())
            {
                foreach (var nested in FlattenTypeTree(arg))
                    yield return nested;
            }
        }
    }

    private static IEnumerable<Type> GetReferencedTypes(Type type)
    {
        foreach (var field in type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            yield return field.FieldType;
        foreach (var prop in type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static))
            yield return prop.PropertyType;
        foreach (var method in type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            yield return method.ReturnType;
            foreach (var p in method.GetParameters())
                yield return p.ParameterType;
        }
    }
}
