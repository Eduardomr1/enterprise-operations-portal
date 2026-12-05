using OpsCore.Application.Abstractions;
using OpsCore.Infrastructure.Analytics;
using OpsCore.Infrastructure.Integrations;
using OpsCore.Infrastructure.Persistence;
using OpsCore.Infrastructure.Persistence.Repositories;
using OpsCore.Infrastructure.Reporting;
using OpsCore.Infrastructure.Security;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace OpsCore.Infrastructure;

public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<JwtOptions>(configuration.GetSection(JwtOptions.SectionName));

        var provider = configuration["Database:Provider"] ?? "SqlServer";
        var connectionString = configuration.GetConnectionString("DefaultConnection");

        services.AddDbContext<OpsCoreDbContext>(options =>
        {
            if (string.Equals(provider, "Sqlite", StringComparison.OrdinalIgnoreCase))
            {
                options.UseSqlite(connectionString ?? "Data Source=opscore-dev.db");
            }
            else
            {
                options.UseSqlServer(
                    connectionString ?? "Server=(localdb)\\MSSQLLocalDB;Database=OpsCoreDb;Trusted_Connection=True;TrustServerCertificate=True;",
                    sql =>
                    {
                        sql.MigrationsAssembly(typeof(OpsCoreDbContext).Assembly.FullName);
                        sql.EnableRetryOnFailure(maxRetryCount: 5, maxRetryDelay: TimeSpan.FromSeconds(10), errorNumbersToAdd: null);
                    });
            }
        });

        services.AddScoped<IUnitOfWork, UnitOfWork>();
        services.AddScoped<IDepartmentRepository, DepartmentRepository>();
        services.AddScoped<IOperationalOrderRepository, OperationalOrderRepository>();
        services.AddScoped<IFinancialLedgerRepository, FinancialLedgerRepository>();
        services.AddScoped<IUserRepository, UserRepository>();
        services.AddScoped<IWebhookRepository, WebhookRepository>();
        services.AddScoped<IAuditRepository, AuditRepository>();
        services.AddScoped<IVendorRepository, VendorRepository>();
        services.AddScoped<IApprovalPolicyRepository, EfApprovalPolicyRepository>();

        services.AddScoped<IDashboardReadService, DapperDashboardReadService>();
        services.AddScoped<DatabaseSeeder>();

        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ITokenService, JwtTokenService>();
        services.AddSingleton<IReportExporter, CsvReportExporter>();

        services.AddHttpClient(WebhookDispatcherService.HttpClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(10);
            client.DefaultRequestHeaders.UserAgent.ParseAdd("OPSCORE-WebhookDispatcher/1.0");
        });

        services.AddScoped<IWebhookDispatcher, WebhookDispatcherService>();

        return services;
    }
}
