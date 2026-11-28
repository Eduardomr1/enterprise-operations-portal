using OpsCore.Application.Abstractions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Application.Services;

public interface IOperationalOrderService
{
    Task<PagedResult<OperationalOrderSummaryDto>> GetPagedAsync(OrderFilterQuery query, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> CreateAsync(CreateOrderRequest request, Guid requestedByUserId, string? actorName = null, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> UpdateDraftAsync(Guid id, UpdateOrderRequest request, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> SubmitAsync(Guid id, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> ApproveAsync(Guid id, Guid approverUserId, string approverName, string? approverEmail = null, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> RejectAsync(Guid id, RejectOrderRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> StartExecutionAsync(Guid id, string actorName, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> CompleteAsync(Guid id, CompleteOrderRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<OperationalOrderDetailDto> CancelAsync(Guid id, CancelOrderRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<byte[]> ExportCsvAsync(OrderFilterQuery query, CancellationToken cancellationToken = default);
}

public sealed class OperationalOrderService(
    IOperationalOrderRepository orderRepository,
    IDepartmentRepository departmentRepository,
    IFinancialLedgerRepository ledgerRepository,
    IWebhookDispatcher webhookDispatcher,
    IReportExporter reportExporter,
    IAuditService auditService,
    IUnitOfWork unitOfWork) : IOperationalOrderService
{
    public async Task<PagedResult<OperationalOrderSummaryDto>> GetPagedAsync(OrderFilterQuery query, CancellationToken cancellationToken = default)
    {
        query.Page = Math.Max(1, query.Page);
        query.PageSize = Math.Clamp(query.PageSize, 1, 100);

        var paged = await orderRepository.GetPagedAsync(query, cancellationToken);
        var now = DateTime.UtcNow;

        var items = paged.Items.Select(o => MapSummary(o, now)).ToList();
        return new PagedResult<OperationalOrderSummaryDto>(items, paged.TotalCount, paged.Page, paged.PageSize);
    }

    public async Task<OperationalOrderDetailDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(OperationalOrder), id);

        return MapDetail(order, DateTime.UtcNow);
    }

    public async Task<OperationalOrderDetailDto> CreateAsync(CreateOrderRequest request, Guid requestedByUserId, string? actorName = null, string? actorEmail = null, CancellationToken cancellationToken = default)
    {
        var department = await departmentRepository.GetByIdAsync(request.DepartmentId, cancellationToken)
            ?? throw new NotFoundException(nameof(Department), request.DepartmentId);

        if (!department.IsActive)
        {
            throw new BusinessRuleValidationException("department.inactive", $"Department '{department.Code}' is inactive.");
        }

        var linesTotal = request.Lines is { Count: > 0 }
            ? decimal.Round(request.Lines.Sum(l => l.Quantity * l.UnitPrice), 2)
            : 0m;

        var estimatedAmount = linesTotal > 0 ? linesTotal : request.EstimatedAmount ?? 0m;
        var now = DateTime.UtcNow;
        var orderNumber = await orderRepository.GenerateNextOrderNumberAsync(now.Year, cancellationToken);

        var order = new OperationalOrder(
            orderNumber,
            request.Title,
            request.Description,
            request.DepartmentId,
            requestedByUserId,
            request.Category,
            request.Priority,
            request.DueDateUtc,
            estimatedAmount,
            request.Currency,
            now);

        if (request.Lines is { Count: > 0 })
        {
            foreach (var line in request.Lines)
            {
                order.AddLine(line.SkuCode, line.Description, line.Quantity, line.UnitPrice);
            }
        }

        if (request.SubmitImmediately)
        {
            order.SubmitForApproval(now);
        }

        await orderRepository.AddAsync(order, cancellationToken);
        await auditService.RecordAsync(
            AuditCategory.Orders,
            "Order.Created",
            nameof(OperationalOrder),
            order.Id.ToString(),
            actorName,
            actorEmail,
            FormattableString.Invariant($"Created operational order {order.OrderNumber} ({order.Title}) in {department.Code} for {order.EstimatedAmount:F2} {order.Currency}."),
            new
            {
                order.OrderNumber,
                DepartmentCode = department.Code,
                Status = order.Status.ToString(),
                Priority = order.Priority.ToString(),
                Category = order.Category.ToString(),
                order.EstimatedAmount,
                order.Currency,
                LineCount = order.Lines.Count,
                request.SubmitImmediately
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var hydrated = await orderRepository.GetByIdWithDetailsAsync(order.Id, cancellationToken) ?? order;
        return MapDetail(hydrated, DateTime.UtcNow);
    }

    public async Task<OperationalOrderDetailDto> UpdateDraftAsync(Guid id, UpdateOrderRequest request, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(OperationalOrder), id);

        if (request.Lines is not null)
        {
            order.ReplaceLines(request.Lines.Select(l => (l.SkuCode, l.Description, l.Quantity, l.UnitPrice)));
        }

        order.UpdateDraft(
            request.Title,
            request.Description,
            request.Category,
            request.Priority,
            request.DueDateUtc,
            request.EstimatedAmount);

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return MapDetail(order, DateTime.UtcNow);
    }

    public async Task<OperationalOrderDetailDto> SubmitAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(OperationalOrder), id);

        order.SubmitForApproval();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return MapDetail(order, DateTime.UtcNow);
    }

    public async Task<OperationalOrderDetailDto> ApproveAsync(Guid id, Guid approverUserId, string approverName, string? approverEmail = null, CancellationToken cancellationToken = default)
    {
        var (order, deptCode) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var entity = await orderRepository.GetByIdWithDetailsAsync(id, ct)
                ?? throw new NotFoundException(nameof(OperationalOrder), id);

            var department = await departmentRepository.GetByIdAsync(entity.DepartmentId, ct)
                ?? throw new NotFoundException(nameof(Department), entity.DepartmentId);

            // ACID domain mutation: approve order + reserve budget + post immutable Commitment ledger entry.
            entity.Approve(approverUserId);
            department.ReserveFunds(entity.EstimatedAmount);

            var commitmentEntry = FinancialLedgerEntry.Create(
                department.Id,
                entity.Id,
                LedgerEntryType.Commitment,
                entity.EstimatedAmount,
                entity.OrderNumber,
                $"Budget commitment reserved upon approval of order {entity.OrderNumber}: {entity.Title}",
                approverName,
                entity.Currency);

            await ledgerRepository.AddAsync(commitmentEntry, ct);
            await auditService.RecordAsync(
                AuditCategory.Orders,
                "Order.Approved",
                nameof(OperationalOrder),
                entity.Id.ToString(),
                approverName,
                approverEmail,
                FormattableString.Invariant($"Approved order {entity.OrderNumber} and reserved {entity.EstimatedAmount:F2} {entity.Currency} from {department.Code}."),
                new
                {
                    entity.OrderNumber,
                    DepartmentCode = department.Code,
                    entity.EstimatedAmount,
                    entity.Currency,
                    ApproverUserId = approverUserId,
                    AvailableBudgetAfter = department.AvailableBudget,
                    LedgerEntryNumber = commitmentEntry.EntryNumber
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return (entity, department.Code);
        }, cancellationToken);

        // Dispatch external webhook integration (Monday.com / Wrike) outside the core DB lock.
        var dispatchSummary = await webhookDispatcher.DispatchOrderEventAsync(
            "order.approved",
            order,
            deptCode,
            approverName,
            cancellationToken);

        if (!string.IsNullOrWhiteSpace(dispatchSummary.AssignedExternalTaskId)
            && Enum.TryParse<WebhookProvider>(dispatchSummary.AssignedExternalProvider, out var provider))
        {
            order.AttachExternalTask(provider, dispatchSummary.AssignedExternalTaskId);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }

        return MapDetail(order, DateTime.UtcNow, dispatchSummary);
    }

    public async Task<OperationalOrderDetailDto> RejectAsync(Guid id, RejectOrderRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(OperationalOrder), id);

        var deptCode = order.Department?.Code ?? "GEN";
        order.Reject(request.Reason);
        await auditService.RecordAsync(
            AuditCategory.Orders,
            "Order.Rejected",
            nameof(OperationalOrder),
            order.Id.ToString(),
            actorName,
            actorEmail,
            $"Rejected order {order.OrderNumber}: {request.Reason}",
            new
            {
                order.OrderNumber,
                DepartmentCode = deptCode,
                request.Reason,
                order.EstimatedAmount,
                order.Currency
            },
            cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var dispatchSummary = await webhookDispatcher.DispatchOrderEventAsync(
            "order.rejected",
            order,
            deptCode,
            actorName,
            cancellationToken);

        return MapDetail(order, DateTime.UtcNow, dispatchSummary);
    }

    public async Task<OperationalOrderDetailDto> StartExecutionAsync(Guid id, string actorName, CancellationToken cancellationToken = default)
    {
        var order = await orderRepository.GetByIdWithDetailsAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(OperationalOrder), id);

        order.StartExecution();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var deptCode = order.Department?.Code ?? "GEN";
        var dispatchSummary = await webhookDispatcher.DispatchOrderEventAsync(
            "order.started",
            order,
            deptCode,
            actorName,
            cancellationToken);

        return MapDetail(order, DateTime.UtcNow, dispatchSummary);
    }

    public async Task<OperationalOrderDetailDto> CompleteAsync(Guid id, CompleteOrderRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default)
    {
        var (order, deptCode) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var entity = await orderRepository.GetByIdWithDetailsAsync(id, ct)
                ?? throw new NotFoundException(nameof(OperationalOrder), id);

            var department = await departmentRepository.GetByIdAsync(entity.DepartmentId, ct)
                ?? throw new NotFoundException(nameof(Department), entity.DepartmentId);

            entity.Complete(request.ActualAmount);
            var variance = department.SettleExpense(entity.EstimatedAmount, request.ActualAmount);

            var expenseEntry = FinancialLedgerEntry.Create(
                department.Id,
                entity.Id,
                LedgerEntryType.Expense,
                request.ActualAmount,
                entity.OrderNumber,
                $"Final settled expense for completed order {entity.OrderNumber}: {entity.Title}",
                actorName,
                entity.Currency);

            await ledgerRepository.AddAsync(expenseEntry, ct);

            if (variance != 0m)
            {
                var varianceEntry = FinancialLedgerEntry.Create(
                    department.Id,
                    entity.Id,
                    variance > 0 ? LedgerEntryType.Reversal : LedgerEntryType.Adjustment,
                    Math.Abs(variance),
                    entity.OrderNumber,
                    variance > 0
                        ? $"Unused budget commitment released for order {entity.OrderNumber}"
                        : $"Budget variance adjustment absorbed for order {entity.OrderNumber}",
                    actorName,
                    entity.Currency);

                await ledgerRepository.AddAsync(varianceEntry, ct);
            }

            await auditService.RecordAsync(
                AuditCategory.Orders,
                "Order.Completed",
                nameof(OperationalOrder),
                entity.Id.ToString(),
                actorName,
                actorEmail,
                FormattableString.Invariant($"Completed order {entity.OrderNumber} with settled actual expense {request.ActualAmount:F2} {entity.Currency} (variance: {variance:F2})."),
                new
                {
                    entity.OrderNumber,
                    DepartmentCode = department.Code,
                    entity.EstimatedAmount,
                    request.ActualAmount,
                    BudgetVariance = variance,
                    entity.Currency,
                    ExpenseLedgerEntryNumber = expenseEntry.EntryNumber
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);
            return (entity, department.Code);
        }, cancellationToken);

        var dispatchSummary = await webhookDispatcher.DispatchOrderEventAsync(
            "order.completed",
            order,
            deptCode,
            actorName,
            cancellationToken);

        return MapDetail(order, DateTime.UtcNow, dispatchSummary);
    }

    public async Task<OperationalOrderDetailDto> CancelAsync(Guid id, CancelOrderRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default)
    {
        var (order, deptCode) = await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var entity = await orderRepository.GetByIdWithDetailsAsync(id, ct)
                ?? throw new NotFoundException(nameof(OperationalOrder), id);

            var requiresBudgetRelease = entity.Status is OrderStatus.Approved or OrderStatus.InProgress;
            var department = await departmentRepository.GetByIdAsync(entity.DepartmentId, ct)
                ?? throw new NotFoundException(nameof(Department), entity.DepartmentId);

            entity.Cancel(request.Reason);

            if (requiresBudgetRelease)
            {
                department.ReleaseReservation(entity.EstimatedAmount);
                var reversal = FinancialLedgerEntry.Create(
                    department.Id,
                    entity.Id,
                    LedgerEntryType.Reversal,
                    entity.EstimatedAmount,
                    entity.OrderNumber,
                    $"Commitment reversed upon cancellation of order {entity.OrderNumber}: {request.Reason}",
                    actorName,
                    entity.Currency);

                await ledgerRepository.AddAsync(reversal, ct);
            }

            await auditService.RecordAsync(
                AuditCategory.Orders,
                "Order.Cancelled",
                nameof(OperationalOrder),
                entity.Id.ToString(),
                actorName,
                actorEmail,
                $"Cancelled order {entity.OrderNumber}: {request.Reason}",
                new
                {
                    entity.OrderNumber,
                    DepartmentCode = department.Code,
                    request.Reason,
                    BudgetReleased = requiresBudgetRelease,
                    ReleasedAmount = requiresBudgetRelease ? entity.EstimatedAmount : 0m,
                    entity.Currency
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);
            return (entity, department.Code);
        }, cancellationToken);

        var dispatchSummary = await webhookDispatcher.DispatchOrderEventAsync(
            "order.cancelled",
            order,
            deptCode,
            actorName,
            cancellationToken);

        return MapDetail(order, DateTime.UtcNow, dispatchSummary);
    }

    public async Task<byte[]> ExportCsvAsync(OrderFilterQuery query, CancellationToken cancellationToken = default)
    {
        var orders = await orderRepository.GetForExportAsync(query, cancellationToken);
        var now = DateTime.UtcNow;
        var summaries = orders.Select(o => MapSummary(o, now)).ToList();
        return reportExporter.ExportOrdersCsv(summaries);
    }

    private static OperationalOrderSummaryDto MapSummary(OperationalOrder order, DateTime nowUtc) =>
        new(
            order.Id,
            order.OrderNumber,
            order.Title,
            order.DepartmentId,
            order.Department?.Code ?? "N/A",
            order.Department?.Name ?? "Unassigned",
            order.Category.ToString(),
            order.Priority.ToString(),
            order.Status.ToString(),
            order.EstimatedAmount,
            order.ActualAmount,
            order.Currency,
            order.DueDateUtc,
            order.IsOverdue(nowUtc),
            order.ExternalProvider?.ToString(),
            order.ExternalTaskId,
            order.CreatedAtUtc);

    private static OperationalOrderDetailDto MapDetail(
        OperationalOrder order,
        DateTime nowUtc,
        WebhookDispatchSummaryDto? dispatchSummary = null) =>
        new(
            order.Id,
            order.OrderNumber,
            order.Title,
            order.Description,
            order.DepartmentId,
            order.Department?.Code ?? "N/A",
            order.Department?.Name ?? "Unassigned",
            order.RequestedByUserId,
            order.RequestedByUser?.FullName ?? "System",
            order.ApprovedByUserId,
            order.Category.ToString(),
            order.Priority.ToString(),
            order.Status.ToString(),
            order.EstimatedAmount,
            order.ActualAmount,
            order.Currency,
            order.DueDateUtc,
            order.IsOverdue(nowUtc),
            order.SubmittedAtUtc,
            order.ApprovedAtUtc,
            order.CompletedAtUtc,
            order.RejectionReason,
            order.ExternalProvider?.ToString(),
            order.ExternalTaskId,
            order.FiscalYear,
            order.FiscalMonth,
            order.CreatedAtUtc,
            order.UpdatedAtUtc,
            order.Lines.Select(l => new OrderLineDto(l.Id, l.SkuCode, l.Description, l.Quantity, l.UnitPrice, l.LineTotal)).ToList(),
            dispatchSummary);
}
