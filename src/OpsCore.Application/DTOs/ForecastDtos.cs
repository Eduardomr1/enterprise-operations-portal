namespace OpsCore.Application.DTOs;

public sealed record DepartmentForecastDto(
    Guid DepartmentId,
    string Code,
    string Name,
    string CostCenterCode,
    decimal AnnualBudget,
    decimal SpentAmount,
    decimal ReservedAmount,
    decimal YtdConsumedAmount,
    decimal AvailableBudget,
    decimal MonthlyBurnRate,
    decimal ProjectedYearEndSpend,
    decimal ProjectedVariance,
    decimal ProjectedUtilizationPct,
    decimal? RunwayMonthsRemaining,
    string RiskLevel);

public sealed record PortfolioForecastReportDto(
    int FiscalYear,
    int ElapsedMonths,
    int RemainingMonths,
    decimal TotalAnnualBudget,
    decimal TotalYtdConsumed,
    decimal TotalProjectedYearEndSpend,
    decimal TotalProjectedVariance,
    decimal PortfolioProjectedUtilizationPct,
    int OverrunDepartmentCount,
    int WatchDepartmentCount,
    int HealthyDepartmentCount,
    IReadOnlyList<DepartmentForecastDto> Departments);
