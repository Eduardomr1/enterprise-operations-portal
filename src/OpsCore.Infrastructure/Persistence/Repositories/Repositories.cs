using OpsCore.Application.Abstractions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace OpsCore.Infrastructure.Persistence.Repositories;

public sealed class DepartmentRepository(OpsCoreDbContext dbContext) : IDepartmentRepository
{
    public async Task<IReadOnlyList<Department>> GetAllAsync(bool includeInactive = false, CancellationToken cancellationToken = default)
    {
        var query = dbContext.Departments.AsNoTracking();
        if (!includeInactive)
        {
            query = query.Where(d => d.IsActive);
        }

        return await query.OrderBy(d => d.Code).ToListAsync(cancellationToken);
    }

    public Task<Department?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Departments.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<Department?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return dbContext.Departments.FirstOrDefaultAsync(d => d.Code == normalized, cancellationToken);
    }

    public async Task AddAsync(Department department, CancellationToken cancellationToken = default) =>
        await dbContext.Departments.AddAsync(department, cancellationToken);
}

public sealed class OperationalOrderRepository(OpsCoreDbContext dbContext) : IOperationalOrderRepository
{
    public Task<OperationalOrder?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.OperationalOrders.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public Task<OperationalOrder?> GetByIdWithDetailsAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.OperationalOrders
            .Include(o => o.Department)
            .Include(o => o.RequestedByUser)
            .Include(o => o.Lines)
            .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);

    public async Task<PagedResult<OperationalOrder>> GetPagedAsync(OrderFilterQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = ApplyFilters(query);
        var total = await filtered.CountAsync(cancellationToken);

        var items = await ApplySorting(filtered, query)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<OperationalOrder>(items, total, query.Page, query.PageSize);
    }

    public async Task<IReadOnlyList<OperationalOrder>> GetForExportAsync(OrderFilterQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = ApplyFilters(query);
        return await ApplySorting(filtered, query)
            .Take(5000)
            .ToListAsync(cancellationToken);
    }

    public async Task<string> GenerateNextOrderNumberAsync(int fiscalYear, CancellationToken cancellationToken = default)
    {
        var prefix = $"ORD-{fiscalYear}-";
        var count = await dbContext.OperationalOrders
            .AsNoTracking()
            .CountAsync(o => o.OrderNumber.StartsWith(prefix), cancellationToken);

        var candidate = $"{prefix}{count + 1:D4}";
        while (await dbContext.OperationalOrders.AsNoTracking().AnyAsync(o => o.OrderNumber == candidate, cancellationToken))
        {
            count++;
            candidate = $"{prefix}{count + 1:D4}";
        }

        return candidate;
    }

    public async Task AddAsync(OperationalOrder order, CancellationToken cancellationToken = default) =>
        await dbContext.OperationalOrders.AddAsync(order, cancellationToken);

    private IQueryable<OperationalOrder> ApplyFilters(OrderFilterQuery query)
    {
        var q = dbContext.OperationalOrders
            .AsNoTracking()
            .Include(o => o.Department)
            .AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(o =>
                o.OrderNumber.ToLower().Contains(term) ||
                o.Title.ToLower().Contains(term) ||
                o.Description.ToLower().Contains(term) ||
                (o.ExternalTaskId != null && o.ExternalTaskId.ToLower().Contains(term)));
        }

        if (query.DepartmentId.HasValue)
        {
            q = q.Where(o => o.DepartmentId == query.DepartmentId.Value);
        }

        if (query.Status.HasValue)
        {
            q = q.Where(o => o.Status == query.Status.Value);
        }

        if (query.Priority.HasValue)
        {
            q = q.Where(o => o.Priority == query.Priority.Value);
        }

        if (query.Category.HasValue)
        {
            q = q.Where(o => o.Category == query.Category.Value);
        }

        if (query.MinAmount.HasValue)
        {
            q = q.Where(o => o.EstimatedAmount >= query.MinAmount.Value);
        }

        if (query.MaxAmount.HasValue)
        {
            q = q.Where(o => o.EstimatedAmount <= query.MaxAmount.Value);
        }

        if (query.CreatedFromUtc.HasValue)
        {
            q = q.Where(o => o.CreatedAtUtc >= query.CreatedFromUtc.Value);
        }

        if (query.CreatedToUtc.HasValue)
        {
            q = q.Where(o => o.CreatedAtUtc <= query.CreatedToUtc.Value);
        }

        if (query.OnlyOverdue == true)
        {
            var now = DateTime.UtcNow;
            q = q.Where(o =>
                (o.Status == OrderStatus.PendingApproval || o.Status == OrderStatus.Approved || o.Status == OrderStatus.InProgress)
                && o.DueDateUtc < now);
        }

        return q;
    }

    private static IQueryable<OperationalOrder> ApplySorting(IQueryable<OperationalOrder> query, OrderFilterQuery filter)
    {
        var key = filter.SortBy?.Trim().ToLowerInvariant() ?? "createdat";
        return (key, filter.SortDesc) switch
        {
            ("ordernumber", false) => query.OrderBy(o => o.OrderNumber),
            ("ordernumber", true) => query.OrderByDescending(o => o.OrderNumber),
            ("amount", false) => query.OrderBy(o => o.EstimatedAmount),
            ("amount", true) => query.OrderByDescending(o => o.EstimatedAmount),
            ("duedate", false) => query.OrderBy(o => o.DueDateUtc),
            ("duedate", true) => query.OrderByDescending(o => o.DueDateUtc),
            ("priority", false) => query.OrderBy(o => o.Priority),
            ("priority", true) => query.OrderByDescending(o => o.Priority),
            ("status", false) => query.OrderBy(o => o.Status),
            ("status", true) => query.OrderByDescending(o => o.Status),
            (_, false) => query.OrderBy(o => o.CreatedAtUtc),
            _ => query.OrderByDescending(o => o.CreatedAtUtc)
        };
    }
}

public sealed class FinancialLedgerRepository(OpsCoreDbContext dbContext) : IFinancialLedgerRepository
{
    public async Task<PagedResult<FinancialLedgerEntry>> GetPagedAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = ApplyFilters(query);
        var total = await filtered.CountAsync(cancellationToken);

        var items = await filtered
            .OrderByDescending(e => e.PostedAtUtc)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<FinancialLedgerEntry>(items, total, query.Page, query.PageSize);
    }

    public async Task<IReadOnlyList<FinancialLedgerEntry>> GetForExportAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default)
    {
        return await ApplyFilters(query)
            .OrderByDescending(e => e.PostedAtUtc)
            .Take(5000)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(FinancialLedgerEntry entry, CancellationToken cancellationToken = default) =>
        await dbContext.FinancialLedgerEntries.AddAsync(entry, cancellationToken);

    private IQueryable<FinancialLedgerEntry> ApplyFilters(LedgerFilterQuery query)
    {
        var q = dbContext.FinancialLedgerEntries
            .AsNoTracking()
            .Include(e => e.Department)
            .AsQueryable();

        if (query.DepartmentId.HasValue)
        {
            q = q.Where(e => e.DepartmentId == query.DepartmentId.Value);
        }

        if (query.EntryType.HasValue)
        {
            q = q.Where(e => e.EntryType == query.EntryType.Value);
        }

        if (query.FiscalYear.HasValue)
        {
            q = q.Where(e => e.FiscalYear == query.FiscalYear.Value);
        }

        if (query.FiscalMonth.HasValue)
        {
            q = q.Where(e => e.FiscalMonth == query.FiscalMonth.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(e =>
                e.EntryNumber.ToLower().Contains(term) ||
                e.ReferenceCode.ToLower().Contains(term) ||
                e.Description.ToLower().Contains(term) ||
                e.PostedBy.ToLower().Contains(term));
        }

        return q;
    }
}

public sealed class UserRepository(OpsCoreDbContext dbContext) : IUserRepository
{
    public Task<ApplicationUser?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Id == id, cancellationToken);

    public Task<ApplicationUser?> GetByEmailAsync(string email, CancellationToken cancellationToken = default)
    {
        var normalized = email.Trim().ToLowerInvariant();
        return dbContext.Users.Include(u => u.Department).FirstOrDefaultAsync(u => u.Email == normalized, cancellationToken);
    }

    public async Task AddAsync(ApplicationUser user, CancellationToken cancellationToken = default) =>
        await dbContext.Users.AddAsync(user, cancellationToken);

    public Task<RefreshToken?> GetRefreshTokenByHashAsync(string tokenHash, CancellationToken cancellationToken = default) =>
        dbContext.RefreshTokens
            .Include(t => t.User)
                .ThenInclude(u => u!.Department)
            .FirstOrDefaultAsync(t => t.TokenHash == tokenHash, cancellationToken);

    public async Task AddRefreshTokenAsync(RefreshToken refreshToken, CancellationToken cancellationToken = default) =>
        await dbContext.RefreshTokens.AddAsync(refreshToken, cancellationToken);

    public async Task RevokeTokenFamilyAsync(Guid tokenFamilyId, string reason, string? ipAddress, CancellationToken cancellationToken = default)
    {
        var activeTokens = await dbContext.RefreshTokens
            .Where(t => t.TokenFamilyId == tokenFamilyId && t.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        var now = DateTime.UtcNow;
        foreach (var token in activeTokens)
        {
            token.Revoke(reason, ipAddress, utcNow: now);
        }
    }
}

public sealed class WebhookRepository(OpsCoreDbContext dbContext) : IWebhookRepository
{
    public async Task<IReadOnlyList<WebhookSubscription>> GetSubscriptionsAsync(CancellationToken cancellationToken = default) =>
        await dbContext.WebhookSubscriptions
            .AsNoTracking()
            .OrderByDescending(s => s.IsActive)
            .ThenBy(s => s.Name)
            .ToListAsync(cancellationToken);

    public Task<WebhookSubscription?> GetSubscriptionByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.WebhookSubscriptions.FirstOrDefaultAsync(s => s.Id == id, cancellationToken);

    public async Task<IReadOnlyList<WebhookSubscription>> GetActiveSubscriptionsForEventAsync(string eventType, CancellationToken cancellationToken = default)
    {
        var active = await dbContext.WebhookSubscriptions
            .AsNoTracking()
            .Where(s => s.IsActive)
            .ToListAsync(cancellationToken);

        return active.Where(s => s.SubscribesTo(eventType)).ToList();
    }

    public async Task AddSubscriptionAsync(WebhookSubscription subscription, CancellationToken cancellationToken = default) =>
        await dbContext.WebhookSubscriptions.AddAsync(subscription, cancellationToken);

    public async Task AddDeliveryLogAsync(WebhookDeliveryLog log, CancellationToken cancellationToken = default) =>
        await dbContext.WebhookDeliveryLogs.AddAsync(log, cancellationToken);

    public Task<WebhookDeliveryLog?> GetDeliveryLogByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.WebhookDeliveryLogs
            .Include(l => l.Subscription)
            .FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public async Task<IReadOnlyList<WebhookDeliveryLog>> GetRecentDeliveryLogsAsync(
        Guid? subscriptionId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var q = dbContext.WebhookDeliveryLogs
            .AsNoTracking()
            .Include(l => l.Subscription)
            .AsQueryable();

        if (subscriptionId.HasValue)
        {
            q = q.Where(l => l.SubscriptionId == subscriptionId.Value);
        }

        return await q
            .OrderByDescending(l => l.DispatchedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<WebhookDeliveryLog>> GetDeadLetterDeliveriesAsync(
        Guid? subscriptionId = null,
        int limit = 50,
        CancellationToken cancellationToken = default)
    {
        var q = dbContext.WebhookDeliveryLogs
            .AsNoTracking()
            .Include(l => l.Subscription)
            .Where(l => l.Status == WebhookDeliveryStatus.DeadLetter);

        if (subscriptionId.HasValue)
        {
            q = q.Where(l => l.SubscriptionId == subscriptionId.Value);
        }

        return await q
            .OrderByDescending(l => l.DispatchedAtUtc)
            .Take(limit)
            .ToListAsync(cancellationToken);
    }
}

public sealed class AuditRepository(OpsCoreDbContext dbContext) : IAuditRepository
{
    public async Task<PagedResult<AuditEvent>> GetPagedAsync(AuditFilterQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = ApplyFilters(query);
        var total = await filtered.CountAsync(cancellationToken);

        var items = await filtered
            .OrderByDescending(e => e.OccurredAtUtc)
            .ThenByDescending(e => e.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<AuditEvent>(items, total, query.Page, query.PageSize);
    }

    public async Task<IReadOnlyList<AuditEvent>> GetForExportAsync(AuditFilterQuery query, CancellationToken cancellationToken = default)
    {
        return await ApplyFilters(query)
            .OrderByDescending(e => e.OccurredAtUtc)
            .ThenByDescending(e => e.Id)
            .Take(5000)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(AuditEvent auditEvent, CancellationToken cancellationToken = default) =>
        await dbContext.AuditEvents.AddAsync(auditEvent, cancellationToken);

    private IQueryable<AuditEvent> ApplyFilters(AuditFilterQuery query)
    {
        var q = dbContext.AuditEvents.AsNoTracking().AsQueryable();

        if (query.Category.HasValue)
        {
            q = q.Where(e => e.Category == query.Category.Value);
        }

        if (!string.IsNullOrWhiteSpace(query.Action))
        {
            var actionTerm = query.Action.Trim().ToLowerInvariant();
            q = q.Where(e => e.Action.ToLower().Contains(actionTerm));
        }

        if (!string.IsNullOrWhiteSpace(query.EntityType))
        {
            var entityTerm = query.EntityType.Trim().ToLowerInvariant();
            q = q.Where(e => e.EntityType.ToLower() == entityTerm);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(e =>
                e.Action.ToLower().Contains(term) ||
                e.EntityType.ToLower().Contains(term) ||
                e.EntityId.ToLower().Contains(term) ||
                e.ActorName.ToLower().Contains(term) ||
                e.ActorEmail.ToLower().Contains(term) ||
                e.Summary.ToLower().Contains(term));
        }

        if (query.FromUtc.HasValue)
        {
            q = q.Where(e => e.OccurredAtUtc >= query.FromUtc.Value);
        }

        if (query.ToUtc.HasValue)
        {
            q = q.Where(e => e.OccurredAtUtc <= query.ToUtc.Value);
        }

        return q;
    }
}

public sealed class VendorRepository(OpsCoreDbContext dbContext) : IVendorRepository
{
    public Task<Vendor?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Vendors.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);

    public Task<Vendor?> GetByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = code.Trim().ToUpperInvariant();
        return dbContext.Vendors.FirstOrDefaultAsync(v => v.Code == normalized, cancellationToken);
    }

    public Task<Vendor?> GetByTaxIdAsync(string taxId, CancellationToken cancellationToken = default)
    {
        var normalized = taxId.Trim().ToUpperInvariant();
        return dbContext.Vendors.FirstOrDefaultAsync(v => v.TaxId == normalized, cancellationToken);
    }

    public async Task<PagedResult<Vendor>> GetPagedAsync(VendorFilterQuery query, CancellationToken cancellationToken = default)
    {
        var filtered = ApplyFilters(query);
        var total = await filtered.CountAsync(cancellationToken);

        var items = await filtered
            .OrderByDescending(v => v.IsActive)
            .ThenBy(v => v.Code)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .ToListAsync(cancellationToken);

        return new PagedResult<Vendor>(items, total, query.Page, query.PageSize);
    }

    public async Task<IReadOnlyList<Vendor>> GetForExportAsync(VendorFilterQuery query, CancellationToken cancellationToken = default)
    {
        return await ApplyFilters(query)
            .OrderByDescending(v => v.IsActive)
            .ThenBy(v => v.Code)
            .Take(5000)
            .ToListAsync(cancellationToken);
    }

    public async Task AddAsync(Vendor vendor, CancellationToken cancellationToken = default) =>
        await dbContext.Vendors.AddAsync(vendor, cancellationToken);

    private IQueryable<Vendor> ApplyFilters(VendorFilterQuery query)
    {
        var q = dbContext.Vendors.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var term = query.Search.Trim().ToLowerInvariant();
            q = q.Where(v =>
                v.Code.ToLower().Contains(term) ||
                v.LegalName.ToLower().Contains(term) ||
                v.TaxId.ToLower().Contains(term) ||
                v.Category.ToLower().Contains(term) ||
                v.ContactEmail.ToLower().Contains(term));
        }

        if (query.RiskRating.HasValue)
        {
            q = q.Where(v => v.RiskRating == query.RiskRating.Value);
        }

        if (query.IsActive.HasValue)
        {
            q = q.Where(v => v.IsActive == query.IsActive.Value);
        }

        return q;
    }
}

public sealed class EfApprovalPolicyRepository(OpsCoreDbContext dbContext) : IApprovalPolicyRepository
{
    public async Task<IReadOnlyList<ApprovalPolicy>> GetAllAsync(
        string? departmentCode = null,
        bool activeOnly = false,
        CancellationToken cancellationToken = default)
    {
        var q = dbContext.ApprovalPolicies.AsNoTracking().AsQueryable();

        if (!string.IsNullOrWhiteSpace(departmentCode))
        {
            var normalized = departmentCode.Trim().ToUpperInvariant();
            q = q.Where(p => p.DepartmentCode == normalized);
        }

        if (activeOnly)
        {
            q = q.Where(p => p.IsActive);
        }

        var items = await q.ToListAsync(cancellationToken);

        return items
            .OrderBy(p => string.Equals(p.DepartmentCode, "GLOBAL", StringComparison.OrdinalIgnoreCase) ? 0 : 1)
            .ThenBy(p => p.DepartmentCode, StringComparer.OrdinalIgnoreCase)
            .ThenBy(p => p.MinAmount)
            .ThenBy(p => p.MaxAmount)
            .ToList();
    }

    public Task<ApprovalPolicy?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.ApprovalPolicies.FirstOrDefaultAsync(p => p.Id == id, cancellationToken);

    public async Task AddAsync(ApprovalPolicy policy, CancellationToken cancellationToken = default) =>
        await dbContext.ApprovalPolicies.AddAsync(policy, cancellationToken);
}
