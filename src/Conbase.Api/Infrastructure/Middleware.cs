using Conbase.Application.Abstractions;
using Conbase.Shared;
using Dapper;
using Microsoft.Extensions.Caching.Memory;

namespace Conbase.Api.Infrastructure;

/// <summary>Maps exceptions to the uniform error envelope. Unexpected errors never leak internals.</summary>
public sealed class ErrorHandlingMiddleware(RequestDelegate next, ILogger<ErrorHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext ctx)
    {
        try
        {
            await next(ctx);
        }
        catch (AppException ex)
        {
            await WriteAsync(ctx, ex.StatusCode, new ApiError(ex.Code, ex.Message, ex.Details));
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            logger.LogWarning(ex, "Unique constraint violation");
            await WriteAsync(ctx, 409, new ApiError("DUPLICATE", "Dữ liệu bị trùng với bản ghi đã có."));
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 547)
        {
            logger.LogWarning(ex, "Constraint violation");
            await WriteAsync(ctx, 422, new ApiError("CONSTRAINT_VIOLATION", "Dữ liệu vi phạm ràng buộc nghiệp vụ hoặc tham chiếu."));
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number == 1205)
        {
            // deadlock victim: SQL Server rolled back the transaction (or statement) it was running. If the request had already committed
            // its work (the deadlock hit a later read), the work is saved and sending it again would repeat it: say so and do not invite a retry.
            var saved = ctx.RequestServices.GetService<Conbase.Infrastructure.Data.DbSession>()?.CommittedTransactions > 0;
            logger.LogWarning("Deadlock victim {TraceId} {Method} {Path} afterCommit={Saved}", ctx.TraceIdentifier, ctx.Request.Method, ctx.Request.Path, saved);
            if (saved)
                await WriteAsync(ctx, 503, new ApiError("DB_DEADLOCK_AFTER_SAVE",
                    "Thao tác đã được lưu nhưng việc tải lại kết quả bị gián đoạn do nhiều thao tác chạy cùng lúc. Vui lòng tải lại trang để xem dữ liệu mới nhất."));
            else
                await WriteAsync(ctx, 503, new ApiError("DB_DEADLOCK",
                    "Hệ thống đang xử lý nhiều thao tác cùng lúc nên thao tác này đã bị hủy, chưa được lưu. Vui lòng thử lại."), retryAfterSeconds: 1);
        }
        catch (BadHttpRequestException ex)
        {
            await WriteAsync(ctx, ex.StatusCode, new ApiError("BAD_REQUEST", "Yêu cầu không hợp lệ."));
        }
        catch (OperationCanceledException) when (ctx.RequestAborted.IsCancellationRequested)
        {
            // client disconnected
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unhandled error {TraceId}", ctx.TraceIdentifier);
            await WriteAsync(ctx, 500, new ApiError("INTERNAL_ERROR", "Đã có lỗi hệ thống. Vui lòng thử lại hoặc liên hệ quản trị viên."));
        }
    }

    public static async Task WriteAsync(HttpContext ctx, int status, ApiError error, int? retryAfterSeconds = null)
    {
        if (ctx.Response.HasStarted) return;
        ctx.Response.Clear();
        ctx.Response.StatusCode = status;
        if (retryAfterSeconds is { } s) ctx.Response.Headers.RetryAfter = s.ToString(System.Globalization.CultureInfo.InvariantCulture);
        await ctx.Response.WriteAsJsonAsync(new ApiResponse<object>(false, null, error, ctx.TraceIdentifier));
    }
}

/// <summary>
/// Resolves the company context (X-Company-Id header or the user's default company) and validates it against core.UserCompany.
/// A company the user does not belong to is rejected even if the UI never offered it.
/// </summary>
public sealed class CompanyContextMiddleware(RequestDelegate next, IMemoryCache cache)
{
    public const string ItemKey = "conbase.companyId";
    public const string Header = "X-Company-Id";

    public async Task InvokeAsync(HttpContext ctx, ICurrentUser me, IDbSession db)
    {
        if (me.IsAuthenticated)
        {
            var key = $"companies:{me.UserId}:{Conbase.Infrastructure.Services.AuthorizationService.TenantVersion(me.TenantId)}";
            if (!cache.TryGetValue(key, out (long Id, bool IsDefault)[]? companies) || companies is null)
            {
                companies = (await db.Connection.QueryAsync<(long Id, bool IsDefault)>("""
                    SELECT uc.CompanyId, uc.IsDefault FROM core.UserCompany uc JOIN core.Company c ON c.Id = uc.CompanyId
                    WHERE uc.UserId = @UserId AND c.TenantId = @TenantId AND c.IsDeleted = 0 AND c.Status = N'ACTIVE'
                    """, new { me.UserId, me.TenantId })).ToArray();
                cache.Set(key, companies, TimeSpan.FromSeconds(30));
            }
            long companyId;
            if (ctx.Request.Headers.TryGetValue(Header, out var raw) && !string.IsNullOrWhiteSpace(raw))
            {
                if (!long.TryParse(raw, out companyId) || companies.All(c => c.Id != companyId))
                {
                    await ErrorHandlingMiddleware.WriteAsync(ctx, 403, new ApiError("COMPANY_FORBIDDEN", "Bạn không có quyền truy cập công ty này."));
                    return;
                }
            }
            else
            {
                companyId = companies.OrderByDescending(c => c.IsDefault).Select(c => c.Id).FirstOrDefault();
            }
            ctx.Items[ItemKey] = companyId;
        }
        await next(ctx);
    }
}

/// <summary>
/// An account flagged MustChangePassword (new account, reset by an administrator, portal account with a temporary password)
/// can only read its profile, change its password or log out – enforced server-side, not only by the web UI.
/// </summary>
public sealed class PasswordChangeGate(RequestDelegate next)
{
    public const string ItemKey = "conbase.mustChangePassword";
    private static readonly string[] Allowed = ["/api/auth/me", "/api/auth/change-password", "/api/auth/logout", "/api/auth/refresh"];

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.Items.ContainsKey(ItemKey) && !Allowed.Any(a => ctx.Request.Path.Equals(a, StringComparison.OrdinalIgnoreCase)))
        {
            await ErrorHandlingMiddleware.WriteAsync(ctx, 403, new ApiError("PASSWORD_CHANGE_REQUIRED", "Bạn cần đổi mật khẩu trước khi tiếp tục."));
            return;
        }
        await next(ctx);
    }
}

/// <summary>
/// Client Portal isolation (S8): an investor (CLIENT) account may call only the client-portal API, its own notifications and the session endpoints.
/// Every internal API answers 403 CLIENT_PORTAL_ONLY whatever permissions exist, so hiding screens is never the only protection.
/// </summary>
public sealed class ClientIsolationGate(RequestDelegate next)
{
    public const string ItemKey = "conbase.clientUser";
    private static readonly string[] AllowedExact =
        ["/api/auth/me", "/api/auth/change-password", "/api/auth/logout", "/api/auth/refresh", "/api/notifications", "/api/client-portal"];
    private static readonly string[] AllowedPrefixes = ["/api/client-portal/", "/api/notifications/", "/api/auth/", "/api/security/me/", "/api/security/step-up"];

    public static bool IsAllowed(PathString path)
    {
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)) return true; // static files of the web app
        var p = path.Value ?? "";
        return AllowedExact.Any(a => p.Equals(a, StringComparison.OrdinalIgnoreCase))
               || AllowedPrefixes.Any(a => p.StartsWith(a, StringComparison.OrdinalIgnoreCase));
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.Items.ContainsKey(ItemKey) && !IsAllowed(ctx.Request.Path))
        {
            await ErrorHandlingMiddleware.WriteAsync(ctx, 403, new ApiError("CLIENT_PORTAL_ONLY", "Tài khoản chủ đầu tư chỉ được sử dụng cổng thông tin chủ đầu tư."));
            return;
        }
        await next(ctx);
    }
}

/// <summary>
/// The tenant policy requires a second factor this user has not set up yet: the session may only reach the sign-in endpoints and the
/// user's own Security Center until a factor is enrolled (enforced server-side, whatever the web app shows).
/// </summary>
public sealed class MfaEnrollmentGate(RequestDelegate next)
{
    public const string ItemKey = "conbase.mfaEnrollRequired";

    public static bool IsAllowed(PathString path)
    {
        if (!path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)) return true;
        var p = path.Value ?? "";
        return p.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("/api/security/me/", StringComparison.OrdinalIgnoreCase)
               || p.Equals("/api/security/step-up", StringComparison.OrdinalIgnoreCase)
               || p.StartsWith("/api/notifications", StringComparison.OrdinalIgnoreCase);
    }

    public async Task InvokeAsync(HttpContext ctx)
    {
        if (ctx.Items.ContainsKey(ItemKey) && !IsAllowed(ctx.Request.Path))
        {
            await ErrorHandlingMiddleware.WriteAsync(ctx, 403, new ApiError("MFA_ENROLLMENT_REQUIRED",
                "Chính sách doanh nghiệp yêu cầu xác thực hai lớp. Vui lòng thiết lập trong Cài đặt → Bảo mật trước khi tiếp tục."));
            return;
        }
        await next(ctx);
    }
}
