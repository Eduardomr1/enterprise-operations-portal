using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OpsCore.Infrastructure.Integrations;
using OpsCore.Infrastructure.Persistence;
using Xunit;

namespace OpsCore.IntegrationTests.TestInfrastructure;

public sealed class OpsCoreWebAppFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    private SqliteConnection _sqliteConnection = null!;

    public Task InitializeAsync()
    {
        _sqliteConnection = new SqliteConnection("Data Source=:memory:");
        return _sqliteConnection.OpenAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Database:Provider", "Sqlite");
        builder.UseSetting("Database:SeedOnStartup", "true");
        builder.UseSetting("Webhooks:SimulatorBaseUrl", "http://localhost");
        builder.UseSetting("Jwt:Issuer", "OpsCore.Api");
        builder.UseSetting("Jwt:Audience", "OpsCore.Portal");
        builder.UseSetting("Jwt:SigningKey", "OPSCORE-Integration-Test-Signing-Key-2026-Strong!");
        builder.UseSetting("Jwt:AccessTokenLifetimeMinutes", "15");
        builder.UseSetting("Jwt:RefreshTokenLifetimeDays", "7");

        builder.ConfigureServices(services =>
        {
            services.RemoveAll<IDbContextOptionsConfiguration<OpsCoreDbContext>>();
            services.RemoveAll<DbContextOptions<OpsCoreDbContext>>();
            services.RemoveAll<OpsCoreDbContext>();

            services.AddDbContext<OpsCoreDbContext>(options =>
            {
                options.UseSqlite(_sqliteConnection);
            });

            // Route outbound webhook HTTP calls directly into the in-memory TestServer
            // so Monday.com & Wrike simulator endpoints are verified end-to-end with real HMAC-SHA256!
            services.AddHttpClient(WebhookDispatcherService.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => Server.CreateHandler());
        });
    }

    public new async Task DisposeAsync()
    {
        await base.DisposeAsync();
        await _sqliteConnection.DisposeAsync();
    }
}
