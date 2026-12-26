using OpsCore.Domain.Enums;

namespace OpsCore.Application.DTOs;

public sealed record CreateWebhookSubscriptionRequest(
    string Name,
    WebhookProvider Provider,
    string TargetUrl,
    string SigningSecret,
    IReadOnlyList<string> EventTypes,
    string ExternalWorkspaceRef,
    int MaxRetries = 3);

public sealed record ToggleWebhookRequest(bool IsActive);

public sealed record WebhookSubscriptionDto(
    Guid Id,
    string Name,
    string Provider,
    string TargetUrl,
    IReadOnlyList<string> EventTypes,
    string ExternalWorkspaceRef,
    bool IsActive,
    int MaxRetries,
    DateTime CreatedAtUtc);

public sealed record WebhookDeliveryLogDto(
    Guid Id,
    Guid SubscriptionId,
    string SubscriptionName,
    string Provider,
    string EventType,
    Guid EntityId,
    string PayloadJson,
    string SignatureHeader,
    int? HttpStatusCode,
    string? ResponseBody,
    int AttemptCount,
    string Status,
    int DurationMs,
    DateTime DispatchedAtUtc,
    DateTime? NextRetryAtUtc,
    int ReplayCount = 0,
    DateTime? LastReplayedAtUtc = null);

public sealed record WebhookDeadLetterReplayResultDto(
    WebhookDeliveryLogDto Delivery,
    bool Replayed,
    bool AlreadyDelivered,
    string Message);

public sealed record WebhookDispatchSummaryDto(
    int MatchedSubscriptions,
    int SucceededCount,
    int FailedCount,
    string? AssignedExternalProvider,
    string? AssignedExternalTaskId,
    IReadOnlyList<WebhookDeliveryLogDto> Deliveries);

public sealed record SimulatedExternalTaskResponse(
    string Provider,
    string ExternalTaskId,
    string WorkspaceRef,
    string SignatureStatus,
    string Message,
    DateTime ReceivedAtUtc);
