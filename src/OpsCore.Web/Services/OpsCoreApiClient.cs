using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using OpsCore.Application.Common;
using OpsCore.Application.DTOs;

namespace OpsCore.Web.Services;

public sealed class ApiCallException(int statusCode, string message) : Exception(message)
{
    public int StatusCode { get; } = statusCode;
}

public sealed class OpsCoreApiClient(HttpClient httpClient, AuthSessionState session)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public async Task<AuthResponse> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        using var response = await httpClient.PostAsJsonAsync("api/v1/auth/login", request, JsonOptions, ct);
        var auth = await ReadResponseAsync<AuthResponse>(response, ct);
        session.SetSession(auth);
        return auth;
    }

    public async Task LogoutAsync(CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(session.RefreshToken))
        {
            try
            {
                await SendAuthorizedAsync(HttpMethod.Post, "api/v1/auth/revoke", new RevokeTokenRequest(session.RefreshToken), ct);
            }
            catch
            {
                // Ignore network errors on logout and clear local session anyway.
            }
        }

        session.Clear();
    }

    public Task<ExecutiveDashboardDto> GetExecutiveDashboardAsync(int? fiscalYear, Guid? departmentId, CancellationToken ct = default)
    {
        var qs = BuildQuery(
            ("fiscalYear", fiscalYear?.ToString()),
            ("departmentId", departmentId?.ToString()));
        return GetJsonAsync<ExecutiveDashboardDto>($"api/v1/dashboard/executive{qs}", ct);
    }

    public Task<IReadOnlyList<DepartmentSummaryDto>> GetDepartmentsAsync(CancellationToken ct = default) =>
        GetJsonAsync<IReadOnlyList<DepartmentSummaryDto>>("api/v1/finance/departments", ct);

    public Task<DepartmentSummaryDto> AllocateBudgetAsync(AllocateBudgetRequest request, CancellationToken ct = default) =>
        PostJsonAsync<DepartmentSummaryDto>("api/v1/finance/departments/allocations", request, ct);

    public Task<PagedResult<FinancialLedgerEntryDto>> GetLedgerAsync(LedgerFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildQuery(
            ("departmentId", query.DepartmentId?.ToString()),
            ("entryType", query.EntryType?.ToString()),
            ("fiscalYear", query.FiscalYear?.ToString()),
            ("fiscalMonth", query.FiscalMonth?.ToString()),
            ("search", query.Search),
            ("page", query.Page.ToString()),
            ("pageSize", query.PageSize.ToString()));
        return GetJsonAsync<PagedResult<FinancialLedgerEntryDto>>($"api/v1/finance/ledger{qs}", ct);
    }

    public Task<byte[]> ExportLedgerCsvAsync(LedgerFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildQuery(
            ("departmentId", query.DepartmentId?.ToString()),
            ("entryType", query.EntryType?.ToString()),
            ("fiscalYear", query.FiscalYear?.ToString()),
            ("fiscalMonth", query.FiscalMonth?.ToString()),
            ("search", query.Search));
        return GetBytesAsync($"api/v1/finance/ledger/export/csv{qs}", ct);
    }

    public Task<PagedResult<OperationalOrderSummaryDto>> GetOrdersAsync(OrderFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildOrderQuery(query, includePaging: true);
        return GetJsonAsync<PagedResult<OperationalOrderSummaryDto>>($"api/v1/orders{qs}", ct);
    }

    public Task<OperationalOrderDetailDto> GetOrderByIdAsync(Guid id, CancellationToken ct = default) =>
        GetJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}", ct);

    public Task<OperationalOrderDetailDto> CreateOrderAsync(CreateOrderRequest request, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>("api/v1/orders", request, ct);

    public Task<OperationalOrderDetailDto> SubmitOrderAsync(Guid id, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}/submit", new { }, ct);

    public Task<OperationalOrderDetailDto> ApproveOrderAsync(Guid id, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}/approve", new { }, ct);

    public Task<OperationalOrderDetailDto> RejectOrderAsync(Guid id, string reason, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}/reject", new RejectOrderRequest(reason), ct);

    public Task<OperationalOrderDetailDto> StartOrderAsync(Guid id, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}/start", new { }, ct);

    public Task<OperationalOrderDetailDto> CompleteOrderAsync(Guid id, decimal actualAmount, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}/complete", new CompleteOrderRequest(actualAmount), ct);

    public Task<OperationalOrderDetailDto> CancelOrderAsync(Guid id, string reason, CancellationToken ct = default) =>
        PostJsonAsync<OperationalOrderDetailDto>($"api/v1/orders/{id}/cancel", new CancelOrderRequest(reason), ct);

    public Task<byte[]> ExportOrdersCsvAsync(OrderFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildOrderQuery(query, includePaging: false);
        return GetBytesAsync($"api/v1/orders/export/csv{qs}", ct);
    }

    public Task<IReadOnlyList<WebhookSubscriptionDto>> GetWebhookSubscriptionsAsync(CancellationToken ct = default) =>
        GetJsonAsync<IReadOnlyList<WebhookSubscriptionDto>>("api/v1/webhooks/subscriptions", ct);

    public Task<WebhookSubscriptionDto> CreateWebhookSubscriptionAsync(CreateWebhookSubscriptionRequest request, CancellationToken ct = default) =>
        PostJsonAsync<WebhookSubscriptionDto>("api/v1/webhooks/subscriptions", request, ct);

    public Task<WebhookSubscriptionDto> ToggleWebhookSubscriptionAsync(Guid id, bool isActive, CancellationToken ct = default) =>
        PatchJsonAsync<WebhookSubscriptionDto>($"api/v1/webhooks/subscriptions/{id}/toggle", new ToggleWebhookRequest(isActive), ct);

    public Task<WebhookDeliveryLogDto> TriggerTestWebhookAsync(Guid subscriptionId, CancellationToken ct = default) =>
        PostJsonAsync<WebhookDeliveryLogDto>($"api/v1/webhooks/subscriptions/{subscriptionId}/test", new { }, ct);

    public Task<IReadOnlyList<WebhookDeliveryLogDto>> GetWebhookDeliveriesAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken ct = default)
    {
        var qs = BuildQuery(("subscriptionId", subscriptionId?.ToString()), ("limit", limit.ToString()));
        return GetJsonAsync<IReadOnlyList<WebhookDeliveryLogDto>>($"api/v1/webhooks/deliveries{qs}", ct);
    }

    public Task<WebhookDeliveryLogDto> RetryWebhookDeliveryAsync(Guid deliveryId, CancellationToken ct = default) =>
        PostJsonAsync<WebhookDeliveryLogDto>($"api/v1/webhooks/deliveries/{deliveryId}/retry", new { }, ct);

    public Task<IReadOnlyList<WebhookDeliveryLogDto>> GetDeadLetterWebhooksAsync(Guid? subscriptionId = null, int limit = 50, CancellationToken ct = default)
    {
        var qs = BuildQuery(("subscriptionId", subscriptionId?.ToString()), ("limit", limit.ToString()));
        return GetJsonAsync<IReadOnlyList<WebhookDeliveryLogDto>>($"api/v1/webhooks/dlq{qs}", ct);
    }

    public Task<WebhookDeadLetterReplayResultDto> ReplayDeadLetterWebhookAsync(Guid deliveryId, CancellationToken ct = default) =>
        PostJsonAsync<WebhookDeadLetterReplayResultDto>($"api/v1/webhooks/dlq/{deliveryId}/replay", new { }, ct);

    public Task<PagedResult<AuditEventDto>> GetAuditEventsAsync(AuditFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildAuditQuery(query, includePaging: true);
        return GetJsonAsync<PagedResult<AuditEventDto>>($"api/v1/audit{qs}", ct);
    }

    public Task<byte[]> ExportAuditCsvAsync(AuditFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildAuditQuery(query, includePaging: false);
        return GetBytesAsync($"api/v1/audit/export/csv{qs}", ct);
    }

    public Task<PagedResult<VendorDto>> GetVendorsAsync(VendorFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildVendorQuery(query, includePaging: true);
        return GetJsonAsync<PagedResult<VendorDto>>($"api/v1/vendors{qs}", ct);
    }

    public Task<VendorDto> GetVendorByIdAsync(Guid id, CancellationToken ct = default) =>
        GetJsonAsync<VendorDto>($"api/v1/vendors/{id}", ct);

    public Task<VendorDto> CreateVendorAsync(CreateVendorRequest request, CancellationToken ct = default) =>
        PostJsonAsync<VendorDto>("api/v1/vendors", request, ct);

    public Task<VendorDto> UpdateVendorAsync(Guid id, UpdateVendorRequest request, CancellationToken ct = default) =>
        PutJsonAsync<VendorDto>($"api/v1/vendors/{id}", request, ct);

    public Task<VendorDto> RecordVendorSpendAsync(Guid id, RecordVendorSpendRequest request, CancellationToken ct = default) =>
        PostJsonAsync<VendorDto>($"api/v1/vendors/{id}/spend", request, ct);

    public Task<byte[]> ExportVendorsCsvAsync(VendorFilterQuery query, CancellationToken ct = default)
    {
        var qs = BuildVendorQuery(query, includePaging: false);
        return GetBytesAsync($"api/v1/vendors/export/csv{qs}", ct);
    }

    public Task<PortfolioForecastReportDto> GetPortfolioForecastAsync(int? fiscalYear = null, int? elapsedMonths = null, CancellationToken ct = default)
    {
        var qs = BuildQuery(
            ("fiscalYear", fiscalYear?.ToString()),
            ("elapsedMonths", elapsedMonths?.ToString()));
        return GetJsonAsync<PortfolioForecastReportDto>($"api/v1/forecast/portfolio{qs}", ct);
    }

    public Task<byte[]> ExportForecastCsvAsync(int? fiscalYear = null, int? elapsedMonths = null, CancellationToken ct = default)
    {
        var qs = BuildQuery(
            ("fiscalYear", fiscalYear?.ToString()),
            ("elapsedMonths", elapsedMonths?.ToString()));
        return GetBytesAsync($"api/v1/forecast/export/csv{qs}", ct);
    }

    public Task<IReadOnlyList<ApprovalPolicyDto>> GetApprovalPoliciesAsync(string? departmentCode = null, CancellationToken ct = default)
    {
        var qs = BuildQuery(("departmentCode", departmentCode));
        return GetJsonAsync<IReadOnlyList<ApprovalPolicyDto>>($"api/v1/approval-policies{qs}", ct);
    }

    public Task<ApprovalPolicyDto> CreateApprovalPolicyAsync(CreateApprovalPolicyRequest request, CancellationToken ct = default) =>
        PostJsonAsync<ApprovalPolicyDto>("api/v1/approval-policies", request, ct);

    public Task<ApprovalPolicyDto> ConfigureApprovalDelegationAsync(Guid policyId, ConfigureApprovalDelegationRequest request, CancellationToken ct = default) =>
        PutJsonAsync<ApprovalPolicyDto>($"api/v1/approval-policies/{policyId}/delegation", request, ct);

    public async Task<ApprovalPolicyDto> ClearApprovalDelegationAsync(Guid policyId, CancellationToken ct = default)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Delete, $"api/v1/approval-policies/{policyId}/delegation", null, ct);
        return await ReadResponseAsync<ApprovalPolicyDto>(response, ct);
    }

    public Task<ApprovalEvaluationResult> EvaluateApprovalAsync(EvaluateApprovalRequest request, CancellationToken ct = default) =>
        PostJsonAsync<ApprovalEvaluationResult>("api/v1/approval-policies/evaluate", request, ct);

    private async Task<T> GetJsonAsync<T>(string uri, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Get, uri, null, ct);
        return await ReadResponseAsync<T>(response, ct);
    }

    private async Task<T> PostJsonAsync<T>(string uri, object payload, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Post, uri, payload, ct);
        return await ReadResponseAsync<T>(response, ct);
    }

    private async Task<T> PutJsonAsync<T>(string uri, object payload, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Put, uri, payload, ct);
        return await ReadResponseAsync<T>(response, ct);
    }

    private async Task<T> PatchJsonAsync<T>(string uri, object payload, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Patch, uri, payload, ct);
        return await ReadResponseAsync<T>(response, ct);
    }

    private async Task<byte[]> GetBytesAsync(string uri, CancellationToken ct)
    {
        using var response = await SendAuthorizedAsync(HttpMethod.Get, uri, null, ct);
        if (!response.IsSuccessStatusCode)
        {
            await ThrowProblemAsync(response, ct);
        }

        return await response.Content.ReadAsByteArrayAsync(ct);
    }

    private async Task<HttpResponseMessage> SendAuthorizedAsync(HttpMethod method, string uri, object? payload, CancellationToken ct)
    {
        var response = await ExecuteOnceAsync(method, uri, payload, ct);

        if (response.StatusCode == HttpStatusCode.Unauthorized && !string.IsNullOrWhiteSpace(session.RefreshToken))
        {
            response.Dispose();
            if (await TryRefreshTokenAsync(ct))
            {
                return await ExecuteOnceAsync(method, uri, payload, ct);
            }

            session.Clear();
            throw new ApiCallException(401, "Your session expired. Please sign in again.");
        }

        return response;
    }

    private async Task<HttpResponseMessage> ExecuteOnceAsync(HttpMethod method, string uri, object? payload, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, uri);
        if (!string.IsNullOrWhiteSpace(session.AccessToken))
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", session.AccessToken);
        }

        if (payload is not null)
        {
            request.Content = new StringContent(JsonSerializer.Serialize(payload, JsonOptions), Encoding.UTF8, "application/json");
        }

        return await httpClient.SendAsync(request, ct);
    }

    private async Task<bool> TryRefreshTokenAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(session.RefreshToken))
        {
            return false;
        }

        using var response = await httpClient.PostAsJsonAsync(
            "api/v1/auth/refresh",
            new RefreshTokenRequest(session.RefreshToken),
            JsonOptions,
            ct);

        if (!response.IsSuccessStatusCode)
        {
            return false;
        }

        var refreshed = await response.Content.ReadFromJsonAsync<AuthResponse>(JsonOptions, ct);
        if (refreshed is null)
        {
            return false;
        }

        session.SetSession(refreshed);
        return true;
    }

    private static async Task<T> ReadResponseAsync<T>(HttpResponseMessage response, CancellationToken ct)
    {
        if (!response.IsSuccessStatusCode)
        {
            await ThrowProblemAsync(response, ct);
        }

        var result = await response.Content.ReadFromJsonAsync<T>(JsonOptions, ct);
        return result ?? throw new ApiCallException((int)response.StatusCode, "Empty JSON response received from API.");
    }

    private static async Task ThrowProblemAsync(HttpResponseMessage response, CancellationToken ct)
    {
        var raw = await response.Content.ReadAsStringAsync(ct);
        var message = $"API request failed with HTTP {(int)response.StatusCode}.";

        if (!string.IsNullOrWhiteSpace(raw))
        {
            try
            {
                using var doc = JsonDocument.Parse(raw);
                var root = doc.RootElement;
                if (root.TryGetProperty("errors", out var errors) && errors.ValueKind == JsonValueKind.Object)
                {
                    var items = errors.EnumerateObject()
                        .SelectMany(p => p.Value.EnumerateArray().Select(v => $"{p.Name}: {v.GetString()}"));
                    var joined = string.Join(" | ", items);
                    if (!string.IsNullOrWhiteSpace(joined))
                    {
                        message = joined;
                    }
                }
                else if (root.TryGetProperty("detail", out var detail) && !string.IsNullOrWhiteSpace(detail.GetString()))
                {
                    message = detail.GetString()!;
                }
                else if (root.TryGetProperty("title", out var title) && !string.IsNullOrWhiteSpace(title.GetString()))
                {
                    message = title.GetString()!;
                }
            }
            catch (JsonException)
            {
                message = raw.Length > 240 ? raw[..240] : raw;
            }
        }

        throw new ApiCallException((int)response.StatusCode, message);
    }

    private static string BuildOrderQuery(OrderFilterQuery q, bool includePaging) =>
        BuildQuery(
            ("search", q.Search),
            ("departmentId", q.DepartmentId?.ToString()),
            ("status", q.Status?.ToString()),
            ("priority", q.Priority?.ToString()),
            ("category", q.Category?.ToString()),
            ("minAmount", q.MinAmount?.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("maxAmount", q.MaxAmount?.ToString(System.Globalization.CultureInfo.InvariantCulture)),
            ("onlyOverdue", q.OnlyOverdue == true ? "true" : null),
            ("sortBy", q.SortBy),
            ("sortDesc", q.SortDesc ? "true" : "false"),
            ("page", includePaging ? q.Page.ToString() : null),
            ("pageSize", includePaging ? q.PageSize.ToString() : null));

    private static string BuildAuditQuery(AuditFilterQuery q, bool includePaging) =>
        BuildQuery(
            ("category", q.Category?.ToString()),
            ("action", q.Action),
            ("entityType", q.EntityType),
            ("search", q.Search),
            ("fromUtc", q.FromUtc?.ToString("O", System.Globalization.CultureInfo.InvariantCulture)),
            ("toUtc", q.ToUtc?.ToString("O", System.Globalization.CultureInfo.InvariantCulture)),
            ("page", includePaging ? q.Page.ToString() : null),
            ("pageSize", includePaging ? q.PageSize.ToString() : null));

    private static string BuildVendorQuery(VendorFilterQuery q, bool includePaging) =>
        BuildQuery(
            ("search", q.Search),
            ("riskRating", q.RiskRating?.ToString()),
            ("isActive", q.IsActive.HasValue ? (q.IsActive.Value ? "true" : "false") : null),
            ("page", includePaging ? q.Page.ToString() : null),
            ("pageSize", includePaging ? q.PageSize.ToString() : null));

    private static string BuildQuery(params (string Key, string? Value)[] pairs)
    {
        var encoded = pairs
            .Where(p => !string.IsNullOrWhiteSpace(p.Value))
            .Select(p => $"{Uri.EscapeDataString(p.Key)}={Uri.EscapeDataString(p.Value!)}")
            .ToArray();

        return encoded.Length == 0 ? string.Empty : "?" + string.Join("&", encoded);
    }
}
