using OpsCore.Application.Services;
using FluentValidation;
using Microsoft.Extensions.DependencyInjection;

namespace OpsCore.Application;

public static class DependencyInjection
{
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        services.AddValidatorsFromAssembly(typeof(DependencyInjection).Assembly);

        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IOperationalOrderService, OperationalOrderService>();
        services.AddScoped<IFinanceService, FinanceService>();
        services.AddScoped<IWebhookManagementService, WebhookManagementService>();
        services.AddScoped<IAuditService, AuditService>();
        services.AddScoped<IVendorService, VendorService>();
        services.AddScoped<IForecastService, ForecastService>();
        services.AddScoped<IApprovalPolicyService, ApprovalPolicyService>();

        return services;
    }
}
