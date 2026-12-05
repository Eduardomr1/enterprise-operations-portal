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
}
