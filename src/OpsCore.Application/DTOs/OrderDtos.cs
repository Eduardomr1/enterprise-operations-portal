using OpsCore.Domain.Enums;

namespace OpsCore.Application.DTOs;

public sealed record OrderLineInputDto(
    string SkuCode,
    string Description,
    decimal Quantity,
    decimal UnitPrice);

public sealed record CreateOrderRequest(
    string Title,
    string Description,
    Guid DepartmentId,
    OrderCategory Category,
    OrderPriority Priority,
    DateTime DueDateUtc,
    decimal? EstimatedAmount,
    string Currency = "USD",
    IReadOnlyList<OrderLineInputDto>? Lines = null,
    bool SubmitImmediately = false);

public sealed record UpdateOrderRequest(
    string Title,
    string Description,
    OrderCategory Category,
    OrderPriority Priority,
    DateTime DueDateUtc,
    decimal? EstimatedAmount,
    IReadOnlyList<OrderLineInputDto>? Lines = null);

public sealed record RejectOrderRequest(string Reason);

public sealed record CompleteOrderRequest(decimal ActualAmount);

public sealed record CancelOrderRequest(string Reason);

public sealed class OrderFilterQuery
{
    public string? Search { get; set; }
    public Guid? DepartmentId { get; set; }
    public OrderStatus? Status { get; set; }
    public OrderPriority? Priority { get; set; }
    public OrderCategory? Category { get; set; }
    public decimal? MinAmount { get; set; }
    public decimal? MaxAmount { get; set; }
    public DateTime? CreatedFromUtc { get; set; }
    public DateTime? CreatedToUtc { get; set; }
    public bool? OnlyOverdue { get; set; }
    public string SortBy { get; set; } = "createdAt";
    public bool SortDesc { get; set; } = true;
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed record OrderLineDto(
    Guid Id,
    string SkuCode,
    string Description,
    decimal Quantity,
    decimal UnitPrice,
    decimal LineTotal);

public sealed record OperationalOrderSummaryDto(
    Guid Id,
    string OrderNumber,
    string Title,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    string Category,
    string Priority,
    string Status,
    decimal EstimatedAmount,
    decimal? ActualAmount,
    string Currency,
    DateTime DueDateUtc,
    bool IsOverdue,
    string? ExternalProvider,
    string? ExternalTaskId,
    DateTime CreatedAtUtc);

public sealed record OperationalOrderDetailDto(
    Guid Id,
    string OrderNumber,
    string Title,
    string Description,
    Guid DepartmentId,
    string DepartmentCode,
    string DepartmentName,
    Guid RequestedByUserId,
    string RequestedByName,
    Guid? ApprovedByUserId,
    string Category,
    string Priority,
    string Status,
    decimal EstimatedAmount,
    decimal? ActualAmount,
    string Currency,
    DateTime DueDateUtc,
    bool IsOverdue,
    DateTime? SubmittedAtUtc,
    DateTime? ApprovedAtUtc,
    DateTime? CompletedAtUtc,
    string? RejectionReason,
    string? ExternalProvider,
    string? ExternalTaskId,
    int FiscalYear,
    int FiscalMonth,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc,
    IReadOnlyList<OrderLineDto> Lines,
    WebhookDispatchSummaryDto? LastWebhookDispatch = null);
