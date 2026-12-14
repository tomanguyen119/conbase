using System.Security.Claims;
using System.Text.Json.Serialization;
using System.Threading.RateLimiting;
using Conbase.Api.Infrastructure;
using Conbase.Application;
using Conbase.Application.Abstractions;
using Conbase.Infrastructure;
using Conbase.Infrastructure.Bootstrap;
using Conbase.Infrastructure.Data;
using Conbase.Infrastructure.Security;
using Conbase.Shared;
using Dapper;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddConbaseInfrastructure(builder.Configuration);
builder.Services.AddConbaseApplication();

builder.Services.AddControllers()
    .AddJsonOptions(o => o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never)
    .ConfigureApiBehaviorOptions(o => o.InvalidModelStateResponseFactory = ctx =>
    {
        var details = ctx.ModelState.Where(kv => kv.Value?.Errors.Count > 0)
            .ToDictionary(kv => kv.Key, kv => kv.Value!.Errors.Select(e => string.IsNullOrEmpty(e.ErrorMessage) ? "Giá trị không hợp lệ." : e.ErrorMessage).ToArray());
        return new BadRequestObjectResult(new ApiResponse<object>(false, null,
            new ApiError("VALIDATION_ERROR", "Dữ liệu gửi lên không hợp lệ.", details), ctx.HttpContext.TraceIdentifier));
    });

// ---------------------------------------------------------------- authentication (JWT) + security stamp check
var jwt = builder.Configuration.GetSection("Jwt").Get<JwtOptions>() ?? new JwtOptions();
var signingKey = jwt.GetKey(); // fail fast at startup on a missing/short key instead of failing every request
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKey = signingKey,
        ValidateIssuerSigningKey = true,
        ValidateLifetime = true,
        ClockSkew = TimeSpan.FromSeconds(30),
        NameClaimType = "unique_name",
    };
    o.Events = new JwtBearerEvents
    {
        // Access tokens die immediately when the user is locked/disabled or the password changes (security stamp rotates).
        OnTokenValidated = async ctx =>
        {
            var uid = ctx.Principal?.FindFirstValue(ConbaseClaims.UserId);
            var stamp = ctx.Principal?.FindFirstValue(ConbaseClaims.SecurityStamp);
            var cache = ctx.HttpContext.RequestServices.GetRequiredService<IMemoryCache>();
            var key = $"stamp:{uid}";
            async Task<SessionState?> LoadAsync()
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<IDbSession>();
                var value = await db.Connection.QueryFirstOrDefaultAsync<SessionState?>("""
                    SELECT LOWER(REPLACE(CONVERT(nvarchar(36), u.SecurityStamp), '-', '')) AS Stamp, u.MustChangePassword, u.UserType
                    FROM core.AppUser u JOIN core.Tenant t ON t.Id = u.TenantId
                    WHERE u.Id = @uid AND u.IsDeleted = 0 AND u.Status = N'ACTIVE' AND u.IsLocked = 0 AND t.Status = N'ACTIVE'
                    """, new { uid = long.TryParse(uid, out var id) ? id : 0 });
                cache.Set(key, value, TimeSpan.FromSeconds(15));
                return value;
            }
            var fromCache = cache.TryGetValue(key, out SessionState? current);
            if (!fromCache) current = await LoadAsync();
            // A token issued after a password change carries the new stamp while the cache may still hold the old one:
            // re-check the database before rejecting, so fresh sessions work immediately and revoked ones still fail.
            else if (!string.Equals(current?.Stamp, stamp, StringComparison.OrdinalIgnoreCase)) current = await LoadAsync();
            if (current is null || !string.Equals(current.Stamp, stamp, StringComparison.OrdinalIgnoreCase)) ctx.Fail("Session revoked.");
            else
            {
                if (current.MustChangePassword) ctx.HttpContext.Items[PasswordChangeGate.ItemKey] = true;
                if (current.UserType == "CLIENT") ctx.HttpContext.Items[ClientIsolationGate.ItemKey] = true;
            }
        },
        OnChallenge = async ctx =>
        {
            ctx.HandleResponse();
            await ErrorHandlingMiddleware.WriteAsync(ctx.HttpContext, 401, new ApiError("UNAUTHORIZED", "Phiên đăng nhập không hợp lệ hoặc đã hết hạn."));
        },
        OnForbidden = ctx => ErrorHandlingMiddleware.WriteAsync(ctx.HttpContext, 403, new ApiError("FORBIDDEN", "Bạn không có quyền thực hiện thao tác này.")),
    };
});
builder.Services.AddAuthorization();

// ---------------------------------------------------------------- rate limiting
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.OnRejected = (ctx, _) => new ValueTask(ErrorHandlingMiddleware.WriteAsync(ctx.HttpContext, 429,
        new ApiError("RATE_LIMITED", "Quá nhiều yêu cầu, vui lòng thử lại sau.")));
    // Login: per-IP cap against password spraying (per-account lockout handles brute force on one user).
    // Sized for an office behind one NAT address. Refresh has its own, higher cap: every page load rotates the token.
    o.AddPolicy("auth", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimit:AuthPerMinute", 60), Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("refresh", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimit:RefreshPerMinute", 300), Window = TimeSpan.FromMinutes(1) }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirstValue(ConbaseClaims.UserId) ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimit:PerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod().WithExposedHeaders("Content-Disposition")));

builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(c =>
{
    c.SwaggerDoc("v1", new OpenApiInfo { Title = "CONBASE API", Version = "v1", Description = "Construction ERP & AI-powered management platform" });
    c.CustomSchemaIds(t => t.FullName!.Replace("+", "."));
    var scheme = new OpenApiSecurityScheme
    {
        Name = "Authorization", Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT", In = ParameterLocation.Header,
        Reference = new OpenApiReference { Type = ReferenceType.SecurityScheme, Id = "Bearer" },
    };
    c.AddSecurityDefinition("Bearer", scheme);
    c.AddSecurityRequirement(new OpenApiSecurityRequirement { [scheme] = [] });
    c.AddSecurityDefinition("Company", new OpenApiSecurityScheme { Name = CompanyContextMiddleware.Header, Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header });
});

var app = builder.Build();

// ---------------------------------------------------------------- database migration + bootstrap
var dbOptions = app.Services.GetRequiredService<DatabaseOptions>();
if (dbOptions.AutoMigrate)
{
    var applied = await app.Services.GetRequiredService<MigrationRunner>().RunAsync();
    app.Logger.LogInformation("Database migrations applied: {Count}", applied);
}
var bootstrapper = app.Services.GetRequiredService<Bootstrapper>();
await bootstrapper.SyncPermissionsAsync();
await bootstrapper.SeedFirstTenantAsync();
using (var scope = app.Services.CreateScope())
{
    // Tool registry: code is the source of truth, ai.Tool is its catalogue (prohibited categories are rejected by a CHECK constraint too)
    var tools = scope.ServiceProvider.GetServices<Conbase.Application.AiOs.AiTool>().Select(t => t.Definition).ToList();
    await scope.ServiceProvider.GetRequiredService<Conbase.Application.AiOs.IAiOsRepository>().SyncToolsAsync(tools);
}

app.UseMiddleware<ErrorHandlingMiddleware>();
app.Use(async (ctx, next) =>
{
    ctx.Response.Headers["X-Content-Type-Options"] = "nosniff";
    ctx.Response.Headers["X-Frame-Options"] = "DENY";
    ctx.Response.Headers["Referrer-Policy"] = "no-referrer";
    await next();
});
if (app.Configuration.GetValue("Swagger:Enabled", app.Environment.IsDevelopment()))
{
    app.UseSwagger();
    app.UseSwaggerUI();
}
app.UseCors();
app.UseAuthentication();
app.UseMiddleware<PasswordChangeGate>();
app.UseMiddleware<ClientIsolationGate>();
app.UseMiddleware<CompanyContextMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", async (IDbSession db) =>
{
    var ok = await db.Connection.ExecuteScalarAsync<int>("SELECT 1");
    return Results.Ok(new { status = ok == 1 ? "healthy" : "degraded", time = DateTime.UtcNow });
}).AllowAnonymous();

// Unknown API routes get a JSON 404 – never the SPA shell.
app.Map("/api/{**rest}", (HttpContext ctx) => Results.Json(
    new ApiResponse<object>(false, null, new ApiError("NOT_FOUND", "Không tìm thấy API."), ctx.TraceIdentifier), statusCode: StatusCodes.Status404NotFound))
   .AllowAnonymous();

// Serve the built SPA (web/ → wwwroot) when deployed on one host; client-side routes fall back to index.html.
app.UseDefaultFiles();
app.UseStaticFiles();
if (File.Exists(Path.Combine(app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot"), "index.html")))
    app.MapFallbackToFile("index.html");

await app.RunAsync();

public partial class Program;

internal sealed record SessionState(string Stamp, bool MustChangePassword, string UserType);
