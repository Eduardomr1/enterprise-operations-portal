using OpsCore.Domain.Common;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Domain.Entities;

public sealed class Vendor : Entity
{
    public string Code { get; private set; } = string.Empty;
    public string LegalName { get; private set; } = string.Empty;
    public string TaxId { get; private set; } = string.Empty;
    public string Category { get; private set; } = string.Empty;
    public VendorRiskRating RiskRating { get; private set; }
    public decimal AnnualContractCap { get; private set; }
    public decimal CommittedSpend { get; private set; }
    public string ContactEmail { get; private set; } = string.Empty;
    public bool IsActive { get; private set; } = true;
    public byte[] RowVersion { get; private set; } = [];

    public decimal RemainingCap => decimal.Round(AnnualContractCap - CommittedSpend, 2);

    public decimal CapUtilizationPercentage =>
        AnnualContractCap <= 0m ? 0m : Math.Round(CommittedSpend / AnnualContractCap * 100m, 2);

    private Vendor() { }

    public Vendor(
        string code,
        string legalName,
        string taxId,
        string category,
        VendorRiskRating riskRating,
        decimal annualContractCap,
        string contactEmail,
        Guid? id = null)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Trim().Length > 24)
        {
            throw new BusinessRuleValidationException("vendor.invalid_code", "Vendor code is required and must be 24 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(legalName) || legalName.Trim().Length > 160)
        {
            throw new BusinessRuleValidationException("vendor.invalid_legal_name", "Vendor legal name is required and must be 160 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(taxId) || taxId.Trim().Length > 40)
        {
            throw new BusinessRuleValidationException("vendor.invalid_tax_id", "Vendor tax identifier is required and must be 40 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 60)
        {
            throw new BusinessRuleValidationException("vendor.invalid_category", "Vendor category is required and must be 60 characters or fewer.");
        }

        if (!Enum.IsDefined(riskRating))
        {
            throw new BusinessRuleValidationException("vendor.invalid_risk_rating", "Vendor risk rating is invalid.");
        }

        if (annualContractCap <= 0m)
        {
            throw new BusinessRuleValidationException("vendor.invalid_contract_cap", "Annual contract cap must be greater than zero.");
        }

        var normalizedEmail = ValidateAndNormalizeEmail(contactEmail);

        if (id.HasValue)
        {
            Id = id.Value;
        }

        Code = code.Trim().ToUpperInvariant();
        LegalName = legalName.Trim();
        TaxId = taxId.Trim().ToUpperInvariant();
        Category = category.Trim();
        RiskRating = riskRating;
        AnnualContractCap = decimal.Round(annualContractCap, 2);
        CommittedSpend = 0m;
        ContactEmail = normalizedEmail;
        IsActive = true;
    }

    public void UpdateDetails(
        string legalName,
        string category,
        VendorRiskRating riskRating,
        decimal annualContractCap,
        string contactEmail,
        bool isActive)
    {
        if (string.IsNullOrWhiteSpace(legalName) || legalName.Trim().Length > 160)
        {
            throw new BusinessRuleValidationException("vendor.invalid_legal_name", "Vendor legal name is required and must be 160 characters or fewer.");
        }

        if (string.IsNullOrWhiteSpace(category) || category.Trim().Length > 60)
        {
            throw new BusinessRuleValidationException("vendor.invalid_category", "Vendor category is required and must be 60 characters or fewer.");
        }

        if (!Enum.IsDefined(riskRating))
        {
            throw new BusinessRuleValidationException("vendor.invalid_risk_rating", "Vendor risk rating is invalid.");
        }

        if (annualContractCap <= 0m)
        {
            throw new BusinessRuleValidationException("vendor.invalid_contract_cap", "Annual contract cap must be greater than zero.");
        }

        var roundedCap = decimal.Round(annualContractCap, 2);
        if (roundedCap < CommittedSpend)
        {
            throw new BusinessRuleValidationException(
                "vendor.cap_below_committed_spend",
                $"Annual contract cap ({roundedCap:F2}) cannot be lower than already committed spend ({CommittedSpend:F2}) for vendor '{Code}'.");
        }

        var normalizedEmail = ValidateAndNormalizeEmail(contactEmail);

        LegalName = legalName.Trim();
        Category = category.Trim();
        RiskRating = riskRating;
        AnnualContractCap = roundedCap;
        ContactEmail = normalizedEmail;
        IsActive = isActive;
        Touch();
    }

    public void RecordCommittedSpend(decimal amount)
    {
        if (!IsActive)
        {
            throw new BusinessRuleValidationException("vendor.inactive", $"Vendor '{Code}' is inactive and cannot accept new spend commitments.");
        }

        if (amount <= 0m)
        {
            throw new BusinessRuleValidationException("vendor.invalid_spend_amount", "Committed spend amount must be greater than zero.");
        }

        var roundedAmount = decimal.Round(amount, 2);
        if (CommittedSpend + roundedAmount > AnnualContractCap)
        {
            throw new BusinessRuleValidationException(
                "vendor.contract_cap_exceeded",
                $"Committed spend of {roundedAmount:F2} exceeds annual contract cap for vendor '{Code}'. Remaining cap: {RemainingCap:F2}, Requested: {roundedAmount:F2}.");
        }

        CommittedSpend = decimal.Round(CommittedSpend + roundedAmount, 2);
        Touch();
    }

    public void ReleaseCommittedSpend(decimal amount)
    {
        if (amount <= 0m)
        {
            throw new BusinessRuleValidationException("vendor.invalid_release_amount", "Release amount must be greater than zero.");
        }

        var roundedAmount = decimal.Round(amount, 2);
        if (roundedAmount > CommittedSpend)
        {
            throw new BusinessRuleValidationException(
                "vendor.spend_underflow",
                $"Cannot release {roundedAmount:F2}; only {CommittedSpend:F2} is currently committed for vendor '{Code}'.");
        }

        CommittedSpend = decimal.Round(CommittedSpend - roundedAmount, 2);
        Touch();
    }

    public void SetActive(bool isActive)
    {
        IsActive = isActive;
        Touch();
    }

    public void SeedCommittedSpend(decimal committedSpend)
    {
        var rounded = decimal.Round(committedSpend, 2);
        if (rounded < 0m || rounded > AnnualContractCap)
        {
            throw new BusinessRuleValidationException("vendor.invalid_seed_spend", "Seeded committed spend violates vendor contract cap invariants.");
        }

        CommittedSpend = rounded;
    }

    private static string ValidateAndNormalizeEmail(string contactEmail)
    {
        if (string.IsNullOrWhiteSpace(contactEmail))
        {
            throw new BusinessRuleValidationException("vendor.invalid_contact_email", "Vendor contact email is required.");
        }

        var normalized = contactEmail.Trim().ToLowerInvariant();
        var atIndex = normalized.IndexOf('@');
        if (normalized.Length > 256 || atIndex <= 0 || atIndex == normalized.Length - 1 || !normalized[(atIndex + 1)..].Contains('.'))
        {
            throw new BusinessRuleValidationException("vendor.invalid_contact_email", "Vendor contact email must be a valid email address.");
        }

        return normalized;
    }
}
