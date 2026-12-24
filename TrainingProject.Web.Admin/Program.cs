using TrainingProject.Web.Admin.Services;
using TrainingProject.Web.Common.Extensions;
using TrainingProject.Web.Common.Middleware;
using TrainingProject.Web.Common.Services;

var builder = WebApplication.CreateBuilder(args);

// Aspire service defaults: OTEL (incl. Azure Monitor when configured), health,
// service discovery, HTTP resilience.
builder.AddServiceDefaults();

// Shared web infrastructure (session, cookie auth, antiforgery, rate limiting, token storage)
builder.Services.AddWebCommonServices(
    builder.Configuration,
    builder.Environment,
    new WebCommonOptions
    {
        SessionCookieName = ".TrainingProject.Admin.Session",
        AuthCookieName = ".TrainingProject.Admin.Auth"
    });

// HTTP client
var apiBaseUrl = builder.Configuration["ApiSettings:BaseUrl"]
                 ?? throw new InvalidOperationException("ApiSettings:BaseUrl is not configured.");

builder.Services.AddHttpClient<IAdminApiClient, AdminApiClient>(
    client => { client.BaseAddress = new Uri(apiBaseUrl); });

// Register IAuthApiClient pointing to same instance as IAdminApiClient
builder.Services.AddScoped<IAuthApiClient>(
    sp => sp.GetRequiredService<IAdminApiClient>());

// MVC
builder.Services.AddControllersWithViews();

var app = builder.Build();

// Ensure SQL session cache table exists (production only)
await app.EnsureSessionCacheTableAsync();

// Security headers
app.UseSecurityHeaders();

// Pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseDefaultRequestLogging();
app.UseHttpsRedirection();
app.UseStaticFiles(new StaticFileOptions
{
    OnPrepareResponse = ctx => { ctx.Context.Response.Headers.CacheControl = "public, max-age=31536000"; }
});
app.UseRouting();
app.UseRateLimiter();
app.UseSession();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    "default",
    "{controller=Admin}/{action=Index}/{id?}");

// Aspire default endpoints (/health, /alive) — Development only by design.
app.MapDefaultEndpoints();

app.Run();
