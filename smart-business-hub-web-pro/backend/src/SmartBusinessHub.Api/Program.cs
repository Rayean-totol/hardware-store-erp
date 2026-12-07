using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Serilog;
using SmartBusinessHub.Api;
using SmartBusinessHub.Api.Data;
using SmartBusinessHub.Api.Domain;
using SmartBusinessHub.Api.Endpoints;
using SmartBusinessHub.Api.Services;

if (args.Length > 0 && args[0] == "provision") return await Provisioner.RunAsync(args[1..]);

var builder = WebApplication.CreateBuilder(new WebApplicationOptions { Args = args, ContentRootPath = AppContext.BaseDirectory });
builder.Host.UseWindowsService(o => o.ServiceName = "SBHWebPro");

var dataRoot = Environment.GetEnvironmentVariable("SBH_DATA_ROOT") ?? builder.Configuration["Storage:DataRoot"] ?? AppPaths.DefaultDataRoot();
var paths = new AppPaths(dataRoot);
// Installation-specific settings written by the installer / management panel (connection string, port, LAN).
builder.Configuration.AddJsonFile(Path.Combine(paths.DataRoot, "config", "server.json"), optional: true, reloadOnChange: false);
builder.Configuration.AddEnvironmentVariables("SBH_");

builder.Host.UseSerilog((ctx, lc) => lc.ReadFrom.Configuration(ctx.Configuration).MinimumLevel.Information()
    .MinimumLevel.Override("Microsoft.AspNetCore", Serilog.Events.LogEventLevel.Warning)
    .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
    .WriteTo.Console()
    .WriteTo.File(Path.Combine(paths.Logs, "server-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 30));

var port = builder.Configuration.GetValue("Server:Port", 5080);
var lan = builder.Configuration.GetValue("Server:LanEnabled", false);
if (!builder.Environment.IsEnvironment("Testing"))
    builder.WebHost.ConfigureKestrel(k =>
    {
        k.Limits.MaxRequestBodySize = 60 * 1024 * 1024;
        if (lan) k.ListenAnyIP(port); else k.Listen(IPAddress.Loopback, port);
        var httpsPort = builder.Configuration.GetValue<int?>("Server:HttpsPort");
        var cert = builder.Configuration["Server:CertificatePath"];
        if (httpsPort is int hp && !string.IsNullOrEmpty(cert) && File.Exists(cert))
        {
            void Https(Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions o) => o.UseHttps(cert, builder.Configuration["Server:CertificatePassword"]);
            if (lan) k.ListenAnyIP(hp, Https); else k.Listen(IPAddress.Loopback, hp, Https);
        }
    });

var cs = builder.Configuration.GetConnectionString("Main") ?? throw new InvalidOperationException("ConnectionStrings:Main is not configured.");
builder.Services.AddSingleton(paths);
builder.Services.AddSingleton(new DatabaseTarget(cs, paths));
builder.Services.AddDbContext<AppDbContext>((sp, o) => o.UseNpgsql(sp.GetRequiredService<DatabaseTarget>().ConnectionString).UseSnakeCaseNamingConvention());
builder.Services.AddMemoryCache();
var dp = builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(paths.Keys)).SetApplicationName("SmartBusinessHubWebPro");
if (OperatingSystem.IsWindows()) dp.ProtectKeysWithDpapi(protectToLocalMachine: true);
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddScoped<AuditService>();
builder.Services.AddScoped<NumberingService>();
builder.Services.AddScoped<SettingsService>();
builder.Services.AddScoped<StockService>();
builder.Services.AddScoped<LedgerService>();
builder.Services.AddScoped<SalesService>();
builder.Services.AddScoped<PurchaseService>();
builder.Services.AddScoped<InventoryService>();
builder.Services.AddScoped<FinanceService>();
builder.Services.AddScoped<ProductService>();
builder.Services.AddScoped<ReportService>();
builder.Services.AddScoped<AuthService>();
builder.Services.AddScoped<SystemSeeder>();
builder.Services.AddSingleton<FileStorage>();
builder.Services.AddSingleton<LicenseService>();
builder.Services.AddSingleton<BackupService>();
builder.Services.AddHostedService<ScheduledBackupWorker>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();

builder.Services.AddAuthentication(AuthConstants.Scheme).AddScheme<AuthenticationSchemeOptions, SessionAuthHandler>(AuthConstants.Scheme, null);
builder.Services.AddSingleton<IAuthorizationPolicyProvider, PermissionPolicyProvider>();
builder.Services.AddAuthorization(o =>
{
    // Deny by default: every endpoint requires a signed-in user unless it is explicitly marked AllowAnonymous.
    o.FallbackPolicy = new AuthorizationPolicyBuilder(AuthConstants.Scheme).RequireAuthenticatedUser().Build();
});

builder.Services.ConfigureHttpJsonOptions(o =>
{
    o.SerializerOptions.PropertyNamingPolicy = JsonNamingPolicy.CamelCase;
    o.SerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
    o.SerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    o.SerializerOptions.NumberHandling = JsonNumberHandling.AllowReadingFromString;
});

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", ctx => RateLimitPartition.GetFixedWindowLimiter(ctx.Connection.RemoteIpAddress?.ToString() ?? "x",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("Security:LoginAttemptsPerMinute", 10), Window = TimeSpan.FromMinutes(1) }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "x", _ => new FixedWindowRateLimiterOptions { PermitLimit = 1200, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

// ------------------------------------------------------------------ database: additive migrations + system data
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
    var applied = (await db.Database.GetAppliedMigrationsAsync()).ToList();
    if (pending.Count > 0 && applied.Count > 0 && !app.Environment.IsEnvironment("Testing"))
    {
        // Upgrade of an existing installation: take a safety backup before changing the schema.
        try { await app.Services.GetRequiredService<BackupService>().CreateAsync("pre_upgrade", null); }
        catch (Exception ex) { app.Logger.LogError(ex, "Pre-upgrade backup failed; upgrade aborted to protect data."); throw; }
    }
    await db.Database.MigrateAsync();
    await scope.ServiceProvider.GetRequiredService<SystemSeeder>().SeedAsync();
}
if (args.Contains("--migrate-only")) return 0;

app.UseForwardedHeaders(new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto });
app.UseMiddleware<ErrorHandlingMiddleware>();
app.Use(async (ctx, next) =>
{
    var h = ctx.Response.Headers;
    h["X-Content-Type-Options"] = "nosniff";
    h["X-Frame-Options"] = "DENY";
    h["Referrer-Policy"] = "same-origin";
    h["Permissions-Policy"] = "camera=(self), microphone=(), geolocation=()";
    h["Content-Security-Policy"] = "default-src 'self'; img-src 'self' data: blob:; style-src 'self' 'unsafe-inline'; script-src 'self' 'wasm-unsafe-eval'; " +
                                   "worker-src 'self' blob:; connect-src 'self' blob: data:; font-src 'self' data:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    // CSRF: state-changing API calls must carry a custom header, which browsers never attach cross-site
    // without a CORS preflight (and no cross-origin requests are allowed). Session cookie is SameSite=Strict too.
    if (ctx.Request.Path.StartsWithSegments("/api") && !HttpMethods.IsGet(ctx.Request.Method) && !HttpMethods.IsHead(ctx.Request.Method)
        && !HttpMethods.IsOptions(ctx.Request.Method) && ctx.Request.Headers[AuthConstants.CsrfHeader] != "1")
    {
        ctx.Response.StatusCode = 403;
        await ctx.Response.WriteAsJsonAsync(new { error = "csrf", message = "Missing request verification header." });
        return;
    }
    await next();
});
app.UseRateLimiter();
app.UseDefaultFiles();
var contentTypes = new Microsoft.AspNetCore.StaticFiles.FileExtensionContentTypeProvider();
// Offline OCR / PDF reading assets (served locally, never from the internet).
contentTypes.Mappings[".mjs"] = "text/javascript";
contentTypes.Mappings[".bcmap"] = "application/octet-stream";
contentTypes.Mappings[".pfb"] = "application/octet-stream";
contentTypes.Mappings[".wasm"] = "application/wasm";
contentTypes.Mappings[".gz"] = "application/gzip";
app.UseStaticFiles(new StaticFileOptions
{
    ContentTypeProvider = contentTypes,
    OnPrepareResponse = c =>
    {
        if (c.File.Name is "sw.js" or "index.html" or "manifest.webmanifest") c.Context.Response.Headers.CacheControl = "no-cache";
        else if (c.Context.Request.Path.StartsWithSegments("/assets")) c.Context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
    },
});
app.UseAuthentication();
app.UseAuthorization();

app.MapAllEndpoints();
app.MapFallback(async ctx =>
{
    if (ctx.Request.Path.StartsWithSegments("/api")) { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsJsonAsync(new { error = "not_found", message = "Not found." }); return; }
    var index = Path.Combine(app.Environment.WebRootPath ?? Path.Combine(AppContext.BaseDirectory, "wwwroot"), "index.html");
    if (File.Exists(index)) { ctx.Response.ContentType = "text/html; charset=utf-8"; ctx.Response.Headers.CacheControl = "no-cache"; await ctx.Response.SendFileAsync(index); }
    else { ctx.Response.StatusCode = 404; await ctx.Response.WriteAsync("Frontend not built."); }
}).AllowAnonymous();

app.Logger.LogInformation("Smart Business Hub Web Pro {Version} listening on port {Port} (LAN {Lan}); data: {Data}", AppInfo.Version, port, lan, paths.DataRoot);
await app.RunAsync();
return 0;

public partial class Program;
