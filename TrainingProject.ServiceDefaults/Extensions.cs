using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Diagnostics.HealthChecks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using System.Security.Claims;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.ServiceDiscovery;
using System.Globalization;
using OpenTelemetry;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using System.Diagnostics;
using Serilog;
using Serilog.Core;
using Serilog.Enrichers.Span;
using Serilog.Events;
using Serilog.Exceptions;

namespace Microsoft.Extensions.Hosting;

public static class Extensions
{
    private const string HealthEndpointPath = "/health";
    private const string AlivenessEndpointPath = "/alive";

    public static TBuilder AddServiceDefaults<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.ConfigureSerilog();

        builder.ConfigureOpenTelemetry();

        builder.AddDefaultHealthChecks();

        builder.Services.AddServiceDiscovery();

        // Service discovery applied to every HttpClient. Standard resilience
        // (retry + circuit breaker + 30s timeout) intentionally NOT added
        // globally: the Web/Web.Admin ApiClientBase handles 401 refresh and
        // relies on seeing the exact non-retried 401 status. Opt resilience
        // in per-client where it makes sense.
        builder.Services.ConfigureHttpClientDefaults(http =>
        {
            http.AddServiceDiscovery();
        });

        return builder;
    }

    public static TBuilder ConfigureSerilog<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // Serilog replaces the default ILogger pipeline so every log line
        // carries trace context (TraceId/SpanId from the ambient Activity)
        // + the ambient user/correlation scope. OpenTelemetry's logger
        // provider is kept alive via writeToProviders: true below, so logs
        // still fan out to OTLP / Azure Monitor alongside the console sink.
        // Console template differs by environment:
        //  - Development: dump full {Properties:j} for local debugging.
        //  - Non-dev (incl. Production): compact — Message + TraceId only.
        //    Container stdout still goes to the platform log driver and
        //    gets shipped to whatever ingests it, so we'd otherwise pay
        //    for the same enriched event twice (container-log pipeline +
        //    OTEL exporter). It also keeps request-log ClientIp / UserAgent
        //    out of the container-log stream — OTEL is still the source
        //    of truth, with ClientIp attached to the span there.
        var consoleTemplate = builder.Environment.IsDevelopment()
            ? "[{Timestamp:HH:mm:ss} {Level:u3}] {Message:lj} {Properties:j}{NewLine}{Exception}"
            : "[{Timestamp:HH:mm:ss} {Level:u3}] {TraceId} {Message:lj}{NewLine}{Exception}";

        var logger = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.FromLogContext()
            .Enrich.WithMachineName()
            // Explicit culture — satisfies CA1305 on the console sink and
            // pins timestamp formatting to the invariant culture so logs
            // don't drift when the host locale changes.
            .Enrich.WithEnvironmentName()
            .Enrich.WithSpan()
            .Enrich.With<ActivityBaggageEnricher>()
            .Enrich.WithExceptionDetails()
            .Enrich.WithProperty("Service", builder.Environment.ApplicationName)
            .WriteTo.Console(outputTemplate: consoleTemplate, formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();

        Log.Logger = logger;
        // Register Serilog as an ILoggerProvider alongside (not replacing)
        // the OpenTelemetry logger provider added in ConfigureOpenTelemetry.
        // Every ILogger<T> fans out to both: console/Serilog for devs, OTLP
        // + Azure Monitor for operators.
        builder.Services.AddSerilog(logger, dispose: true);

        return builder;
    }

    public static TBuilder ConfigureOpenTelemetry<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        var serviceName = builder.Configuration["Otel:ServiceName"] ?? builder.Environment.ApplicationName;

        builder.Logging.AddOpenTelemetry(logging =>
        {
            logging.IncludeFormattedMessage = true;
            logging.IncludeScopes = true;
        });

        builder.Services.AddOpenTelemetry()
            .ConfigureResource(r => r.AddService(serviceName))
            .WithMetrics(metrics =>
            {
                metrics.AddAspNetCoreInstrumentation()
                    .AddHttpClientInstrumentation()
                    .AddRuntimeInstrumentation()
                    // First-party meter for domain counters
                    // (training.attempts.completed, training.certificates.issued).
                    // Keep the literal here rather than referencing Domain so
                    // ServiceDefaults stays dependency-free from app projects.
                    .AddMeter("TrainingProject.Training");
            })
            .WithTracing(tracing =>
            {
                // Head sampler honours the W3C/OTel-standard OTEL_TRACES_SAMPLER
                // enum alongside OTEL_TRACES_SAMPLER_ARG, so operators can switch
                // strategies via the same env vars every OTel SDK recognises.
                // Default is ParentBased(TraceIdRatioBased) — upstream traceparent
                // decisions win so a sampled request stays whole across HTTP →
                // Service Bus → consumer; unparented roots roll the dice at the
                // configured ratio. Prod should pin the ratio low (e.g. 0.1 /
                // 0.05) via env var to cap OTLP/AppInsights ingestion cost.
                tracing.SetSampler(BuildSampler(builder.Configuration));

                tracing.AddSource(serviceName)
                    // Azure.Messaging.ServiceBus emits Producer/Consumer
                    // Activities on send + process, and propagates trace
                    // context via ApplicationProperties — picking these up
                    // joins outbox dispatch and consumer handlers to the
                    // originating HTTP trace end-to-end.
                    .AddSource("Azure.Messaging.ServiceBus")
                    // EF Core 7+ auto-emits spans on this source.
                    .AddSource("Microsoft.EntityFrameworkCore")
                    .AddAspNetCoreInstrumentation(o =>
                        o.Filter = context =>
                            !context.Request.Path.StartsWithSegments(HealthEndpointPath)
                            && !context.Request.Path.StartsWithSegments(AlivenessEndpointPath)
                    )
                    .AddHttpClientInstrumentation();
            });

        builder.AddOpenTelemetryExporters();

        return builder;
    }

    // Resolves the head sampler from OTEL_TRACES_SAMPLER (enum) +
    // OTEL_TRACES_SAMPLER_ARG (ratio). Legacy Otel:TracesSamplerArg config
    // key is still honoured for the ratio. Unknown sampler names fall back
    // to parentbased_traceidratio so a typo doesn't silently disable tracing.
    private static Sampler BuildSampler(IConfiguration configuration)
    {
        var samplerName = (configuration["OTEL_TRACES_SAMPLER"] ?? "parentbased_traceidratio")
            .Trim()
            .ToLowerInvariant();

        var samplerArg = configuration["OTEL_TRACES_SAMPLER_ARG"]
            ?? configuration["Otel:TracesSamplerArg"];
        var ratio = double.TryParse(samplerArg, NumberStyles.Float, CultureInfo.InvariantCulture, out var r)
            ? Math.Clamp(r, 0.0, 1.0)
            : 1.0;

        return samplerName switch
        {
            "always_on" => new AlwaysOnSampler(),
            "always_off" => new AlwaysOffSampler(),
            "traceidratio" => new TraceIdRatioBasedSampler(ratio),
            "parentbased_always_on" => new ParentBasedSampler(new AlwaysOnSampler()),
            "parentbased_always_off" => new ParentBasedSampler(new AlwaysOffSampler()),
            _ => new ParentBasedSampler(new TraceIdRatioBasedSampler(ratio)),
        };
    }

    private static TBuilder AddOpenTelemetryExporters<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        // OTLP exporter. Honours the Aspire-standard OTEL_EXPORTER_OTLP_ENDPOINT
        // and the legacy Otel:OtlpEndpoint config key (preserved from the pre-
        // Aspire Api wiring to avoid breaking existing deployments).
        var otlpEndpoint = builder.Configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]
            ?? builder.Configuration["Otel:OtlpEndpoint"];
        if (!string.IsNullOrWhiteSpace(otlpEndpoint))
        {
            builder.Services.AddOpenTelemetry().UseOtlpExporter();
        }

        // Azure Monitor / Application Insights exporter. Gated on either the
        // standard APPLICATIONINSIGHTS_CONNECTION_STRING env var or the
        // ApplicationInsights:ConnectionString config key. Absent → no-op.
        // Note: if BOTH OTLP and Azure Monitor are configured, every signal
        // is double-exported (intended for Aspire-in-Azure scenarios; be
        // deliberate about cost in local dev).
        var aiConnection = builder.Configuration["APPLICATIONINSIGHTS_CONNECTION_STRING"]
            ?? builder.Configuration["ApplicationInsights:ConnectionString"];
        if (!string.IsNullOrWhiteSpace(aiConnection))
        {
            builder.Services.AddOpenTelemetry().UseAzureMonitor(o =>
            {
                o.ConnectionString = aiConnection;
            });
        }

        return builder;
    }

    public static TBuilder AddDefaultHealthChecks<TBuilder>(this TBuilder builder) where TBuilder : IHostApplicationBuilder
    {
        builder.Services.AddHealthChecks()
            .AddCheck("self", () => HealthCheckResult.Healthy(), ["live"]);

        return builder;
    }

    public static WebApplication UseDefaultRequestLogging(this WebApplication app)
    {
        // Emit one structured log per HTTP request (method, path, status,
        // elapsed). Serilog picks up the ambient Activity automatically, so
        // each entry carries TraceId + SpanId. Opt out of noisy health-probe
        // paths — they'd otherwise dominate the log volume on a healthy app.
        app.UseSerilogRequestLogging(opts =>
        {
            opts.GetLevel = (ctx, elapsed, ex) =>
            {
                var path = ctx.Request.Path.Value ?? string.Empty;
                if (path.StartsWith("/health", StringComparison.OrdinalIgnoreCase)
                    || path.StartsWith("/alive", StringComparison.OrdinalIgnoreCase))
                {
                    return Serilog.Events.LogEventLevel.Verbose;
                }
                return ex is not null || ctx.Response.StatusCode >= 500
                    ? Serilog.Events.LogEventLevel.Error
                    : Serilog.Events.LogEventLevel.Information;
            };
            opts.EnrichDiagnosticContext = (diag, ctx) =>
            {
                // Prefer NameIdentifier (JWT sub / Identity GUID) over Identity.Name:
                // the latter is DisplayName on the MVC cookie principal and
                // email on the API JWT principal, both PII. UserId lands on
                // every request log line + fans out to OTLP / Azure Monitor.
                diag.Set("UserId", ctx.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? "anonymous");
                diag.Set("ClientIp", ctx.Connection.RemoteIpAddress?.ToString() ?? "-");
                diag.Set("UserAgent", ctx.Request.Headers.UserAgent.ToString());
            };
        });

        return app;
    }

    public static WebApplication MapDefaultEndpoints(this WebApplication app)
    {
        // Development-only: exposing health/liveness publicly in prod leaks
        // information. Api keeps its own authenticated /health mapping so
        // does not call MapDefaultEndpoints; Web + Web.Admin get the pair
        // only in dev. In production neither Web nor Admin exposes a
        // liveness endpoint.
        if (app.Environment.IsDevelopment())
        {
            app.MapHealthChecks(HealthEndpointPath);
            app.MapHealthChecks(AlivenessEndpointPath, new HealthCheckOptions
            {
                Predicate = r => r.Tags.Contains("live")
            });
        }

        return app;
    }

    public static WebApplication UseBaggageFromUser(this WebApplication app)
    {
        // Stamp the authenticated user id onto Activity.Baggage so downstream
        // services (Service Bus consumers, outbound HTTP) see "user.id" in
        // their own traces + logs. Azure.Messaging.ServiceBus propagates
        // W3C traceparent + baggage via ApplicationProperties automatically;
        // the matching Serilog enricher below surfaces baggage into every
        // log entry. Run after UseAuthentication so ctx.User is populated.
        //
        // Use NameIdentifier (JWT `sub` / AspNet Identity GUID), NEVER
        // Identity.Name — on the Web MVC cookie principal Name is
        // DisplayName, on the API JWT principal it can be email. Baggage
        // is exported via OTLP and Azure Monitor and written to every log
        // line, so a name/email here is a PII leak on every request.
        app.Use(async (context, next) =>
        {
            var activity = Activity.Current;
            if (activity is not null)
            {
                var userId = context.User?.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!string.IsNullOrEmpty(userId))
                {
                    activity.AddBaggage("user.id", userId);
                }
            }
            await next();
        });

        return app;
    }
}

internal sealed class ActivityBaggageEnricher : ILogEventEnricher
{
    // Surfaces every baggage entry on the ambient Activity as a log
    // property. Combined with UseBaggageFromUser, consumer logs on the
    // far side of a Service Bus publish automatically carry "user.id"
    // even though the consumer never saw the HTTP request.
    public void Enrich(LogEvent logEvent, ILogEventPropertyFactory factory)
    {
        var baggage = Activity.Current?.Baggage;
        if (baggage is null) return;

        foreach (var (key, value) in baggage)
        {
            if (value is null) continue;
            logEvent.AddPropertyIfAbsent(factory.CreateProperty(key, value));
        }
    }
}
