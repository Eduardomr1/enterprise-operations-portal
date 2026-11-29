using OpsCore.Application.Abstractions;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Application.Services;

public interface IVendorService
{
    Task<PagedResult<VendorDto>> GetPagedAsync(VendorFilterQuery query, CancellationToken cancellationToken = default);
    Task<VendorDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<VendorDto> CreateAsync(CreateVendorRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<VendorDto> UpdateAsync(Guid id, UpdateVendorRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<VendorDto> RecordCommittedSpendAsync(Guid id, RecordVendorSpendRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<byte[]> ExportCsvAsync(VendorFilterQuery query, CancellationToken cancellationToken = default);
}

public sealed class VendorService(
    IVendorRepository vendorRepository,
    IReportExporter reportExporter,
    IAuditService auditService,
    IUnitOfWork unitOfWork) : IVendorService
{
    public async Task<PagedResult<VendorDto>> GetPagedAsync(VendorFilterQuery query, CancellationToken cancellationToken = default)
    {
        query.Page = Math.Max(1, query.Page);
        query.PageSize = Math.Clamp(query.PageSize, 1, 100);

        var paged = await vendorRepository.GetPagedAsync(query, cancellationToken);
        var items = paged.Items.Select(MapDto).ToList();

        return new PagedResult<VendorDto>(items, paged.TotalCount, paged.Page, paged.PageSize);
    }

    public async Task<VendorDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var vendor = await vendorRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(Vendor), id);

        return MapDto(vendor);
    }

    public async Task<VendorDto> CreateAsync(
        CreateVendorRequest request,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var normalizedCode = request.Code.Trim().ToUpperInvariant();
            if (await vendorRepository.GetByCodeAsync(normalizedCode, ct) is not null)
            {
                throw new ConflictException(
                    "vendor.duplicate_code",
                    $"A vendor with code '{normalizedCode}' already exists.");
            }

            var normalizedTaxId = request.TaxId.Trim().ToUpperInvariant();
            if (await vendorRepository.GetByTaxIdAsync(normalizedTaxId, ct) is not null)
            {
                throw new ConflictException(
                    "vendor.duplicate_tax_id",
                    $"A vendor with tax identifier '{normalizedTaxId}' already exists.");
            }

            var vendor = new Vendor(
                request.Code,
                request.LegalName,
                request.TaxId,
                request.Category,
                request.RiskRating,
                request.AnnualContractCap,
                request.ContactEmail);

            await vendorRepository.AddAsync(vendor, ct);
            await auditService.RecordAsync(
                AuditCategory.Finance,
                "Vendor.Created",
                nameof(Vendor),
                vendor.Id.ToString(),
                actorName,
                actorEmail,
                FormattableString.Invariant($"Registered vendor {vendor.Code} ({vendor.LegalName}) with annual contract cap {vendor.AnnualContractCap:F2} USD and {vendor.RiskRating} risk rating."),
                new
                {
                    vendor.Code,
                    vendor.LegalName,
                    vendor.TaxId,
                    vendor.Category,
                    RiskRating = vendor.RiskRating.ToString(),
                    vendor.AnnualContractCap,
                    vendor.ContactEmail
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return MapDto(vendor);
        }, cancellationToken);
    }

    public async Task<VendorDto> UpdateAsync(
        Guid id,
        UpdateVendorRequest request,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var vendor = await vendorRepository.GetByIdAsync(id, ct)
                ?? throw new NotFoundException(nameof(Vendor), id);

            var previousCap = vendor.AnnualContractCap;
            var previousRisk = vendor.RiskRating;
            var previousActive = vendor.IsActive;

            vendor.UpdateDetails(
                request.LegalName,
                request.Category,
                request.RiskRating,
                request.AnnualContractCap,
                request.ContactEmail,
                request.IsActive);

            await auditService.RecordAsync(
                AuditCategory.Finance,
                "Vendor.Updated",
                nameof(Vendor),
                vendor.Id.ToString(),
                actorName,
                actorEmail,
                FormattableString.Invariant($"Updated vendor {vendor.Code} ({vendor.LegalName}); annual cap {vendor.AnnualContractCap:F2} USD, risk {vendor.RiskRating}, active={vendor.IsActive}."),
                new
                {
                    vendor.Code,
                    vendor.LegalName,
                    vendor.Category,
                    RiskRatingBefore = previousRisk.ToString(),
                    RiskRatingAfter = vendor.RiskRating.ToString(),
                    AnnualContractCapBefore = previousCap,
                    AnnualContractCapAfter = vendor.AnnualContractCap,
                    IsActiveBefore = previousActive,
                    IsActiveAfter = vendor.IsActive
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return MapDto(vendor);
        }, cancellationToken);
    }

    public async Task<VendorDto> RecordCommittedSpendAsync(
        Guid id,
        RecordVendorSpendRequest request,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var vendor = await vendorRepository.GetByIdAsync(id, ct)
                ?? throw new NotFoundException(nameof(Vendor), id);

            var committedBefore = vendor.CommittedSpend;
            vendor.RecordCommittedSpend(request.Amount);

            var normalizedRef = request.ReferenceCode.Trim();
            await auditService.RecordAsync(
                AuditCategory.Finance,
                "Vendor.SpendRecorded",
                nameof(Vendor),
                vendor.Id.ToString(),
                actorName,
                actorEmail,
                FormattableString.Invariant($"Recorded {request.Amount:F2} USD committed spend against vendor {vendor.Code} ({normalizedRef}). Utilization: {vendor.CapUtilizationPercentage:F2}%."),
                new
                {
                    vendor.Code,
                    vendor.LegalName,
                    Amount = decimal.Round(request.Amount, 2),
                    ReferenceCode = normalizedRef,
                    Notes = string.IsNullOrWhiteSpace(request.Notes) ? null : request.Notes.Trim(),
                    CommittedSpendBefore = committedBefore,
                    CommittedSpendAfter = vendor.CommittedSpend,
                    vendor.AnnualContractCap,
                    vendor.RemainingCap,
                    vendor.CapUtilizationPercentage
                },
                ct);
            await unitOfWork.SaveChangesAsync(ct);

            return MapDto(vendor);
        }, cancellationToken);
    }

    public async Task<byte[]> ExportCsvAsync(VendorFilterQuery query, CancellationToken cancellationToken = default)
    {
        var vendors = await vendorRepository.GetForExportAsync(query, cancellationToken);
        return reportExporter.ExportVendorsCsv(vendors.Select(MapDto));
    }

    private static VendorDto MapDto(Vendor v) =>
        new(
            v.Id,
            v.Code,
            v.LegalName,
            v.TaxId,
            v.Category,
            v.RiskRating.ToString(),
            v.AnnualContractCap,
            v.CommittedSpend,
            v.RemainingCap,
            v.CapUtilizationPercentage,
            v.ContactEmail,
            v.IsActive,
            v.CreatedAtUtc,
            v.UpdatedAtUtc);
}
