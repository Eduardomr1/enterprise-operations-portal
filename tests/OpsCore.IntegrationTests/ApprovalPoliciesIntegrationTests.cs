using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using FluentAssertions;
using OpsCore.Application.DTOs;
using OpsCore.Infrastructure.Persistence;
using OpsCore.IntegrationTests.TestInfrastructure;
using Xunit;

namespace OpsCore.IntegrationTests;

public sealed class ApprovalPoliciesIntegrationTests(OpsCoreWebAppFactory factory) : IClassFixture<OpsCoreWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    [Fact]
    public async Task ApprovalPolicyEndpoints_SupportListingCreationAndThresholdEvaluation()
    {
        var client = factory.CreateClient();

        // Unauthenticated requests must be rejected with 401
        var unauth = await client.GetAsync("/api/v1/approval-policies");
        unauth.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Authenticate as seeded Admin
        var loginResp = await client.PostAsJsonAsync(
            "/api/v1/auth/login",
            new LoginRequest("admin@opscore.local", DatabaseSeeder.DefaultDemoPassword),
            JsonOptions);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);

        // 1. GET all seeded policies
        var allPolicies = await client.GetFromJsonAsync<List<ApprovalPolicyDto>>("/api/v1/approval-policies", JsonOptions);
        allPolicies.Should().NotBeNull();
        allPolicies!.Count.Should().BeGreaterThanOrEqualTo(6);

        // 2. GET filtered by departmentCode
        var engPolicies = await client.GetFromJsonAsync<List<ApprovalPolicyDto>>("/api/v1/approval-policies?departmentCode=ENG-03", JsonOptions);
        engPolicies.Should().NotBeNull();
        engPolicies!.Should().HaveCount(2);
        engPolicies.Should().OnlyContain(p => p.DepartmentCode == "ENG-03");

        // 3. POST invalid policy -> 400 BadRequest (FluentValidation)
        var invalidResp = await client.PostAsJsonAsync(
            "/api/v1/approval-policies",
            new CreateApprovalPolicyRequest("OPS-01", 50_000m, 10_000m, "Admin", 0, false),
            JsonOptions);
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);

        // 4. POST valid department-specific policy -> 201 Created
        var createReq = new CreateApprovalPolicyRequest("OPS-01", 0m, 30_000m, "OperationsManager", 18, false);
        var createResp = await client.PostAsJsonAsync("/api/v1/approval-policies", createReq, JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);

        var created = await createResp.Content.ReadFromJsonAsync<ApprovalPolicyDto>(JsonOptions);
        created.Should().NotBeNull();
        created!.DepartmentCode.Should().Be("OPS-01");
        created.MaxAmount.Should().Be(30_000m);
        created.SlaHours.Should().Be(18);

        // 5. POST /evaluate -> department match for OPS-01
        var deptEvalResp = await client.PostAsJsonAsync(
            "/api/v1/approval-policies/evaluate",
            new EvaluateApprovalRequest("OPS-01", 22_000m),
            JsonOptions);
        deptEvalResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var deptEval = await deptEvalResp.Content.ReadFromJsonAsync<ApprovalEvaluationResult>(JsonOptions);
        deptEval.Should().NotBeNull();
        deptEval!.MatchedPolicyId.Should().Be(created.Id);
        deptEval.RequiredApproverRole.Should().Be("OperationsManager");
        deptEval.RequiresExecutiveSignOff.Should().BeFalse();
        deptEval.PolicyStatus.Should().Be("MatchedDepartmentPolicy");

        // 6. POST /evaluate -> GLOBAL fallback for LOG-04 high amount (executive sign-off)
        var fallbackEvalResp = await client.PostAsJsonAsync(
            "/api/v1/approval-policies/evaluate",
            new EvaluateApprovalRequest("LOG-04", 120_000m),
            JsonOptions);
        fallbackEvalResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var fallbackEval = await fallbackEvalResp.Content.ReadFromJsonAsync<ApprovalEvaluationResult>(JsonOptions);
        fallbackEval.Should().NotBeNull();
        fallbackEval!.MatchedPolicyId.Should().NotBeNull();
        fallbackEval.RequiredApproverRole.Should().Be("Admin");
        fallbackEval.RequiresExecutiveSignOff.Should().BeTrue();
        fallbackEval.SlaHours.Should().Be(72);
        fallbackEval.PolicyStatus.Should().Be("MatchedGlobalFallback");

        // 7. PUT /delegation -> configure out-of-office delegation on newly created OPS-01 tier
        var delegationReq = new ConfigureApprovalDelegationRequest(
            "ops.manager@opscore.local",
            DateTime.UtcNow.AddHours(-1),
            DateTime.UtcNow.AddHours(24),
            "Director on annual leave");

        var delResp = await client.PutAsJsonAsync($"/api/v1/approval-policies/{created.Id}/delegation", delegationReq, JsonOptions);
        delResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var delegatedPolicy = await delResp.Content.ReadFromJsonAsync<ApprovalPolicyDto>(JsonOptions);
        delegatedPolicy!.DelegateApproverEmail.Should().Be("ops.manager@opscore.local");

        // 8. POST /evaluate with different requester -> routes to active delegate
        var delegatedEvalResp = await client.PostAsJsonAsync(
            "/api/v1/approval-policies/evaluate",
            new EvaluateApprovalRequest("OPS-01", 15_000m, "fpna.analyst@opscore.local"),
            JsonOptions);
        delegatedEvalResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var delegatedEval = await delegatedEvalResp.Content.ReadFromJsonAsync<ApprovalEvaluationResult>(JsonOptions);
        delegatedEval!.IsDelegated.Should().BeTrue();
        delegatedEval.EffectiveApproverEmail.Should().Be("ops.manager@opscore.local");
        delegatedEval.SeparationOfDutiesViolation.Should().BeFalse();
        delegatedEval.PolicyStatus.Should().Be("MatchedDepartmentPolicyDelegated");

        // 9. POST /evaluate when requester == delegate -> Separation of Duties violation escalates to ExecutiveCommittee
        var sodEvalResp = await client.PostAsJsonAsync(
            "/api/v1/approval-policies/evaluate",
            new EvaluateApprovalRequest("OPS-01", 15_000m, "ops.manager@opscore.local"),
            JsonOptions);
        sodEvalResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var sodEval = await sodEvalResp.Content.ReadFromJsonAsync<ApprovalEvaluationResult>(JsonOptions);
        sodEval!.SeparationOfDutiesViolation.Should().BeTrue();
        sodEval.IsDelegated.Should().BeFalse();
        sodEval.RequiredApproverRole.Should().Be("ExecutiveCommittee");
        sodEval.RequiresExecutiveSignOff.Should().BeTrue();
        sodEval.PolicyStatus.Should().Be("SoDViolationEscalated");

        // 10. DELETE /delegation -> clears out-of-office delegation
        var clearResp = await client.DeleteAsync($"/api/v1/approval-policies/{created.Id}/delegation");
        clearResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var cleared = await clearResp.Content.ReadFromJsonAsync<ApprovalPolicyDto>(JsonOptions);
        cleared!.DelegateApproverEmail.Should().BeNull();

        // 11. Prometheus /metrics exposes opscore_approvals_routed_total
        var metricsText = await client.GetStringAsync("/metrics");
        metricsText.Should().Contain("opscore_approvals_routed");
    }
}
