using System.Text;
using FluentAssertions;
using OpsCore.Application.Services;
using OpsCore.Domain.Entities;
using OpsCore.Infrastructure.Reporting;
using Xunit;

namespace OpsCore.UnitTests.Application;

public sealed class BudgetForecastTests
{
    [Fact]
    public void ComputeDepartmentForecast_HighBurnRateEarlyInYear_FlagsOverrunRiskAndNegativeVariance()
    {
        var dept = new Department("ENG-01", "Platform Engineering", "CC-300", 600_000m);
        dept.SeedBalances(reservedAmount: 100_000m, spentAmount: 200_000m); // 300k consumed in 4 months -> 75k/mo -> 900k projected

        var result = BudgetForecastCalculator.ComputeDepartmentForecast(dept, elapsedMonths: 4);

        result.YtdConsumedAmount.Should().Be(300_000m);
        result.MonthlyBurnRate.Should().Be(75_000m);
        result.ProjectedYearEndSpend.Should().Be(900_000m);
        result.ProjectedVariance.Should().Be(-300_000m);
        result.ProjectedUtilizationPct.Should().Be(150.00m);
        result.RunwayMonthsRemaining.Should().Be(4.0m);
        result.RiskLevel.Should().Be("OverrunRisk");
    }

    [Fact]
    public void ComputeDepartmentForecast_ModerateUtilization_FlagsWatchAndHealthyAppropriately()
    {
        var watchDept = new Department("OPS-01", "Operations", "CC-100", 1_000_000m);
        watchDept.SeedBalances(reservedAmount: 50_000m, spentAmount: 400_000m); // 450k in 6 months -> 900k (90%)

        var healthyDept = new Department("FIN-01", "Finance", "CC-200", 1_000_000m);
        healthyDept.SeedBalances(reservedAmount: 20_000m, spentAmount: 180_000m); // 200k in 6 months -> 400k (40%)

        var report = BudgetForecastCalculator.BuildPortfolioReport([watchDept, healthyDept], 2026, 6);

        report.WatchDepartmentCount.Should().Be(1);
        report.HealthyDepartmentCount.Should().Be(1);
        report.OverrunDepartmentCount.Should().Be(0);
        report.TotalProjectedYearEndSpend.Should().Be(1_300_000m);
        report.TotalProjectedVariance.Should().Be(700_000m);
    }

    [Fact]
    public void ExportForecastCsv_EmitsUtf8BomAndAllForecastColumns()
    {
        var dept = new Department("LOG-01", "Logistics, \"North\"", "CC-400", 400_000m);
        dept.SeedBalances(0m, 100_000m);
        var report = BudgetForecastCalculator.BuildPortfolioReport([dept], 2026, 6);

        var exporter = new CsvReportExporter();
        var bytes = exporter.ExportForecastCsv(report);
        var csv = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        csv.Should().Contain("FiscalYear,ElapsedMonths,Code,DepartmentName");
        csv.Should().Contain("\"Logistics, \"\"North\"\"\"");
        csv.Should().Contain("Healthy");
    }
}
