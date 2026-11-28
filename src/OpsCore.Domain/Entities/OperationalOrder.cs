using OpsCore.Domain.Common;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class OperationalOrderLine : Entity
{
    public Guid OperationalOrderId { get; private set; }
    public string SkuCode { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public decimal Quantity { get; private set; }
    public decimal UnitPrice { get; private set; }
    public decimal LineTotal => decimal.Round(Quantity * UnitPrice, 2);

    private OperationalOrderLine() { }

    public OperationalOrderLine(Guid operationalOrderId, string skuCode, string description, decimal quantity, decimal unitPrice)
    {
        if (string.IsNullOrWhiteSpace(skuCode))
        {
            throw new BusinessRuleValidationException("order_line.invalid_sku", "Line SKU code is required.");
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            throw new BusinessRuleValidationException("order_line.invalid_description", "Line description is required.");
        }

        if (quantity <= 0)
        {
            throw new BusinessRuleValidationException("order_line.invalid_quantity", "Line quantity must be greater than zero.");
        }

        if (unitPrice < 0)
        {
            throw new BusinessRuleValidationException("order_line.invalid_price", "Line unit price cannot be negative.");
        }

        OperationalOrderId = operationalOrderId;
        SkuCode = skuCode.Trim().ToUpperInvariant();
        Description = description.Trim();
        Quantity = decimal.Round(quantity, 2);
        UnitPrice = decimal.Round(unitPrice, 2);
    }
}

public sealed class OperationalOrder : Entity
{
    private readonly List<OperationalOrderLine> _lines = [];

    public string OrderNumber { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Description { get; private set; } = string.Empty;
    public Guid DepartmentId { get; private set; }
    public Department? Department { get; private set; }
    public Guid RequestedByUserId { get; private set; }
    public ApplicationUser? RequestedByUser { get; private set; }
    public Guid? ApprovedByUserId { get; private set; }
    public OrderCategory Category { get; private set; }
    public OrderPriority Priority { get; private set; }
    public OrderStatus Status { get; private set; } = OrderStatus.Draft;
    public decimal EstimatedAmount { get; private set; }
    public decimal? ActualAmount { get; private set; }
    public string Currency { get; private set; } = "USD";
    public DateTime DueDateUtc { get; private set; }
    public DateTime? SubmittedAtUtc { get; private set; }
    public DateTime? ApprovedAtUtc { get; private set; }
    public DateTime? CompletedAtUtc { get; private set; }
    public string? RejectionReason { get; private set; }
    public WebhookProvider? ExternalProvider { get; private set; }
    public string? ExternalTaskId { get; private set; }
    public int FiscalYear { get; private set; }
    public int FiscalMonth { get; private set; }
    public byte[] RowVersion { get; private set; } = [];

    public IReadOnlyCollection<OperationalOrderLine> Lines => _lines.AsReadOnly();

    private OperationalOrder() { }

    public OperationalOrder(
        string orderNumber,
        string title,
        string description,
        Guid departmentId,
        Guid requestedByUserId,
        OrderCategory category,
        OrderPriority priority,
        DateTime dueDateUtc,
        decimal estimatedAmount,
        string currency = "USD",
        DateTime? createdAtUtc = null,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(orderNumber))
        {
            throw new BusinessRuleValidationException("order.invalid_number", "Order number is required.");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new BusinessRuleValidationException("order.invalid_title", "Order title is required.");
        }

        if (estimatedAmount <= 0)
        {
            throw new BusinessRuleValidationException("order.invalid_amount", "Estimated amount must be greater than zero.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        var timestamp = createdAtUtc ?? DateTime.UtcNow;
        CreatedAtUtc = timestamp;
        OrderNumber = orderNumber.Trim().ToUpperInvariant();
        Title = title.Trim();
        Description = description.Trim();
        DepartmentId = departmentId;
        RequestedByUserId = requestedByUserId;
        Category = category;
        Priority = priority;
        Status = OrderStatus.Draft;
        EstimatedAmount = decimal.Round(estimatedAmount, 2);
        Currency = string.IsNullOrWhiteSpace(currency) ? "USD" : currency.Trim().ToUpperInvariant();
        DueDateUtc = DateTime.SpecifyKind(dueDateUtc, DateTimeKind.Utc);
        FiscalYear = timestamp.Year;
        FiscalMonth = timestamp.Month;
    }

    public void AddLine(string skuCode, string description, decimal quantity, decimal unitPrice)
    {
        if (Status != OrderStatus.Draft)
        {
            throw new ConflictException("order.immutable_lines", "Order lines can only be modified while the order is in Draft status.");
        }

        var line = new OperationalOrderLine(Id, skuCode, description, quantity, unitPrice);
        _lines.Add(line);
        RecalculateEstimatedAmountFromLines();
        Touch();
    }

    public void ReplaceLines(IEnumerable<(string SkuCode, string Description, decimal Quantity, decimal UnitPrice)> items)
    {
        if (Status != OrderStatus.Draft)
        {
            throw new ConflictException("order.immutable_lines", "Order lines can only be modified while the order is in Draft status.");
        }

        _lines.Clear();
        foreach (var item in items)
        {
            _lines.Add(new OperationalOrderLine(Id, item.SkuCode, item.Description, item.Quantity, item.UnitPrice));
        }

        if (_lines.Count > 0)
        {
            RecalculateEstimatedAmountFromLines();
        }

        Touch();
    }

    public void UpdateDraft(string title, string description, OrderCategory category, OrderPriority priority, DateTime dueDateUtc, decimal? estimatedAmountOverride = null)
    {
        if (Status != OrderStatus.Draft)
        {
            throw new ConflictException("order.not_editable", $"Order '{OrderNumber}' cannot be edited in '{Status}' status.");
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            throw new BusinessRuleValidationException("order.invalid_title", "Order title is required.");
        }

        Title = title.Trim();
        Description = description.Trim();
        Category = category;
        Priority = priority;
        DueDateUtc = DateTime.SpecifyKind(dueDateUtc, DateTimeKind.Utc);

        if (_lines.Count == 0 && estimatedAmountOverride.HasValue)
        {
            if (estimatedAmountOverride.Value <= 0)
            {
                throw new BusinessRuleValidationException("order.invalid_amount", "Estimated amount must be greater than zero.");
            }

            EstimatedAmount = decimal.Round(estimatedAmountOverride.Value, 2);
        }

        Touch();
    }

    public void SubmitForApproval(DateTime? utcNow = null)
    {
        if (Status != OrderStatus.Draft)
        {
            throw new ConflictException("order.invalid_transition", $"Cannot submit order '{OrderNumber}' from '{Status}' status.");
        }

        Status = OrderStatus.PendingApproval;
        SubmittedAtUtc = utcNow ?? DateTime.UtcNow;
        Touch(SubmittedAtUtc);
    }

    public void Approve(Guid approverUserId, DateTime? utcNow = null)
    {
        if (Status != OrderStatus.PendingApproval)
        {
            throw new ConflictException("order.invalid_transition", $"Only PendingApproval orders can be approved. Current status: '{Status}'.");
        }

        Status = OrderStatus.Approved;
        ApprovedByUserId = approverUserId;
        ApprovedAtUtc = utcNow ?? DateTime.UtcNow;
        RejectionReason = null;
        Touch(ApprovedAtUtc);
    }

    public void Reject(string reason, DateTime? utcNow = null)
    {
        if (Status != OrderStatus.PendingApproval)
        {
            throw new ConflictException("order.invalid_transition", $"Only PendingApproval orders can be rejected. Current status: '{Status}'.");
        }

        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new BusinessRuleValidationException("order.rejection_reason_required", "A rejection reason must be provided.");
        }

        Status = OrderStatus.Rejected;
        RejectionReason = reason.Trim();
        Touch(utcNow);
    }

    public void StartExecution(DateTime? utcNow = null)
    {
        if (Status != OrderStatus.Approved)
        {
            throw new ConflictException("order.invalid_transition", $"Only Approved orders can start execution. Current status: '{Status}'.");
        }

        Status = OrderStatus.InProgress;
        Touch(utcNow);
    }

    public void Complete(decimal actualAmount, DateTime? utcNow = null)
    {
        if (Status is not (OrderStatus.Approved or OrderStatus.InProgress))
        {
            throw new ConflictException("order.invalid_transition", $"Only Approved or InProgress orders can be completed. Current status: '{Status}'.");
        }

        if (actualAmount < 0)
        {
            throw new BusinessRuleValidationException("order.negative_actual_amount", "Actual settled amount cannot be negative.");
        }

        Status = OrderStatus.Completed;
        ActualAmount = decimal.Round(actualAmount, 2);
        CompletedAtUtc = utcNow ?? DateTime.UtcNow;
        Touch(CompletedAtUtc);
    }

    public void Cancel(string reason, DateTime? utcNow = null)
    {
        if (Status is OrderStatus.Completed or OrderStatus.Cancelled)
        {
            throw new ConflictException("order.invalid_transition", $"Cannot cancel an order in '{Status}' status.");
        }

        Status = OrderStatus.Cancelled;
        RejectionReason = string.IsNullOrWhiteSpace(reason) ? "Cancelled by operator." : reason.Trim();
        Touch(utcNow);
    }

    public void AttachExternalTask(WebhookProvider provider, string externalTaskId)
    {
        if (string.IsNullOrWhiteSpace(externalTaskId))
        {
            return;
        }

        ExternalProvider = provider;
        ExternalTaskId = externalTaskId.Trim();
        Touch();
    }

    public bool IsOverdue(DateTime utcNow) =>
        Status is OrderStatus.PendingApproval or OrderStatus.Approved or OrderStatus.InProgress
        && DueDateUtc < utcNow;

    private void RecalculateEstimatedAmountFromLines()
    {
        var total = _lines.Sum(l => l.LineTotal);
        if (total > 0)
        {
            EstimatedAmount = decimal.Round(total, 2);
        }
    }
}
