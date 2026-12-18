using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Conbase.Shared;

namespace Conbase.Application.Security;

// Export control / data-leakage prevention (spec "PHẦN N" §39–§43, V091): values, models, the pure policy evaluator and the repository contract.
// The pipeline itself is ExportSecurityPipeline (ExportPipeline.cs); administration is ExportPolicyService (ExportAdmin.cs).

public static class ExportPolicyActions
{
    public const string Allow = "ALLOW", Deny = "DENY", RequireMfa = "REQUIRE_MFA", RequireApproval = "REQUIRE_APPROVAL",
        MaxRows = "MAX_ROWS", MaxFileSize = "MAX_FILE_SIZE";
    public static readonly string[] All = [Allow, Deny, RequireMfa, RequireApproval, MaxRows, MaxFileSize];
    public static bool IsLimit(string action) => action is MaxRows or MaxFileSize;
}

public static class ExportAuditResults
{
    public const string Success = "SUCCESS", Denied = "DENIED", Failed = "FAILED", PendingApproval = "PENDING_APPROVAL";
    public static readonly string[] All = [Success, Denied, Failed, PendingApproval];
}

/// <summary>Error / reason codes of the pipeline (API error codes and sec.ExportAuditLog.ReasonCode).</summary>
public static class ExportReasons
{
    public const string Denied = "EXPORT_DENIED", MfaRequired = "EXPORT_MFA_REQUIRED", ApprovalRequired = "EXPORT_APPROVAL_REQUIRED",
        TooManyRows = "EXPORT_TOO_MANY_ROWS", TooLarge = "EXPORT_TOO_LARGE", StepUpRequired = "STEP_UP_REQUIRED", ProduceFailed = "PRODUCE_FAILED",
        WatermarkFailed = "WATERMARK_FAILED", SystemCannotConfirm = "SYSTEM_CANNOT_CONFIRM", ApprovalGrantUsed = "APPROVAL_GRANT";
    // streaming of stored files (docs/26 §streaming): a file that must be changed in memory but is larger than the cap; how a streamed send ended
    public const string TooLargeForWatermark = "EXPORT_TOO_LARGE_FOR_WATERMARK", Aborted = "EXPORT_ABORTED", StreamFailed = "EXPORT_STREAM_FAILED",
        RangeNotSatisfiable = "EXPORT_RANGE_NOT_SATISFIABLE";
}

public static class ExportApprovalStatus
{
    public const string Pending = "PENDING", Approved = "APPROVED", Rejected = "REJECTED", Returned = "RETURNED", Cancelled = "CANCELLED";
}

/// <summary>A refused export (403 EXPORT_DENIED, 422 for the other EXPORT_* codes). Details carry ids the screen needs, never data.</summary>
public sealed class ExportBlockedException(string code, string message, int statusCode, IReadOnlyDictionary<string, string[]>? details = null)
    : AppException(code, message, statusCode, details);

public sealed class ExportSecurityOptions
{
    /// <summary>How long an approved export request stays usable (one download of exactly that export).</summary>
    public int ApprovalGrantHours { get; set; } = 24;
    /// <summary>Default life of a signed download link (minutes, 1–60).</summary>
    public int DownloadTokenMinutes { get; set; } = 10;
    /// <summary>HMAC key of signed download links (≥ 32 characters). Empty: derived from the JWT signing key at start-up.</summary>
    public string DownloadTokenKey { get; set; } = "";
    /// <summary>
    /// Largest stored file the pipeline loads into memory to watermark it or zip it with sidecars (bytes, default 128 MiB, clamped to 1 MiB – 1 GiB).
    /// Larger files are refused with EXPORT_TOO_LARGE_FOR_WATERMARK (422) instead of exhausting memory; files that need no change are streamed
    /// whatever their size (IFC always).
    /// </summary>
    public long MaxInMemoryBytes { get; set; } = 128L * 1024 * 1024;

    public long EffectiveMaxInMemoryBytes => Math.Clamp(MaxInMemoryBytes, 1L * 1024 * 1024, 1L * 1024 * 1024 * 1024);
}

/// <summary>
/// Set by a background job before it exports (e.g. Report Studio scheduled distribution): what ran the export, for the audit log
/// ("REPORT_SCHEDULE:12 → recipient 5"). Never put secrets or document content here.
/// </summary>
public sealed class ExportActorContext
{
    public string? SystemDetail { get; private set; }
    public void DescribeSystemRun(string detail) => SystemDetail = detail.Length > 300 ? detail[..300] : detail;

    /// <summary>Set by the signed-download endpoint: the scope runs as the person the link was issued to – audited as that USER (no session, so an
    /// MFA requirement cannot be met through a link).</summary>
    public bool SignedLink { get; private set; }
    public void MarkSignedLink() => SignedLink = true;

    /// <summary>Set by <see cref="Identity.ExportGuard.EnsureAsync"/>: the endpoint records its own DATA_EXPORT security event (and volume
    /// detection) through the guard, so the pipeline does not record a second one for the same file.</summary>
    public bool SecurityEventByCaller { get; private set; }
    public void MarkSecurityEventByCaller() => SecurityEventByCaller = true;
}

// ---- models -----------------------------------------------------------------------------------------------------------------------------

public sealed record ClassificationRuleDto(long Id, long? TenantId, string Module, string? DocumentType, string Classification, string? Note, bool IsActive,
    int VersionNo, DateTime CreatedAt, DateTime? UpdatedAt, string? UpdatedByName, string RowVersion)
{
    public bool IsSystem => TenantId is null;
}

public sealed record ClassificationRuleInput(string Module, string? DocumentType, string Classification, string? Note, bool IsActive, string? RowVersion);

public sealed record ExportPolicyDto(long Id, long? TenantId, string PolicyName, string PolicyAction, long? RoleId, string? RoleName, string? Module,
    string? DocumentType, string? Classification, string? ExportFormat, string? Purpose, long? LimitValue, string? Note, bool IsActive, int VersionNo,
    DateTime CreatedAt, DateTime? UpdatedAt, string? UpdatedByName, string RowVersion)
{
    public bool IsSystem => TenantId is null;
}

public sealed record ExportPolicyInput(string PolicyName, string PolicyAction, long? RoleId, string? Module, string? DocumentType, string? Classification,
    string? ExportFormat, string? Purpose, long? LimitValue, string? Note, bool IsActive, string? RowVersion);

public sealed record PolicyChangeDto(long Id, int VersionNo, string ChangeType, string SnapshotJson, string? ChangedByName, DateTime ChangedAt);

public sealed record ExportPreflight(bool Allowed, string Classification, bool RequiresMfa, bool MfaSatisfied, bool RequiresApproval, string? Warning,
    long? MaxRows, long? MaxFileSize, string? DenyMessage);

public sealed record ExportCatalogModule(string Module, IReadOnlyList<string> DocumentTypes);
/// <summary>Choices of the export policy screens: modules / document types (the shared <see cref="ExportCatalog"/> plus codes seen in this tenant),
/// the known export points with their suggested classification, formats, purposes, classifications, actions and the tenant's roles.</summary>
public sealed record ExportPolicyOptions(IReadOnlyList<ExportCatalogModule> Modules, IReadOnlyList<ExportPoint> Points, IReadOnlyList<string> Formats, IReadOnlyList<string> Purposes,
    IReadOnlyList<string> Classifications, IReadOnlyList<string> Actions, IReadOnlyList<ExportRoleOption> Roles);
public sealed record ExportRoleOption(long Id, string RoleCode, string RoleName);

public sealed record ExportAuditEntry(long TenantId, long? CompanyId, long? UserId, string ActorType, string? ActorDetail, string Module, string DocumentType,
    string ExportFormat, string Purpose, string Classification, string FileName, string? DocumentCode, string? EntityName, long? EntityId, long? ProjectId,
    string Result, string? ReasonCode, long? ExportPolicyId, int? ExportPolicyVersion, long? WatermarkPolicyId, int? WatermarkPolicyVersion,
    long? WatermarkTemplateId, bool Watermarked, int? RowCount, long? FileSize, string? FileSha256, long? ApprovalRequestId, string? Notes,
    string? IpAddress, Guid? SessionId, string? CorrelationId);

public sealed record ExportAuditRow(long Id, DateTime CreatedAt, long? UserId, string? UserName, string? FullName, string ActorType, string? ActorDetail,
    string Module, string DocumentType, string ExportFormat, string Purpose, string Classification, string FileName, string? DocumentCode,
    string? EntityName, long? EntityId, long? ProjectId, string Result, string? ReasonCode, long? ExportPolicyId, int? ExportPolicyVersion,
    long? WatermarkPolicyId, int? WatermarkPolicyVersion, bool Watermarked, int? RowCountValue, long? FileSize, string? FileSha256,
    long? ApprovalRequestId, string? Notes, string? IpAddress, string? UserAgent, string? DeviceName);

public sealed class ExportAuditQuery : ListQuery
{
    public DateOnly? From { get; set; }
    public DateOnly? To { get; set; }
    public long? UserId { get; set; }
    public string? Module { get; set; }
    public string? DocumentType { get; set; }
    public string? Format { get; set; }
    public string? Classification { get; set; }
    public string? Result { get; set; }
    public string? Purpose { get; set; }
}

public sealed record ExportStatBucket(string Key, int Count);
public sealed record ExportAuditStats(int Total, int Success, int Denied, int Failed, int PendingApproval, int Watermarked, long TotalBytes,
    IReadOnlyList<ExportStatBucket> ByModule, IReadOnlyList<ExportStatBucket> ByFormat, IReadOnlyList<ExportStatBucket> ByClassification,
    IReadOnlyList<ExportStatBucket> TopUsers, IReadOnlyList<ExportStatBucket> ByDay);

public sealed record ExportApprovalHead(long Id, long TenantId, long CompanyId, string RequestNo, long RequestedBy, string Fingerprint, string Module,
    string DocumentType, string ExportFormat, string Purpose, string Classification, string FileName, string? DocumentCode, long? ProjectId, string Status,
    long? WorkflowInstanceId, DateTime? ExpiresAt, DateTime? UsedAt);

public sealed record ExportApprovalRow(long Id, string RequestNo, long RequestedBy, string? RequestedByName, string Module, string DocumentType,
    string ExportFormat, string Purpose, string Classification, string FileName, string? DocumentCode, string Status, long? WorkflowInstanceId,
    DateTime CreatedAt, DateTime? DecidedAt, DateTime? ExpiresAt, DateTime? UsedAt);

public sealed record NewExportApproval(long TenantId, long CompanyId, string RequestNo, long RequestedBy, string Fingerprint, ExportRequest Request,
    string Classification);

/// <summary>Step-up state of a session (sec.UserSession) for "MFA before export".</summary>
public sealed record SessionStepUp(long TenantId, long UserId, DateTime? RevokedAt, DateTime CreatedAt, DateTime? StepUpUntil, string? StepUpMethod,
    string AuthMethod, string? MfaMethod);

public sealed record ActiveUser(long Id, long TenantId, bool IsTenantAdmin, bool InCompany);

public interface IExportSecurityRepository
{
    Task<IReadOnlyList<ClassificationRuleDto>> ClassificationRulesAsync(long tenantId, bool activeOnly);
    Task<ClassificationRuleDto?> ClassificationRuleAsync(long tenantId, long id);
    Task<bool> ClassificationRuleExistsAsync(long tenantId, string module, string? documentType, long exceptId);
    Task<long> InsertClassificationRuleAsync(long tenantId, ClassificationRuleInput i, long userId);
    Task<bool> UpdateClassificationRuleAsync(long tenantId, long id, ClassificationRuleInput i, byte[]? rowVersion, long userId);
    Task<bool> DeleteClassificationRuleAsync(long tenantId, long id, byte[]? rowVersion, long userId);

    Task<IReadOnlyList<ExportPolicyDto>> PoliciesAsync(long tenantId, bool activeOnly);
    Task<ExportPolicyDto?> PolicyAsync(long tenantId, long id);
    Task<long> InsertPolicyAsync(long tenantId, ExportPolicyInput i, long userId);
    Task<bool> UpdatePolicyAsync(long tenantId, long id, ExportPolicyInput i, byte[]? rowVersion, long userId);
    Task<bool> DeletePolicyAsync(long tenantId, long id, byte[]? rowVersion, long userId);
    Task<bool> RoleExistsAsync(long tenantId, long roleId);
    Task<IReadOnlyList<ExportRoleOption>> RolesAsync(long tenantId);

    Task InsertChangeAsync(long tenantId, string entityType, long entityId, int versionNo, string changeType, string snapshotJson, long? userId);
    Task<IReadOnlyList<PolicyChangeDto>> ChangesAsync(long tenantId, string entityType, long entityId);

    Task<IReadOnlyList<long>> RoleIdsOfUserAsync(long tenantId, long userId, DateOnly today);
    Task<SessionStepUp?> SessionAsync(Guid sessionId);
    Task<ActiveUser?> ActiveUserAsync(long tenantId, long userId, long companyId);

    Task<long?> ClaimApprovalGrantAsync(long tenantId, long userId, string fingerprint, DateTime now);
    Task ReleaseApprovalGrantAsync(long id);
    Task LinkApprovalGrantAuditAsync(long id, long auditId);
    Task<ExportApprovalHead?> PendingApprovalAsync(long tenantId, long userId, string fingerprint);
    Task<long> InsertApprovalAsync(NewExportApproval a);
    Task SetApprovalWorkflowAsync(long id, long instanceId);
    Task<ExportApprovalHead?> ApprovalAsync(long tenantId, long id, bool forUpdate = false);
    Task<bool> SetApprovalStatusAsync(long id, string from, string to, DateTime decidedAt, DateTime? expiresAt);
    Task<PagedResult<ExportApprovalRow>> ApprovalsAsync(long tenantId, long? requestedBy, ListQuery q);

    /// <summary>Writes one export audit row. Uses its own connection when the caller is inside a transaction, so a refused export stays audited
    /// even when the caller's transaction is rolled back.</summary>
    Task<long> InsertAuditAsync(ExportAuditEntry e);
    Task<PagedResult<ExportAuditRow>> AuditAsync(long tenantId, ExportAuditQuery q);
    Task<IReadOnlyList<ExportAuditRow>> AuditForExportAsync(long tenantId, ExportAuditQuery q, int max);
    Task<ExportAuditStats> AuditStatsAsync(long tenantId, ExportAuditQuery q);
    Task<IReadOnlyList<(string Module, string DocumentType)>> KnownDocumentTypesAsync(long tenantId);
}

// ---- pure rules (unit-tested) -----------------------------------------------------------------------------------------------------------

/// <summary>Facts of one export the policies are matched against (all server-side).</summary>
public sealed record ExportFacts(string Module, string DocumentType, string Classification, string Format, string Purpose, IReadOnlyCollection<long> RoleIds);

/// <summary>Outcome of the export policies for one export.</summary>
public sealed record ExportPolicyDecision(ExportPolicyDto? DenyRule, ExportPolicyDto? MfaRule, ExportPolicyDto? ApprovalRule, ExportPolicyDto? MaxRowsRule,
    ExportPolicyDto? MaxSizeRule)
{
    public bool Allowed => DenyRule is null;
    public long? MaxRows => MaxRowsRule?.LimitValue;
    public long? MaxFileSize => MaxSizeRule?.LimitValue;
    public static readonly ExportPolicyDecision AllowAll = new(null, null, null, null, null);
}

/// <summary>
/// How export policies combine (documented in docs/26-export-security.md):
/// • A policy matches when every scope field it sets (role, module, document type, classification, format, purpose) equals the export's; empty = any.
/// • ALLOW / DENY: the tenant's own policies outrank system policies; within one level the most specific matching policy wins
///   (more scope fields set), DENY wins a tie. Nothing matching = allowed (today's behaviour).
/// • MAX_ROWS / MAX_FILE_SIZE: same precedence (most specific wins), the smaller limit wins a tie – so "Admin 100 000 rows, everyone 1 000" works.
/// • REQUIRE_MFA / REQUIRE_APPROVAL: cumulative – any matching active policy (tenant or system) requires it.
/// </summary>
public static class ExportPolicyEvaluator
{
    public static bool Matches(ExportPolicyDto p, ExportFacts f) =>
        p.IsActive
        && (p.RoleId is null || f.RoleIds.Contains(p.RoleId.Value))
        && Eq(p.Module, f.Module) && Eq(p.DocumentType, f.DocumentType) && Eq(p.Classification, f.Classification)
        && Eq(p.ExportFormat, f.Format) && Eq(p.Purpose, f.Purpose);

    private static bool Eq(string? rule, string value) => rule is null || string.Equals(rule, value, StringComparison.OrdinalIgnoreCase);

    public static int Specificity(ExportPolicyDto p) =>
        (p.RoleId is null ? 0 : 1) + (p.Module is null ? 0 : 1) + (p.DocumentType is null ? 0 : 1) + (p.Classification is null ? 0 : 1)
        + (p.ExportFormat is null ? 0 : 1) + (p.Purpose is null ? 0 : 1);

    public static ExportPolicyDecision Evaluate(IEnumerable<ExportPolicyDto> policies, ExportFacts facts)
    {
        var matched = policies.Where(p => Matches(p, facts)).ToList();
        if (matched.Count == 0) return ExportPolicyDecision.AllowAll;

        // tenant level (TenantId set) before system level, then most specific, then the tie-breaker
        IOrderedEnumerable<ExportPolicyDto> Ranked(IEnumerable<ExportPolicyDto> xs) =>
            xs.OrderBy(p => p.IsSystem ? 1 : 0).ThenByDescending(Specificity);

        var access = Ranked(matched.Where(p => p.PolicyAction is ExportPolicyActions.Allow or ExportPolicyActions.Deny))
            .ThenBy(p => p.PolicyAction == ExportPolicyActions.Deny ? 0 : 1).ThenBy(p => p.Id).FirstOrDefault();
        var deny = access?.PolicyAction == ExportPolicyActions.Deny ? access : null;

        ExportPolicyDto? Limit(string action) =>
            Ranked(matched.Where(p => p.PolicyAction == action)).ThenBy(p => p.LimitValue).ThenBy(p => p.Id).FirstOrDefault();

        ExportPolicyDto? Requirement(string action) =>
            matched.Where(p => p.PolicyAction == action).OrderBy(p => p.IsSystem ? 1 : 0).ThenByDescending(Specificity).ThenBy(p => p.Id).FirstOrDefault();

        return new ExportPolicyDecision(deny, Requirement(ExportPolicyActions.RequireMfa), Requirement(ExportPolicyActions.RequireApproval),
            Limit(ExportPolicyActions.MaxRows), Limit(ExportPolicyActions.MaxFileSize));
    }

    /// <summary>
    /// Classification of a document: the tenant's rule for exactly this document type → the system rule for it → what the module proposes →
    /// the tenant's rule for the whole module → the system rule for the module → INTERNAL.
    /// </summary>
    public static string Classify(IEnumerable<ClassificationRuleDto> rules, string module, string documentType, string? proposed)
    {
        var active = rules.Where(r => r.IsActive && string.Equals(r.Module, module, StringComparison.OrdinalIgnoreCase)).ToList();
        ClassificationRuleDto? Find(bool system, bool exact) => active.FirstOrDefault(r => r.IsSystem == system
            && (exact ? string.Equals(r.DocumentType, documentType, StringComparison.OrdinalIgnoreCase) : r.DocumentType is null));
        return Find(false, true)?.Classification
               ?? Find(true, true)?.Classification
               ?? (proposed is not null && DocumentClassifications.All.Contains(proposed) ? proposed : null)
               ?? Find(false, false)?.Classification
               ?? Find(true, false)?.Classification
               ?? DocumentClassifications.Internal;
    }

    /// <summary>CSV carries no visual watermark (spec §39.5): warn before a CSV of confidential data leaves the system.</summary>
    public static string? Warning(string format, string classification) =>
        format == ExportFormats.Csv && classification is DocumentClassifications.Confidential or DocumentClassifications.HighlyConfidential
            ? "Tệp CSV không thể gắn watermark. Dữ liệu được phân loại mật – lượt tải được ghi nhật ký với tên bạn; chỉ tải khi thật cần thiết."
            : null;

    /// <summary>Second factor of the latest step-up: a TOTP / passkey / e-mail code / recovery code – a password alone or a remembered device is not MFA.</summary>
    public static bool IsSecondFactor(string? method) =>
        method is MfaMethodNames.Totp or MfaMethodNames.Passkey or MfaMethodNames.Email or MfaMethodNames.Recovery;

    /// <summary>True when the session holds a step-up confirmed with a second factor that has not expired. The step-up granted at sign-in counts
    /// only when the sign-in itself used a second factor (or a passkey).</summary>
    public static bool HasRecentMfa(SessionStepUp s, long tenantId, long userId, DateTime now)
    {
        if (s.TenantId != tenantId || s.UserId != userId || s.RevokedAt is not null) return false;
        if (s.StepUpUntil is null || s.StepUpUntil <= now) return false;
        var method = s.StepUpMethod ?? s.MfaMethod ?? (s.AuthMethod == MfaMethodNames.Passkey ? MfaMethodNames.Passkey : null);
        return IsSecondFactor(method);
    }

    private static readonly Regex CodeRx = new("^[A-Z][A-Z0-9_]{1,59}$", RegexOptions.Compiled);
    public static bool ValidCode(string? code, int max) => code is not null && code.Length <= max && CodeRx.IsMatch(code);

    /// <summary>SHA-256 of the exact export scope an approval is granted for (one person, one document, one format, one purpose).</summary>
    public static string Fingerprint(long tenantId, long userId, ExportRequest r, string classification) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('|', tenantId, userId, r.Module.ToUpperInvariant(),
            r.DocumentType.ToUpperInvariant(), r.Format.ToUpperInvariant(), r.Purpose.ToUpperInvariant(), r.EntityName ?? "", r.EntityId?.ToString() ?? "",
            r.DocumentCode ?? "", r.ProjectId?.ToString() ?? "", classification)))).ToLowerInvariant();
}

/// <summary>Method names stored in sec.UserSession (same values as Identity.MfaMethods / AuthMethods).</summary>
public static class MfaMethodNames
{
    public const string Totp = "TOTP", Email = "EMAIL", Recovery = "RECOVERY", Passkey = "PASSKEY", Password = "PASSWORD";
}
