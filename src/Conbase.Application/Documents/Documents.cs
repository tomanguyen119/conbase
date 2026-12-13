using Conbase.Application.Abstractions;
using Conbase.Application.Admin;
using Conbase.Domain;
using Conbase.Shared;

namespace Conbase.Application.Documents;

public sealed class DocumentQuery : ListQuery
{
    public string? Category { get; set; }
    public long? ProjectId { get; set; }
    public long? PartnerId { get; set; }
    public string? EntityName { get; set; }
    public long? EntityId { get; set; }
}

public sealed record DocumentListItem(long Id, string DocumentNo, string Title, string Category, long? ProjectId, string? ProjectName,
    long? PartnerId, int CurrentVersionNo, string Confidentiality, string? FileName, long? FileSize, string? ContentType, DateTime UpdatedAt, string? CreatedByName);
public sealed record VersionDto(long Id, int VersionNo, string FileName, string ContentType, long FileSize, string Sha256, string? ChangeNote,
    DateTime CreatedAt, string? CreatedByName);
public sealed record LinkDto(string EntityName, long EntityId, string? Purpose);
public sealed record DocumentDetail(long Id, string DocumentNo, string Title, string Category, long? FolderId, long? ProjectId, string? ProjectName,
    long? PartnerId, int CurrentVersionNo, string Confidentiality, string? Tags, string? Description, string Status, long? CreatedBy,
    IReadOnlyList<VersionDto> Versions, IReadOnlyList<LinkDto> Links);

public sealed record UploadMeta(string Title, string Category, long? ProjectId, long? PartnerId, string Confidentiality, string? Tags,
    string? Description, string? EntityName, long? EntityId);
public sealed record IncomingFile(string FileName, string ContentType, long Length, Func<Stream> Open);
public sealed record FileDownload(Stream Content, string FileName, string ContentType);

public interface IDocumentRepository
{
    Task<PagedResult<DocumentListItem>> ListAsync(long tenantId, long companyId, DocumentQuery q, ProjectScope scope, long userId, bool canSeeRestricted);
    Task<DocumentDetail?> GetAsync(long tenantId, long companyId, long id);
    Task<long> InsertAsync(long tenantId, long companyId, string docNo, UploadMeta meta, long userId);
    Task InsertVersionAsync(long tenantId, long documentId, int versionNo, string fileName, string contentType, StoredFile file, string? note, long userId);
    Task<int> BumpVersionAsync(long documentId, long userId);
    Task InsertLinkAsync(long tenantId, long documentId, string entityName, long entityId, string? purpose, long userId);
    Task<VersionDto?> GetVersionAsync(long tenantId, long documentId, int versionNo);
    Task<string?> GetStorageKeyAsync(long versionId);
    Task<bool> HasExplicitAccessAsync(long documentId, long userId);
    Task<bool> EntityExistsAsync(long tenantId, string entityName, long entityId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
}

/// <summary>Document management (Module 16): versioned files, links to business records, project-scoped and confidentiality-based access.</summary>
public sealed class DocumentService(IDocumentRepository repo, IFileStorage storage, ICurrentUser me, IAuthorizationService authz, IDbSession db,
    IAuditService audit, INumberingService numbering)
{
    public const long MaxFileSize = 50L * 1024 * 1024;

    /// <summary>Allowed extensions with their magic-byte signatures (null = text, validated as UTF-8 without NUL).</summary>
    private static readonly Dictionary<string, byte[][]?> Allowed = new(StringComparer.OrdinalIgnoreCase)
    {
        [".pdf"] = [[0x25, 0x50, 0x44, 0x46]],
        [".png"] = [[0x89, 0x50, 0x4E, 0x47]],
        [".jpg"] = [[0xFF, 0xD8, 0xFF]],
        [".jpeg"] = [[0xFF, 0xD8, 0xFF]],
        [".webp"] = [[0x52, 0x49, 0x46, 0x46]],
        [".docx"] = [[0x50, 0x4B, 0x03, 0x04]],
        [".xlsx"] = [[0x50, 0x4B, 0x03, 0x04]],
        [".pptx"] = [[0x50, 0x4B, 0x03, 0x04]],
        [".zip"] = [[0x50, 0x4B, 0x03, 0x04]],
        [".doc"] = [[0xD0, 0xCF, 0x11, 0xE0]],
        [".xls"] = [[0xD0, 0xCF, 0x11, 0xE0]],
        [".dwg"] = [[0x41, 0x43, 0x31, 0x30]],
        [".csv"] = null,
        [".txt"] = null,
    };

    /// <summary>Business entities a document may be linked to (whitelist – prevents arbitrary polymorphic links).</summary>
    public static readonly string[] LinkableEntities =
        ["prj.Project", "core.Partner", "ctr.Contract", "tnd.TenderPackage", "pur.PurchaseOrder", "pur.Rfq", "acp.Acceptance", "acp.PaymentClaim", "ops.SiteDiary", "ops.Incident"];

    public async Task<PagedResult<DocumentListItem>> ListAsync(DocumentQuery q)
    {
        await authz.EnsurePermissionAsync(Permissions.Document.View);
        var scope = await authz.GetProjectScopeAsync(Permissions.Document.View);
        var restricted = await authz.HasPermissionAsync(Permissions.Document.Manage);
        return await repo.ListAsync(me.TenantId, me.CompanyId, q, scope, me.UserId, restricted);
    }

    public async Task<DocumentDetail> GetAsync(long id)
    {
        await authz.EnsurePermissionAsync(Permissions.Document.View);
        var doc = await repo.GetAsync(me.TenantId, me.CompanyId, id) ?? throw new NotFoundException("Tài liệu", id);
        await EnsureCanReadAsync(doc);
        return doc;
    }

    public async Task<DocumentDetail> UploadAsync(UploadMeta meta, IncomingFile file)
    {
        await authz.EnsurePermissionAsync(Permissions.Document.Upload);
        var clean = meta with
        {
            Title = AdminService.Required(meta.Title, "title"),
            Tags = AdminService.Optional(meta.Tags, "tags", 500),
            Description = AdminService.Optional(meta.Description, "description", 2000),
        };
        if (!DocumentCategories.All.Contains(clean.Category)) throw ValidationException.For("category", "Loại tài liệu không hợp lệ.");
        if (clean.Confidentiality is not ("PUBLIC" or "INTERNAL" or "CONFIDENTIAL" or "RESTRICTED")) throw ValidationException.For("confidentiality", "Mức bảo mật không hợp lệ.");
        if (clean.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Document.Upload);
        if (clean.PartnerId is { } partner && !await repo.PartnerExistsAsync(me.TenantId, partner)) throw ValidationException.For("partnerId", "Đối tác không tồn tại.");
        if (clean.EntityName is not null)
        {
            if (!LinkableEntities.Contains(clean.EntityName) || clean.EntityId is null) throw ValidationException.For("entityName", "Đối tượng liên kết không hợp lệ.");
            if (!await repo.EntityExistsAsync(me.TenantId, clean.EntityName, clean.EntityId.Value)) throw ValidationException.For("entityId", "Đối tượng liên kết không tồn tại.");
        }
        var (ext, safeName) = await ValidateFileAsync(file);

        await using var content = file.Open();
        var stored = await storage.SaveAsync(me.TenantId, content, ext, CancellationToken.None);
        var id = await db.InTransactionAsync(async () =>
        {
            var docNo = await numbering.NextAsync("DOCUMENT", "TL");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, docNo, clean, me.UserId);
            await repo.InsertVersionAsync(me.TenantId, newId, 1, safeName, NormalizeContentType(ext), stored, null, me.UserId);
            if (clean.EntityName is not null) await repo.InsertLinkAsync(me.TenantId, newId, clean.EntityName, clean.EntityId!.Value, null, me.UserId);
            await audit.WriteAsync("UPLOAD", "doc.Document", newId, null, new { docNo, clean.Title, safeName, stored.Size, stored.Sha256 });
            return newId;
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, id))!;
    }

    public async Task<DocumentDetail> UploadVersionAsync(long documentId, IncomingFile file, string? changeNote)
    {
        await authz.EnsurePermissionAsync(Permissions.Document.Upload);
        var doc = await repo.GetAsync(me.TenantId, me.CompanyId, documentId) ?? throw new NotFoundException("Tài liệu", documentId);
        await EnsureCanReadAsync(doc);
        if (doc.Status != "ACTIVE") throw new BusinessRuleException("DOCUMENT_ARCHIVED", "Tài liệu đã lưu trữ, không thể thêm phiên bản.");
        var (ext, safeName) = await ValidateFileAsync(file);
        var note = AdminService.Optional(changeNote, "changeNote", 500);
        await using var content = file.Open();
        var stored = await storage.SaveAsync(me.TenantId, content, ext, CancellationToken.None);
        await db.InTransactionAsync(async () =>
        {
            var version = await repo.BumpVersionAsync(documentId, me.UserId);
            await repo.InsertVersionAsync(me.TenantId, documentId, version, safeName, NormalizeContentType(ext), stored, note, me.UserId);
            await audit.WriteAsync("NEW_VERSION", "doc.Document", documentId, new { doc.CurrentVersionNo }, new { version, safeName, stored.Sha256 });
        });
        return (await repo.GetAsync(me.TenantId, me.CompanyId, documentId))!;
    }

    public async Task<FileDownload> DownloadAsync(long documentId, int? versionNo)
    {
        var doc = await GetAsync(documentId);
        var version = await repo.GetVersionAsync(me.TenantId, documentId, versionNo ?? doc.CurrentVersionNo) ?? throw new NotFoundException("Phiên bản", versionNo ?? 0);
        var key = await repo.GetStorageKeyAsync(version.Id) ?? throw new NotFoundException("Tệp", version.Id);
        await audit.WriteAsync("DOWNLOAD", "doc.Document", documentId, null, new { version.VersionNo });
        return new FileDownload(await storage.OpenReadAsync(key, CancellationToken.None), version.FileName, version.ContentType);
    }

    private async Task EnsureCanReadAsync(DocumentDetail doc)
    {
        if (doc.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Document.View);
        if (doc.Confidentiality == "RESTRICTED" && doc.CreatedBy != me.UserId
            && !await authz.HasPermissionAsync(Permissions.Document.Manage) && !await repo.HasExplicitAccessAsync(doc.Id, me.UserId))
            throw new NotFoundException("Tài liệu", doc.Id);
    }

    private static async Task<(string Ext, string SafeName)> ValidateFileAsync(IncomingFile file)
    {
        if (file.Length <= 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (file.Length > MaxFileSize) throw ValidationException.For("file", "Tệp vượt quá 50 MB.");
        var safeName = Path.GetFileName(file.FileName ?? "").Trim();
        foreach (var c in Path.GetInvalidFileNameChars()) safeName = safeName.Replace(c, '_');
        if (safeName.Length is 0 or > 255) throw ValidationException.For("file", "Tên tệp không hợp lệ.");
        var ext = Path.GetExtension(safeName);
        if (!Allowed.TryGetValue(ext, out var signatures)) throw ValidationException.For("file", $"Định dạng {ext} không được phép.");

        var head = new byte[512];
        int read;
        await using (var s = file.Open()) read = await s.ReadAtLeastAsync(head, head.Length, throwOnEndOfStream: false);
        if (signatures is null)
        {
            if (head.AsSpan(0, read).Contains((byte)0)) throw ValidationException.For("file", "Nội dung tệp không khớp định dạng.");
        }
        else if (!signatures.Any(sig => read >= sig.Length && head.AsSpan(0, sig.Length).SequenceEqual(sig)))
            throw ValidationException.For("file", "Nội dung tệp không khớp định dạng khai báo.");
        return (ext.ToLowerInvariant(), safeName);
    }

    private static string NormalizeContentType(string ext) => ext switch
    {
        ".pdf" => "application/pdf",
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        ".webp" => "image/webp",
        ".docx" => "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
        ".xlsx" => "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
        ".pptx" => "application/vnd.openxmlformats-officedocument.presentationml.presentation",
        ".doc" => "application/msword",
        ".xls" => "application/vnd.ms-excel",
        ".zip" => "application/zip",
        ".csv" => "text/csv",
        ".txt" => "text/plain",
        _ => "application/octet-stream",
    };
}
