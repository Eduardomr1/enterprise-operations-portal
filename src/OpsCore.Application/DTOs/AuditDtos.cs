using OpsCore.Domain.Enums;

namespace OpsCore.Application.DTOs;

public sealed class AuditFilterQuery
{
    public AuditCategory? Category { get; set; }
    public string? Action { get; set; }
    public string? EntityType { get; set; }
    public string? Search { get; set; }
    public DateTime? FromUtc { get; set; }
    public DateTime? ToUtc { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 25;
}

public sealed record AuditEventDto(
    Guid Id,
    string Category,
    string Action,
    string EntityType,
    string EntityId,
    string ActorName,
    string ActorEmail,
    string Summary,
    string MetadataJson,
    DateTime OccurredAtUtc);
