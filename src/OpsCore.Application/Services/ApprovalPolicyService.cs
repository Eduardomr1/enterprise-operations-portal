using OpsCore.Application.Abstractions;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Entities;
using OpsCore.Domain.Enums;
using OpsCore.Domain.Exceptions;

namespace OpsCore.Application.Services;

public interface IApprovalPolicyService
{
    Task<IReadOnlyList<ApprovalPolicyDto>> GetAllAsync(string? departmentCode = null, CancellationToken cancellationToken = default);
    Task<ApprovalPolicyDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ApprovalPolicyDto> CreateAsync(CreateApprovalPolicyRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<ApprovalPolicyDto> ConfigureDelegationAsync(Guid id, ConfigureApprovalDelegationRequest request, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<ApprovalPolicyDto> ClearDelegationAsync(Guid id, string actorName, string? actorEmail = null, CancellationToken cancellationToken = default);
    Task<ApprovalEvaluationResult> EvaluateAsync(EvaluateApprovalRequest request, DateTime? evaluatedAtUtc = null, CancellationToken cancellationToken = default);
}

public sealed class ApprovalPolicyService(
    IApprovalPolicyRepository policyRepository,
    IAuditService auditService,
    IUnitOfWork unitOfWork) : IApprovalPolicyService
{
    public const string GlobalDepartmentCode = "GLOBAL";
    private const string UnmatchedFallbackRole = "ExecutiveCommittee";
    private const int UnmatchedFallbackSlaHours = 72;

    public async Task<IReadOnlyList<ApprovalPolicyDto>> GetAllAsync(
        string? departmentCode = null,
        CancellationToken cancellationToken = default)
    {
        var policies = await policyRepository.GetAllAsync(departmentCode, activeOnly: false, cancellationToken);
        return policies.Select(MapDto).ToList();
    }

    public async Task<ApprovalPolicyDto> GetByIdAsync(Guid id, CancellationToken cancellationToken = default)
    {
        var policy = await policyRepository.GetByIdAsync(id, cancellationToken)
            ?? throw new NotFoundException(nameof(ApprovalPolicy), id);

        return MapDto(policy);
    }

    public async Task<ApprovalPolicyDto> CreateAsync(
        CreateApprovalPolicyRequest request,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var normalizedDepartment = request.DepartmentCode.Trim().ToUpperInvariant();
            var existingForDepartment = await policyRepository.GetAllAsync(normalizedDepartment, activeOnly: true, ct);

            var roundedMin = decimal.Round(request.MinAmount, 2);
            var roundedMax = decimal.Round(request.MaxAmount, 2);

            if (existingForDepartment.Any(p => p.OverlapsWith(roundedMin, roundedMax)))
            {
                throw new ConflictException(
                    "approval_policy.overlapping_threshold",
                    $"An active approval policy for '{normalizedDepartment}' already overlaps the range {roundedMin:F2} - {roundedMax:F2}.");
            }

            var policy = new ApprovalPolicy(
                normalizedDepartment,
                roundedMin,
                roundedMax,
                request.RequiredApproverRole,
                request.SlaHours,
                request.RequiresExecutiveSignOff);

            await policyRepository.AddAsync(policy, ct);

            await auditService.RecordAsync(
                AuditCategory.Finance,
                "ApprovalPolicy.Created",
                nameof(ApprovalPolicy),
                policy.Id.ToString(),
                actorName,
                actorEmail,
                FormattableString.Invariant(
                    $"Created approval policy for {policy.DepartmentCode} ({policy.MinAmount:F2} - {policy.MaxAmount:F2} USD) requiring {policy.RequiredApproverRole} within {policy.SlaHours}h (ExecutiveSignOff={policy.RequiresExecutiveSignOff})."),
                new
                {
                    policy.DepartmentCode,
                    policy.MinAmount,
                    policy.MaxAmount,
                    policy.RequiredApproverRole,
                    policy.SlaHours,
                    policy.RequiresExecutiveSignOff
                },
                ct);

            await unitOfWork.SaveChangesAsync(ct);

            return MapDto(policy);
        }, cancellationToken);
    }

    public async Task<ApprovalPolicyDto> ConfigureDelegationAsync(
        Guid id,
        ConfigureApprovalDelegationRequest request,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var policy = await policyRepository.GetByIdAsync(id, ct)
                ?? throw new NotFoundException(nameof(ApprovalPolicy), id);

            policy.ConfigureDelegation(
                request.DelegateApproverEmail,
                request.StartsAtUtc,
                request.EndsAtUtc,
                request.Reason);

            await auditService.RecordAsync(
                AuditCategory.Finance,
                "ApprovalPolicy.DelegationConfigured",
                nameof(ApprovalPolicy),
                policy.Id.ToString(),
                actorName,
                actorEmail,
                FormattableString.Invariant(
                    $"Configured out-of-office delegation on {policy.DepartmentCode} ({policy.MinAmount:F2} - {policy.MaxAmount:F2}) to {policy.DelegateApproverEmail} from {policy.DelegationStartsAtUtc:O} to {policy.DelegationEndsAtUtc:O}."),
                new
                {
                    policy.DepartmentCode,
                    policy.DelegateApproverEmail,
                    policy.DelegationStartsAtUtc,
                    policy.DelegationEndsAtUtc,
                    policy.DelegationReason
                },
                ct);

            await unitOfWork.SaveChangesAsync(ct);
            return MapDto(policy);
        }, cancellationToken);
    }

    public async Task<ApprovalPolicyDto> ClearDelegationAsync(
        Guid id,
        string actorName,
        string? actorEmail = null,
        CancellationToken cancellationToken = default)
    {
        return await unitOfWork.ExecuteInTransactionAsync(async ct =>
        {
            var policy = await policyRepository.GetByIdAsync(id, ct)
                ?? throw new NotFoundException(nameof(ApprovalPolicy), id);

            var previousDelegate = policy.DelegateApproverEmail;
            policy.ClearDelegation();

            await auditService.RecordAsync(
                AuditCategory.Finance,
                "ApprovalPolicy.DelegationCleared",
                nameof(ApprovalPolicy),
                policy.Id.ToString(),
                actorName,
                actorEmail,
                $"Cleared out-of-office delegation on {policy.DepartmentCode} policy (previous delegate: {previousDelegate ?? "none"}).",
                new { policy.DepartmentCode, PreviousDelegate = previousDelegate },
                ct);

            await unitOfWork.SaveChangesAsync(ct);
            return MapDto(policy);
        }, cancellationToken);
    }

    public async Task<ApprovalEvaluationResult> EvaluateAsync(
        EvaluateApprovalRequest request,
        DateTime? evaluatedAtUtc = null,
        CancellationToken cancellationToken = default)
    {
        var allActive = await policyRepository.GetAllAsync(departmentCode: null, activeOnly: true, cancellationToken);
        return EvaluatePolicies(allActive, request.DepartmentCode, request.Amount, evaluatedAtUtc, request.RequesterEmail);
    }

    public static ApprovalEvaluationResult EvaluatePolicies(
        IEnumerable<ApprovalPolicy> policies,
        string departmentCode,
        decimal amount,
        DateTime? evaluatedAtUtc = null,
        string? requesterEmail = null)
    {
        if (string.IsNullOrWhiteSpace(departmentCode))
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_department_code",
                "Department code is required for approval evaluation.");
        }

        if (amount < 0m)
        {
            throw new BusinessRuleValidationException(
                "approval_policy.invalid_evaluation_amount",
                "Evaluation amount cannot be negative.");
        }

        var normalizedDepartment = departmentCode.Trim().ToUpperInvariant();
        var roundedAmount = decimal.Round(amount, 2);
        var now = evaluatedAtUtc ?? DateTime.UtcNow;

        var activePolicies = policies
            .Where(p => p.IsActive)
            .OrderBy(p => p.MinAmount)
            .ThenBy(p => p.MaxAmount)
            .ToList();

        var departmentMatch = activePolicies.FirstOrDefault(p =>
            string.Equals(p.DepartmentCode, normalizedDepartment, StringComparison.OrdinalIgnoreCase) &&
            p.MatchesAmount(roundedAmount));

        if (departmentMatch is not null)
        {
            var baseStatus = string.Equals(normalizedDepartment, GlobalDepartmentCode, StringComparison.OrdinalIgnoreCase)
                ? "MatchedGlobalPolicy"
                : "MatchedDepartmentPolicy";

            return BuildEvaluationResult(departmentMatch, normalizedDepartment, roundedAmount, now, baseStatus, requesterEmail);
        }

        if (!string.Equals(normalizedDepartment, GlobalDepartmentCode, StringComparison.OrdinalIgnoreCase))
        {
            var globalFallback = activePolicies.FirstOrDefault(p =>
                string.Equals(p.DepartmentCode, GlobalDepartmentCode, StringComparison.OrdinalIgnoreCase) &&
                p.MatchesAmount(roundedAmount));

            if (globalFallback is not null)
            {
                return BuildEvaluationResult(globalFallback, normalizedDepartment, roundedAmount, now, "MatchedGlobalFallback", requesterEmail);
            }
        }

        return new ApprovalEvaluationResult(
            roundedAmount,
            normalizedDepartment,
            null,
            UnmatchedFallbackRole,
            true,
            UnmatchedFallbackSlaHours,
            now.AddHours(UnmatchedFallbackSlaHours),
            "UnmatchedEscalation");
    }

    private static ApprovalEvaluationResult BuildEvaluationResult(
        ApprovalPolicy matched,
        string normalizedDepartment,
        decimal roundedAmount,
        DateTime now,
        string baseStatus,
        string? requesterEmail)
    {
        if (matched.HasActiveDelegation(now))
        {
            if (matched.ViolatesSeparationOfDuties(requesterEmail, now))
            {
                return new ApprovalEvaluationResult(
                    roundedAmount,
                    normalizedDepartment,
                    matched.Id,
                    UnmatchedFallbackRole,
                    true,
                    matched.SlaHours,
                    now.AddHours(matched.SlaHours),
                    "SoDViolationEscalated",
                    IsDelegated: false,
                    EffectiveApproverEmail: null,
                    SeparationOfDutiesViolation: true,
                    RoutingNotes: $"Separation of Duties violation: requester '{requesterEmail!.Trim().ToLowerInvariant()}' cannot self-approve via active delegation; escalated to {UnmatchedFallbackRole}.");
            }

            return new ApprovalEvaluationResult(
                roundedAmount,
                normalizedDepartment,
                matched.Id,
                matched.RequiredApproverRole,
                matched.RequiresExecutiveSignOff,
                matched.SlaHours,
                now.AddHours(matched.SlaHours),
                $"{baseStatus}Delegated",
                IsDelegated: true,
                EffectiveApproverEmail: matched.DelegateApproverEmail,
                SeparationOfDutiesViolation: false,
                RoutingNotes: $"Delegated to {matched.DelegateApproverEmail} until {matched.DelegationEndsAtUtc:yyyy-MM-dd HH:mm} UTC ({matched.DelegationReason}).");
        }

        return new ApprovalEvaluationResult(
            roundedAmount,
            normalizedDepartment,
            matched.Id,
            matched.RequiredApproverRole,
            matched.RequiresExecutiveSignOff,
            matched.SlaHours,
            now.AddHours(matched.SlaHours),
            baseStatus);
    }

    private static ApprovalPolicyDto MapDto(ApprovalPolicy p) =>
        new(
            p.Id,
            p.DepartmentCode,
            p.MinAmount,
            p.MaxAmount,
            p.RequiredApproverRole,
            p.SlaHours,
            p.RequiresExecutiveSignOff,
            p.IsActive,
            p.CreatedAtUtc,
            p.DelegateApproverEmail,
            p.DelegationStartsAtUtc,
            p.DelegationEndsAtUtc,
            p.DelegationReason);
}
