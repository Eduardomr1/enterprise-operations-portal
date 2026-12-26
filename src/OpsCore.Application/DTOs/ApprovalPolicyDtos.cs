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
    DateTime CreatedAtUtc,
    string? DelegateApproverEmail = null,
    DateTime? DelegationStartsAtUtc = null,
    DateTime? DelegationEndsAtUtc = null,
    string? DelegationReason = null);

public sealed record CreateApprovalPolicyRequest(
    string DepartmentCode,
    decimal MinAmount,
    decimal MaxAmount,
    string RequiredApproverRole,
    int SlaHours,
    bool RequiresExecutiveSignOff);

public sealed record ConfigureApprovalDelegationRequest(
    string DelegateApproverEmail,
    DateTime StartsAtUtc,
    DateTime EndsAtUtc,
    string Reason);

public sealed record EvaluateApprovalRequest(
    string DepartmentCode,
    decimal Amount,
    string? RequesterEmail = null);

public sealed record ApprovalEvaluationResult(
    decimal Amount,
    string DepartmentCode,
    Guid? MatchedPolicyId,
    string RequiredApproverRole,
    bool RequiresExecutiveSignOff,
    int SlaHours,
    DateTime EscalationDeadlineUtc,
    string PolicyStatus,
    bool IsDelegated = false,
    string? EffectiveApproverEmail = null,
    bool SeparationOfDutiesViolation = false,
    string? RoutingNotes = null);
