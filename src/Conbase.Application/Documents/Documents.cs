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

public sealed record EntityOwner(long? CompanyId, long? ProjectId);

public sealed record UploadMeta(string Title, string Category, long? ProjectId, long? PartnerId, string Confidentiality, string? Tags,
    string? Description, string? EntityName, long? EntityId);
public sealed record IncomingFile(string FileName, string ContentType, long Length, Func<Stream> Open);
/// <summary>An opened stored file. DocumentCode / Confidentiality / ProjectId describe it for the export pipeline (classification, audit).</summary>
public sealed record FileDownload(Stream Content, string FileName, string ContentType, string? DocumentCode = null, string? Confidentiality = null,
    long? ProjectId = null);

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
    /// <summary>Owning company/project of a linkable record in the tenant, or null when it does not exist.</summary>
    Task<EntityOwner?> GetEntityOwnerAsync(long tenantId, string entityName, long entityId);
    Task<bool> PartnerExistsAsync(long tenantId, long partnerId);
    // vendor portal: only files uploaded by the partner's own portal accounts
    Task<long?> PortalCompanyIdAsync(long tenantId, long userId);
    Task<PagedResult<PortalFileDto>> PortalListAsync(long tenantId, long partnerId, ListQuery q);
    Task<PortalFileDto?> PortalGetAsync(long tenantId, long partnerId, long documentId);
}

public sealed record PortalFileDto(long Id, string DocumentNo, string Title, string Category, string FileName, string ContentType, long FileSize, DateTime CreatedAt,
    string? CreatedByName);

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
        // IFC (ISO 10303-21 STEP text), with or without a UTF-8 BOM – stored for the BIM module, parsed only by its background job
        [".ifc"] = [[0x49, 0x53, 0x4F, 0x2D, 0x31, 0x30, 0x33, 0x30, 0x33, 0x2D, 0x32, 0x31], [0xEF, 0xBB, 0xBF, 0x49, 0x53, 0x4F, 0x2D, 0x31, 0x30, 0x33, 0x30, 0x33]],
        [".csv"] = null,
        [".txt"] = null,
    };

    /// <summary>Business entities a document may be linked to (whitelist – prevents arbitrary polymorphic links).</summary>
    public static readonly string[] LinkableEntities =
        ["prj.Project", "core.Partner", "ctr.Contract", "tnd.TenderPackage", "pur.PurchaseOrder", "pur.Rfq", "acp.Acceptance", "acp.PaymentClaim", "ops.SiteDiary", "ops.Incident", "ops.FieldIssue"];

    public static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".png", ".webp"];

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
            var owner = await repo.GetEntityOwnerAsync(me.TenantId, clean.EntityName, clean.EntityId.Value)
                ?? throw ValidationException.For("entityId", "Đối tượng liên kết không tồn tại.");
            // same company as the document, and a project the uploader may work on (not only the same tenant)
            if (owner.CompanyId is { } oc && oc != me.CompanyId) throw ValidationException.For("entityId", "Đối tượng liên kết không tồn tại.");
            if (owner.ProjectId is { } op)
            {
                if (clean.ProjectId is { } dp && dp != op) throw ValidationException.For("entityId", "Đối tượng liên kết thuộc dự án khác với tài liệu.");
                await authz.EnsureProjectAccessAsync(op, Permissions.Document.Upload);
            }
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

    /// <summary>
    /// Stores a file that belongs to a business record the CALLER has already authorised (e.g. a photo of a field issue the user may work on):
    /// same validation (extension whitelist, magic bytes, size) and numbering as an upload, but no document-module permission is required.
    /// Returns the new document id. Runs inside the caller's transaction when there is one.
    /// </summary>
    public async Task<long> StoreAttachmentAsync(UploadMeta meta, IncomingFile file, IReadOnlyCollection<string> allowedExtensions, long? maxSize = null)
    {
        var (ext, safeName) = await ValidateFileAsync(file, maxSize ?? MaxFileSize);
        if (!allowedExtensions.Contains(ext)) throw ValidationException.For("file", $"Chỉ nhận tệp {string.Join(", ", allowedExtensions)}.");
        if (!DocumentCategories.All.Contains(meta.Category)) throw ValidationException.For("category", "Loại tài liệu không hợp lệ.");
        await using var content = file.Open();
        var stored = await storage.SaveAsync(me.TenantId, content, ext, CancellationToken.None);
        return await db.InTransactionAsync(async () =>
        {
            var docNo = await numbering.NextAsync("DOCUMENT", "TL");
            var newId = await repo.InsertAsync(me.TenantId, me.CompanyId, docNo, meta, me.UserId);
            await repo.InsertVersionAsync(me.TenantId, newId, 1, safeName, NormalizeContentType(ext), stored, null, me.UserId);
            if (meta.EntityName is not null && meta.EntityId is { } eid) await repo.InsertLinkAsync(me.TenantId, newId, meta.EntityName, eid, null, me.UserId);
            await audit.WriteAsync("UPLOAD", "doc.Document", newId, null, new { docNo, meta.Title, safeName, stored.Size, stored.Sha256, meta.EntityName, meta.EntityId });
            return newId;
        });
    }

    /// <summary>Opens the current version of a document for a caller that has authorised access through the owning business record.</summary>
    public async Task<FileDownload> OpenAttachmentAsync(long documentId)
    {
        var doc = await repo.GetAsync(me.TenantId, me.CompanyId, documentId) ?? throw new NotFoundException("Tài liệu", documentId);
        var version = await repo.GetVersionAsync(me.TenantId, documentId, doc.CurrentVersionNo) ?? throw new NotFoundException("Phiên bản", doc.CurrentVersionNo);
        var key = await repo.GetStorageKeyAsync(version.Id) ?? throw new NotFoundException("Tệp", version.Id);
        return new FileDownload(await storage.OpenReadAsync(key, CancellationToken.None), version.FileName, version.ContentType, doc.DocumentNo,
            doc.Confidentiality, doc.ProjectId);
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
        return new FileDownload(await storage.OpenReadAsync(key, CancellationToken.None), version.FileName, version.ContentType, doc.DocumentNo,
            doc.Confidentiality, doc.ProjectId);
    }

    /// <summary>
    /// File uploaded by a supplier/subcontractor portal account. Stored as a CONFIDENTIAL document of that partner (never tied to a project), so the
    /// vendor can attach it to its legal records; internal users see it through the normal document permissions.
    /// </summary>
    internal async Task<PortalFileDto> UploadForPartnerAsync(long tenantId, long partnerId, long userId, string category, string? title, IncomingFile file)
    {
        var (ext, safeName) = await ValidateFileAsync(file);
        var cleanTitle = AdminService.Optional(title, "title", 255) ?? Path.GetFileNameWithoutExtension(safeName);
        if (cleanTitle.Length == 0) cleanTitle = safeName;
        var companyId = await repo.PortalCompanyIdAsync(tenantId, userId) ?? throw new BusinessRuleException("NO_COMPANY", "Tenant chưa có công ty để lưu tài liệu.");
        await using var content = file.Open();
        var stored = await storage.SaveAsync(tenantId, content, ext, CancellationToken.None);
        var id = await db.InTransactionAsync(async () =>
        {
            // Portal numbers use their own prefix: the gap-free company sequence belongs to internal users.
            var docNo = $"TLNCC-{DateTime.UtcNow:yyyy}-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5))}";
            var meta = new UploadMeta(cleanTitle, category, null, partnerId, "CONFIDENTIAL", null, "Tải lên từ cổng nhà cung cấp", null, null);
            var newId = await repo.InsertAsync(tenantId, companyId, docNo, meta, userId);
            await repo.InsertVersionAsync(tenantId, newId, 1, safeName, NormalizeContentType(ext), stored, null, userId);
            await audit.WriteAsync("PORTAL_UPLOAD", "doc.Document", newId, null, new { docNo, partnerId, cleanTitle, safeName, stored.Size, stored.Sha256 });
            return newId;
        });
        return (await repo.PortalGetAsync(tenantId, partnerId, id))!;
    }

    internal async Task<FileDownload> PortalDownloadAsync(long tenantId, long partnerId, long documentId)
    {
        var f = await repo.PortalGetAsync(tenantId, partnerId, documentId) ?? throw new NotFoundException("Tệp", documentId);
        var version = await repo.GetVersionAsync(tenantId, documentId, 1) ?? throw new NotFoundException("Tệp", documentId);
        var key = await repo.GetStorageKeyAsync(version.Id) ?? throw new NotFoundException("Tệp", documentId);
        await audit.WriteAsync("PORTAL_DOWNLOAD", "doc.Document", documentId, null, new { partnerId });
        return new FileDownload(await storage.OpenReadAsync(key, CancellationToken.None), f.FileName, f.ContentType, f.DocumentNo);
    }

    /// <summary>
    /// File sent by an investor (client portal) for one project it has been granted: stored as an INTERNAL document of that project and of the
    /// investor partner, in the project's company, so the contractor's project team sees it through the normal document permissions.
    /// The caller (ClientPortalService) has already checked the client's access to the project and its role.
    /// </summary>
    internal async Task<(long Id, string DocumentNo)> UploadForClientAsync(long tenantId, long companyId, long projectId, long partnerId, long userId,
        string category, string title, IncomingFile file)
    {
        var (ext, safeName) = await ValidateFileAsync(file);
        await using var content = file.Open();
        var stored = await storage.SaveAsync(tenantId, content, ext, CancellationToken.None);
        return await db.InTransactionAsync(async () =>
        {
            // Client numbers use their own prefix: the gap-free company sequence belongs to internal users.
            var docNo = $"TLCDT-{DateTime.UtcNow:yyyy}-{Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(5))}";
            var meta = new UploadMeta(title, category, projectId, partnerId, "INTERNAL", null, "Tải lên từ cổng chủ đầu tư", null, null);
            var newId = await repo.InsertAsync(tenantId, companyId, docNo, meta, userId);
            await repo.InsertVersionAsync(tenantId, newId, 1, safeName, NormalizeContentType(ext), stored, null, userId);
            await audit.WriteAsync("CLIENT_UPLOAD", "doc.Document", newId, null, new { docNo, projectId, partnerId, title, safeName, stored.Size, stored.Sha256 });
            return (newId, docNo);
        });
    }

    private async Task EnsureCanReadAsync(DocumentDetail doc)
    {
        if (doc.ProjectId is { } pid) await authz.EnsureProjectAccessAsync(pid, Permissions.Document.View);
        if (doc.Confidentiality == "RESTRICTED" && doc.CreatedBy != me.UserId
            && !await authz.HasPermissionAsync(Permissions.Document.Manage) && !await repo.HasExplicitAccessAsync(doc.Id, me.UserId))
            throw new NotFoundException("Tài liệu", doc.Id);
    }

    private static async Task<(string Ext, string SafeName)> ValidateFileAsync(IncomingFile file, long maxSize = MaxFileSize)
    {
        if (file.Length <= 0) throw ValidationException.For("file", "Tệp rỗng.");
        if (file.Length > maxSize) throw ValidationException.For("file", $"Tệp vượt quá {maxSize / (1024 * 1024):N0} MB.");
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
        // RIFF is a container (WAV, AVI…): a WebP image carries "WEBP" at offset 8
        if (ext.Equals(".webp", StringComparison.OrdinalIgnoreCase) && (read < 12 || !head.AsSpan(8, 4).SequenceEqual("WEBP"u8)))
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
        ".ifc" => "application/x-step",
        _ => "application/octet-stream",
    };
}

/// <summary>Vendor portal files: upload, list and download only the files the caller's own partner uploaded through the portal.</summary>
public sealed class PortalFileService(Vendors.PortalContext portal, DocumentService documents, IDocumentRepository repo)
{
    public async Task<PortalFileDto> UploadAsync(string? title, IncomingFile file)
    {
        var who = await portal.RequireAsync();
        return await documents.UploadForPartnerAsync(who.TenantId, who.PartnerId, who.UserId, who.UserType == "SUBCONTRACTOR" ? "SUBCONTRACTOR" : "SUPPLIER", title, file);
    }

    public async Task<PagedResult<PortalFileDto>> ListAsync(ListQuery q)
    {
        var who = await portal.RequireAsync();
        return await repo.PortalListAsync(who.TenantId, who.PartnerId, q);
    }

    public async Task<FileDownload> DownloadAsync(long id)
    {
        var who = await portal.RequireAsync();
        return await documents.PortalDownloadAsync(who.TenantId, who.PartnerId, id);
    }

    /// <summary>True when the document was uploaded through the portal by this partner (used before linking it to the partner's records).</summary>
    public async Task<bool> OwnsAsync(long documentId)
    {
        var who = await portal.RequireAsync();
        return await repo.PortalGetAsync(who.TenantId, who.PartnerId, documentId) is not null;
    }
}
