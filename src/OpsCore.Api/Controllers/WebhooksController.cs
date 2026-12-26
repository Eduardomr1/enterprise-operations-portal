using OpsCore.Api.Extensions;
using OpsCore.Api.Observability;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/webhooks")]
[Authorize]
[Produces("application/json")]
public sealed class WebhooksController(
    IWebhookManagementService webhookService,
    OpsCoreMetrics metrics) : ControllerBase
{
    [HttpGet("subscriptions")]
    [ProducesResponseType(typeof(IReadOnlyList<WebhookSubscriptionDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WebhookSubscriptionDto>>> GetSubscriptions(CancellationToken cancellationToken)
    {
        var items = await webhookService.GetSubscriptionsAsync(cancellationToken);
        return Ok(items);
    }

    [HttpPost("subscriptions")]
    [Authorize(Policy = "CanManageWebhooks")]
    [ProducesResponseType(typeof(WebhookSubscriptionDto), StatusCodes.Status201Created)]
    public async Task<ActionResult<WebhookSubscriptionDto>> CreateSubscription(
        [FromBody] CreateWebhookSubscriptionRequest request,
        CancellationToken cancellationToken)
    {
        var created = await webhookService.CreateSubscriptionAsync(request, cancellationToken);
        return CreatedAtAction(nameof(GetSubscriptions), new { id = created.Id }, created);
    }

    [HttpPatch("subscriptions/{id:guid}/toggle")]
    [Authorize(Policy = "CanManageWebhooks")]
    [ProducesResponseType(typeof(WebhookSubscriptionDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<WebhookSubscriptionDto>> ToggleSubscription(
        Guid id,
        [FromBody] ToggleWebhookRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await webhookService.ToggleSubscriptionAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("subscriptions/{id:guid}/test")]
    [Authorize(Policy = "CanManageWebhooks")]
    [ProducesResponseType(typeof(WebhookDeliveryLogDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<WebhookDeliveryLogDto>> TriggerTest(Guid id, CancellationToken cancellationToken)
    {
        var log = await webhookService.TriggerTestDeliveryAsync(id, User.GetDisplayName(), cancellationToken);
        return Ok(log);
    }

    [HttpGet("deliveries")]
    [ProducesResponseType(typeof(IReadOnlyList<WebhookDeliveryLogDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WebhookDeliveryLogDto>>> GetDeliveries(
        [FromQuery] Guid? subscriptionId,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var logs = await webhookService.GetDeliveryLogsAsync(subscriptionId, limit, cancellationToken);
        return Ok(logs);
    }

    [HttpPost("deliveries/{id:guid}/retry")]
    [Authorize(Policy = "CanManageWebhooks")]
    [ProducesResponseType(typeof(WebhookDeliveryLogDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<WebhookDeliveryLogDto>> RetryDelivery(Guid id, CancellationToken cancellationToken)
    {
        var log = await webhookService.RetryDeliveryAsync(id, cancellationToken);
        return Ok(log);
    }

    [HttpGet("dlq")]
    [ProducesResponseType(typeof(IReadOnlyList<WebhookDeliveryLogDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<WebhookDeliveryLogDto>>> GetDeadLetterQueue(
        [FromQuery] Guid? subscriptionId,
        [FromQuery] int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var logs = await webhookService.GetDeadLetterDeliveriesAsync(subscriptionId, limit, cancellationToken);
        return Ok(logs);
    }

    [HttpPost("dlq/{id:guid}/replay")]
    [Authorize(Policy = "CanManageWebhooks")]
    [ProducesResponseType(typeof(WebhookDeadLetterReplayResultDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<WebhookDeadLetterReplayResultDto>> ReplayDeadLetter(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var result = await webhookService.ReplayDeadLetterAsync(
            id,
            User.GetDisplayName(),
            User.GetEmail(),
            cancellationToken);

        var outcome = result.AlreadyDelivered
            ? "already_delivered"
            : result.Delivery.Status.ToLowerInvariant();
        metrics.RecordWebhookReplay(result.Delivery.Provider, outcome);

        return Ok(result);
    }
}
