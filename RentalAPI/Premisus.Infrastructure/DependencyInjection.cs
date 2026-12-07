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
            if (databaseProvider == "PostgreSQL")
            {
                options.UseNpgsql(configuration.GetConnectionString("PostgreSqlConnection"));
            }
            else
            {
                options.UseSqlServer(configuration.GetConnectionString("SqlServerConnection"));
            }
        });

        services.AddScoped<ITenantContext, TenantContext>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddSingleton<IPhotoUrlSigner, HmacPhotoUrlSigner>();
        services.AddSingleton<IPhotoStorageService, VisitorPhotoStorageService>();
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
