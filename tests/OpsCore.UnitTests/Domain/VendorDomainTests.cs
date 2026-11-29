using System.Text;
using OpsCore.Application.DTOs;
using OpsCore.Application.Validators;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;
using OpsCore.Infrastructure.Reporting;
using FluentAssertions;
using Xunit;

namespace OpsCore.UnitTests.Domain;

public sealed class VendorDomainTests
{
    [Fact]
    public void Constructor_ValidInputs_NormalizesFieldsAndInitializesCapBalances()
    {
        var vendor = new Vendor(
            "  vnd-cloud-99 ",
            "  Vertex Cloud Systems Inc.  ",
            "  us-99-1234567 ",
            "  Infrastructure ",
            VendorRiskRating.Low,
            250_000.555m,
            "  CONTRACTS@VERTEXCLOUD.EXAMPLE ");

        vendor.Code.Should().Be("VND-CLOUD-99");
        vendor.LegalName.Should().Be("Vertex Cloud Systems Inc.");
        vendor.TaxId.Should().Be("US-99-1234567");
        vendor.Category.Should().Be("Infrastructure");
        vendor.RiskRating.Should().Be(VendorRiskRating.Low);
        vendor.AnnualContractCap.Should().Be(250_000.56m);
        vendor.CommittedSpend.Should().Be(0m);
        vendor.RemainingCap.Should().Be(250_000.56m);
        vendor.CapUtilizationPercentage.Should().Be(0m);
        vendor.ContactEmail.Should().Be("contracts@vertexcloud.example");
        vendor.IsActive.Should().BeTrue();
    }

    [Theory]
    [InlineData("", "Valid Corp", "US-12-3456", "Software", 10_000, "a@b.com", "vendor.invalid_code")]
    [InlineData("VND-01", "   ", "US-12-3456", "Software", 10_000, "a@b.com", "vendor.invalid_legal_name")]
    [InlineData("VND-01", "Valid Corp", "", "Software", 10_000, "a@b.com", "vendor.invalid_tax_id")]
    [InlineData("VND-01", "Valid Corp", "US-12-3456", " ", 10_000, "a@b.com", "vendor.invalid_category")]
    [InlineData("VND-01", "Valid Corp", "US-12-3456", "Software", 0, "a@b.com", "vendor.invalid_contract_cap")]
    [InlineData("VND-01", "Valid Corp", "US-12-3456", "Software", -500, "a@b.com", "vendor.invalid_contract_cap")]
    [InlineData("VND-01", "Valid Corp", "US-12-3456", "Software", 10_000, "not-an-email", "vendor.invalid_contact_email")]
    public void Constructor_InvalidInputs_ThrowsBusinessRuleValidationException(
        string code,
        string legalName,
        string taxId,
        string category,
        decimal annualCap,
        string email,
        string expectedErrorCode)
    {
        var act = () => new Vendor(code, legalName, taxId, category, VendorRiskRating.Medium, annualCap, email);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == expectedErrorCode && ex.StatusCode == 422);
    }

    [Fact]
    public void RecordCommittedSpend_WithinCap_UpdatesCommittedRemainingAndUtilization()
    {
        var vendor = new Vendor("VND-01", "Apex Telecom Ltd.", "US-45-882100", "Infrastructure", VendorRiskRating.Low, 200_000m, "ops@apextel.example");

        vendor.RecordCommittedSpend(50_000m);
        vendor.RecordCommittedSpend(33_333.33m);

        vendor.CommittedSpend.Should().Be(83_333.33m);
        vendor.RemainingCap.Should().Be(116_666.67m);
        vendor.CapUtilizationPercentage.Should().Be(41.67m);
        vendor.UpdatedAtUtc.Should().NotBeNull();
    }

    [Fact]
    public void RecordCommittedSpend_ExceedingAnnualContractCap_Throws422AndPreservesState()
    {
        var vendor = new Vendor("VND-02", "Cobalt Security LLC", "US-45-991002", "Compliance", VendorRiskRating.High, 100_000m, "billing@cobaltsec.example");
        vendor.RecordCommittedSpend(75_000m);

        var act = () => vendor.RecordCommittedSpend(25_000.01m);

        act.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "vendor.contract_cap_exceeded" && ex.StatusCode == 422);
        vendor.CommittedSpend.Should().Be(75_000m);
        vendor.RemainingCap.Should().Be(25_000m);
        vendor.CapUtilizationPercentage.Should().Be(75.00m);
    }

    [Fact]
    public void RecordCommittedSpend_WhenInactiveOrNonPositive_ThrowsBusinessRuleValidationException()
    {
        var vendor = new Vendor("VND-03", "Northwind Logistics", "US-11-774003", "Logistics", VendorRiskRating.Medium, 80_000m, "ap@northwind.example");

        var nonPositiveAct = () => vendor.RecordCommittedSpend(0m);
        nonPositiveAct.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "vendor.invalid_spend_amount" && ex.StatusCode == 422);

        vendor.SetActive(false);
        vendor.IsActive.Should().BeFalse();

        var inactiveAct = () => vendor.RecordCommittedSpend(5_000m);
        inactiveAct.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "vendor.inactive" && ex.StatusCode == 422);
    }

    [Fact]
    public void ReleaseCommittedSpend_ValidAndUnderflowGuards_EnforceInvariants()
    {
        var vendor = new Vendor("VND-04", "Summit Hardware Group", "US-22-661204", "Equipment", VendorRiskRating.Medium, 120_000m, "ar@summithw.example");
        vendor.RecordCommittedSpend(60_000m);

        vendor.ReleaseCommittedSpend(15_000m);

        vendor.CommittedSpend.Should().Be(45_000m);
        vendor.RemainingCap.Should().Be(75_000m);
        vendor.CapUtilizationPercentage.Should().Be(37.50m);

        var underflowAct = () => vendor.ReleaseCommittedSpend(50_000m);
        underflowAct.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "vendor.spend_underflow" && ex.StatusCode == 422);
    }

    [Fact]
    public void UpdateDetails_LoweringCapBelowCommittedSpend_ThrowsBusinessRuleValidationException()
    {
        var vendor = new Vendor("VND-05", "Pulse Analytics Corp.", "US-33-551105", "Software", VendorRiskRating.Low, 150_000m, "finance@pulse.example");
        vendor.RecordCommittedSpend(90_000m);

        var invalidUpdate = () => vendor.UpdateDetails("Pulse Analytics Corp.", "Software", VendorRiskRating.Medium, 85_000m, "finance@pulse.example", true);

        invalidUpdate.Should().Throw<BusinessRuleValidationException>()
            .Where(ex => ex.ErrorCode == "vendor.cap_below_committed_spend" && ex.StatusCode == 422);

        vendor.UpdateDetails("Pulse Enterprise Analytics Corp.", "Data & Software", VendorRiskRating.Medium, 180_000m, "billing@pulse.example", true);

        vendor.LegalName.Should().Be("Pulse Enterprise Analytics Corp.");
        vendor.Category.Should().Be("Data & Software");
        vendor.RiskRating.Should().Be(VendorRiskRating.Medium);
        vendor.AnnualContractCap.Should().Be(180_000m);
        vendor.CapUtilizationPercentage.Should().Be(50.00m);
    }

    [Fact]
    public void VendorValidators_ValidateCreateUpdateAndSpendRequests()
    {
        var createValidator = new CreateVendorRequestValidator();
        var validCreate = createValidator.Validate(new CreateVendorRequest(
            "VND-VAL-01",
            "Granite Cloud Solutions LLC",
            "US-90-441122",
            "Infrastructure",
            VendorRiskRating.Low,
            300_000m,
            "contracts@granite.example"));
        validCreate.IsValid.Should().BeTrue();

        var invalidCreate = createValidator.Validate(new CreateVendorRequest(
            "BAD CODE!",
            "AB",
            "12",
            "",
            VendorRiskRating.High,
            -100m,
            "invalid-email"));
        invalidCreate.IsValid.Should().BeFalse();
        invalidCreate.Errors.Select(e => e.PropertyName)
            .Should().Contain(["Code", "LegalName", "TaxId", "Category", "AnnualContractCap", "ContactEmail"]);

        var updateValidator = new UpdateVendorRequestValidator();
        updateValidator.Validate(new UpdateVendorRequest("Valid Name", "Compliance", VendorRiskRating.Medium, 50_000m, "team@valid.example", true))
            .IsValid.Should().BeTrue();
        updateValidator.Validate(new UpdateVendorRequest("A", "", VendorRiskRating.Medium, 0m, "bad", false))
            .IsValid.Should().BeFalse();

        var spendValidator = new RecordVendorSpendRequestValidator();
        spendValidator.Validate(new RecordVendorSpendRequest(12_500m, "PO-2026-8801", "Annual renewal milestone"))
            .IsValid.Should().BeTrue();
        spendValidator.Validate(new RecordVendorSpendRequest(0m, "P1", null))
            .IsValid.Should().BeFalse();
    }

    [Fact]
    public void CsvReportExporter_ExportVendorsCsv_IncludesBomHeaderAndRfc4180Escaping()
    {
        var exporter = new CsvReportExporter();
        var vendorDto = new VendorDto(
            Guid.Parse("88888888-8888-8888-8888-888888888801"),
            "VND-CSV-01",
            "Helios, \"Tier-1\" Engineering LLC",
            "US-77-908172",
            "Hardware, Logistics",
            "High",
            250_000.00m,
            187_500.50m,
            62_499.50m,
            75.00m,
            "billing@helios.example",
            true,
            new DateTime(2026, 11, 29, 10, 30, 0, DateTimeKind.Utc),
            null);

        var bytes = exporter.ExportVendorsCsv([vendorDto]);
        var csv = Encoding.UTF8.GetString(bytes.Skip(3).ToArray());

        bytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        csv.Should().StartWith("Code,LegalName,TaxId,Category,RiskRating,AnnualContractCap,CommittedSpend,RemainingCap,CapUtilizationPercentage,ContactEmail,IsActive,CreatedAtUtc");
        csv.Should().Contain("\"Helios, \"\"Tier-1\"\" Engineering LLC\"");
        csv.Should().Contain("\"Hardware, Logistics\"");
        csv.Should().Contain("250000.00,187500.50,62499.50,75.00");
        csv.Should().Contain("billing@helios.example,true");
    }
}
