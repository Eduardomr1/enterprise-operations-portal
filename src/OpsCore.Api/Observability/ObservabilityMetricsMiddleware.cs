using System.Diagnostics;

namespace OpsCore.Api.Observability;

public sealed class ObservabilityMetricsMiddleware(RequestDelegate next, OpsCoreMetrics metrics)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments("/metrics", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var started = Stopwatch.GetTimestamp();
        try
        {
            await next(context);
        }
        finally
        {
            var elapsedMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            var route = context.Request.Path.HasValue ? context.Request.Path.Value! : "/";
            metrics.RecordRequest(context.Request.Method, route, context.Response.StatusCode, elapsedMs);
        }
    }
}
