using OpsCore.Domain.Common;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class WebhookSubscription : Entity
{
    public string Name { get; private set; } = string.Empty;
    public WebhookProvider Provider { get; private set; }
    public string TargetUrl { get; private set; } = string.Empty;
    public string SigningSecret { get; private set; } = string.Empty;
    public string EventTypes { get; private set; } = string.Empty;
    public string ExternalWorkspaceRef { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public int MaxRetries { get; private set; } = 3;

    private WebhookSubscription() { }

    public WebhookSubscription(
        string name,
        WebhookProvider provider,
        string targetUrl,
        string signingSecret,
        IEnumerable<string> eventTypes,
        string externalWorkspaceRef,
        int maxRetries = 3,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleValidationException("webhook.invalid_name", "Subscription name is required.");
        }

        if (!Uri.TryCreate(targetUrl, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            throw new BusinessRuleValidationException("webhook.invalid_url", "TargetUrl must be a valid HTTP or HTTPS URI.");
        }

        if (string.IsNullOrWhiteSpace(signingSecret) || signingSecret.Length < 12)
        {
            throw new BusinessRuleValidationException("webhook.weak_secret", "SigningSecret must be at least 12 characters.");
        }

        if (maxRetries is < 0 or > 10)
        {
            throw new BusinessRuleValidationException("webhook.invalid_retries", "MaxRetries must be between 0 and 10.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        Name = name.Trim();
        Provider = provider;
        TargetUrl = targetUrl.Trim();
        SigningSecret = signingSecret.Trim();
        EventTypes = NormalizeEvents(eventTypes);
        ExternalWorkspaceRef = externalWorkspaceRef.Trim();
        MaxRetries = maxRetries;
        IsActive = true;
    }

    public IReadOnlyList<string> GetSubscribedEvents() =>
        EventTypes.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public bool SubscribesTo(string eventType) =>
        IsActive && GetSubscribedEvents().Any(e => e == "*" || string.Equals(e, eventType, StringComparison.OrdinalIgnoreCase));

    public void SetActive(bool active)
    {
        IsActive = active;
        Touch();
    }

    private static string NormalizeEvents(IEnumerable<string> eventTypes)
    {
        var normalized = eventTypes
            .Where(e => !string.IsNullOrWhiteSpace(e))
            .Select(e => e.Trim().ToLowerInvariant())
            .Distinct()
            .ToArray();

        if (normalized.Length == 0)
        {
            throw new BusinessRuleValidationException("webhook.events_required", "At least one subscribed event type is required.");
        }

        return string.Join(',', normalized);
    }
}

public sealed class WebhookDeliveryLog : Entity
{
    public Guid SubscriptionId { get; private set; }
    public WebhookSubscription? Subscription { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public Guid EntityId { get; private set; }
    public string PayloadJson { get; private set; } = string.Empty;
    public string SignatureHeader { get; private set; } = string.Empty;
    public int? HttpStatusCode { get; private set; }
    public string? ResponseBody { get; private set; }
    public int AttemptCount { get; private set; }
    public WebhookDeliveryStatus Status { get; private set; }
    public int DurationMs { get; private set; }
    public DateTime DispatchedAtUtc { get; private set; }
    public DateTime? NextRetryAtUtc { get; private set; }
    public int ReplayCount { get; private set; }
    public DateTime? LastReplayedAtUtc { get; private set; }

    private WebhookDeliveryLog() { }

    public WebhookDeliveryLog(
        Guid subscriptionId,
        string eventType,
        Guid entityId,
        string payloadJson,
        string signatureHeader)
    {
        SubscriptionId = subscriptionId;
        EventType = eventType;
        EntityId = entityId;
        PayloadJson = payloadJson;
        SignatureHeader = signatureHeader;
        Status = WebhookDeliveryStatus.Pending;
        AttemptCount = 0;
        DispatchedAtUtc = DateTime.UtcNow;
    }

    public void RecordAttempt(int? httpStatusCode, string? responseBody, int durationMs, bool succeeded, int maxRetries)
    {
        AttemptCount++;
        HttpStatusCode = httpStatusCode;
        ResponseBody = responseBody?.Length > 1900 ? responseBody[..1900] : responseBody;
        DurationMs = Math.Max(0, durationMs);
        DispatchedAtUtc = DateTime.UtcNow;

        if (succeeded)
        {
            Status = WebhookDeliveryStatus.Delivered;
            NextRetryAtUtc = null;
        }
        else if (AttemptCount >= Math.Max(1, maxRetries))
        {
            Status = WebhookDeliveryStatus.DeadLetter;
            NextRetryAtUtc = null;
        }
        else
        {
            Status = WebhookDeliveryStatus.Failed;
            NextRetryAtUtc = DispatchedAtUtc.AddSeconds(Math.Pow(2, AttemptCount) * 15);
        }

        Touch(DispatchedAtUtc);
    }

    public bool CanReplayFromDeadLetter() =>
        Status is WebhookDeliveryStatus.DeadLetter or WebhookDeliveryStatus.Failed;

    public void MarkReplayed(DateTime? utcNow = null)
    {
        var now = utcNow ?? DateTime.UtcNow;
        ReplayCount++;
        LastReplayedAtUtc = now;
        Touch(now);
    }
}
