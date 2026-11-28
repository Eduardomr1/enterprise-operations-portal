using System.Text;
using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Infrastructure.Integrations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

/// <summary>
/// Built-in Monday.com &amp; Wrike Webhook Receiver Simulator.
/// Validates HMAC-SHA256 signatures and returns realistic external item/task identifiers
/// so operators can verify full end-to-end automation locally without paid SaaS credentials.
/// </summary>
[ApiController]
[Route("api/v1/webhooks/simulator")]
[AllowAnonymous]
public sealed class WebhookSimulatorController(
    IWebhookRepository webhookRepository,
    ILogger<WebhookSimulatorController> logger) : ControllerBase
{
    [HttpPost("{provider}")]
    [ProducesResponseType(typeof(SimulatedExternalTaskResponse), StatusCodes.Status202Accepted)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status401Unauthorized)]
    public async Task<ActionResult<SimulatedExternalTaskResponse>> Receive(
        string provider,
        CancellationToken cancellationToken)
    {
        using var reader = new StreamReader(Request.Body, Encoding.UTF8);
        var rawPayload = await reader.ReadToEndAsync(cancellationToken);

        var signature = Request.Headers["X-OpsCore-Signature-256"].FirstOrDefault();
        var eventType = Request.Headers["X-OpsCore-Event"].FirstOrDefault() ?? "unknown";
        var subIdHeader = Request.Headers["X-OpsCore-Subscription-Id"].FirstOrDefault();

        var signatureStatus = "Unverified";
        var workspaceRef = "sim-workspace";

        if (Guid.TryParse(subIdHeader, out var subId))
        {
            var subscription = await webhookRepository.GetSubscriptionByIdAsync(subId, cancellationToken);
            if (subscription is not null)
            {
                workspaceRef = subscription.ExternalWorkspaceRef;
                var valid = WebhookPayloadBuilder.VerifySignature(rawPayload, subscription.SigningSecret, signature);
                if (!valid)
                {
                    return Problem(
                        title: "Invalid Webhook HMAC Signature",
                        detail: "X-OpsCore-Signature-256 did not match expected HMAC-SHA256 digest.",
                        statusCode: StatusCodes.Status401Unauthorized);
                }

                signatureStatus = "Verified-HMAC-SHA256";
            }
        }

        var normalizedProvider = provider.Trim().ToLowerInvariant();
        var prefix = normalizedProvider switch
        {
            "monday" or "mondaycom" => "MON-ITEM",
            "wrike" => "WRK-TASK",
            _ => "EXT-JOB"
        };

        var externalId = $"{prefix}-{Random.Shared.Next(10000, 99999)}";
        logger.LogInformation(
            "Webhook simulator [{Provider}] accepted event '{EventType}' -> generated external task '{ExternalId}' ({SigStatus})",
            normalizedProvider, eventType, externalId, signatureStatus);

        return Accepted(new SimulatedExternalTaskResponse(
            normalizedProvider,
            externalId,
            workspaceRef,
            signatureStatus,
            $"Simulated {normalizedProvider} automation processed '{eventType}' successfully.",
            DateTime.UtcNow));
    }
}
