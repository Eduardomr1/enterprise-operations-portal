using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;

namespace OpsCore.Application.Services;

public interface IForecastService
{
    Task<PortfolioForecastReportDto> GetPortfolioForecastAsync(int? fiscalYear = null, int? elapsedMonths = null, CancellationToken cancellationToken = default);
    Task<byte[]> ExportForecastCsvAsync(int? fiscalYear = null, int? elapsedMonths = null, CancellationToken cancellationToken = default);
}

public static class BudgetForecastCalculator
{
    public static DepartmentForecastDto ComputeDepartmentForecast(Department department, int elapsedMonths)
    {
        var clampedElapsed = Math.Clamp(elapsedMonths, 1, 12);
        var ytdConsumed = decimal.Round(department.SpentAmount + department.ReservedAmount, 2);
        var monthlyBurnRate = decimal.Round(ytdConsumed / clampedElapsed, 2);
        var annualizedRunRate = decimal.Round(ytdConsumed * 12m / clampedElapsed, 2);
        var projectedYearEnd = Math.Max(ytdConsumed, annualizedRunRate);
        var projectedVariance = decimal.Round(department.AnnualBudget - projectedYearEnd, 2);

        var projectedUtilPct = department.AnnualBudget <= 0m
            ? 0m
            : Math.Round(projectedYearEnd / department.AnnualBudget * 100m, 2);

        decimal? runwayMonths = monthlyBurnRate <= 0m
            ? null
            : Math.Round(Math.Max(0m, department.AvailableBudget) / monthlyBurnRate, 1);

        var riskLevel = projectedYearEnd > department.AnnualBudget
            ? "OverrunRisk"
            : projectedUtilPct >= 85m
                ? "Watch"
                : "Healthy";

        return new DepartmentForecastDto(
            department.Id,
            department.Code,
            department.Name,
            department.CostCenterCode,
            department.AnnualBudget,
            department.SpentAmount,
            department.ReservedAmount,
            ytdConsumed,
            department.AvailableBudget,
            monthlyBurnRate,
            projectedYearEnd,
            projectedVariance,
            projectedUtilPct,
            runwayMonths,
            riskLevel);
    }

    public static PortfolioForecastReportDto BuildPortfolioReport(
        IReadOnlyList<Department> departments,
        int fiscalYear,
        int elapsedMonths)
    {
        var clampedElapsed = Math.Clamp(elapsedMonths, 1, 12);
        var remaining = 12 - clampedElapsed;

        var items = departments
            .OrderBy(d => d.Code)
            .Select(d => ComputeDepartmentForecast(d, clampedElapsed))
            .ToList();

        var totalBudget = items.Sum(i => i.AnnualBudget);
        var totalConsumed = items.Sum(i => i.YtdConsumedAmount);
        var totalProjected = items.Sum(i => i.ProjectedYearEndSpend);
        var totalVariance = decimal.Round(totalBudget - totalProjected, 2);
        var portfolioUtilPct = totalBudget <= 0m ? 0m : Math.Round(totalProjected / totalBudget * 100m, 2);

        return new PortfolioForecastReportDto(
            fiscalYear,
            clampedElapsed,
            remaining,
            totalBudget,
            totalConsumed,
            totalProjected,
            totalVariance,
            portfolioUtilPct,
            items.Count(i => i.RiskLevel == "OverrunRisk"),
            items.Count(i => i.RiskLevel == "Watch"),
            items.Count(i => i.RiskLevel == "Healthy"),
            items);
    }
}

public sealed class ForecastService(
    IDepartmentRepository departmentRepository,
    IReportExporter reportExporter) : IForecastService
{
    public async Task<PortfolioForecastReportDto> GetPortfolioForecastAsync(
        int? fiscalYear = null,
        int? elapsedMonths = null,
        CancellationToken cancellationToken = default)
    {
        var now = DateTime.UtcNow;
        var targetYear = fiscalYear ?? now.Year;
        var months = elapsedMonths ?? (targetYear < now.Year ? 12 : Math.Clamp(now.Month, 1, 12));

        var departments = await departmentRepository.GetAllAsync(includeInactive: false, cancellationToken);
        return BudgetForecastCalculator.BuildPortfolioReport(departments, targetYear, months);
    }

    public async Task<byte[]> ExportForecastCsvAsync(
        int? fiscalYear = null,
        int? elapsedMonths = null,
        CancellationToken cancellationToken = default)
    {
        var report = await GetPortfolioForecastAsync(fiscalYear, elapsedMonths, cancellationToken);
        return reportExporter.ExportForecastCsv(report);
    }
}
