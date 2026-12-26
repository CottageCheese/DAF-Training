using System.Text;
using System.Threading.RateLimiting;
using Azure.Messaging.ServiceBus;
using Azure.Storage.Blobs;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.IdentityModel.Tokens;
using TrainingProject.Api.Certificates;
using TrainingProject.Api.Infrastructure;
using TrainingProject.Api.Messaging;
using TrainingProject.Api.Services;
using TrainingProject.Contracts;
using TrainingProject.Domain.Data;
using TrainingProject.Domain.Models.Domain;
using TrainingProject.Domain.Services;

// QuestPDF Community licence (free for revenue < $1M).
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

// Aspire service defaults: OTEL (incl. Azure Monitor when configured), health,
// service discovery, HTTP resilience.
builder.AddServiceDefaults();

// Database
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseSqlServer(
        builder.Configuration.GetConnectionString("DefaultConnection"),
        x => x.MigrationsAssembly("TrainingProject.Domain")));

// Identity
builder.Services.AddIdentityCore<ApplicationUser>(options =>
    {
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Password.RequiredLength = 8;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(5);
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.User.RequireUniqueEmail = true;
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders()
    .AddSignInManager();

// JWT Settings + Bearer
builder.Services.Configure<JwtSettings>(builder.Configuration.GetSection("JwtSettings"));

builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        var s = builder.Configuration.GetSection("JwtSettings").Get<JwtSettings>()!;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidateAudience = true,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            ValidIssuer = s.Issuer,
            ValidAudience = s.Audience,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(s.SecretKey)),
            ClockSkew = TimeSpan.Zero
        };
    });

// Rate limiting
builder.Services.AddRateLimiter(options =>
{
    options.AddFixedWindowLimiter("auth", limiterOptions =>
    {
        limiterOptions.PermitLimit = 10;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        limiterOptions.QueueLimit = 0;
    });
    // DLQ replay is expensive (up to 60s wall-clock, 5000 msgs per call) and admin-only.
    // Cap at 5 requests/min per admin to prevent accidental storm during incident response.
    options.AddFixedWindowLimiter("dlq-replay", limiterOptions =>
    {
        limiterOptions.PermitLimit = 5;
        limiterOptions.Window = TimeSpan.FromMinutes(1);
        limiterOptions.QueueProcessingOrder = QueueProcessingOrder.OldestFirst;
        limiterOptions.QueueLimit = 0;
    });
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
});

// CORS (Web frontend only)
var allowedOrigins = builder.Configuration.GetSection("AllowedOrigins").Get<string[]>()
                     ?? ["https://localhost:5001", "http://localhost:5000", "https://localhost:5003", "http://localhost:5002"];

builder.Services.AddCors(options =>
{
    options.AddDefaultPolicy(policy =>
        policy.WithOrigins(allowedOrigins)
            .WithMethods("GET", "POST", "PUT", "DELETE")
            .WithHeaders("Content-Type", "Authorization"));
});

// Application services
builder.Services.AddScoped<ITokenService, TokenService>();
builder.Services.AddScoped<ITrainingService, TrainingService>();
builder.Services.AddScoped<IAdminTrainingService, AdminTrainingService>();

// First-party metrics (training.attempts.completed, training.certificates.issued).
// Singleton Meter is picked up by OTEL via ServiceDefaults' AddMeter registration.
builder.Services.AddSingleton<TrainingProject.Domain.Observability.TrainingMetrics>();

// Alert routing. Teams webhook when Alerts:TeamsWebhookUrl is set, otherwise
// NullAlertNotifier logs at Warning. Critical events (OutboxDispatchJob EventId
// 9001 and future additions) call IAlertNotifier so the configured target
// decides whether to page a human.
builder.Services.Configure<TrainingProject.Api.Observability.AlertOptions>(builder.Configuration.GetSection("Alerts"));
var teamsWebhook = builder.Configuration["Alerts:TeamsWebhookUrl"];
if (!string.IsNullOrWhiteSpace(teamsWebhook))
{
    // Named client (not typed) so the notifier can be a singleton that
    // resolves a fresh HttpClient per NotifyAsync via IHttpClientFactory.
    // Typed clients register as transient, which combined with a singleton
    // facade would pin one HttpMessageHandler for the app's lifetime and
    // break the factory's handler rotation.
    builder.Services.AddHttpClient(TrainingProject.Api.Observability.TeamsWebhookAlertNotifier.HttpClientName);
    builder.Services.AddSingleton<TrainingProject.Api.Observability.IAlertNotifier,
        TrainingProject.Api.Observability.TeamsWebhookAlertNotifier>();
}
else
{
    builder.Services.AddSingleton<TrainingProject.Api.Observability.IAlertNotifier, TrainingProject.Api.Observability.NullAlertNotifier>();
}

// Caching
var cacheMode = builder.Configuration["Cache:Mode"] ?? "None";
switch (cacheMode.ToLowerInvariant())
{
    case "redis":
        var redisConnection = builder.Configuration.GetConnectionString("Redis")
                              ?? throw new InvalidOperationException(
                                  "Cache:Mode=Redis requires ConnectionStrings:Redis");
        builder.Services.AddStackExchangeRedisCache(options =>
        {
            options.Configuration = redisConnection;
            options.InstanceName = "TrainingProject:";
        });
        break;
    case "memory":
        builder.Services.AddDistributedMemoryCache();
        break;
    default: // "None"
        builder.Services.AddSingleton<IDistributedCache, NullDistributedCache>();
        break;
}

// Admin audit log retention (always on — audit log exists regardless of Service Bus)
var auditCleanupOptions = new TrainingProject.Api.Audit.AdminAuditCleanupOptions();
builder.Configuration.GetSection("AdminAudit:Cleanup").Bind(auditCleanupOptions);
builder.Services.AddSingleton(auditCleanupOptions);
builder.Services.AddSingleton<TrainingProject.Api.Audit.IAdminAuditCleanupJob, TrainingProject.Api.Audit.AdminAuditCleanupJob>();
builder.Services.AddHostedService<TrainingProject.Api.Audit.AdminAuditCleanupHostedService>();

// Certificate rendering (cheap, always registered)
builder.Services.AddSingleton<ICertificateRenderer, QuestPdfCertificateRenderer>();

// Email sender — MailKit SMTP when Smtp:Host set, otherwise no-op logger.
builder.Services.Configure<SmtpOptions>(builder.Configuration.GetSection("Smtp"));
var smtpHost = builder.Configuration["Smtp:Host"];
if (!string.IsNullOrWhiteSpace(smtpHost))
    builder.Services.AddSingleton<IEmailSender, MailKitSmtpEmailSender>();
else
    builder.Services.AddSingleton<IEmailSender, NullEmailSender>();

// Service Bus + certificate issuance (fan-out subscriber)
var serviceBusConnection = builder.Configuration.GetConnectionString("ServiceBus");
if (!string.IsNullOrWhiteSpace(serviceBusConnection))
{
    var serviceBusOptions = new ServiceBusClientOptions
    {
        RetryOptions =
        {
            Mode = ServiceBusRetryMode.Exponential,
            MaxRetries = 5,
            Delay = TimeSpan.FromMilliseconds(200),
            MaxDelay = TimeSpan.FromSeconds(10),
            TryTimeout = TimeSpan.FromSeconds(30)
        }
    };
    builder.Services.AddSingleton(new ServiceBusClient(serviceBusConnection, serviceBusOptions));
    builder.Services.AddSingleton(new Azure.Messaging.ServiceBus.Administration.ServiceBusAdministrationClient(serviceBusConnection));
    builder.Services.AddSingleton<ITrainingEventPublisher, ServiceBusTrainingEventPublisher>();
    builder.Services.AddScoped<IOutbox, DbOutbox>();
    builder.Services.AddSingleton<IOutboxDispatchJob, OutboxDispatchJob>();
    builder.Services.AddHostedService<OutboxDispatcher>();

    var cleanupOptions = new OutboxCleanupOptions();
    builder.Configuration.GetSection("Outbox:Cleanup").Bind(cleanupOptions);
    builder.Services.AddSingleton(cleanupOptions);
    builder.Services.AddSingleton<IOutboxCleanupJob, OutboxCleanupJob>();
    builder.Services.AddHostedService<OutboxCleanupHostedService>();
    builder.Services.Configure<MessagingConsumerOptions>(
        builder.Configuration.GetSection("Messaging:Consumer"));
    builder.Services.AddScoped<TrainingCompletionProcessor>();
    builder.Services.AddHostedService<TrainingCompletionConsumer>();

    // Blob storage for certificates. Azurite fallback when no connection string is configured.
    var blobConnection = builder.Configuration.GetConnectionString("BlobStorage");
    var effectiveBlobConnection = string.IsNullOrWhiteSpace(blobConnection)
        ? "UseDevelopmentStorage=true"
        : blobConnection;
    var certificateContainerName = builder.Configuration["Certificates:ContainerName"] ?? "certificates";

    builder.Services.AddSingleton(_ =>
    {
        var blobService = new BlobServiceClient(effectiveBlobConnection);
        var container = blobService.GetBlobContainerClient(certificateContainerName);
        container.CreateIfNotExists();
        return container;
    });
    builder.Services.AddSingleton<ICertificateStore, AzureBlobCertificateStore>();
    builder.Services.AddScoped<CertificateIssuanceProcessor>();
    builder.Services.AddHostedService<CertificateIssuanceConsumer>();
}
else
{
    builder.Services.AddSingleton<ITrainingEventPublisher, NullTrainingEventPublisher>();
    builder.Services.AddScoped<IOutbox, NullOutbox>();
}

// OpenTelemetry: AspNetCore/Http/Runtime instrumentation + OTLP + Azure Monitor
// are all wired by AddServiceDefaults(). Only the project-specific OutboxDispatchJob
// Meter needs to be added so its counters flow through the shared metrics pipeline.
builder.Services.AddOpenTelemetry()
    .WithMetrics(m => m
        .AddMeter(OutboxDispatchJob.Meter.Name)
        .AddMeter(TrainingProject.Api.Observability.SyntheticProbe.MeterName))
    .WithTracing(t => t.AddSource(OutboxDispatchJob.ActivitySource.Name));

// Synthetic readiness probe. Off by default — flip
// Observability:SyntheticProbe:Enabled=true per environment. Emits
// synthetic.probe.result + synthetic.probe.duration via the meter above.
builder.Services.Configure<TrainingProject.Api.Observability.SyntheticProbeOptions>(
    builder.Configuration.GetSection("Observability:SyntheticProbe"));
builder.Services.AddHostedService<TrainingProject.Api.Observability.SyntheticProbe>();

// Health checks. `ready` tag groups the dependency probes consumed by the
// readiness endpoint (/health/ready); orchestrators probe /alive (self-only)
// for liveness so the DB + Service Bus + Blob + cache calls below never
// run on the hot liveness path.
string[] readyTags = ["ready"];
string[] readyMessagingTags = ["ready", "messaging"];
builder.Services.AddHealthChecks()
    .AddDbContextCheck<ApplicationDbContext>(tags: readyTags)
    .AddCheck<MessagingHealthCheck>("messaging", tags: readyMessagingTags)
    .AddCheck<TrainingProject.Api.Infrastructure.BlobStorageHealthCheck>("blobStorage", tags: readyTags)
    .AddCheck<TrainingProject.Api.Infrastructure.DistributedCacheHealthCheck>("distributedCache", tags: readyTags);

// Problem Details (RFC 7807)
builder.Services.AddProblemDetails();

// Controllers
builder.Services.AddControllers(o => o.Filters.Add<DomainValidationExceptionFilter>());

var app = builder.Build();

// Fail fast if JWT secret is still a placeholder
if (!app.Environment.IsEnvironment("Testing"))
{
    var jwtKey = app.Configuration["JwtSettings:SecretKey"] ?? "";
    if (jwtKey.Contains("REPLACE", StringComparison.OrdinalIgnoreCase) || jwtKey.Length < 32)
        throw new InvalidOperationException(
            "JwtSettings:SecretKey must be a real secret (>=32 chars). "
            + "Set it via User Secrets or environment variable JwtSettings__SecretKey.");
}

// Database migration + seed
// Integration tests use a separate SQLite seed path in CustomWebApplicationFactory.
if (!app.Environment.IsEnvironment("Testing"))
{
    using var scope = app.Services.CreateScope();
    await SeedData.InitialiseAsync(scope.ServiceProvider);
}

// Security headers
app.Use(async (context, next) =>
{
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["X-Frame-Options"] = "DENY";
    context.Response.Headers["Referrer-Policy"] = "strict-origin-when-cross-origin";
    await next();
});

// Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler();
    app.UseHsts();
}

app.UseDefaultRequestLogging();
app.UseHttpsRedirection();
app.UseRouting();
// UseRateLimiter must run after UseRouting so endpoint-attached
// [EnableRateLimiting] metadata is visible when the limiter decides.
// Disabled in the test host: integration tests make many logins per factory
// and would otherwise exhaust the auth window. Tests that specifically
// exercise rate limiting opt in via a factory subclass.
if (!app.Environment.IsEnvironment("Testing")
    || app.Configuration.GetValue("RateLimit:Enabled", false))
{
    app.UseRateLimiter();
}
app.UseCors();
app.UseAuthentication();
app.UseBaggageFromUser();
app.UseAuthorization();
app.MapControllers();
// Custom health endpoints: use project-specific JSON response writer. These
// supersede the /health mapping ServiceDefaults would add, so we do NOT call
// app.MapDefaultEndpoints() here. Aliveness is covered by /health (self + DbContext).
app.MapHealthChecks("/health", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    ResponseWriter = TrainingProject.Api.Infrastructure.HealthCheckResponseWriter.WriteJsonAsync
});
// Readiness — every dependency probe tagged "ready". k8s / ACA / Aspire
// should point readinessProbe at this path and livenessProbe at /alive.
app.MapHealthChecks("/health/ready", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("ready"),
    ResponseWriter = TrainingProject.Api.Infrastructure.HealthCheckResponseWriter.WriteJsonAsync
});
app.MapHealthChecks("/health/messaging", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("messaging"),
    ResponseWriter = TrainingProject.Api.Infrastructure.HealthCheckResponseWriter.WriteJsonAsync
});
// Shallow liveness: only the "self" check registered by AddDefaultHealthChecks,
// so container orchestrators (k8s / ACA / Aspire tests) can probe readiness
// without triggering the DB + Service Bus admin API calls on /health.
app.MapHealthChecks("/alive", new Microsoft.AspNetCore.Diagnostics.HealthChecks.HealthCheckOptions
{
    Predicate = r => r.Tags.Contains("live"),
    ResponseWriter = TrainingProject.Api.Infrastructure.HealthCheckResponseWriter.WriteJsonAsync
});

app.Run();

public partial class Program
{
}
