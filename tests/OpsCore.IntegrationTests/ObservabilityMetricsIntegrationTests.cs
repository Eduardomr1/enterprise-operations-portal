using System.Net;
using FluentAssertions;
using OpsCore.IntegrationTests.TestInfrastructure;
using Xunit;

namespace OpsCore.IntegrationTests;

public sealed class ObservabilityMetricsIntegrationTests(OpsCoreWebAppFactory factory) : IClassFixture<OpsCoreWebAppFactory>
{
    [Fact]
    public async Task MetricsEndpoint_ReturnsPrometheusExpositionFormatAnonymously()
    {
        var client = factory.CreateClient();

        // Trigger at least one API request so ASP.NET Core and OpsCore.Operations meters record observations
        var rootResp = await client.GetAsync("/");
        rootResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var healthResp = await client.GetAsync("/health");
        healthResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // /metrics must be anonymously scrapable by Prometheus without JWT authentication
        var metricsResp = await client.GetAsync("/metrics");
        metricsResp.StatusCode.Should().Be(HttpStatusCode.OK);
        metricsResp.Content.Headers.ContentType!.MediaType.Should().Be("text/plain");

        var payload = await metricsResp.Content.ReadAsStringAsync();
        payload.Should().Contain("# TYPE");
        payload.Should().Contain("# HELP");
        payload.Should().Contain("opscore_requests_observed");
        payload.Should().Contain("http_server_request_duration_seconds");
    }
}
