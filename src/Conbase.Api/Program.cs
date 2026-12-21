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
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi.Models;

// operator step (V095): print a new VAPID key pair for Web Push to the console (not to the log) and exit; store it in Push:VapidPublicKey /
// Push:VapidPrivateKey of the server's secret configuration
if (args.Contains("--generate-vapid-keys", StringComparer.OrdinalIgnoreCase))
{
    var (vapidPublic, vapidPrivate) = Conbase.Infrastructure.Services.WebPushCrypto.GenerateVapidKeys();
    Console.WriteLine($"Push__VapidPublicKey={vapidPublic}");
    Console.WriteLine($"Push__VapidPrivateKey={vapidPrivate}");
    return;
}
var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUser, HttpCurrentUser>();
builder.Services.AddConbaseInfrastructure(builder.Configuration);
builder.Services.AddConbaseApplication();

builder.Services.AddScoped<ModuleGateFilter>();
builder.Services.AddControllers(o => o.Filters.AddService<ModuleGateFilter>()) // Đợt 5: switched-off modules answer 403 MODULE_DISABLED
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
var validationKeys = jwt.GetValidationKeys(); // fail fast at startup on a missing/short key instead of failing every request
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(o =>
{
    o.MapInboundClaims = false;
    o.TokenValidationParameters = new TokenValidationParameters
    {
        ValidIssuer = jwt.Issuer,
        ValidAudience = jwt.Audience,
        IssuerSigningKeys = validationKeys, // [current, ...previous] – rotation without signing everyone out
        ValidateIssuerSigningKey = true,
        ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
        RequireExpirationTime = true,
        RequireSignedTokens = true,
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
            var key = SessionCacheKeys.Stamp(long.TryParse(uid, out var parsedUid) ? parsedUid : 0);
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
            if (current is null || !string.Equals(current.Stamp, stamp, StringComparison.OrdinalIgnoreCase))
            {
                ctx.Fail("Session revoked.");
                return;
            }
            if (current.MustChangePassword) ctx.HttpContext.Items[PasswordChangeGate.ItemKey] = true;
            if (current.UserType == "CLIENT") ctx.HttpContext.Items[ClientIsolationGate.ItemKey] = true;

            // Session check (sid = refresh-token family): a revoked or expired session stops its access tokens within the cache window
            // (15 s; at once on the instance that revoked it, which drops the entry). Tokens issued before sessions existed carry no sid.
            var sidClaim = ctx.Principal?.FindFirstValue(ConbaseClaims.SessionId);
            if (sidClaim is null) return;
            if (!Guid.TryParseExact(sidClaim, "N", out var sid))
            {
                ctx.Fail("Invalid session.");
                return;
            }
            var sessionKey = SessionCacheKeys.Session(sid);
            if (!cache.TryGetValue(sessionKey, out SessionCheck? session))
            {
                var db = ctx.HttpContext.RequestServices.GetRequiredService<IDbSession>();
                session = await db.Connection.QueryFirstOrDefaultAsync<SessionCheck>("""
                    SELECT UserId, CAST(CASE WHEN RevokedAt IS NULL AND ExpiresAt > sysutcdatetime() THEN 1 ELSE 0 END AS bit) AS Active, MfaEnrollRequired
                    FROM sec.UserSession WHERE SessionId = @sid
                    """, new { sid });
                cache.Set(sessionKey, session, TimeSpan.FromSeconds(15));
            }
            if (session is null || !session.Active || session.UserId.ToString() != uid) ctx.Fail("Session revoked.");
            else if (session.MfaEnrollRequired) ctx.HttpContext.Items[MfaEnrollmentGate.ItemKey] = true;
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

// BAD-032 (R-D402-1): compress JSON / SPA assets in the app itself (in-process IIS sends every request here, and IIS 10 has no
// built-in brotli). Fastest level: large estimate sheets (tens of MB) must not cost seconds of CPU. Off switch: ResponseCompression:Enabled=false.
var compressionOn = builder.Configuration.GetValue("ResponseCompression:Enabled", true);
if (compressionOn)
{
    builder.Services.AddResponseCompression(o =>
    {
        o.EnableForHttps = true; // responses carrying secrets are excluded by path below (BREACH)
        o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProvider>();
        o.Providers.Add<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProvider>();
        o.MimeTypes = Microsoft.AspNetCore.ResponseCompression.ResponseCompressionDefaults.MimeTypes.Concat(["image/svg+xml", "application/wasm"]);
    });
    builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.BrotliCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
    builder.Services.Configure<Microsoft.AspNetCore.ResponseCompression.GzipCompressionProviderOptions>(o => o.Level = System.IO.Compression.CompressionLevel.Fastest);
}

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
    // QR sign-in: a desktop polls about every 2 s while its code lives (90 s)
    o.AddPolicy("qrpoll", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimit:QrPollPerMinute", 240), Window = TimeSpan.FromMinutes(1) }));
    // SePay webhooks: one call per transaction, retried by SePay; generous per address, a cap against a flood with guessed keys
    o.AddPolicy("webhook", ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimit:WebhookPerMinute", 300), Window = TimeSpan.FromMinutes(1) }));
    o.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(ctx => RateLimitPartition.GetFixedWindowLimiter(
        ctx.User.FindFirstValue(ConbaseClaims.UserId) ?? ctx.Connection.RemoteIpAddress?.ToString() ?? "anon",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = builder.Configuration.GetValue("RateLimit:PerMinute", 600), Window = TimeSpan.FromMinutes(1) }));
});

builder.Services.AddCors(o => o.AddDefaultPolicy(p => p
    .WithOrigins(builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [])
    .AllowAnyHeader().AllowAnyMethod().WithExposedHeaders(["Content-Disposition", "X-Content-SHA256", .. ExportResults.ExposedHeaders])));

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
// stored files are never static files (spec N §41): refuse to start with the storage root inside the web root
StorageExposureCheck.Ensure(app.Services.GetRequiredService<Conbase.Infrastructure.Services.FileStorageOptions>().RootPath, app.Environment.WebRootPath,
    app.Environment.ContentRootPath);

// ---------------------------------------------------------------- database migration + bootstrap
var dbOptions = app.Services.GetRequiredService<DatabaseOptions>();
var migrator = app.Services.GetRequiredService<MigrationRunner>();
// deployment step: `dotnet Conbase.Api.dll --migrate` applies migrations with Database:MigrationConnectionString and exits
var migrateOnly = args.Contains("--migrate", StringComparer.OrdinalIgnoreCase);
if (dbOptions.AutoMigrate || migrateOnly)
{
    var applied = await migrator.RunAsync();
    app.Logger.LogInformation("Database migrations applied: {Count}", applied);
    if (migrateOnly) return;
}
// SQL Server 2014 support: choose the statements once, before any request (SqlCompat)
SqlCompat.Configure(await SqlCompat.DetectAsync(dbOptions.ConnectionString, dbOptions.SqlCompatibility));
if (SqlCompat.Legacy) app.Logger.LogWarning("SQL Server 2014 compatibility mode: JSON lists are sent as XML (SqlCompat). SQL Server 2014 no longer receives security updates.");
// key rotation step: re-encrypt stored secrets with the current Security:SecretKey, then exit
if (args.Contains("--rotate-secrets", StringComparer.OrdinalIgnoreCase))
{
    await app.Services.GetRequiredService<SecretRotation>().RunAsync();
    return;
}
await migrator.CheckRuntimePrivilegesAsync();
var bootstrapper = app.Services.GetRequiredService<Bootstrapper>();
await bootstrapper.SyncPermissionsAsync();
await bootstrapper.SeedFirstTenantAsync();
using (var scope = app.Services.CreateScope())
{
    // Tool registry: code is the source of truth, ai.Tool is its catalogue (prohibited categories are rejected by a CHECK constraint too)
    var tools = scope.ServiceProvider.GetServices<Conbase.Application.AiOs.AiTool>().Select(t => t.Definition).ToList();
    await scope.ServiceProvider.GetRequiredService<Conbase.Application.AiOs.IAiOsRepository>().SyncToolsAsync(tools);
}

// Behind a reverse proxy / load balancer: trust X-Forwarded-For/Proto only from the configured proxies, so rate limits and
// security logs see the real client address. Off unless configured (a directly exposed API must not trust these headers).
var proxies = app.Configuration.GetSection("Security:ForwardedHeaders:KnownProxies").Get<string[]>() ?? [];
if (proxies.Length > 0)
{
    var fh = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto, ForwardLimit = 1 };
    fh.KnownNetworks.Clear();
    fh.KnownProxies.Clear();
    foreach (var p in proxies) fh.KnownProxies.Add(System.Net.IPAddress.Parse(p));
    app.UseForwardedHeaders(fh);
}
ConfigurationChecks.Warn(app.Configuration, app.Environment, app.Logger);

if (compressionOn)
    // Never compress endpoints whose bodies carry tokens or one-time secrets next to request-controlled text (BREACH).
    app.UseWhen(ctx => !ResponseCompressionPolicy.IsExcluded(ctx.Request.Path), b => b.UseResponseCompression());
app.UseMiddleware<ErrorHandlingMiddleware>();
app.Use(async (ctx, next) =>
{
    // set when the response starts, so error/401 envelopes written after Response.Clear() carry them too
    ctx.Response.OnStarting(() =>
    {
        var h = ctx.Response.Headers;
        h["X-Content-Type-Options"] = "nosniff";
        h["X-Frame-Options"] = "DENY";
        h["Referrer-Policy"] = "no-referrer";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        h["Permissions-Policy"] = "camera=(self), geolocation=(self), microphone=(), payment=(), usb=(), publickey-credentials-get=(self), publickey-credentials-create=(self)";
        // The SPA is served from this origin; web-ifc needs WebAssembly compilation, Tailwind/recharts need inline style attributes.
        if (!ctx.Request.Path.StartsWithSegments("/swagger"))
            h["Content-Security-Policy"] = "default-src 'self'; script-src 'self' 'wasm-unsafe-eval'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; "
                + "font-src 'self' data:; connect-src 'self'; worker-src 'self' blob:; frame-ancestors 'none'; base-uri 'self'; form-action 'self'; object-src 'none'";
        if (ctx.Request.IsHttps) h["Strict-Transport-Security"] = "max-age=31536000; includeSubDomains";
        // file responses (ExportResults) already say "private, no-store"
        if (ctx.Request.Path.StartsWithSegments("/api") && !h.CacheControl.ToString().Contains("no-store")) h["Cache-Control"] = "no-store";
        return Task.CompletedTask;
    });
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
app.UseMiddleware<MfaEnrollmentGate>();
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

internal static class ResponseCompressionPolicy
{
    private static readonly string[] Excluded = ["/api/auth", "/api/portal", "/api/client-portal"];
    public static bool IsExcluded(PathString path) => Excluded.Any(p => path.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));
}

internal sealed record SessionState(string Stamp, bool MustChangePassword, string UserType);
internal sealed record SessionCheck(long UserId, bool Active, bool MfaEnrollRequired);
