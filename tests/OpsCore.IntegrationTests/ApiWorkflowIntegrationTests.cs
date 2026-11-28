using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;
using OpsCore.Domain.Enums;
using OpsCore.Infrastructure.Persistence;
using OpsCore.IntegrationTests.TestInfrastructure;
using FluentAssertions;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace OpsCore.IntegrationTests;

public sealed class ApiWorkflowIntegrationTests(OpsCoreWebAppFactory factory) : IClassFixture<OpsCoreWebAppFactory>
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private async Task<(HttpClient Client, AuthResponse Auth)> CreateAuthenticatedClientAsync(
        string email = "admin@opscore.local",
        string password = DatabaseSeeder.DefaultDemoPassword)
    {
        var client = factory.CreateClient();
        var loginResp = await client.PostAsJsonAsync("/api/v1/auth/login", new LoginRequest(email, password), JsonOptions);
        loginResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var auth = await loginResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        auth.Should().NotBeNull();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", auth!.AccessToken);
        return (client, auth);
    }

    [Fact]
    public async Task Auth_RefreshTokenRotation_And_ReuseDetection_RevokesEntireFamily()
    {
        var (client, initialAuth) = await CreateAuthenticatedClientAsync();

        // 1. Rotate refresh token once — must succeed
        var rotateResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(initialAuth.RefreshToken), JsonOptions);
        rotateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var rotatedAuth = await rotateResp.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions);
        rotatedAuth!.RefreshToken.Should().NotBe(initialAuth.RefreshToken);

        // 2. Replay the already-used original refresh token — triggers reuse detection (401 + ProblemDetails)
        var replayResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(initialAuth.RefreshToken), JsonOptions);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
        replayResp.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");
        var problem = await replayResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        problem!.Extensions["errorCode"]!.ToString().Should().Be("auth.refresh_token_reuse_detected");

        // 3. Previously valid rotated token from the same family must now also be revoked!
        var familyCheckResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(rotatedAuth.RefreshToken), JsonOptions);
        familyCheckResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }

    [Fact]
    public async Task OperationalOrder_EndToEndAcidWorkflow_ReservesSettlesAndDispatchesMondayWrikeWebhooks()
    {
        var (client, _) = await CreateAuthenticatedClientAsync();

        // Snapshot department budget before workflow
        var deptsBefore = await client.GetFromJsonAsync<List<DepartmentSummaryDto>>("/api/v1/finance/departments", JsonOptions);
        var finBefore = deptsBefore!.Single(d => d.Id == DatabaseSeeder.DeptFinId);

        // 1. Create draft order with 2 SKU lines totaling $15,000
        var createReq = new CreateOrderRequest(
            "Automated Tax Compliance Engine",
            "Deploy automated VAT/ISR reconciliation workers for multi-entity close.",
            DatabaseSeeder.DeptFinId,
            OrderCategory.Software,
            OrderPriority.High,
            DateTime.UtcNow.AddDays(15),
            null,
            "USD",
            [
                new OrderLineInputDto("TAX-CORE", "Tax Rules Engine License", 1m, 10_000m),
                new OrderLineInputDto("TAX-IMPL", "ERP Connector Integration", 2m, 2_500m)
            ],
            SubmitImmediately: false);

        var createResp = await client.PostAsJsonAsync("/api/v1/orders", createReq, JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<OperationalOrderDetailDto>(JsonOptions);
        created!.EstimatedAmount.Should().Be(15_000m);
        created.Status.Should().Be("Draft");

        // 2. Submit for approval
        var submitResp = await client.PostAsync($"/api/v1/orders/{created.Id}/submit", null);
        submitResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // 3. Approve (ACID: reserves $15,000 + Commitment ledger + dispatches live Monday.com & Wrike simulator webhooks!)
        var approveResp = await client.PostAsync($"/api/v1/orders/{created.Id}/approve", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var approved = await approveResp.Content.ReadFromJsonAsync<OperationalOrderDetailDto>(JsonOptions);
        approved!.Status.Should().Be("Approved");
        approved.ExternalTaskId.Should().NotBeNullOrWhiteSpace();
        approved.LastWebhookDispatch.Should().NotBeNull();
        approved.LastWebhookDispatch!.SucceededCount.Should().BeGreaterThanOrEqualTo(2);

        // Verify department reserved balance increased by exactly $15,000
        var deptsAfterApprove = await client.GetFromJsonAsync<List<DepartmentSummaryDto>>("/api/v1/finance/departments", JsonOptions);
        var finAfterApprove = deptsAfterApprove!.Single(d => d.Id == DatabaseSeeder.DeptFinId);
        finAfterApprove.ReservedAmount.Should().Be(finBefore.ReservedAmount + 15_000m);

        // 4. Start execution & Complete under budget at $13,200 (releases $1,800 variance)
        var startResp = await client.PostAsync($"/api/v1/orders/{created.Id}/start", null);
        startResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var completeResp = await client.PostAsJsonAsync($"/api/v1/orders/{created.Id}/complete", new CompleteOrderRequest(13_200m), JsonOptions);
        completeResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var completed = await completeResp.Content.ReadFromJsonAsync<OperationalOrderDetailDto>(JsonOptions);
        completed!.Status.Should().Be("Completed");
        completed.ActualAmount.Should().Be(13_200m);

        // Verify final department balances reconciled cleanly
        var deptsFinal = await client.GetFromJsonAsync<List<DepartmentSummaryDto>>("/api/v1/finance/departments", JsonOptions);
        var finFinal = deptsFinal!.Single(d => d.Id == DatabaseSeeder.DeptFinId);
        finFinal.ReservedAmount.Should().Be(finBefore.ReservedAmount);
        finFinal.SpentAmount.Should().Be(finBefore.SpentAmount + 13_200m);

        // Verify ledger contains Commitment + Expense + Reversal entries for this order
        var ledger = await client.GetFromJsonAsync<PagedResult<FinancialLedgerEntryDto>>(
            $"/api/v1/finance/ledger?search={Uri.EscapeDataString(created.OrderNumber)}", JsonOptions);
        ledger!.Items.Select(i => i.EntryType).Should().Contain(["Commitment", "Expense", "Reversal"]);
    }

    [Fact]
    public async Task ApproveOrder_InsufficientBudget_Returns422ProblemDetailsAndRollsBackAtomically()
    {
        var (client, _) = await CreateAuthenticatedClientAsync();

        var hugeOrder = new CreateOrderRequest(
            "Over-Budget Datacenter Buildout",
            "Intentionally exceeds department available budget.",
            DatabaseSeeder.DeptFinId,
            OrderCategory.Infrastructure,
            OrderPriority.Critical,
            DateTime.UtcNow.AddDays(30),
            EstimatedAmount: 9_999_999m,
            SubmitImmediately: true);

        var createResp = await client.PostAsJsonAsync("/api/v1/orders", hugeOrder, JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<OperationalOrderDetailDto>(JsonOptions);

        var approveResp = await client.PostAsync($"/api/v1/orders/{created!.Id}/approve", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        approveResp.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var problem = await approveResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        problem!.Extensions["errorCode"]!.ToString().Should().Be("budget.insufficient_funds");

        // Confirm atomic rollback: order remains PendingApproval
        var fetched = await client.GetFromJsonAsync<OperationalOrderDetailDto>($"/api/v1/orders/{created.Id}", JsonOptions);
        fetched!.Status.Should().Be("PendingApproval");
    }

    [Fact]
    public async Task FluentValidation_DashboardDapperKpis_CsvExport_And_RoleAuthorization_WorkEndToEnd()
    {
        var (adminClient, _) = await CreateAuthenticatedClientAsync();

        // 1. Validation returns RFC 7807 400 ValidationProblemDetails
        var invalidResp = await adminClient.PostAsJsonAsync("/api/v1/orders", new CreateOrderRequest(
            "No", "", Guid.Empty, OrderCategory.Software, OrderPriority.Low, DateTime.UtcNow.AddDays(-5), -10m, "ZZ"), JsonOptions);
        invalidResp.StatusCode.Should().Be(HttpStatusCode.BadRequest);
        invalidResp.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        // 2. Dapper Executive Dashboard KPIs return complete aggregates
        var dashboard = await adminClient.GetFromJsonAsync<ExecutiveDashboardDto>("/api/v1/dashboard/executive", JsonOptions);
        dashboard.Should().NotBeNull();
        dashboard!.TotalAnnualBudget.Should().BeGreaterThan(3_000_000m);
        dashboard.DepartmentUtilization.Should().HaveCount(4);
        dashboard.MonthlyCashflow.Should().HaveCount(12);

        // 3. CSV export returns valid text/csv with BOM & header
        var csvResp = await adminClient.GetAsync("/api/v1/orders/export/csv");
        csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
        csvResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");
        var csvText = await csvResp.Content.ReadAsStringAsync();
        csvText.Should().Contain("OrderNumber,Title,DepartmentCode");

        // 4. Role policy: FinancialAnalyst cannot approve orders (403 Forbidden)
        var (analystClient, _) = await CreateAuthenticatedClientAsync("fpna.analyst@opscore.local");
        var forbiddenResp = await analystClient.PostAsync($"/api/v1/orders/{Guid.NewGuid()}/approve", null);
        forbiddenResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 5. Webhook simulator rejects invalid HMAC signature (401 Unauthorized)
        using var badWebhookReq = new HttpRequestMessage(HttpMethod.Post, "/api/v1/webhooks/simulator/monday")
        {
            Content = new StringContent("{\"test\":true}", Encoding.UTF8, "application/json")
        };
        badWebhookReq.Headers.Add("X-OpsCore-Subscription-Id", "44444444-4444-4444-4444-444444444401");
        badWebhookReq.Headers.Add("X-OpsCore-Signature-256", "sha256=tampered_invalid_signature");

        var simResp = await adminClient.SendAsync(badWebhookReq);
        simResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);
    }
}
