namespace Conbase.Shared;

/// <summary>Base exception for expected business failures. Mapped to a uniform API error response.</summary>
public abstract class AppException : Exception
{
    protected AppException(string code, string message, int statusCode, IReadOnlyDictionary<string, string[]>? details = null)
        : base(message)
    {
        Code = code;
        StatusCode = statusCode;
        Details = details;
    }

    public string Code { get; }
    public int StatusCode { get; }
    public IReadOnlyDictionary<string, string[]>? Details { get; }
}

public sealed class ValidationException : AppException
{
    public ValidationException(string message, IReadOnlyDictionary<string, string[]>? details = null)
        : base("VALIDATION_ERROR", message, 400, details) { }

    public static ValidationException For(string field, string message) =>
        new(message, new Dictionary<string, string[]> { [field] = [message] });
}

public sealed class NotFoundException(string entity, object id)
    : AppException("NOT_FOUND", $"{entity} '{id}' không tồn tại hoặc bạn không có quyền truy cập.", 404);

public sealed class ForbiddenException(string message = "Bạn không có quyền thực hiện thao tác này.")
    : AppException("FORBIDDEN", message, 403);

public sealed class UnauthorizedException(string message = "Phiên đăng nhập không hợp lệ.")
    : AppException("UNAUTHORIZED", message, 401);

public sealed class ConflictException(string message, string code = "CONFLICT")
    : AppException(code, message, 409);

public sealed class BusinessRuleException(string code, string message)
    : AppException(code, message, 422);

/// <summary>An external dependency (e.g. the AI provider) failed; nothing was changed.</summary>
public sealed class UpstreamException(string code, string message)
    : AppException(code, message, 503);
