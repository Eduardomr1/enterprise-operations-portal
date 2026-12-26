using FluentAssertions;
using OpsCore.Application.DTOs;
using OpsCore.Application.Services;
using OpsCore.Application.Validators;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Exceptions;
using Xunit;

namespace OpsCore.UnitTests.Application;

public sealed class ApprovalPolicyTests
{
    private static readonly DateTime FixedUtcNow = new(2026, 12, 5, 14, 0, 0, DateTimeKind.Utc);

    private static List<ApprovalPolicy> BuildSamplePolicies() =>
    [
        new ApprovalPolicy("GLOBAL", 0m, 10_000m, "OperationsManager", 24, false),
        new ApprovalPolicy("GLOBAL", 10_000.01m, 50_000m, "FinancialAnalyst", 48, false),
        new ApprovalPolicy("GLOBAL", 50_000.01m, 250_000m, "Admin", 72, true),
        new ApprovalPolicy("ENG-03", 0m, 25_000m, "OperationsManager", 12, false),
        new ApprovalPolicy("ENG-03", 25_000.01m, 150_000m, "Admin", 36, true)
    ];

    [Fact]
    public void EvaluatePolicies_DepartmentSpecificTier_MatchesDepartmentPolicyWithExecutiveSignOff()
    {
        var policies = BuildSamplePolicies();

        var result = ApprovalPolicyService.EvaluatePolicies(policies, "eng-03", 75_000m, FixedUtcNow);

        result.DepartmentCode.Should().Be("ENG-03");
        result.Amount.Should().Be(75_000m);
        result.MatchedPolicyId.Should().NotBeNull();
        result.RequiredApproverRole.Should().Be("Admin");
        result.RequiresExecutiveSignOff.Should().BeTrue();
        result.SlaHours.Should().Be(36);
        result.EscalationDeadlineUtc.Should().Be(FixedUtcNow.AddHours(36));
        result.PolicyStatus.Should().Be("MatchedDepartmentPolicy");
    }

    [Fact]
    public void EvaluatePolicies_NoDepartmentOverride_FallsBackToGlobalPolicy()
    {
        var policies = BuildSamplePolicies();

        var result = ApprovalPolicyService.EvaluatePolicies(policies, "LOG-04", 18_500m, FixedUtcNow);

        result.DepartmentCode.Should().Be("LOG-04");
        result.MatchedPolicyId.Should().NotBeNull();
        result.RequiredApproverRole.Should().Be("FinancialAnalyst");
        result.RequiresExecutiveSignOff.Should().BeFalse();
        result.SlaHours.Should().Be(48);
        result.EscalationDeadlineUtc.Should().Be(FixedUtcNow.AddHours(48));
        result.PolicyStatus.Should().Be("MatchedGlobalFallback");
    }

    [Fact]
    public void EvaluatePolicies_DepartmentRangeExceeded_FallsBackToGlobalHigherTier()
    {
        var policies = BuildSamplePolicies();

        // ENG-03 only covers up to 150,000; 200,000 falls back to GLOBAL 50,000.01 - 250,000
        var result = ApprovalPolicyService.EvaluatePolicies(policies, "ENG-03", 200_000m, FixedUtcNow);

        result.MatchedPolicyId.Should().NotBeNull();
        result.RequiredApproverRole.Should().Be("Admin");
        result.RequiresExecutiveSignOff.Should().BeTrue();
        result.SlaHours.Should().Be(72);
        result.PolicyStatus.Should().Be("MatchedGlobalFallback");
    }

    [Fact]
    public void EvaluatePolicies_AboveAllConfiguredCeilings_EscalatesToExecutiveCommittee()
    {
        var policies = BuildSamplePolicies();

        var result = ApprovalPolicyService.EvaluatePolicies(policies, "OPS-01", 950_000m, FixedUtcNow);

        result.MatchedPolicyId.Should().BeNull();
        result.RequiredApproverRole.Should().Be("ExecutiveCommittee");
        result.RequiresExecutiveSignOff.Should().BeTrue();
        result.SlaHours.Should().Be(72);
        result.EscalationDeadlineUtc.Should().Be(FixedUtcNow.AddHours(72));
        result.PolicyStatus.Should().Be("UnmatchedEscalation");
    }

    [Theory]
    [InlineData(-1, 1000, 24, "approval_policy.invalid_min_amount")]
    [InlineData(5000, 5000, 24, "approval_policy.invalid_amount_range")]
    [InlineData(5000, 2000, 24, "approval_policy.invalid_amount_range")]
    [InlineData(0, 5000, 0, "approval_policy.invalid_sla_hours")]
    [InlineData(0, 5000, -12, "approval_policy.invalid_sla_hours")]
    public void ApprovalPolicyConstructor_InvalidInvariants_ThrowsBusinessRuleValidationException(
        decimal minAmount,
        decimal maxAmount,
        int slaHours,
        string expectedErrorCode)
    {
        var act = () => new ApprovalPolicy("OPS-01", minAmount, maxAmount, "OperationsManager", slaHours, false);

        act.Should()
            .Throw<BusinessRuleValidationException>()
            .Which.ErrorCode.Should().Be(expectedErrorCode);
    }

    [Fact]
    public void Validators_RejectInvalidCreateAndEvaluateRequests()
    {
        var createValidator = new CreateApprovalPolicyRequestValidator();
        var invalidCreate = new CreateApprovalPolicyRequest("BAD DEPT!", -10m, -20m, "", 0, false);
        var createResult = createValidator.Validate(invalidCreate);

        createResult.IsValid.Should().BeFalse();
        createResult.Errors.Should().Contain(e => e.PropertyName == nameof(CreateApprovalPolicyRequest.DepartmentCode));
        createResult.Errors.Should().Contain(e => e.PropertyName == nameof(CreateApprovalPolicyRequest.MinAmount));
        createResult.Errors.Should().Contain(e => e.PropertyName == nameof(CreateApprovalPolicyRequest.MaxAmount));
        createResult.Errors.Should().Contain(e => e.PropertyName == nameof(CreateApprovalPolicyRequest.RequiredApproverRole));
        createResult.Errors.Should().Contain(e => e.PropertyName == nameof(CreateApprovalPolicyRequest.SlaHours));

        var evaluateValidator = new EvaluateApprovalRequestValidator();
        var invalidEvaluate = new EvaluateApprovalRequest("", -50m);
        var evalResult = evaluateValidator.Validate(invalidEvaluate);

        evalResult.IsValid.Should().BeFalse();
        evalResult.Errors.Should().Contain(e => e.PropertyName == nameof(EvaluateApprovalRequest.DepartmentCode));
        evalResult.Errors.Should().Contain(e => e.PropertyName == nameof(EvaluateApprovalRequest.Amount));
    }

    [Fact]
    public void EvaluatePolicies_ActiveDelegationWithDifferentRequester_RoutesToDelegate()
    {
        var policy = new ApprovalPolicy("ENG-03", 0m, 25_000m, "OperationsManager", 12, false);
        policy.ConfigureDelegation(
            "delegate.approver@opscore.local",
            FixedUtcNow.AddHours(-2),
            FixedUtcNow.AddHours(24),
            "Primary approver out of office");

        var result = ApprovalPolicyService.EvaluatePolicies(
            [policy],
            "ENG-03",
            12_000m,
            FixedUtcNow,
            requesterEmail: "requester@opscore.local");

        result.PolicyStatus.Should().Be("MatchedDepartmentPolicyDelegated");
        result.IsDelegated.Should().BeTrue();
        result.EffectiveApproverEmail.Should().Be("delegate.approver@opscore.local");
        result.SeparationOfDutiesViolation.Should().BeFalse();
        result.RequiredApproverRole.Should().Be("OperationsManager");
        result.RequiresExecutiveSignOff.Should().BeFalse();
    }

    [Fact]
    public void EvaluatePolicies_ActiveDelegationMatchingRequester_BlocksSelfApprovalAndEscalatesForSoD()
    {
        var policy = new ApprovalPolicy("ENG-03", 0m, 25_000m, "OperationsManager", 12, false);
        policy.ConfigureDelegation(
            "ops.manager@opscore.local",
            FixedUtcNow.AddHours(-1),
            FixedUtcNow.AddHours(48),
            "Out-of-office delegation");

        var result = ApprovalPolicyService.EvaluatePolicies(
            [policy],
            "ENG-03",
            15_000m,
            FixedUtcNow,
            requesterEmail: "OPS.MANAGER@opscore.local");

        result.PolicyStatus.Should().Be("SoDViolationEscalated");
        result.IsDelegated.Should().BeFalse();
        result.EffectiveApproverEmail.Should().BeNull();
        result.SeparationOfDutiesViolation.Should().BeTrue();
        result.RequiredApproverRole.Should().Be("ExecutiveCommittee");
        result.RequiresExecutiveSignOff.Should().BeTrue();
        result.RoutingNotes.Should().Contain("Separation of Duties");
    }

    [Fact]
    public void EvaluatePolicies_ExpiredDelegation_IgnoresDelegateAndUsesStandardRole()
    {
        var policy = new ApprovalPolicy("ENG-03", 0m, 25_000m, "OperationsManager", 12, false);
        policy.ConfigureDelegation(
            "delegate.approver@opscore.local",
            FixedUtcNow.AddDays(-5),
            FixedUtcNow.AddDays(-1),
            "Completed vacation");

        var result = ApprovalPolicyService.EvaluatePolicies(
            [policy],
            "ENG-03",
            10_000m,
            FixedUtcNow,
            requesterEmail: "requester@opscore.local");

        result.PolicyStatus.Should().Be("MatchedDepartmentPolicy");
        result.IsDelegated.Should().BeFalse();
        result.EffectiveApproverEmail.Should().BeNull();
        result.SeparationOfDutiesViolation.Should().BeFalse();
    }

    [Theory]
    [InlineData("", 0, 24, "OOO", "approval_policy.invalid_delegate_email")]
    [InlineData("not-an-email", 0, 24, "OOO", "approval_policy.invalid_delegate_email")]
    [InlineData("delegate@opscore.local", 10, 5, "OOO", "approval_policy.invalid_delegation_window")]
    [InlineData("delegate@opscore.local", 10, 10, "OOO", "approval_policy.invalid_delegation_window")]
    [InlineData("delegate@opscore.local", 0, 24, "", "approval_policy.invalid_delegation_reason")]
    public void ConfigureDelegation_InvalidInputs_ThrowsBusinessRuleValidationException(
        string email,
        int startOffsetHours,
        int endOffsetHours,
        string reason,
        string expectedErrorCode)
    {
        var policy = new ApprovalPolicy("OPS-01", 0m, 10_000m, "OperationsManager", 24, false);

        var act = () => policy.ConfigureDelegation(
            email,
            FixedUtcNow.AddHours(startOffsetHours),
            FixedUtcNow.AddHours(endOffsetHours),
            reason);

        act.Should()
            .Throw<BusinessRuleValidationException>()
            .Which.ErrorCode.Should().Be(expectedErrorCode);
    }

    [Fact]
    public void ConfigureApprovalDelegationRequestValidator_RejectsInvalidRequest()
    {
        var validator = new ConfigureApprovalDelegationRequestValidator();
        var invalid = new ConfigureApprovalDelegationRequest(
            "bad-email",
            FixedUtcNow.AddHours(4),
            FixedUtcNow.AddHours(2),
            "");

        var result = validator.Validate(invalid);

        result.IsValid.Should().BeFalse();
        result.Errors.Should().Contain(e => e.PropertyName == nameof(ConfigureApprovalDelegationRequest.DelegateApproverEmail));
        result.Errors.Should().Contain(e => e.PropertyName == nameof(ConfigureApprovalDelegationRequest.EndsAtUtc));
        result.Errors.Should().Contain(e => e.PropertyName == nameof(ConfigureApprovalDelegationRequest.Reason));
    }
}
