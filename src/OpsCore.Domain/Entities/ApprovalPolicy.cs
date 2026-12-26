using OpsCore.Domain.Common;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class ApprovalPolicy : Entity
{
    public string DepartmentCode { get; private set; } = string.Empty;
    public decimal MinAmount { get; private set; }
    public decimal MaxAmount { get; private set; }
    public string RequiredApproverRole { get; private set; } = string.Empty;
    public int SlaHours { get; private set; }
    public bool RequiresExecutiveSignOff { get; private set; }
    public bool IsActive { get; private set; } = true;
    public string? DelegateApproverEmail { get; private set; }
    public DateTime? DelegationStartsAtUtc { get; private set; }
    public DateTime? DelegationEndsAtUtc { get; private set; }
    public string? DelegationReason { get; private set; }

    private ApprovalPolicy() { }

    public ApprovalPolicy(
        string departmentCode,
        decimal minAmount,
        decimal maxAmount,
        string requiredApproverRole,
        int slaHours,
        bool requiresExecutiveSignOff,
        bool isActive = true,
        Guid? id = null,
        DateTime? createdAtUtc = null)
    {
        if (string.IsNullOrWhiteSpace(departmentCode) || departmentCode.Trim().Length > 20)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_department_code",
                "Department code is required and must be at most 20 characters.");
        }

        if (minAmount < 0m)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_min_amount",
                "Minimum amount cannot be negative.");
        }

        if (maxAmount <= minAmount)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_amount_range",
                "Maximum amount must be strictly greater than minimum amount.");
        }

        if (string.IsNullOrWhiteSpace(requiredApproverRole) || requiredApproverRole.Trim().Length > 60)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_approver_role",
                "Required approver role is required and must be at most 60 characters.");
        }

        if (slaHours <= 0)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_sla_hours",
                "SLA hours must be greater than zero.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        if (createdAtUtc.HasValue)
        {
            CreatedAtUtc = createdAtUtc.Value;
        }

        DepartmentCode = departmentCode.Trim().ToUpperInvariant();
        MinAmount = decimal.Round(minAmount, 2);
        MaxAmount = decimal.Round(maxAmount, 2);
        RequiredApproverRole = requiredApproverRole.Trim();
        SlaHours = slaHours;
        RequiresExecutiveSignOff = requiresExecutiveSignOff;
        IsActive = isActive;
    }

    public bool MatchesAmount(decimal amount) =>
        IsActive && amount >= MinAmount && amount <= MaxAmount;

    public bool OverlapsWith(decimal minAmount, decimal maxAmount) =>
        IsActive && MinAmount <= maxAmount && minAmount <= MaxAmount;

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
        Touch();
    }

    public void ConfigureDelegation(
        string delegateApproverEmail,
        DateTime startsAtUtc,
        DateTime endsAtUtc,
        string reason)
    {
        if (string.IsNullOrWhiteSpace(delegateApproverEmail))
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_delegate_email",
                "Delegate approver email is required.");
        }

        var normalizedEmail = delegateApproverEmail.Trim().ToLowerInvariant();
        var atIndex = normalizedEmail.IndexOf('@');
        if (normalizedEmail.Length > 256 || atIndex <= 0 || atIndex == normalizedEmail.Length - 1 || !normalizedEmail[(atIndex + 1)..].Contains('.'))
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_delegate_email",
                "Delegate approver email must be a valid email address.");
        }

        var startUtc = DateTime.SpecifyKind(startsAtUtc, DateTimeKind.Utc);
        var endUtc = DateTime.SpecifyKind(endsAtUtc, DateTimeKind.Utc);
        if (endUtc <= startUtc)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_delegation_window",
                "Delegation end time must be strictly greater than start time.");
        }

        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length > 300)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_delegation_reason",
                "Delegation reason is required and must be at most 300 characters.");
        }

        DelegateApproverEmail = normalizedEmail;
        DelegationStartsAtUtc = startUtc;
        DelegationEndsAtUtc = endUtc;
        DelegationReason = reason.Trim();
        Touch();
    }

    public void ClearDelegation()
    {
        DelegateApproverEmail = null;
        DelegationStartsAtUtc = null;
        DelegationEndsAtUtc = null;
        DelegationReason = null;
        Touch();
    }

    public bool HasActiveDelegation(DateTime utcNow) =>
        IsActive
        && !string.IsNullOrWhiteSpace(DelegateApproverEmail)
        && DelegationStartsAtUtc.HasValue
        && DelegationEndsAtUtc.HasValue
        && utcNow >= DelegationStartsAtUtc.Value
        && utcNow <= DelegationEndsAtUtc.Value;

    public bool ViolatesSeparationOfDuties(string? requesterEmail, DateTime utcNow) =>
        HasActiveDelegation(utcNow)
        && !string.IsNullOrWhiteSpace(requesterEmail)
        && string.Equals(DelegateApproverEmail, requesterEmail.Trim(), StringComparison.OrdinalIgnoreCase);
}
