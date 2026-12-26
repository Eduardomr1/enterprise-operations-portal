using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Enums;
using OpsCore.Infrastructure.Persistence;
using OpsCore.IntegrationTests.TestInfrastructure;
using Xunit;

namespace OpsCore.IntegrationTests;

public sealed class WebhookDeadLetterIntegrationTests(OpsCoreWebAppFactory factory) : IClassFixture<OpsCoreWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task WebhookDeadLetterQueue_ListsDeadLetteredDeliveries_ReplaysAndExposesPrometheusMetrics()
    {
        var client = factory.CreateClient();

        var loginResp = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("admin@opscore.local", DatabaseSeeder.DefaultDemoPassword),
            JsonOptions);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // 1. Create a webhook subscription pointing to an unreachable/404 local endpoint with MaxRetries=1
        // so the first failed delivery transitions directly into DeadLetter.
        var createSubReq = new CreateWebhookSubscriptionRequest(
            "DLQ Verification Connector",
            WebhookProvider.MondayCom,
            "http://localhost/api/v1/non-existent-webhook-target",
            "dlq-test-signing-secret-2026",
            ["webhook.ping"],
            "BOARD-DLQ-01",
            MaxRetries: 1);

        var subResp = await client.PostAsJsonAsync("/api/v1/webhooks/subscriptions", createSubReq, JsonOptions);
        subResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var subscription = await subResp.Content.ReadFromJsonAsync<WebhookSubscriptionDto>(JsonOptions);

        // 2. Trigger test delivery -> fails with 404 and becomes DeadLetter
        var testResp = await client.PostAsJsonAsync($"/api/v1/webhooks/subscriptions/{subscription!.Id}/test", new { }, JsonOptions);
        testResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var failedLog = await testResp.Content.ReadFromJsonAsync<WebhookDeliveryLogDto>(JsonOptions);
        failedLog!.Status.Should().Be(nameof(WebhookDeliveryStatus.DeadLetter));

        // 3. GET /api/v1/webhooks/dlq lists the dead-letter delivery
        var dlqList = await client.GetFromJsonAsync<List<WebhookDeliveryLogDto>>(
            $"/api/v1/webhooks/dlq?subscriptionId={subscription.Id}",
            JsonOptions);
        dlqList.Should().NotBeNull();
        dlqList!.Should().ContainSingle(l => l.Id == failedLog.Id);

        // 4. POST /api/v1/webhooks/dlq/{id}/replay replays and increments ReplayCount
        var replayResp = await client.PostAsJsonAsync($"/api/v1/webhooks/dlq/{failedLog.Id}/replay", new { }, JsonOptions);
        replayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var replayResult = await replayResp.Content.ReadFromJsonAsync<WebhookDeadLetterReplayResultDto>(JsonOptions);
        replayResult!.Replayed.Should().BeTrue();
        replayResult.AlreadyDelivered.Should().BeFalse();
        replayResult.Delivery.ReplayCount.Should().Be(1);
        replayResult.Delivery.LastReplayedAtUtc.Should().NotBeNull();

        // 5. Verify idempotent replay on an already-delivered webhook (using a working simulator target)
        var workingSubReq = new CreateWebhookSubscriptionRequest(
            "Simulator Working Connector",
            WebhookProvider.Wrike,
            "http://localhost/api/v1/webhooks/simulator/wrike",
            "opscore-wrike-sim-secret-2026",
            ["webhook.ping"],
            "FOLDER-OK-01",
            MaxRetries: 2);

        var workingSubResp = await client.PostAsJsonAsync("/api/v1/webhooks/subscriptions", workingSubReq, JsonOptions);
        workingSubResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var workingSub = await workingSubResp.Content.ReadFromJsonAsync<WebhookSubscriptionDto>(JsonOptions);

        var okTestResp = await client.PostAsJsonAsync($"/api/v1/webhooks/subscriptions/{workingSub!.Id}/test", new { }, JsonOptions);
        okTestResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var deliveredLog = await okTestResp.Content.ReadFromJsonAsync<WebhookDeliveryLogDto>(JsonOptions);
        deliveredLog!.Status.Should().Be(nameof(WebhookDeliveryStatus.Delivered));

        var idempotentReplayResp = await client.PostAsJsonAsync($"/api/v1/webhooks/dlq/{deliveredLog.Id}/replay", new { }, JsonOptions);
        idempotentReplayResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var idempotentResult = await idempotentReplayResp.Content.ReadFromJsonAsync<WebhookDeadLetterReplayResultDto>(JsonOptions);
        idempotentResult!.AlreadyDelivered.Should().BeTrue();
        idempotentResult.Replayed.Should().BeFalse();
        idempotentResult.Delivery.AttemptCount.Should().Be(deliveredLog.AttemptCount);

        // 6. Verify Prometheus /metrics exposes opscore_webhook_replay counter
        var metricsText = await client.GetStringAsync("/metrics");
        metricsText.Should().Contain("opscore_webhook_replay");
    }
}
