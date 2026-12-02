using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;

namespace OpsCore.Application.Abstractions;

public interface IPasswordHasher
{
    string Hash(string password);
    bool Verify(string password, string storedHash);
}

public sealed record GeneratedAccessToken(string Token, string JwtId, DateTime ExpiresAtUtc);

public interface ITokenService
{
    GeneratedAccessToken GenerateAccessToken(ApplicationUser user);
    string GenerateRefreshToken();
    string HashToken(string rawToken);
    int RefreshTokenLifetimeDays { get; }
}

public interface IDashboardReadService
{
    Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(DashboardFilterRequest filter, CancellationToken cancellationToken = default);
}

public interface IWebhookDispatcher
{
    Task<WebhookDispatchSummaryDto> DispatchOrderEventAsync(
        string eventType,
        OperationalOrder order,
        string departmentCode,
        string actorName,
        CancellationToken cancellationToken = default);

    Task<WebhookDeliveryLogDto> SendTestEventAsync(
        WebhookSubscription subscription,
        string actorName,
        CancellationToken cancellationToken = default);

    Task<WebhookDeliveryLogDto> RetryDeliveryAsync(
        WebhookDeliveryLog deliveryLog,
        WebhookSubscription subscription,
        CancellationToken cancellationToken = default);
}

public interface IReportExporter
{
    byte[] ExportOrdersCsv(IEnumerable<OperationalOrderSummaryDto> orders);
    byte[] ExportLedgerCsv(IEnumerable<FinancialLedgerEntryDto> entries);
    byte[] ExportAuditCsv(IEnumerable<AuditEventDto> events);
    byte[] ExportVendorsCsv(IEnumerable<VendorDto> vendors);
    byte[] ExportForecastCsv(PortfolioForecastReportDto report);
}
