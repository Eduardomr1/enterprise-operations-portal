using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace OpsCore.Api.Observability;

public sealed class OpsCoreMetrics : IDisposable
{
    public const string MeterName = "OpsCore.Operations";

    private readonly Meter _meter;
    private readonly Counter<long> _requestsObserved;
    private readonly Counter<long> _orderWorkflowEvents;
    private readonly Counter<long> _approvalEvaluations;
    private readonly Counter<long> _approvalsRouted;
    private readonly Counter<long> _webhookReplays;
    private readonly Histogram<double> _requestDurationMs;

    public OpsCoreMetrics()
    {
        _meter = new Meter(MeterName, "1.0.0");

        _requestsObserved = _meter.CreateCounter<long>(
            name: "opscore_requests_observed",
            unit: "{request}",
            description: "Total HTTP requests observed by OpsCore API.");

        _orderWorkflowEvents = _meter.CreateCounter<long>(
            name: "opscore_orders_workflow_events",
            unit: "{event}",
            description: "Operational order workflow transitions processed by OpsCore.");

        _approvalEvaluations = _meter.CreateCounter<long>(
            name: "opscore_approvals_evaluations",
            unit: "{evaluation}",
            description: "Approval policy evaluations executed by OpsCore.");

        _approvalsRouted = _meter.CreateCounter<long>(
            name: "opscore_approvals_routed",
            unit: "{approval}",
            description: "Approval policy routing decisions (including delegated and SoD-escalated routes).");

        _webhookReplays = _meter.CreateCounter<long>(
            name: "opscore_webhook_replay",
            unit: "{replay}",
            description: "Dead-letter webhook replay operations executed by OpsCore.");

        _requestDurationMs = _meter.CreateHistogram<double>(
            name: "opscore_api_request_duration_ms",
            unit: "ms",
            description: "Observed HTTP request latency in milliseconds.");
    }

    public void RecordRequest(string method, string path, int statusCode, double elapsedMs)
    {
        var tags = new TagList
        {
            { "http.method", method },
            { "http.route", path },
            { "http.status_class", $"{statusCode / 100}xx" }
        };

        _requestsObserved.Add(1, tags);
        _requestDurationMs.Record(elapsedMs, tags);
    }

    public void RecordOrderWorkflowEvent(string action)
    {
        _orderWorkflowEvents.Add(1, new KeyValuePair<string, object?>("action", action));
    }

    public void RecordApprovalEvaluation(string departmentCode, bool requiresExecutiveSignOff)
    {
        var tags = new TagList
        {
            { "department", departmentCode },
            { "executive_signoff", requiresExecutiveSignOff }
        };

        _approvalEvaluations.Add(1, tags);
    }

    public void RecordApprovalRouted(string departmentCode, string policyStatus, bool isDelegated, bool sodViolation)
    {
        var tags = new TagList
        {
            { "department", departmentCode },
            { "policy_status", policyStatus },
            { "delegated", isDelegated },
            { "sod_violation", sodViolation }
        };

        _approvalsRouted.Add(1, tags);
    }

    public void RecordWebhookReplay(string provider, string outcome)
    {
        var tags = new TagList
        {
            { "provider", provider },
            { "outcome", outcome }
        };

        _webhookReplays.Add(1, tags);
    }

    public void Dispose() => _meter.Dispose();
}
