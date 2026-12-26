using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Application.Services;

public interface IWebhookManagementService
{
    Task<IReadOnlyList<WebhookSubscriptionDto>> GetSubscriptionsAsync(CancellationToken cancellationToken = default);
    Task<WebhookSubscriptionDto> CreateSubscriptionAsync(CreateWebhookSubscriptionRequest request, CancellationToken cancellationToken = default);
    Task<WebhookSubscriptionDto> ToggleSubscriptionAsync(Guid id, ToggleWebhookRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WebhookDeliveryLogDto>> GetDeliveryLogsAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WebhookDeliveryLogDto>> GetDeadLetterDeliveriesAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken cancellationToken = default);
    Task<WebhookDeliveryLogDto> TriggerTestDeliveryAsync(Guid subscriptionId, string actorName, CancellationToken cancellationToken = default);
    Task<WebhookDeliveryLogDto> RetryDeliveryAsync(Guid deliveryLogId, CancellationToken cancellationToken = default);
    Task<WebhookDeadLetterReplayResultDto> ReplayDeadLetterAsync(Guid deliveryLogId, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
}

public sealed class WebhookManagementService(
    IWebhookRepository webhookRepository,
    IWebhookDispatcher webhookDispatcher,
    IAuditService auditService,
    IUnitOfWork unitOfWork) : IWebhookManagementService
{
    public async Task<IReadOnlyList<WebhookSubscriptionDto>> GetSubscriptionsAsync(CancellationToken cancellationToken = default)
    {
        var items = await webhookRepository.GetSubscriptionsAsync(cancellationToken);
        return items.Select(MapSubscription).ToList();
    }

    public async Task<WebhookSubscriptionDto> CreateSubscriptionAsync(CreateWebhookSubscriptionRequest request, CancellationToken cancellationToken = default)
    {
        var subscription = new WebhookSubscription(
            request.Name,
            request.Provider,
            request.TargetUrl,
            request.SigningSecret,
            request.EventTypes,
            request.ExternalWorkspaceRef,
            request.MaxRetries);

        await webhookRepository.AddSubscriptionAsync(subscription, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapSubscription(subscription);
    }

    public async Task<WebhookSubscriptionDto> ToggleSubscriptionAsync(Guid id, ToggleWebhookRequest request, CancellationToken cancellationToken = default)
    {
        var subscription = await webhookRepository.GetSubscriptionByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookSubscription), id);

        subscription.SetActive(request.IsActive);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapSubscription(subscription);
    }

    public async Task<IReadOnlyList<WebhookDeliveryLogDto>> GetDeliveryLogsAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        var logs = await webhookRepository.GetRecentDeliveryLogsAsync(subscriptionId, Math.Clamp(limit, 1, 200), cancellationToken);
        return logs.Select(MapLog).ToList();
    }

    public async Task<IReadOnlyList<WebhookDeliveryLogDto>> GetDeadLetterDeliveriesAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken cancellationToken = default)
    {
        var logs = await webhookRepository.GetDeadLetterDeliveriesAsync(subscriptionId, Math.Clamp(limit, 1, 200), cancellationToken);
        return logs.Select(MapLog).ToList();
    }

    public async Task<WebhookDeliveryLogDto> TriggerTestDeliveryAsync(Guid subscriptionId, string actorName, CancellationToken cancellationToken = default)
    {
        var subscription = await webhookRepository.GetSubscriptionByIdAsync(subscriptionId, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookSubscription), subscriptionId);

        return await webhookDispatcher.SendTestEventAsync(subscription, actorName, cancellationToken);
    }

    public async Task<WebhookDeliveryLogDto> RetryDeliveryAsync(Guid deliveryLogId, CancellationToken cancellationToken = default)
    {
        var log = await webhookRepository.GetDeliveryLogByIdAsync(deliveryLogId, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookDeliveryLog), deliveryLogId);

        var subscription = await webhookRepository.GetSubscriptionByIdAsync(log.SubscriptionId, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookSubscription), log.SubscriptionId);

        return await webhookDispatcher.RetryDeliveryAsync(log, subscription, cancellationToken);
    }

    public async Task<WebhookDeadLetterReplayResultDto> ReplayDeadLetterAsync(
        Guid deliveryLogId,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        var log = await webhookRepository.GetDeliveryLogByIdAsync(deliveryLogId, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookDeliveryLog), deliveryLogId);

        // Idempotent guard: already-delivered webhooks are never re-dispatched.
        if (log.Status == WebhookDeliveryStatus.Delivered)
        {
            return new WebhookDeadLetterReplayResultDto(
                MapLog(log),
                Replayed: false,
                AlreadyDelivered: true,
                Message: "Delivery was already completed; dead-letter replay skipped idempotently.");
        }

        if (!log.CanReplayFromDeadLetter())
        {
            throw new ConflictException(
                "webhook.not_dead_letter",
                $"Webhook delivery '{deliveryLogId}' is in '{log.Status}' status and is not eligible for dead-letter replay.");
        }

        var subscription = await webhookRepository.GetSubscriptionByIdAsync(log.SubscriptionId, cancellationToken)
            ?? throw new NotFoundException(nameof(WebhookSubscription), log.SubscriptionId);

        await webhookDispatcher.RetryDeliveryAsync(log, subscription, cancellationToken);
        log.MarkReplayed();

        await auditService.RecordAsync(
            AuditCategory.Integrations,
            "Webhook.DeadLetterReplayed",
            nameof(WebhookDeliveryLog),
            log.Id.ToString(),
            actorName,
            actorEmail,
            $"Replayed dead-letter webhook delivery {log.Id} ({subscription.Provider}, event '{log.EventType}'); resulting status: {log.Status} (HTTP {log.HttpStatusCode?.ToString() ?? "N/A"}).",
            new
            {
                log.SubscriptionId,
                Provider = subscription.Provider.ToString(),
                log.EventType,
                log.AttemptCount,
                log.ReplayCount,
                Status = log.Status.ToString(),
                log.HttpStatusCode
            },
            cancellationToken);

        await unitOfWork.SaveChangesAsync(cancellationToken);

        var mapped = MapLog(log) with
        {
            SubscriptionName = subscription.Name,
            Provider = subscription.Provider.ToString()
        };

        var message = log.Status == WebhookDeliveryStatus.Delivered
            ? "Dead-letter webhook replayed and delivered successfully."
            : $"Dead-letter webhook replayed (attempt {log.AttemptCount}), current status: {log.Status}.";

        return new WebhookDeadLetterReplayResultDto(
            mapped,
            Replayed: true,
            AlreadyDelivered: false,
            Message: message);
    }

    public static WebhookSubscriptionDto MapSubscription(WebhookSubscription s) =>
        new(
            s.Id,
            s.Name,
            s.Provider.ToString(),
            s.TargetUrl,
            s.GetSubscribedEvents(),
            s.ExternalWorkspaceRef,
            s.IsActive,
            s.MaxRetries,
            s.CreatedAtUtc);

    public static WebhookDeliveryLogDto MapLog(WebhookDeliveryLog log) =>
        new(
            log.Id,
            log.SubscriptionId,
            log.Subscription?.Name ?? "Webhook Connector",
            log.Subscription?.Provider.ToString() ?? "GenericWebhook",
            log.EventType,
            log.EntityId,
            log.PayloadJson,
            log.SignatureHeader,
            log.HttpStatusCode,
            log.ResponseBody,
            log.AttemptCount,
            log.Status.ToString(),
            log.DurationMs,
            log.DispatchedAtUtc,
            log.NextRetryAtUtc,
            log.ReplayCount,
            log.LastReplayedAtUtc);
}
