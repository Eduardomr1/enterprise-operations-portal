using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using Microsoft.Extensions.Logging;

namespace OpsCore.Infrastructure.Integrations;

public static class WebhookPayloadBuilder
{
    private static readonly JsonSerializerOptions SerializerOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public static string BuildOrderPayload(
        WebhookSubscription subscription,
        string eventType,
        OperationalOrder order,
        string departmentCode,
        string actorName)
    {
        object payload = subscription.Provider switch
        {
            WebhookProvider.MondayCom => new
            {
                provider = "MondayCom",
                eventType,
                workspaceBoardId = subscription.ExternalWorkspaceRef,
                graphql = new
                {
                    operation = "CreateOrSyncOperationalItem",
                    query = "mutation ($boardId: ID!, $itemName: String!, $columnValues: JSON!) { create_item(board_id: $boardId, item_name: $itemName, column_values: $columnValues) { id name } }",
                    variables = new
                    {
                        boardId = subscription.ExternalWorkspaceRef,
                        itemName = $"[{order.OrderNumber}] {order.Title}",
                        columnValues = new
                        {
                            status = order.Status.ToString(),
                            priority = order.Priority.ToString(),
                            department = departmentCode,
                            estimated_budget = order.EstimatedAmount,
                            actual_budget = order.ActualAmount,
                            currency = order.Currency,
                            due_date = order.DueDateUtc.ToString("yyyy-MM-dd"),
                            actor = actorName,
                            erp_order_id = order.Id
                        }
                    }
                },
                timestampUtc = DateTime.UtcNow
            },
            WebhookProvider.Wrike => new
            {
                provider = "Wrike",
                eventType,
                folderId = subscription.ExternalWorkspaceRef,
                task = new
                {
                    title = $"[{order.OrderNumber}] {order.Title}",
                    description = order.Description,
                    importance = order.Priority is OrderPriority.Critical or OrderPriority.High ? "High" : "Normal",
                    status = order.Status switch
                    {
                        OrderStatus.Completed => "Completed",
                        OrderStatus.Rejected or OrderStatus.Cancelled => "Cancelled",
                        _ => "Active"
                    },
                    dates = new
                    {
                        type = "Planned",
                        due = order.DueDateUtc.ToString("yyyy-MM-ddTHH:mm:ssZ")
                    },
                    metadata = new[]
                    {
                        new { key = "erpOrderId", value = order.Id.ToString() },
                        new { key = "orderNumber", value = order.OrderNumber },
                        new { key = "department", value = departmentCode },
                        new { key = "estimatedAmount", value = $"{order.EstimatedAmount:F2} {order.Currency}" },
                        new { key = "triggeredBy", value = actorName }
                    }
                },
                timestampUtc = DateTime.UtcNow
            },
            _ => new
            {
                specVersion = "1.0",
                source = "enterprise-operations-portal",
                type = eventType,
                workspaceRef = subscription.ExternalWorkspaceRef,
                time = DateTime.UtcNow,
                data = new
                {
                    orderId = order.Id,
                    order.OrderNumber,
                    order.Title,
                    departmentCode,
                    status = order.Status.ToString(),
                    priority = order.Priority.ToString(),
                    order.EstimatedAmount,
                    order.ActualAmount,
                    order.Currency,
                    order.DueDateUtc,
                    actorName
                }
            }
        };

        return JsonSerializer.Serialize(payload, SerializerOptions);
    }

    public static string BuildTestPayload(WebhookSubscription subscription, string actorName)
    {
        var payload = new
        {
            provider = subscription.Provider.ToString(),
            eventType = "webhook.ping",
            workspaceRef = subscription.ExternalWorkspaceRef,
            subscriptionId = subscription.Id,
            triggeredBy = actorName,
            message = "OpsCore ERP connectivity verification event.",
            timestampUtc = DateTime.UtcNow
        };

        return JsonSerializer.Serialize(payload, SerializerOptions);
    }

    public static string ComputeSignature(string payloadJson, string signingSecret)
    {
        var keyBytes = Encoding.UTF8.GetBytes(signingSecret);
        var payloadBytes = Encoding.UTF8.GetBytes(payloadJson);
        using var hmac = new HMACSHA256(keyBytes);
        var hash = hmac.ComputeHash(payloadBytes);
        return $"sha256={Convert.ToHexString(hash).ToLowerInvariant()}";
    }

    public static bool VerifySignature(string payloadJson, string signingSecret, string? signatureHeader)
    {
        if (string.IsNullOrWhiteSpace(signatureHeader))
        {
            return false;
        }

        var expected = ComputeSignature(payloadJson, signingSecret);
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(expected),
            Encoding.UTF8.GetBytes(signatureHeader.Trim()));
    }
}

public sealed class WebhookDispatcherService(
    IWebhookRepository webhookRepository,
    IUnitOfWork unitOfWork,
    IHttpClientFactory httpClientFactory,
    ILogger<WebhookDispatcherService> logger) : IWebhookDispatcher
{
    public const string HttpClientName = "OpsCoreWebhooks";

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public async Task<WebhookDispatchSummaryDto> DispatchOrderEventAsync(
        string eventType,
        OperationalOrder order,
        string departmentCode,
        string actorName,
        CancellationToken cancellationToken = default)
    {
        var subscriptions = await webhookRepository.GetActiveSubscriptionsForEventAsync(eventType, cancellationToken);
        if (subscriptions.Count == 0)
        {
            return new WebhookDispatchSummaryDto(0, 0, 0, null, null, []);
        }

        var deliveries = new List<WebhookDeliveryLogDto>(subscriptions.Count);
        string? assignedProvider = null;
        string? assignedExternalTaskId = null;
        var succeeded = 0;
        var failed = 0;

        foreach (var subscription in subscriptions)
        {
            var payloadJson = WebhookPayloadBuilder.BuildOrderPayload(subscription, eventType, order, departmentCode, actorName);
            var signature = WebhookPayloadBuilder.ComputeSignature(payloadJson, subscription.SigningSecret);
            var log = new WebhookDeliveryLog(subscription.Id, eventType, order.Id, payloadJson, signature);

            var externalTaskId = await ExecuteHttpDispatchAsync(subscription, log, cancellationToken);
            await webhookRepository.AddDeliveryLogAsync(log, cancellationToken);

            if (log.Status == WebhookDeliveryStatus.Delivered)
            {
                succeeded++;
                if (assignedExternalTaskId is null && !string.IsNullOrWhiteSpace(externalTaskId))
                {
                    assignedExternalTaskId = externalTaskId;
                    assignedProvider = subscription.Provider.ToString();
                }
            }
            else
            {
                failed++;
            }

            deliveries.Add(MapLogWithSubscription(log, subscription));
        }

        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new WebhookDispatchSummaryDto(
            subscriptions.Count,
            succeeded,
            failed,
            assignedProvider,
            assignedExternalTaskId,
            deliveries);
    }

    public async Task<WebhookDeliveryLogDto> SendTestEventAsync(
        WebhookSubscription subscription,
        string actorName,
        CancellationToken cancellationToken = default)
    {
        var payloadJson = WebhookPayloadBuilder.BuildTestPayload(subscription, actorName);
        var signature = WebhookPayloadBuilder.ComputeSignature(payloadJson, subscription.SigningSecret);
        var log = new WebhookDeliveryLog(subscription.Id, "webhook.ping", subscription.Id, payloadJson, signature);

        await ExecuteHttpDispatchAsync(subscription, log, cancellationToken);
        await webhookRepository.AddDeliveryLogAsync(log, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapLogWithSubscription(log, subscription);
    }

    public async Task<WebhookDeliveryLogDto> RetryDeliveryAsync(
        WebhookDeliveryLog deliveryLog,
        WebhookSubscription subscription,
        CancellationToken cancellationToken = default)
    {
        await ExecuteHttpDispatchAsync(subscription, deliveryLog, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapLogWithSubscription(deliveryLog, subscription);
    }

    private async Task<string?> ExecuteHttpDispatchAsync(
        WebhookSubscription subscription,
        WebhookDeliveryLog log,
        CancellationToken cancellationToken)
    {
        var client = httpClientFactory.CreateClient(HttpClientName);
        var stopwatch = Stopwatch.StartNew();

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, subscription.TargetUrl)
            {
                Content = new StringContent(log.PayloadJson, Encoding.UTF8, "application/json")
            };

            request.Headers.Add("X-OpsCore-Event", log.EventType);
            request.Headers.Add("X-OpsCore-Delivery", log.Id.ToString());
            request.Headers.Add("X-OpsCore-Provider", subscription.Provider.ToString());
            request.Headers.Add("X-OpsCore-Signature-256", log.SignatureHeader);
            request.Headers.Add("X-OpsCore-Subscription-Id", subscription.Id.ToString());

            using var response = await client.SendAsync(request, cancellationToken);
            stopwatch.Stop();

            var body = await response.Content.ReadAsStringAsync(cancellationToken);
            var statusCode = (int)response.StatusCode;
            log.RecordAttempt(statusCode, body, (int)stopwatch.ElapsedMilliseconds, response.IsSuccessStatusCode, subscription.MaxRetries);

            if (response.IsSuccessStatusCode)
            {
                return TryExtractExternalTaskId(body);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException)
        {
            stopwatch.Stop();
            logger.LogWarning(ex, "Webhook dispatch failed for subscription {SubscriptionId} ({TargetUrl})", subscription.Id, subscription.TargetUrl);
            log.RecordAttempt(null, $"Transport error: {ex.Message}", (int)stopwatch.ElapsedMilliseconds, false, subscription.MaxRetries);
        }

        return null;
    }

    private static string? TryExtractExternalTaskId(string responseBody)
    {
        if (string.IsNullOrWhiteSpace(responseBody))
        {
            return null;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<SimulatedExternalTaskResponse>(responseBody, JsonOptions);
            return parsed?.ExternalTaskId;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static WebhookDeliveryLogDto MapLogWithSubscription(WebhookDeliveryLog log, WebhookSubscription subscription) =>
        new(
            log.Id,
            log.SubscriptionId,
            subscription.Name,
            subscription.Provider.ToString(),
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
