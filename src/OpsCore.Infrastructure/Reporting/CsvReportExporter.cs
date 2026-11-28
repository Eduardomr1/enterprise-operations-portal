using System.Globalization;
using System.Text;
using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;

namespace OpsCore.Infrastructure.Reporting;

public sealed class CsvReportExporter : IReportExporter
{
    public byte[] ExportOrdersCsv(IEnumerable<OperationalOrderSummaryDto> orders)
    {
        var sb = new StringBuilder();
        sb.AppendLine("OrderNumber,Title,DepartmentCode,DepartmentName,Category,Priority,Status,EstimatedAmount,ActualAmount,Currency,DueDateUtc,IsOverdue,ExternalProvider,ExternalTaskId,CreatedAtUtc");

        foreach (var o in orders)
        {
            sb.AppendJoin(',',
                Escape(o.OrderNumber),
                Escape(o.Title),
                Escape(o.DepartmentCode),
                Escape(o.DepartmentName),
                Escape(o.Category),
                Escape(o.Priority),
                Escape(o.Status),
                o.EstimatedAmount.ToString("F2", CultureInfo.InvariantCulture),
                o.ActualAmount?.ToString("F2", CultureInfo.InvariantCulture) ?? string.Empty,
                Escape(o.Currency),
                o.DueDateUtc.ToString("O", CultureInfo.InvariantCulture),
                o.IsOverdue ? "true" : "false",
                Escape(o.ExternalProvider ?? string.Empty),
                Escape(o.ExternalTaskId ?? string.Empty),
                o.CreatedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            sb.AppendLine();
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public byte[] ExportLedgerCsv(IEnumerable<FinancialLedgerEntryDto> entries)
    {
        var sb = new StringBuilder();
        sb.AppendLine("EntryNumber,DepartmentCode,DepartmentName,EntryType,Amount,Currency,ReferenceCode,Description,FiscalYear,FiscalMonth,PostedBy,PostedAtUtc");

        foreach (var e in entries)
        {
            sb.AppendJoin(',',
                Escape(e.EntryNumber),
                Escape(e.DepartmentCode),
                Escape(e.DepartmentName),
                Escape(e.EntryType),
                e.Amount.ToString("F2", CultureInfo.InvariantCulture),
                Escape(e.Currency),
                Escape(e.ReferenceCode),
                Escape(e.Description),
                e.FiscalYear.ToString(CultureInfo.InvariantCulture),
                e.FiscalMonth.ToString(CultureInfo.InvariantCulture),
                Escape(e.PostedBy),
                e.PostedAtUtc.ToString("O", CultureInfo.InvariantCulture));
            sb.AppendLine();
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public byte[] ExportAuditCsv(IEnumerable<AuditEventDto> events)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Id,OccurredAtUtc,Category,Action,EntityType,EntityId,ActorName,ActorEmail,Summary,MetadataJson");

        foreach (var e in events)
        {
            sb.AppendJoin(',',
                e.Id.ToString("D"),
                e.OccurredAtUtc.ToString("O", CultureInfo.InvariantCulture),
                Escape(e.Category),
                Escape(e.Action),
                Escape(e.EntityType),
                Escape(e.EntityId),
                Escape(e.ActorName),
                Escape(e.ActorEmail),
                Escape(e.Summary),
                Escape(e.MetadataJson));
            sb.AppendLine();
        }

        return Encoding.UTF8.GetPreamble().Concat(Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
    }

    public static string Escape(string value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var requiresQuotes = value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r');
        var escaped = value.Replace("\"", "\"\"");
        return requiresQuotes ? $"\"{escaped}\"" : escaped;
    }
}
