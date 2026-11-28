using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/audit")]
[Authorize]
[Produces("application/json")]
public sealed class AuditController(IAuditService auditService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<AuditEventDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<AuditEventDto>>> GetAuditEvents(
        [FromQuery] AuditFilterQuery query,
        CancellationToken cancellationToken)
    {
        var result = await auditService.GetPagedAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] AuditFilterQuery query,
        CancellationToken cancellationToken)
    {
        var bytes = await auditService.ExportCsvAsync(query, cancellationToken);
        var filename = $"opscore-audit-trail-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv";
        return File(bytes, "text/csv; charset=utf-8", filename);
    }
}
