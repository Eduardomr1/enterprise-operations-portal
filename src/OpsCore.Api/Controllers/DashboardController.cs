using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/dashboard")]
[Authorize]
[Produces("application/json")]
public sealed class DashboardController(IDashboardReadService dashboardReadService) : ControllerBase
{
    [HttpGet("executive")]
    [ProducesResponseType(typeof(ExecutiveDashboardDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<ExecutiveDashboardDto>> GetExecutiveDashboard(
        [FromQuery] DashboardFilterRequest filter,
        CancellationToken cancellationToken)
    {
        var dashboard = await dashboardReadService.GetExecutiveDashboardAsync(filter, cancellationToken);
        return Ok(dashboard);
    }
}
