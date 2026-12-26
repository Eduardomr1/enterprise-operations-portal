using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OpsCore.Api.Extensions;
using OpsCore.Api.Observability;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;

namespace OpsCore.Api.Controllers;

[ApiController]
[Route("api/v1/approval-policies")]
[Authorize]
[Produces("application/json")]
public sealed class ApprovalPoliciesController(
    IApprovalPolicyService approvalPolicyService,
    OpsCoreMetrics metrics) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType(typeof(IReadOnlyList<ApprovalPolicyDto>), StatusCodes.Status200OK)]
    public async Task<ActionResult<IReadOnlyList<ApprovalPolicyDto>>> GetAll(
        [FromQuery] string? departmentCode = null,
        CancellationToken cancellationToken = default)
    {
        var policies = await approvalPolicyService.GetAllAsync(departmentCode, cancellationToken);
        return Ok(policies);
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(ApprovalPolicyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalPolicyDto>> GetById(Guid id, CancellationToken cancellationToken = default)
    {
        var policy = await approvalPolicyService.GetByIdAsync(id, cancellationToken);
        return Ok(policy);
    }

    [HttpPost]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(ApprovalPolicyDto), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status409Conflict)]
    public async Task<ActionResult<ApprovalPolicyDto>> Create(
        [FromBody] CreateApprovalPolicyRequest request,
        CancellationToken cancellationToken = default)
    {
        var created = await approvalPolicyService.CreateAsync(
            request,
            User.GetDisplayName(),
            User.GetEmail(),
            cancellationToken);

        return CreatedAtAction(nameof(GetById), new { id = created.Id }, created);
    }

    [HttpPut("{id:guid}/delegation")]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(ApprovalPolicyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalPolicyDto>> ConfigureDelegation(
        Guid id,
        [FromBody] ConfigureApprovalDelegationRequest request,
        CancellationToken cancellationToken = default)
    {
        var updated = await approvalPolicyService.ConfigureDelegationAsync(
            id,
            request,
            User.GetDisplayName(),
            User.GetEmail(),
            cancellationToken);

        return Ok(updated);
    }

    [HttpDelete("{id:guid}/delegation")]
    [Authorize(Policy = "CanManageFinance")]
    [ProducesResponseType(typeof(ApprovalPolicyDto), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ProblemDetails), StatusCodes.Status404NotFound)]
    public async Task<ActionResult<ApprovalPolicyDto>> ClearDelegation(
        Guid id,
        CancellationToken cancellationToken = default)
    {
        var updated = await approvalPolicyService.ClearDelegationAsync(
            id,
            User.GetDisplayName(),
            User.GetEmail(),
            cancellationToken);

        return Ok(updated);
    }

    [HttpPost("evaluate")]
    [ProducesResponseType(typeof(ApprovalEvaluationResult), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ValidationProblemDetails), StatusCodes.Status400BadRequest)]
    public async Task<ActionResult<ApprovalEvaluationResult>> Evaluate(
        [FromBody] EvaluateApprovalRequest request,
        CancellationToken cancellationToken = default)
    {
        var result = await approvalPolicyService.EvaluateAsync(request, cancellationToken: cancellationToken);
        metrics.RecordApprovalEvaluation(result.DepartmentCode, result.RequiresExecutiveSignOff);
        metrics.RecordApprovalRouted(result.DepartmentCode, result.PolicyStatus, result.IsDelegated, result.SeparationOfDutiesViolation);
        return Ok(result);
    }
}
