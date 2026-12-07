using Microsoft.Extensions.DependencyInjection;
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

namespace Premisus.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddScoped<IPmAccountService, PmAccountService>();
        services.AddScoped<IPmAdminAccountService, PmAdminAccountService>();
        services.AddScoped<INotificationQueryService, NotificationQueryService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IPublicSocietyQueryService, PublicSocietyQueryService>();
        services.AddScoped<ISocietyConfigurationService, SocietyConfigurationService>();
        services.AddScoped<IResidentService, ResidentService>();
        services.AddScoped<IResidentApprovalService, ResidentApprovalService>();
        services.AddScoped<ISocietyAdminProvisioningService, SocietyAdminProvisioningService>();
        services.AddScoped<ISecurityStaffService, SecurityStaffService>();
        services.AddScoped<ISocietyAlertService, SocietyAlertService>();
        services.AddScoped<IVisitorWorkflowService, VisitorWorkflowService>();
        services.AddScoped<IVisitorQueryService, VisitorQueryService>();

        return services;
    }
}
