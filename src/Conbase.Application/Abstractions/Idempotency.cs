using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Conbase.Shared;

namespace Conbase.Application.Abstractions;

/// <summary>Kinds of document created behind an idempotency key (V107). A key is unique per tenant and scope.</summary>
public static class IdempotencyScopes
{
    public const string CashVoucher = "CASH_VOUCHER";
    public const string PaymentOrder = "PAYMENT_ORDER";
    public const string ExpenseRequest = "EXPENSE_REQUEST";
}

/// <summary>A key already used: who used it, for what request (hash) and the document it created (null only while its transaction is open).</summary>
public sealed record IdempotencyRecord(long Id, long CompanyId, long CreatedBy, string RequestHash, long? ResultId);

public interface IIdempotencyRepository
{
    Task<IdempotencyRecord?> FindAsync(long tenantId, string scope, string key);
    /// <summary>
    /// Inside the creating transaction: records the key unless it exists. A second request with the same key waits here until the first one's
    /// transaction ends, then sees its row (committed) or records the key itself (rolled back). Returns the existing row, or null when recorded now.
    /// </summary>
    Task<IdempotencyRecord?> ClaimAsync(long tenantId, long companyId, string scope, string key, string requestHash, long userId);
    Task CompleteAsync(long tenantId, string scope, string key, long resultId);
}

/// <summary>
/// Server-side protection against a create request sent twice (double click, client retry after a lost response): the client sends an
/// <c>Idempotency-Key</c> header (one value per form / attempt); the first request creates the document, every later request with the same key
/// gets that document back instead of a second one. The key is optional – without it the request behaves as before.
/// Use: <see cref="ReplayAsync"/> before the transaction, <see cref="ClaimAsync"/> as the FIRST statement in it (return the existing id when
/// it answers one), <see cref="CompleteAsync"/> with the new id before the transaction ends.
/// The same key with a different request body, or from another user / company, is refused (409 IDEMPOTENCY_KEY_REUSED).
/// </summary>
public sealed class IdempotencyGuard(IIdempotencyRepository repo, ICurrentUser me)
{
    public const string HeaderName = "Idempotency-Key";
    public const int MaxKeyLength = 100;

    /// <summary>Trimmed key, null when not sent; refused when too long or with characters outside [A-Za-z0-9-_.:].</summary>
    public static string? Normalize(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        var k = key.Trim();
        if (k.Length > MaxKeyLength || !k.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' or ':'))
            throw ValidationException.For("idempotencyKey", $"Khóa chống gửi trùng (Idempotency-Key) tối đa {MaxKeyLength} ký tự chữ, số, '-', '_', '.', ':'.");
        return k;
    }

    /// <summary>SHA-256 (hex) of the request as JSON: the same key must come with the same request.</summary>
    public static string Hash(object request) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(request, request.GetType()))));

    /// <summary>Before the transaction: the id created earlier with this key, or null (no key, or not used yet).</summary>
    public async Task<long?> ReplayAsync(string scope, string? key, object request)
    {
        var k = Normalize(key);
        if (k is null) return null;
        var r = await repo.FindAsync(me.TenantId, scope, k);
        return r is null ? null : Check(r, Hash(request));
    }

    /// <summary>First statement of the creating transaction: null = go on and create; a value = the document already created with this key.</summary>
    public async Task<long?> ClaimAsync(string scope, string? key, object request)
    {
        var k = Normalize(key);
        if (k is null) return null;
        var hash = Hash(request);
        var r = await repo.ClaimAsync(me.TenantId, me.CompanyId, scope, k, hash, me.UserId);
        return r is null ? null : Check(r, hash);
    }

    public Task CompleteAsync(string scope, string? key, long resultId)
    {
        var k = Normalize(key);
        return k is null ? Task.CompletedTask : repo.CompleteAsync(me.TenantId, scope, k, resultId);
    }

    private long? Check(IdempotencyRecord r, string hash)
    {
        if (r.CreatedBy != me.UserId || r.CompanyId != me.CompanyId || !string.Equals(r.RequestHash, hash, StringComparison.OrdinalIgnoreCase))
            throw new ConflictException("Khóa chống gửi trùng đã được dùng cho một yêu cầu khác. Tải lại biểu mẫu rồi gửi lại.", "IDEMPOTENCY_KEY_REUSED");
        if (r.ResultId is null)
            throw new ConflictException("Yêu cầu giống hệt đang được xử lý. Vui lòng chờ rồi tải lại.", "IDEMPOTENCY_IN_PROGRESS");
        return r.ResultId;
    }
}
