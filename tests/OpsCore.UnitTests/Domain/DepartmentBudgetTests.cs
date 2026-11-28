using OpsCore.Domain.Entities;
using OpsCore.Domain.Exceptions;
using FluentAssertions;
using Xunit;

namespace OpsCore.UnitTests.Domain;

public sealed class DepartmentBudgetTests
{
    [Fact]
    public void ReserveFunds_WithinAvailableBudget_UpdatesReservedAndAvailableBalances()
    {
        var dept = new Department("ENG-01", "Platform Engineering", "CC-300", 500_000m);

        dept.ReserveFunds(125_000m);

        dept.ReservedAmount.Should().Be(125_000m);
        dept.SpentAmount.Should().Be(0m);
        dept.AvailableBudget.Should().Be(375_000m);
        dept.UtilizationPercentage.Should().Be(25.00m);
    }

    [Fact]
    public void ReserveFunds_ExceedingAvailableBudget_ThrowsBusinessRuleValidationException()
    {
        var dept = new Department("OPS-01", "Operations", "CC-100", 100_000m);
        dept.ReserveFunds(80_000m);

        var act = () => dept.ReserveFunds(25_000m);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "budget.insufficient_funds" && ex.StatusCode == 422);
    }

    [Fact]
    public void SettleExpense_UnderBudget_ReturnsPositiveVarianceAndReleasesUnusedFunds()
    {
        var dept = new Department("FIN-01", "Finance", "CC-200", 200_000m);
        dept.ReserveFunds(50_000m);

        var variance = dept.SettleExpense(reservedAmountToRelease: 50_000m, actualExpense: 42_500m);

        variance.Should().Be(7_500m);
        dept.ReservedAmount.Should().Be(0m);
        dept.SpentAmount.Should().Be(42_500m);
        dept.AvailableBudget.Should().Be(157_500m);
    }

    [Fact]
    public void SettleExpense_ExceedingAnnualLimit_ThrowsBusinessRuleValidationException()
    {
        var dept = new Department("LOG-01", "Logistics", "CC-400", 100_000m);
        dept.ReserveFunds(90_000m);

        var act = () => dept.SettleExpense(reservedAmountToRelease: 90_000m, actualExpense: 110_000m);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "budget.exceeds_annual_limit");
    }

    [Fact]
    public void ReleaseReservation_GreaterThanReserved_ThrowsConflictException()
    {
        var dept = new Department("OPS-02", "Ops", "CC-102", 50_000m);
        dept.ReserveFunds(10_000m);

        var act = () => dept.ReleaseReservation(15_000m);

        act.Should().Throw<ConflictException>()
            .Where(ex => ex.ErrorCode == "budget.reservation_underflow");
    }
}
