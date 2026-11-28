using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

/// <summary>
/// Strictly immutable compliance and operational audit event.
/// Contains no public mutators; once created and persisted, records are append-only.
/// </summary>
public sealed class AuditEvent
{
    public Guid Id { get; private set; }
    public AuditCategory Category { get; private set; }
    public string Action { get; private set; } = string.Empty;
    public string EntityType { get; private set; } = string.Empty;
    public string EntityId { get; private set; } = string.Empty;
    public string ActorName { get; private set; } = string.Empty;
    public string ActorEmail { get; private set; } = string.Empty;
    public string Summary { get; private set; } = string.Empty;
    public string MetadataJson { get; private set; } = "{}";
    public DateTime OccurredAtUtc { get; private set; }

    private AuditEvent() { }

    private AuditEvent(
        Guid id,
        AuditCategory category,
        string action,
        string entityType,
        string entityId,
        string actorName,
        string actorEmail,
        string summary,
        string metadataJson,
        DateTime occurredAtUtc)
    {
        Id = id;
        Category = category;
        Action = action;
        EntityType = entityType;
        EntityId = entityId;
        ActorName = actorName;
        ActorEmail = actorEmail;
        Summary = summary;
        MetadataJson = metadataJson;
        OccurredAtUtc = occurredAtUtc;
    }

    public static AuditEvent Create(
        AuditCategory category,
        string action,
        string entityType,
        string entityId,
        string? actorName,
        string? actorEmail,
        string summary,
        string? metadataJson = null,
        DateTime? occurredAtUtc = null,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            throw new BusinessRuleValidationException("audit.invalid_action", "Audit event action is required.");
        }

        if (string.IsNullOrWhiteSpace(entityType))
        {
            throw new BusinessRuleValidationException("audit.invalid_entity_type", "Audit event entity type is required.");
        }

        if (string.IsNullOrWhiteSpace(entityId))
        {
            throw new BusinessRuleValidationException("audit.invalid_entity_id", "Audit event entity identifier is required.");
        }

        if (string.IsNullOrWhiteSpace(summary))
        {
            throw new BusinessRuleValidationException("audit.invalid_summary", "Audit event summary is required.");
        }

        var normalizedAction = Truncate(action.Trim(), 100);
        var normalizedEntityType = Truncate(entityType.Trim(), 80);
        var normalizedEntityId = Truncate(entityId.Trim(), 100);
        var normalizedActorName = string.IsNullOrWhiteSpace(actorName) ? "System" : Truncate(actorName.Trim(), 150);
        var normalizedActorEmail = string.IsNullOrWhiteSpace(actorEmail)
            ? "system@opscore.local"
            : Truncate(actorEmail.Trim().ToLowerInvariant(), 256);
        var normalizedSummary = Truncate(summary.Trim(), 500);
        var normalizedMetadata = string.IsNullOrWhiteSpace(metadataJson) ? "{}" : metadataJson.Trim();

        var timestamp = occurredAtUtc ?? DateTime.UtcNow;
        var utcTimestamp = timestamp.Kind switch
        {
            DateTimeKind.Utc => timestamp,
            DateTimeKind.Local => timestamp.ToUniversalTime(),
            _ => DateTime.SpecifyKind(timestamp, DateTimeKind.Utc)
        };

        return new AuditEvent(
            id ?? Guid.NewGuid(),
            category,
            normalizedAction,
            normalizedEntityType,
            normalizedEntityId,
            normalizedActorName,
            normalizedActorEmail,
            normalizedSummary,
            normalizedMetadata,
            utcTimestamp);
    }

    private static string Truncate(string value, int maxLength) =>
        value.Length <= maxLength ? value : value[..maxLength];
}
