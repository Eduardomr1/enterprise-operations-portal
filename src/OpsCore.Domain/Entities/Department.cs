using OpsCore.Domain.Common;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class Department : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public string CostCenterCode { get; private set; } = string.Empty;
    public decimal AnnualBudget { get; private set; }
    public decimal ReservedAmount { get; private set; }
    public decimal SpentAmount { get; private set; }
    public bool IsActive { get; private set; } = true;
    public byte[] RowVersion { get; private set; } = [];

    public decimal AvailableBudget => AnnualBudget - ReservedAmount - SpentAmount;

    public decimal UtilizationPercentage =>
        AnnualBudget <= 0 ? 0m : Math.Round((ReservedAmount + SpentAmount) / AnnualBudget * 100m, 2);

    private Department() { }

    public Department(
        string code,
        string name,
        string costCenterCode,
        decimal annualBudget,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            throw new BusinessRuleValidationException("department.invalid_code", "Department code is required.");
        }

        if (string.IsNullOrWhiteSpace(name))
        {
            throw new BusinessRuleValidationException("department.invalid_name", "Department name is required.");
        }

        if (string.IsNullOrWhiteSpace(costCenterCode))
        {
            throw new BusinessRuleValidationException("department.invalid_cost_center", "Cost center code is required.");
        }

        if (annualBudget < 0)
        {
            throw new BusinessRuleValidationException("department.negative_budget", "Annual budget cannot be negative.");
        }

        if (id.HasValue)
        {
            Id = id.Value;
        }

        Code = code.Trim().ToUpperInvariant();
        Name = name.Trim();
        CostCenterCode = costCenterCode.Trim().ToUpperInvariant();
        AnnualBudget = decimal.Round(annualBudget, 2);
        IsActive = true;
    }

    public void AllocateBudget(decimal additionalAmount)
    {
        if (additionalAmount <= 0)
        {
            throw new BusinessRuleValidationException("budget.invalid_allocation", "Budget allocation amount must be strictly positive.");
        }

        AnnualBudget = decimal.Round(AnnualBudget + additionalAmount, 2);
        Touch();
    }

    public void ReserveFunds(decimal amount)
    {
        if (!IsActive)
        {
            throw new BusinessRuleValidationException("department.inactive", $"Department '{Code}' is inactive.");
        }

        if (amount <= 0)
        {
            throw new BusinessRuleValidationException("budget.invalid_reservation", "Reservation amount must be greater than zero.");
        }

        if (amount > AvailableBudget)
        {
            throw new BusinessRuleValidationException(
                "budget.insufficient_funds",
                $"Insufficient budget in department '{Code}'. Available: {AvailableBudget:F2}, Requested: {amount:F2}.");
        }

        ReservedAmount = decimal.Round(ReservedAmount + amount, 2);
        Touch();
    }

    public void ReleaseReservation(decimal amount)
    {
        if (amount <= 0)
        {
            throw new BusinessRuleValidationException("budget.invalid_release", "Release amount must be greater than zero.");
        }

        if (amount > ReservedAmount)
        {
            throw new ConflictException(
                "budget.reservation_underflow",
                $"Cannot release {amount:F2}; only {ReservedAmount:F2} is currently reserved in department '{Code}'.");
        }

        ReservedAmount = decimal.Round(ReservedAmount - amount, 2);
        Touch();
    }

    public decimal SettleExpense(decimal reservedAmountToRelease, decimal actualExpense)
    {
        if (reservedAmountToRelease < 0 || actualExpense < 0)
        {
            throw new BusinessRuleValidationException("budget.negative_settlement", "Settlement amounts cannot be negative.");
        }

        if (reservedAmountToRelease > ReservedAmount)
        {
            throw new ConflictException(
                "budget.reservation_mismatch",
                $"Reserved balance mismatch in department '{Code}'. Reserved: {ReservedAmount:F2}, Expected: {reservedAmountToRelease:F2}.");
        }

        var projectedReserved = decimal.Round(ReservedAmount - reservedAmountToRelease, 2);
        var projectedSpent = decimal.Round(SpentAmount + actualExpense, 2);

        if (projectedReserved + projectedSpent > AnnualBudget)
        {
            throw new BusinessRuleValidationException(
                "budget.exceeds_annual_limit",
                $"Actual expense {actualExpense:F2} exceeds remaining department budget ({AnnualBudget - projectedReserved - SpentAmount:F2}).");
        }

        ReservedAmount = projectedReserved;
        SpentAmount = projectedSpent;
        Touch();

        return decimal.Round(reservedAmountToRelease - actualExpense, 2);
    }

    public void SeedBalances(decimal reservedAmount, decimal spentAmount)
    {
        if (reservedAmount < 0 || spentAmount < 0 || reservedAmount + spentAmount > AnnualBudget)
        {
            throw new BusinessRuleValidationException("budget.invalid_seed_balances", "Seed balances violate department budget invariants.");
        }

        ReservedAmount = decimal.Round(reservedAmount, 2);
        SpentAmount = decimal.Round(spentAmount, 2);
    }
}
