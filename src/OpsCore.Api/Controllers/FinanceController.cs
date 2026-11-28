using OpsCore.Api.Extensions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/finance")]
[Authorize]
[Produces("application/json")]
public sealed class FinanceController(IFinanceService financeService) : ControllerBase
{
    [HttpGet("departments")]
    [ProducesResponseType(typeof(IReadOnlyList<DepartmentSummaryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<DepartmentSummaryDto>>> GetDepartments(CancellationToken cancellationToken)
    {
        var departments = await financeService.GetDepartmentsAsync(cancellationToken);
        return Ok(departments);
    }

    [HttpPost("departments/allocations")]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(DepartmentSummaryDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<DepartmentSummaryDto>> AllocateBudget(
        [FromBody] AllocateBudgetRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await financeService.AllocateBudgetAsync(request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(updated);
    }

    [HttpGet("ledger")]
    [ProducesResponseType(typeof(PagedResult<FinancialLedgerEntryDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<FinancialLedgerEntryDto>>> GetLedger(
        [FromQuery] LedgerFilterQuery query,
        CancellationToken cancellationToken)
    {
        var ledger = await financeService.GetLedgerAsync(query, cancellationToken);
        return Ok(ledger);
    }

    [HttpGet("ledger/export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportLedgerCsv([FromQuery] LedgerFilterQuery query, CancellationToken cancellationToken)
    {
        var bytes = await financeService.ExportLedgerCsvAsync(query, cancellationToken);
        var filename = $"opscore-financial-ledger-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv";
        return File(bytes, "text/csv; charset=utf-8", filename);
    }
}
