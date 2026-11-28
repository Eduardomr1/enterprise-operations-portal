using OpsCore.Api.Extensions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/orders")]
[Authorize]
[Produces("application/json")]
public sealed class OrdersController(IOperationalOrderService orderService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<OperationalOrderSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<OperationalOrderSummaryDto>>> GetOrders(
        [FromQuery] OrderFilterQuery query,
        CancellationToken cancellationToken)
    {
        var result = await orderService.GetPagedAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<OperationalOrderDetailDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var result = await orderService.GetByIdAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpPost]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<OperationalOrderDetailDto>> Create(
        [FromBody] CreateOrderRequest request,
        CancellationToken cancellationToken)
    {
        var userId = User.GetRequiredUserId();
        var created = await orderService.CreateAsync(request, userId, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<OperationalOrderDetailDto>> UpdateDraft(
        Guid id,
        [FromBody] UpdateOrderRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await orderService.UpdateDraftAsync(id, request, cancellationToken);
        return Ok(updated);
    }

    [HttpPost("{id:guid}/submit")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOrderDetailDto>> Submit(Guid id, CancellationToken cancellationToken)
    {
        var result = await orderService.SubmitAsync(id, cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:guid}/approve")]
    [Authorize(Policy = "CanApproveOrders")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<OperationalOrderDetailDto>> Approve(Guid id, CancellationToken cancellationToken)
    {
        var result = await orderService.ApproveAsync(id, User.GetRequiredUserId(), User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:guid}/reject")]
    [Authorize(Policy = "CanApproveOrders")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOrderDetailDto>> Reject(
        Guid id,
        [FromBody] RejectOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await orderService.RejectAsync(id, request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:guid}/start")]
    [Authorize(Policy = "CanApproveOrders")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOrderDetailDto>> StartExecution(Guid id, CancellationToken cancellationToken)
    {
        var result = await orderService.StartExecutionAsync(id, User.GetDisplayName(), cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:guid}/complete")]
    [Authorize(Policy = "CanApproveOrders")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOrderDetailDto>> Complete(
        Guid id,
        [FromBody] CompleteOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await orderService.CompleteAsync(id, request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(result);
    }

    [HttpPost("{id:guid}/cancel")]
    [Authorize(Policy = "CanApproveOrders")]
    [ProducesResponseType(typeof(OperationalOrderDetailDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<OperationalOrderDetailDto>> Cancel(
        Guid id,
        [FromBody] CancelOrderRequest request,
        CancellationToken cancellationToken)
    {
        var result = await orderService.CancelAsync(id, request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(result);
    }

    [HttpGet("export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCsv([FromQuery] OrderFilterQuery query, CancellationToken cancellationToken)
    {
        var bytes = await orderService.ExportCsvAsync(query, cancellationToken);
        var filename = $"opscore-operational-orders-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv";
        return File(bytes, "text/csv; charset=utf-8", filename);
    }
}
