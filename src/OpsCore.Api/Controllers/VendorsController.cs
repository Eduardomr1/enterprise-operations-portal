using OpsCore.Api.Extensions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/vendors")]
[Authorize]
[Produces("application/json")]
public sealed class VendorsController(IVendorService vendorService) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(PagedResult<VendorDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<PagedResult<VendorDto>>> GetVendors(
        [FromQuery] VendorFilterQuery query,
        CancellationToken cancellationToken)
    {
        var result = await vendorService.GetPagedAsync(query, cancellationToken);
        return Ok(result);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(VendorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<VendorDto>> GetById(Guid id, CancellationToken cancellationToken)
    {
        var vendor = await vendorService.GetByIdAsync(id, cancellationToken);
        return Ok(vendor);
    }

    [HttpPost]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(VendorDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<VendorDto>> Create(
        [FromBody] CreateVendorRequest request,
        CancellationToken cancellationToken)
    {
        var created = await vendorService.CreateAsync(request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}")]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(VendorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<VendorDto>> Update(
        Guid id,
        [FromBody] UpdateVendorRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await vendorService.UpdateAsync(id, request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(updated);
    }

    [HttpPost("{id:guid}/spend")]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(VendorDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status422UnprocessableEntity)]
    public async Task<ActionResult<VendorDto>> RecordSpend(
        Guid id,
        [FromBody] RecordVendorSpendRequest request,
        CancellationToken cancellationToken)
    {
        var updated = await vendorService.RecordCommittedSpendAsync(id, request, User.GetDisplayName(), User.GetEmail(), cancellationToken);
        return Ok(updated);
    }

    [HttpGet("export/csv")]
    [Produces("text/csv")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    public async Task<IActionResult> ExportCsv(
        [FromQuery] VendorFilterQuery query,
        CancellationToken cancellationToken)
    {
        var bytes = await vendorService.ExportCsvAsync(query, cancellationToken);
        var filename = $"opscore-vendors-{DateTime.UtcNow:yyyyMMdd-HHmm}.csv";
        return File(bytes, "text/csv; charset=utf-8", filename);
    }
}
