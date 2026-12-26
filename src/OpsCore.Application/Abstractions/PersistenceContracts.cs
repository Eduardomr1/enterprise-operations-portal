using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;

namespace OpsCore.Application.Abstractions;

public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<TResult> ExecuteInTransactionAsync<TResult>(Func<CancellationToken, Task<TResult>> operation, CancellationToken cancellationToken = default);
    Task ExecuteInTransactionAsync(Func<CancellationToken, Task> operation, CancellationToken cancellationToken = default);
}

public interface IDepartmentRepository
{
    Task<IReadOnlyList<Department>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default);
    Task<Department?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Department?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task AddAsync(Department department, CancellationToken cancellationToken = default);
}

public interface IOperationalOrderRepository
{
    Task<OperationalOrder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<OperationalOrder?> GetByIdWithDetailsAsync(Guid id, CancellationToken cancellationToken = default);
    Task<PagedResult<OperationalOrder>> GetPagedAsync(OrderFilterQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<OperationalOrder>> GetForExportAsync(OrderFilterQuery query, CancellationToken cancellationToken = default);
    Task<string> GenerateNextOrderNumberAsync(int fiscalYear, CancellationToken cancellationToken = default);
    Task AddAsync(OperationalOrder order, CancellationToken cancellationToken = default);
}

public interface IFinancialLedgerRepository
{
    Task<PagedResult<FinancialLedgerEntry>> GetPagedAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FinancialLedgerEntry>> GetForExportAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default);
    Task AddAsync(FinancialLedgerEntry entry, CancellationToken cancellationToken = default);
}

public interface IUserRepository
{
    Task<ApplicationUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ApplicationUser?> GetByEmailAsync(string email, CancellationToken cancellationToken = default);
    Task AddAsync(ApplicationUser user, CancellationToken cancellationToken = default);
    Task<RefreshToken?> GetRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken = default);
    Task AddRefreshTokenAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default);
    Task RevokeTokenFamilyAsync(Guid tokenFamilyId, string reason, string? ipAddress, CancellationToken cancellationToken = default);
}

public interface IWebhookRepository
{
    Task<IReadOnlyList<WebhookSubscription>> GetSubscriptionsAsync(CancellationToken cancellationToken = default);
    Task<WebhookSubscription?> GetSubscriptionByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WebhookSubscription>> GetActiveSubscriptionsForEventAsync(string eventType, CancellationToken cancellationToken = default);
    Task AddSubscriptionAsync(WebhookSubscription subscription, CancellationToken cancellationToken = default);
    Task AddDeliveryLogAsync(WebhookDeliveryLog log, CancellationToken cancellationToken = default);
    Task<WebhookDeliveryLog?> GetDeliveryLogByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WebhookDeliveryLog>> GetRecentDeliveryLogsAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<WebhookDeliveryLog>> GetDeadLetterDeliveriesAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken cancellationToken = default);
}

public interface IAuditRepository
{
    Task<PagedResult<AuditEvent>> GetPagedAsync(AuditFilterQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<AuditEvent>> GetForExportAsync(AuditFilterQuery query, CancellationToken cancellationToken = default);
    Task AddAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default);
}

public interface IVendorRepository
{
    Task<Vendor?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Vendor?> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<Vendor?> GetByTaxIdAsync(string taxId, CancellationToken cancellationToken = default);
    Task<PagedResult<Vendor>> GetPagedAsync(VendorFilterQuery query, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Vendor>> GetForExportAsync(VendorFilterQuery query, CancellationToken cancellationToken = default);
    Task AddAsync(Vendor vendor, CancellationToken cancellationToken = default);
}

public interface IApprovalPolicyRepository
{
    Task<IReadOnlyList<ApprovalPolicy>> GetAllAsync(string? departmentCode = null, bool activeOnly = false, CancellationToken cancellationToken = default);
    Task<ApprovalPolicy?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task AddAsync(ApprovalPolicy policy, CancellationToken cancellationToken = default);
}
