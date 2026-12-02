using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using OpsCore.Application.DTOs;
using OpsCore.Infrastructure.Persistence;
using OpsCore.IntegrationTests.TestInfrastructure;
using Xunit;

namespace OpsCore.IntegrationTests;

public sealed class ForecastIntegrationTests(OpsCoreWebAppFactory factory) : IClassFixture<OpsCoreWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task ForecastEndpoints_ReturnPortfolioBurnRateAndCsvExport()
    {
        var client = factory.CreateClient();

        // Unauthenticated requests must be rejected with 401
        var unauth = await client.GetAsync("/api/v1/forecast/portfolio");
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Login as seeded FP&A Analyst
        var loginResp = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("fpna.analyst@opscore.local", DatabaseSeeder.DefaultDemoPassword),
            JsonOptions);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // Fetch forecast with 3 elapsed months (forces burn-rate overrun detection on higher-utilization departments)
        var report = await client.GetFromJsonAsync<PortfolioForecastReportDto>(
            "/api/v1/forecast/portfolio?fiscalYear=2026&elapsedMonths=3",
            JsonOptions);

        report.Should().NotBeNull();
        report!.ElapsedMonths.Should().Be(3);
        report.RemainingMonths.Should().Be(9);
        report.Departments.Should().HaveCount(4);
        report.OverrunDepartmentCount.Should().BeGreaterThan(0);

        // Export CSV
        var csvResp = await client.GetAsync("/api/v1/forecast/export/csv?fiscalYear=2026&elapsedMonths=6");
        csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
        csvResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var csv = await csvResp.Content.ReadAsStringAsync();
        csv.Should().Contain("FiscalYear,ElapsedMonths,Code,DepartmentName");
        csv.Should().Contain("ENG-03");
    }
}
