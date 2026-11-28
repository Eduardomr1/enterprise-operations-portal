using OpsCore.Application.Abstractions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Application.Services;

public interface IFinanceService
{
    Task<IReadOnlyList<DepartmentSummaryDto>> GetDepartmentsAsync(CancellationToken cancellationToken = default);
    Task<DepartmentSummaryDto> AllocateBudgetAsync(AllocateBudgetRequest request, string postedBy, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<PagedResult<FinancialLedgerEntryDto>> GetLedgerAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default);
    Task<byte[]> ExportLedgerCsvAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default);
}

public sealed class FinanceService(
    IDepartmentRepository departmentRepository,
    IFinancialLedgerRepository ledgerRepository,
    IReportExporter reportExporter,
    IAuditService auditService,
    IUnitOfWork unitOfWork) : IFinanceService
{
    public async Task<IReadOnlyList<DepartmentSummaryDto>> GetDepartmentsAsync(CancellationToken cancellationToken = default)
    {
        var departments = await departmentRepository.GetAllAsync(includeInactive: false, cancellationToken);
        return departments.Select(MapDepartment).ToList();
    }

    public async Task<DepartmentSummaryDto> AllocateBudgetAsync(AllocateBudgetRequest request, string postedBy, string? actorEmail = null, CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var department = await departmentRepository.GetByIdAsync(request.DepartmentId, ct)
                ?? throw new NotFoundException(nameof(Department), request.DepartmentId);

            department.AllocateBudget(request.Amount);

            var entry = FinancialLedgerEntry.Create(
                department.Id,
                null,
                LedgerEntryType.BudgetAllocation,
                request.Amount,
                request.ReferenceCode,
                request.Description,
                postedBy);

            await ledgerRepository.AddAsync(entry, ct);
            await auditService.RecordAsync(
                AuditCategory.Finance,
                "Finance.BudgetAllocated",
                nameof(Department),
                department.Id.ToString(),
                postedBy,
                actorEmail,
                FormattableString.Invariant($"Allocated {request.Amount:F2} USD supplemental budget to {department.Code} ({request.ReferenceCode})."),
                new
                {
                    DepartmentCode = department.Code,
                    DepartmentName = department.Name,
                    AllocatedAmount = request.Amount,
                    request.ReferenceCode,
                    request.Description,
                    AnnualBudgetAfter = department.AnnualBudget,
                    AvailableBudgetAfter = department.AvailableBudget,
                    LedgerEntryNumber = entry.EntryNumber
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return MapDepartment(department);
        }, cancellationToken);
    }

    public async Task<PagedResult<FinancialLedgerEntryDto>> GetLedgerAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default)
    {
        query.Page = Math.Max(1, query.Page);
        query.PageSize = Math.Clamp(query.PageSize, 1, 100);

        var paged = await ledgerRepository.GetPagedAsync(query, cancellationToken);
        var mapped = paged.Items.Select(MapLedgerEntry).ToList();

        return new PagedResult<FinancialLedgerEntryDto>(mapped, paged.TotalCount, paged.Page, paged.PageSize);
    }

    public async Task<byte[]> ExportLedgerCsvAsync(LedgerFilterQuery query, CancellationToken cancellationToken = default)
    {
        var entries = await ledgerRepository.GetForExportAsync(query, cancellationToken);
        return reportExporter.ExportLedgerCsv(entries.Select(MapLedgerEntry));
    }

    private static DepartmentSummaryDto MapDepartment(Department d) =>
        new(
            d.Id,
            d.Code,
            d.Name,
            d.CostCenterCode,
            d.AnnualBudget,
            d.ReservedAmount,
            d.SpentAmount,
            d.AvailableBudget,
            d.UtilizationPercentage,
            d.IsActive);

    private static FinancialLedgerEntryDto MapLedgerEntry(FinancialLedgerEntry e) =>
        new(
            e.Id,
            e.EntryNumber,
            e.DepartmentId,
            e.Department?.Code ?? "N/A",
            e.Department?.Name ?? "Unassigned",
            e.OperationalOrderId,
            e.EntryType.ToString(),
            e.Amount,
            e.Currency,
            e.ReferenceCode,
            e.Description,
            e.FiscalYear,
            e.FiscalMonth,
            e.PostedBy,
            e.PostedAtUtc);
}
