using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Premisus.Application.Common.Interfaces;
using Premisus.Application.Features.Authentication.Interfaces;
using Premisus.Application.Features.NotificationManagement.Interfaces;
using Premisus.Application.Features.ResidentManagement.Interfaces;
using Premisus.Application.Features.SecurityManagement.Interfaces;
using Premisus.Application.Features.SocietyConfiguration.Interfaces;
using Premisus.Application.Features.SocietyManagement.Interfaces;
using Premisus.Application.Features.VisitorManagement.Interfaces;
using Premisus.Infrastructure.Identity;
using Premisus.Infrastructure.Logging;
using Premisus.Infrastructure.Options;
using Premisus.Infrastructure.Persistence;
using Premisus.Infrastructure.Persistence.Repositories;
using Premisus.Infrastructure.Persistence.Services;
using Premisus.Infrastructure.Storage;

namespace Premisus.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var databaseProvider = configuration["DatabaseProvider"];

        services.AddDbContext<AppDbContext>(options =>
        {
            if (string.Equals(databaseProvider, "PostgreSQL", StringComparison.OrdinalIgnoreCase))
            {
                var connectionString = configuration.GetConnectionString("PostgreSqlConnection");
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException(
                        "ConnectionStrings:PostgreSqlConnection is not configured. Provide it via environment variables (ConnectionStrings__PostgreSqlConnection) or dotnet user-secrets.");
                }

                options.UseNpgsql(connectionString);
            }
            else if (!string.Equals(databaseProvider, "InMemory", StringComparison.OrdinalIgnoreCase))
            {
                var connectionString = configuration.GetConnectionString("SqlServerConnection");
                if (string.IsNullOrWhiteSpace(connectionString))
                {
                    throw new InvalidOperationException(
                        "ConnectionStrings:SqlServerConnection is not configured.");
                }

                options.UseSqlServer(connectionString);
            }
        });

        services.Configure<VisitorOtpOptions>(options =>
        {
            if (int.TryParse(configuration["VisitorOtp:MaxFailedAttempts"], out var maxAttempts))
            {
                options.MaxFailedAttempts = maxAttempts;
            }

            if (int.TryParse(configuration["VisitorOtp:LockoutMinutes"], out var lockoutMinutes))
            {
                options.LockoutMinutes = lockoutMinutes;
            }
        });

        services.Configure<AuthenticationOptions>(options =>
        {
            if (bool.TryParse(configuration["Authentication:AllowLegacyPlaintextPasswordUpgrade"], out var allowLegacy))
            {
                options.AllowLegacyPlaintextPasswordUpgrade = allowLegacy;
            }
        });

        var (photoOptions, localOptions, s3Options, azureOptions) =
            PhotoStorageConfigurationValidator.BindOptions(configuration);

        PhotoStorageConfigurationValidator.Validate(
            photoOptions,
            localOptions,
            s3Options,
            azureOptions,
            allowInsecureHttpEndpoints: true,
            requireDedicatedSigningKey: false,
            jwtSigningKey: configuration["Jwt:Key"]);

        var effectiveSigningKey = string.IsNullOrWhiteSpace(photoOptions.SigningKey)
            // Per-process ephemeral fallback only when omitted in Dev/Testing; never derived from Jwt:Key.
            // Non-development startup enforces an explicit PhotoStorage:SigningKey in ValidateRuntimeConfiguration.
            ? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))
            : photoOptions.SigningKey;

        services.Configure<PhotoStorageOptions>(options =>
        {
            options.Provider = photoOptions.Provider;
            options.SigningKey = effectiveSigningKey;
            options.PresignedUrlExpiryMinutes = photoOptions.PresignedUrlExpiryMinutes;
        });
        services.Configure<LocalStorageOptions>(options =>
        {
            options.RootPath = localOptions.RootPath;
        });
        services.Configure<S3StorageOptions>(options =>
        {
            options.ServiceUrl = s3Options.ServiceUrl;
            options.Region = s3Options.Region;
            options.BucketName = s3Options.BucketName;
            options.AccessKey = s3Options.AccessKey;
            options.SecretKey = s3Options.SecretKey;
            options.UseIamRole = s3Options.UseIamRole;
            options.ForcePathStyle = s3Options.ForcePathStyle;
            options.PresignedUrlExpiryMinutes = s3Options.PresignedUrlExpiryMinutes;
        });
        services.Configure<AzureStorageOptions>(options =>
        {
            options.ServiceUri = azureOptions.ServiceUri;
            options.ConnectionString = azureOptions.ConnectionString;
            options.ContainerName = azureOptions.ContainerName;
            options.UseManagedIdentity = azureOptions.UseManagedIdentity;
            options.PresignedUrlExpiryMinutes = azureOptions.PresignedUrlExpiryMinutes;
        });

        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddSingleton<IPhotoUrlSigner, HmacPhotoUrlSigner>();
        services.AddSingleton<LegacyLocalPhotoFallback>();

        switch (photoOptions.Provider)
        {
            case PhotoStorageProviders.Local:
                services.AddSingleton<IPhotoStorageService, LocalPhotoStorageService>();
                break;

            case PhotoStorageProviders.S3:
                services.AddSingleton<IPhotoStorageService, S3PhotoStorageService>();
                break;

            case PhotoStorageProviders.AzureBlob:
                services.AddSingleton<IPhotoStorageService, AzureBlobPhotoStorageService>();
                break;
        }

        services.AddSingleton<IOtpAttemptTracker, InMemoryOtpAttemptTracker>();
        services.AddSingleton<IPasswordHasherService, PasswordHasherService>();
        services.AddSingleton(typeof(IAppLogger<>), typeof(LoggerAdapter<>));

        services.AddScoped<IResidentRepository, ResidentRepository>();
        services.AddScoped<IAdminRepository, AdminRepository>();
        services.AddScoped<IVisitorRepository, VisitorRepository>();
        services.AddScoped<INotificationService, NotificationService>();
        services.AddScoped<INotificationQueryRepository, NotificationQueryRepository>();
        services.AddScoped<IAuthUserRepository, AuthUserRepository>();
        services.AddScoped<ISocietyAlertRepository, SocietyAlertRepository>();
        services.AddScoped<ISocietyConfigurationRepository, SocietyConfigurationRepository>();
        services.AddScoped<IPublicSocietyQueryRepository, PublicSocietyQueryRepository>();
        services.AddScoped<IPmAccountRepository, PmAccountRepository>();
        services.AddScoped<IPmAdminAccountRepository, PmAdminAccountRepository>();

        services.AddScoped<JwtService>();
        services.AddScoped<IJwtTokenService>(sp => sp.GetRequiredService<JwtService>());

        return services;
    }
}
