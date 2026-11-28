using System.Text.Json;
using OpsCore.Application.Abstractions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;

namespace OpsCore.Application.Services;

public interface IAuditService
{
    Task<PagedResult<AuditEventDto>> GetPagedAsync(AuditFilterQuery query, CancellationToken cancellationToken = default);
    Task<byte[]> ExportCsvAsync(AuditFilterQuery query, CancellationToken cancellationToken = default);
    Task RecordAsync(
        AuditCategory category,
        string action,
        string entityType,
        string entityId,
        string? actorName,
        string? actorEmail,
        string summary,
        object? metadata = null,
        CancellationToken cancellationToken = default);
}

public sealed class AuditService(
    IAuditRepository auditRepository,
    IReportExporter reportExporter) : IAuditService
{
    private static readonly JsonSerializerOptions MetadataJsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false
    };

    public async Task<PagedResult<AuditEventDto>> GetPagedAsync(AuditFilterQuery query, CancellationToken cancellationToken = default)
    {
        query.Page = Math.Max(1, query.Page);
        query.PageSize = Math.Clamp(query.PageSize, 1, 100);

        var paged = await auditRepository.GetPagedAsync(query, cancellationToken);
        var items = paged.Items.Select(MapDto).ToList();

        return new PagedResult<AuditEventDto>(items, paged.TotalCount, paged.Page, paged.PageSize);
    }

    public async Task<byte[]> ExportCsvAsync(AuditFilterQuery query, CancellationToken cancellationToken = default)
    {
        var events = await auditRepository.GetForExportAsync(query, cancellationToken);
        return reportExporter.ExportAuditCsv(events.Select(MapDto));
    }

    public async Task RecordAsync(
        AuditCategory category,
        string action,
        string entityType,
        string entityId,
        string? actorName,
        string? actorEmail,
        string summary,
        object? metadata = null,
        CancellationToken cancellationToken = default)
    {
        var metadataJson = metadata switch
        {
            null => "{}",
            string raw => raw,
            _ => JsonSerializer.Serialize(metadata, MetadataJsonOptions)
        };

        var auditEvent = AuditEvent.Create(
            category,
            action,
            entityType,
            entityId,
            actorName,
            actorEmail,
            summary,
            metadataJson);

        await auditRepository.AddAsync(auditEvent, cancellationToken);
    }

    private static AuditEventDto MapDto(AuditEvent e) =>
        new(
            e.Id,
            e.Category.ToString(),
            e.Action,
            e.EntityType,
            e.EntityId,
            e.ActorName,
            e.ActorEmail,
            e.Summary,
            e.MetadataJson,
            e.OccurredAtUtc);
}
