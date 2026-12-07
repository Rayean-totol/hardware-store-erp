using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartBusinessHub.Api.Services;

namespace SmartBusinessHub.Api.Endpoints;

public static class EndpointHelpers
{
    public static RouteHandlerBuilder Perm(this RouteHandlerBuilder b, string permission) => b.RequireAuthorization("perm:" + permission);

    /// <summary>Business transaction: requires a valid license (and the module, when given). Enforced on the server.</summary>
    public static RouteHandlerBuilder Licensed(this RouteHandlerBuilder b, string? module = null) =>
        b.AddEndpointFilter(async (ctx, next) =>
        {
            var lic = ctx.HttpContext.RequestServices.GetRequiredService<LicenseService>();
            await lic.EnsureTransactionsAllowedAsync(module);
            return await next(ctx);
        });

    public static long UserId(this ClaimsPrincipal p) => long.Parse(p.FindFirstValue(ClaimTypes.NameIdentifier)!);

    public record Page<T>(List<T> Items, int Total, int PageNo, int PageSize);

    public static async Task<Page<T>> ToPageAsync<T>(this IQueryable<T> q, int? page, int? size)
    {
        var p = Math.Max(page ?? 1, 1); var s = Math.Clamp(size ?? 50, 1, 500);
        var total = await q.CountAsync();
        return new Page<T>(await q.Skip((p - 1) * s).Take(s).ToListAsync(), total, p, s);
    }

    public static void MapAllEndpoints(this WebApplication app)
    {
        var api = app.MapGroup("/api");
        AuthEndpoints.Map(api);
        AdminEndpoints.Map(api);
        CatalogEndpoints.Map(api);
        ImageImportEndpoints.Map(api);
        PartyEndpoints.Map(api);
        SalesEndpoints.Map(api);
        PurchaseEndpoints.Map(api);
        InventoryEndpoints.Map(api);
        AccountingEndpoints.Map(api);
        ReportEndpoints.Map(api);
    }
}

public class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> log)
{
    public async Task Invoke(HttpContext ctx)
    {
        try { await next(ctx); }
        catch (Exception ex) when (!ctx.Response.HasStarted)
        {
            var (status, code, message) = ex switch
            {
                BusinessException b => (400, b.Code, b.Message),
                NotFoundException n => (404, "not_found", n.Message),
                LicenseBlockedException l => (402, "license_required", l.Message),
                DbUpdateConcurrencyException => (409, "conflict", "This record was changed by someone else. Reload and try again."),
                DbUpdateException { InnerException: PostgresException { SqlState: "23505" } } => (409, "duplicate", "A record with the same unique value already exists."),
                BadHttpRequestException bad => (400, "bad_request", bad.Message),
                System.Text.Json.JsonException => (400, "bad_request", "The request data is not valid."),
                _ => (500, "server_error", "An unexpected error occurred. It has been logged."),
            };
            if (status == 500) log.LogError(ex, "Unhandled error on {Path}", ctx.Request.Path);
            ctx.Response.StatusCode = status;
            await ctx.Response.WriteAsJsonAsync(new { error = code, message });
        }
    }
}
