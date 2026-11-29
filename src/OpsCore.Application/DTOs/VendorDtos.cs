using OpsCore.Domain.Enums;

namespace OpsCore.Application.DTOs;

public sealed record CreateVendorRequest(
    string Code,
    string LegalName,
    string TaxId,
    string Category,
    VendorRiskRating RiskRating,
    decimal AnnualContractCap,
    string ContactEmail);

public sealed record UpdateVendorRequest(
    string LegalName,
    string Category,
    VendorRiskRating RiskRating,
    decimal AnnualContractCap,
    string ContactEmail,
    bool IsActive);

public sealed record RecordVendorSpendRequest(
    decimal Amount,
    string ReferenceCode,
    string? Notes = null);

public sealed class VendorFilterQuery
{
    public string? Search { get; set; }
    public VendorRiskRating? RiskRating { get; set; }
    public bool? IsActive { get; set; }
    public int Page { get; set; } = 1;
    public int PageSize { get; set; } = 20;
}

public sealed record VendorDto(
    Guid Id,
    string Code,
    string LegalName,
    string TaxId,
    string Category,
    string RiskRating,
    decimal AnnualContractCap,
    decimal CommittedSpend,
    decimal RemainingCap,
    decimal CapUtilizationPercentage,
    string ContactEmail,
    bool IsActive,
    DateTime CreatedAtUtc,
    DateTime? UpdatedAtUtc);
