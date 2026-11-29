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

    [Fact]
    public async Task AuditTrail_RecordsOrderApprovalAndTokenReuseDetection_AndExportsValidCsv()
    {
        // 1. Audit endpoints require authentication
        var anonClient = factory.CreateClient();
        var unauthResp = await anonClient.GetAsync("/api/v1/audit");
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Authenticate and approve a new operational order
        var (client, initialAuth) = await CreateAuthenticatedClientAsync();

        var createReq = new CreateOrderRequest(
            "Immutable Audit Compliance Storage",
            "Provision WORM compliance archive for enterprise audit telemetry.",
            DatabaseSeeder.DeptOpsId,
            OrderCategory.Compliance,
            OrderPriority.High,
            DateTime.UtcNow.AddDays(12),
            EstimatedAmount: 9_500m,
            Currency: "USD",
            Lines: null,
            SubmitImmediately: true);

        var createResp = await client.PostAsJsonAsync("/api/v1/orders", createReq, JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var createdOrder = await createResp.Content.ReadFromJsonAsync<OperationalOrderDetailDto>(JsonOptions);
        createdOrder.Should().NotBeNull();

        var approveResp = await client.PostAsync($"/api/v1/orders/{createdOrder!.Id}/approve", null);
        approveResp.StatusCode.Should().Be(HttpStatusCode.OK);

        // Query audit trail filtered for this Order.Approved event
        var approvalAudit = await client.GetFromJsonAsync<PagedResult<AuditEventDto>>(
            $"/api/v1/audit?category=Orders&action=Order.Approved&search={Uri.EscapeDataString(createdOrder.OrderNumber)}",
            JsonOptions);

        approvalAudit.Should().NotBeNull();
        approvalAudit!.Items.Should().ContainSingle(e =>
            e.Category == "Orders"
            && e.Action == "Order.Approved"
            && e.EntityType == "OperationalOrder"
            && e.EntityId == createdOrder.Id.ToString()
            && e.ActorEmail == "admin@opscore.local");

        var approvalEvent = approvalAudit.Items.Single();
        using (var metaDoc = JsonDocument.Parse(approvalEvent.MetadataJson))
        {
            metaDoc.RootElement.GetProperty("orderNumber").GetString().Should().Be(createdOrder.OrderNumber);
            metaDoc.RootElement.GetProperty("estimatedAmount").GetDecimal().Should().Be(9_500m);
        }

        // 3. Trigger refresh token rotation followed by replay attack to record Auth.TokenReuseDetected
        var rotateResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(initialAuth.RefreshToken), JsonOptions);
        rotateResp.StatusCode.Should().Be(HttpStatusCode.OK);

        var replayResp = await client.PostAsJsonAsync("/api/v1/auth/refresh", new RefreshTokenRequest(initialAuth.RefreshToken), JsonOptions);
        replayResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // Query audit trail for Auth.TokenReuseDetected event
        var reuseAudit = await client.GetFromJsonAsync<PagedResult<AuditEventDto>>(
            "/api/v1/audit?category=Auth&action=Auth.TokenReuseDetected",
            JsonOptions);

        reuseAudit.Should().NotBeNull();
        reuseAudit!.Items.Should().NotBeEmpty();
        reuseAudit.Items.Should().Contain(e =>
            e.Category == "Auth"
            && e.Action == "Auth.TokenReuseDetected"
            && e.EntityType == "RefreshToken"
            && e.ActorEmail == "admin@opscore.local");

        var reuseEvent = reuseAudit.Items.First();
        using (var reuseMeta = JsonDocument.Parse(reuseEvent.MetadataJson))
        {
            reuseMeta.RootElement.GetProperty("tokenFamilyId").GetString().Should().NotBeNullOrWhiteSpace();
        }

        // 4. Verify CSV export returns UTF-8 BOM, RFC 4180 headers, and both audit records
        var csvResp = await client.GetAsync("/api/v1/audit/export/csv");
        csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
        csvResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");

        var csvBytes = await csvResp.Content.ReadAsByteArrayAsync();
        csvBytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        var csvText = Encoding.UTF8.GetString(csvBytes.Skip(3).ToArray());
        csvText.Should().StartWith("Id,OccurredAtUtc,Category,Action,EntityType,EntityId,ActorName,ActorEmail,Summary,MetadataJson");
        csvText.Should().Contain("Order.Approved");
        csvText.Should().Contain(createdOrder.OrderNumber);
        csvText.Should().Contain("Auth.TokenReuseDetected");
    }

    [Fact]
    public async Task VendorGovernance_CreateRecordSpendCapViolationAuditTrailAndCsvExport_WorkEndToEnd()
    {
        // 1. Vendor endpoints require authentication
        var anonClient = factory.CreateClient();
        var unauthResp = await anonClient.GetAsync("/api/v1/vendors");
        unauthResp.StatusCode.Should().Be(HttpStatusCode.Unauthorized);

        // 2. Role policy: OperationsManager cannot create vendors (requires CanManageFinance)
        var (managerClient, _) = await CreateAuthenticatedClientAsync("ops.manager@opscore.local");
        var forbiddenResp = await managerClient.PostAsJsonAsync("/api/v1/vendors", new CreateVendorRequest(
            "VND-DENIED-01",
            "Unauthorized Creation Corp",
            "US-00-000001",
            "Software",
            VendorRiskRating.Low,
            50_000m,
            "ops@denied.example"), JsonOptions);
        forbiddenResp.StatusCode.Should().Be(HttpStatusCode.Forbidden);

        // 3. Authenticate as Admin and register a new vendor with $100,000 annual contract cap
        var (client, _) = await CreateAuthenticatedClientAsync();
        var vendorCode = $"VND-GOV-{Guid.NewGuid().ToString("N")[..6].ToUpperInvariant()}";
        var taxId = $"US-99-{Guid.NewGuid().ToString("N")[..7].ToUpperInvariant()}";

        var createReq = new CreateVendorRequest(
            vendorCode,
            "Vector Enterprise Storage LLC",
            taxId,
            "Infrastructure",
            VendorRiskRating.Medium,
            100_000m,
            "contracts@vectorstorage.example");

        var createResp = await client.PostAsJsonAsync("/api/v1/vendors", createReq, JsonOptions);
        createResp.StatusCode.Should().Be(HttpStatusCode.Created);
        var created = await createResp.Content.ReadFromJsonAsync<VendorDto>(JsonOptions);
        created.Should().NotBeNull();
        created!.Code.Should().Be(vendorCode);
        created.AnnualContractCap.Should().Be(100_000m);
        created.CommittedSpend.Should().Be(0m);
        created.RemainingCap.Should().Be(100_000m);
        created.CapUtilizationPercentage.Should().Be(0m);

        // 4. Update vendor metadata via PUT /api/v1/vendors/{id}
        var updateReq = new UpdateVendorRequest(
            "Vector Enterprise Cloud Storage LLC",
            "Cloud Infrastructure",
            VendorRiskRating.Low,
            100_000m,
            "billing@vectorstorage.example",
            true);
        var updateResp = await client.PutAsJsonAsync($"/api/v1/vendors/{created.Id}", updateReq, JsonOptions);
        updateResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var updated = await updateResp.Content.ReadFromJsonAsync<VendorDto>(JsonOptions);
        updated!.LegalName.Should().Be("Vector Enterprise Cloud Storage LLC");
        updated.RiskRating.Should().Be("Low");

        // 5. Record committed spend of $65,000 within annual contract cap
        var spendResp = await client.PostAsJsonAsync(
            $"/api/v1/vendors/{created.Id}/spend",
            new RecordVendorSpendRequest(65_000m, "PO-2026-9101", "Q4 regional storage expansion"),
            JsonOptions);
        spendResp.StatusCode.Should().Be(HttpStatusCode.OK);
        var afterSpend = await spendResp.Content.ReadFromJsonAsync<VendorDto>(JsonOptions);
        afterSpend!.CommittedSpend.Should().Be(65_000m);
        afterSpend.RemainingCap.Should().Be(35_000m);
        afterSpend.CapUtilizationPercentage.Should().Be(65.00m);

        // 6. Attempt to exceed annual contract cap ($65,000 + $40,000 > $100,000) -> 422 ProblemDetails
        var overCapResp = await client.PostAsJsonAsync(
            $"/api/v1/vendors/{created.Id}/spend",
            new RecordVendorSpendRequest(40_000m, "PO-2026-9102", "Exceeds annual contract ceiling"),
            JsonOptions);
        overCapResp.StatusCode.Should().Be(HttpStatusCode.UnprocessableEntity);
        overCapResp.Content.Headers.ContentType!.MediaType.Should().Be("application/problem+json");

        var problem = await overCapResp.Content.ReadFromJsonAsync<ProblemDetails>(JsonOptions);
        problem!.Extensions["errorCode"]!.ToString().Should().Be("vendor.contract_cap_exceeded");

        // Confirm committed spend was NOT modified on failed cap check
        var reloaded = await client.GetFromJsonAsync<VendorDto>($"/api/v1/vendors/{created.Id}", JsonOptions);
        reloaded!.CommittedSpend.Should().Be(65_000m);
        reloaded.RemainingCap.Should().Be(35_000m);

        // 7. Verify immutable Finance audit trail recorded Vendor.Created, Vendor.Updated, and Vendor.SpendRecorded
        var auditFeed = await client.GetFromJsonAsync<PagedResult<AuditEventDto>>(
            $"/api/v1/audit?category=Finance&entityType=Vendor&search={Uri.EscapeDataString(vendorCode)}",
            JsonOptions);
        auditFeed.Should().NotBeNull();
        auditFeed!.Items.Select(a => a.Action).Should().Contain(["Vendor.Created", "Vendor.Updated", "Vendor.SpendRecorded"]);

        var spendAudit = auditFeed.Items.Single(a => a.Action == "Vendor.SpendRecorded");
        spendAudit.EntityId.Should().Be(created.Id.ToString());
        spendAudit.ActorEmail.Should().Be("admin@opscore.local");
        using (var metaDoc = JsonDocument.Parse(spendAudit.MetadataJson))
        {
            metaDoc.RootElement.GetProperty("referenceCode").GetString().Should().Be("PO-2026-9101");
            metaDoc.RootElement.GetProperty("amount").GetDecimal().Should().Be(65_000m);
            metaDoc.RootElement.GetProperty("remainingCap").GetDecimal().Should().Be(35_000m);
        }

        // 8. Verify CSV export returns UTF-8 BOM, headers, seeded vendors, and newly created vendor
        var csvResp = await client.GetAsync("/api/v1/vendors/export/csv");
        csvResp.StatusCode.Should().Be(HttpStatusCode.OK);
        csvResp.Content.Headers.ContentType!.MediaType.Should().Be("text/csv");

        var csvBytes = await csvResp.Content.ReadAsByteArrayAsync();
        csvBytes.Take(3).Should().Equal(Encoding.UTF8.GetPreamble());
        var csvText = Encoding.UTF8.GetString(csvBytes.Skip(3).ToArray());
        csvText.Should().StartWith("Code,LegalName,TaxId,Category,RiskRating,AnnualContractCap,CommittedSpend,RemainingCap,CapUtilizationPercentage,ContactEmail,IsActive,CreatedAtUtc");
        csvText.Should().Contain(vendorCode);
        csvText.Should().Contain("VND-CLOUD-01");
        csvText.Should().Contain("65000.00,35000.00,65.00");
    }
}
