using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/forecast")]
[Authorize]
[Produces("application/json")]
public sealed class ForecastController(IForecastService forecastService) : ControllerBase
{
    [HttpGet("portfolio")]
    [ProducesResponseType(typeof(PortfolioForecastReportDto), StatusCodes.Status200OK)]
    public async Task<ActionResult<PortfolioForecastReportDto>> GetPortfolioForecast(
        [FromQuery] int? fiscalYear = null,
        [FromQuery] int? elapsedMonths = null,
        CancellationToken cancellationToken = default)
    {
        var report = await forecastService.GetPortfolioForecastAsync(fiscalYear, elapsedMonths, cancellationToken);
        return Ok(report);
    }

    [HttpGet("export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportForecastCsv(
        [FromQuery] int? fiscalYear = null,
        [FromQuery] int? elapsedMonths = null,
        CancellationToken cancellationToken = default)
    {
        var bytes = await forecastService.ExportForecastCsvAsync(fiscalYear, elapsedMonths, cancellationToken);
        var filename = $"opscore-budget-forecast-{fiscalYear ?? DateTime.UtcNow.Year}.csv";
        return File(bytes, "text/csv; charset=utf-8", filename);
    }
}
