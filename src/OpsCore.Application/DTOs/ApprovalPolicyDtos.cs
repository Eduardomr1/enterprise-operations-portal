namespace OpsCore.Application.DTOs;

public sealed record ApprovalPolicyDto(
    Guid Id,
    string DepartmentCode,
    decimal MinAmount,
    decimal MaxAmount,
    string RequiredApproverRole,
    int SlaHours,
    bool RequiresExecutiveSignOff,
    bool IsActive,
    DateTime CreatedAtUtc);

public sealed record CreateApprovalPolicyRequest(
    string DepartmentCode,
    decimal MinAmount,
    decimal MaxAmount,
    string RequiredApproverRole,
    int SlaHours,
    bool RequiresExecutiveSignOff);

public sealed record EvaluateApprovalRequest(
    string DepartmentCode,
    decimal Amount);

public sealed record ApprovalEvaluationResult(
    decimal Amount,
    string DepartmentCode,
    Guid? MatchedPolicyId,
    string RequiredApproverRole,
    bool RequiresExecutiveSignOff,
    int SlaHours,
    DateTime EscalationDeadlineUtc,
    string PolicyStatus);
