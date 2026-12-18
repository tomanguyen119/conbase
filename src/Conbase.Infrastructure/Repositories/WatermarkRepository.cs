using Conbase.Application.Abstractions;
using Conbase.Application.Security;
using Conbase.Infrastructure.Data;
using Dapper;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Caching.Memory;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Watermark policies (V090). Versions are immutable, so a loaded version and a logo's bytes are cached by id without invalidation.</summary>
public sealed class WatermarkRepository(IDbSession db, IMemoryCache cache, IFileStorage storage) : RepositoryBase(db), IWatermarkRepository
{
    private async Task<List<T>> Q<T>(string sql, object? p = null) => (await QueryAsync<T>(sql, p)).AsList();

    private sealed record VersionRow(long Id, long PolicyId, int VersionNo, string? CopyrightText, bool AllowUserEmail, bool AllowIpAddress, bool AllowSessionId,
        string? UiModules, string? UiTemplateKey);

    private const string VersionColumns = "v.Id, v.PolicyId, v.VersionNo, v.CopyrightText, v.AllowUserEmail, v.AllowIpAddress, v.AllowSessionId, v.UiModules, v.UiTemplateKey";

    private async Task<WatermarkPolicySnapshot> LoadAsync(VersionRow v)
    {
        var key = $"wm:version:{v.Id}";
        if (cache.TryGetValue(key, out WatermarkPolicySnapshot? hit) && hit is not null) return hit;
        var templates = await Q<WatermarkTemplateDto>("""
            SELECT TemplateKey, TemplateName, ContentText, HeaderText, FooterText, FontFamily, FontSize, ColorHex, Opacity, RotationDegrees, Position,
                   SpacingX, SpacingY, LogoAssetId, Layer
            FROM sec.WatermarkTemplate WHERE PolicyVersionId = @Id ORDER BY Id
            """, new { v.Id });
        var rules = await Q<WatermarkRuleDto>("""
            SELECT SortOrder, ScopeType, ScopeValue, Format, Purpose, EnableWatermark, EnableUi, EnableDocument, EnableExport, EnablePrint, EnableDynamic,
                   EnableInvisible, EnableConfidential, EnableAudit, TemplateKey, Note
            FROM sec.WatermarkRule WHERE PolicyVersionId = @Id ORDER BY SortOrder, Id
            """, new { v.Id });
        var screens = (v.UiModules ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var snap = new WatermarkPolicySnapshot(v.PolicyId, v.Id, v.VersionNo,
            new WatermarkSettingsDto(v.CopyrightText, v.AllowUserEmail, v.AllowIpAddress, v.AllowSessionId, screens, v.UiTemplateKey), templates, rules);
        cache.Set(key, snap, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(30) });
        return snap;
    }

    public async Task<WatermarkPolicySnapshot?> CurrentAsync(long? tenantId)
    {
        var v = await FirstAsync<VersionRow>($"""
            SELECT {VersionColumns}
            FROM sec.WatermarkPolicy h JOIN sec.WatermarkPolicyVersion v ON v.PolicyId = h.Id AND v.VersionNo = h.CurrentVersionNo
            WHERE (h.TenantId = @tenantId OR (@tenantId IS NULL AND h.TenantId IS NULL))
            """, new { tenantId });
        return v is null ? null : await LoadAsync(v);
    }

    public Task<WatermarkHead?> HeadAsync(long tenantId) => FirstAsync<WatermarkHead>($"""
        SELECT h.Id AS PolicyId, h.CurrentVersionNo AS VersionNo, {RowVersionB64("h.RowVersion")} AS RowVersion, h.UpdatedAt, u.FullName AS UpdatedByName
        FROM sec.WatermarkPolicy h LEFT JOIN core.AppUser u ON u.Id = h.UpdatedBy
        WHERE h.TenantId = @tenantId
        """, new { tenantId });

    public async Task<WatermarkPolicySnapshot?> VersionAsync(long tenantId, int versionNo)
    {
        var v = await FirstAsync<VersionRow>($"""
            SELECT {VersionColumns}
            FROM sec.WatermarkPolicy h JOIN sec.WatermarkPolicyVersion v ON v.PolicyId = h.Id
            WHERE h.TenantId = @tenantId AND v.VersionNo = @versionNo
            """, new { tenantId, versionNo });
        return v is null ? null : await LoadAsync(v);
    }

    public async Task<IReadOnlyList<WatermarkVersionItem>> VersionsAsync(long tenantId) => await Q<WatermarkVersionItem>("""
        SELECT v.VersionNo, v.CreatedAt, u.FullName AS CreatedByName, v.ChangeNote,
               (SELECT COUNT(*) FROM sec.WatermarkTemplate t WHERE t.PolicyVersionId = v.Id) AS TemplateCount,
               (SELECT COUNT(*) FROM sec.WatermarkRule r WHERE r.PolicyVersionId = v.Id) AS RuleCount,
               CAST(CASE WHEN v.VersionNo = h.CurrentVersionNo THEN 1 ELSE 0 END AS bit) AS IsCurrent
        FROM sec.WatermarkPolicy h JOIN sec.WatermarkPolicyVersion v ON v.PolicyId = h.Id
        LEFT JOIN core.AppUser u ON u.Id = v.CreatedBy
        WHERE h.TenantId = @tenantId
        ORDER BY v.VersionNo DESC
        """, new { tenantId });

    public async Task<int?> SaveVersionAsync(long tenantId, WatermarkHead? head, byte[]? rowVersion, WatermarkPolicyInput input, long userId)
    {
        long policyId;
        int versionNo;
        if (head is null)
        {
            try
            {
                policyId = await ScalarAsync<long>("""
                    INSERT sec.WatermarkPolicy (TenantId, CurrentVersionNo, UpdatedBy) OUTPUT inserted.Id VALUES (@tenantId, 1, @userId)
                    """, new { tenantId, userId });
            }
            catch (SqlException ex) when (ex.Number is 2601 or 2627)
            {
                return null; // someone saved the first version at the same moment
            }
            versionNo = 1;
        }
        else
        {
            var next = await ScalarAsync<int?>("""
                UPDATE sec.WatermarkPolicy SET CurrentVersionNo = CurrentVersionNo + 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
                OUTPUT inserted.CurrentVersionNo
                WHERE Id = @Id AND TenantId = @tenantId AND RowVersion = @rowVersion
                """, new { head.PolicyId, Id = head.PolicyId, tenantId, userId, rowVersion });
            if (next is null) return null;
            policyId = head.PolicyId;
            versionNo = next.Value;
        }
        var s = input.Settings;
        var versionId = await ScalarAsync<long>("""
            INSERT sec.WatermarkPolicyVersion (PolicyId, TenantId, VersionNo, CopyrightText, AllowUserEmail, AllowIpAddress, AllowSessionId, UiModules,
                UiTemplateKey, ChangeNote, CreatedBy)
            OUTPUT inserted.Id
            VALUES (@policyId, @tenantId, @versionNo, @CopyrightText, @AllowUserEmail, @AllowIpAddress, @AllowSessionId, @ui, @UiTemplateKey, @ChangeNote, @userId)
            """, new
        {
            policyId, tenantId, versionNo, s.CopyrightText, s.AllowUserEmail, s.AllowIpAddress, s.AllowSessionId,
            ui = s.UiScreens.Count == 0 ? null : string.Join(',', s.UiScreens), s.UiTemplateKey, input.ChangeNote, userId,
        });
        foreach (var t in input.Templates)
            await ExecAsync("""
                INSERT sec.WatermarkTemplate (PolicyVersionId, TenantId, TemplateKey, TemplateName, ContentText, HeaderText, FooterText, FontFamily, FontSize,
                    ColorHex, Opacity, RotationDegrees, Position, SpacingX, SpacingY, LogoAssetId, Layer)
                VALUES (@versionId, @tenantId, @TemplateKey, @TemplateName, @ContentText, @HeaderText, @FooterText, @FontFamily, @FontSize, @ColorHex, @Opacity,
                    @RotationDegrees, @Position, @SpacingX, @SpacingY, @LogoAssetId, @Layer)
                """, new
            {
                versionId, tenantId, t.TemplateKey, t.TemplateName, t.ContentText, t.HeaderText, t.FooterText, t.FontFamily, t.FontSize, t.ColorHex, t.Opacity,
                t.RotationDegrees, t.Position, t.SpacingX, t.SpacingY, t.LogoAssetId, t.Layer,
            });
        foreach (var r in input.Rules)
            await ExecAsync("""
                INSERT sec.WatermarkRule (PolicyVersionId, TenantId, SortOrder, ScopeType, ScopeValue, Format, Purpose, EnableWatermark, EnableUi, EnableDocument,
                    EnableExport, EnablePrint, EnableDynamic, EnableInvisible, EnableConfidential, EnableAudit, TemplateKey, Note)
                VALUES (@versionId, @tenantId, @SortOrder, @ScopeType, @ScopeValue, @Format, @Purpose, @EnableWatermark, @EnableUi, @EnableDocument,
                    @EnableExport, @EnablePrint, @EnableDynamic, @EnableInvisible, @EnableConfidential, @EnableAudit, @TemplateKey, @Note)
                """, new
            {
                versionId, tenantId, r.SortOrder, r.ScopeType, r.ScopeValue, r.Format, r.Purpose, r.EnableWatermark, r.EnableUi, r.EnableDocument, r.EnableExport,
                r.EnablePrint, r.EnableDynamic, r.EnableInvisible, r.EnableConfidential, r.EnableAudit, r.TemplateKey, r.Note,
            });
        return versionNo;
    }

    /// <summary>Roles of the user, directly or through a group, valid today (same rules as the permission check).</summary>
    public async Task<IReadOnlySet<long>> RoleIdsAsync(long tenantId, long userId, DateOnly today) => (await Q<long>("""
        SELECT DISTINCT a.RoleId
        FROM core.RoleAssignment a JOIN core.Role r ON r.Id = a.RoleId AND r.TenantId = @tenantId AND r.IsDeleted = 0
        WHERE a.TenantId = @tenantId AND a.IsDeleted = 0
          AND (a.ValidFrom IS NULL OR a.ValidFrom <= @today) AND (a.ValidTo IS NULL OR a.ValidTo >= @today)
          AND (a.UserId = @userId OR a.GroupId IN (SELECT gm.GroupId FROM core.UserGroupMember gm WHERE gm.UserId = @userId))
        """, new { tenantId, userId, today = today.ToDateTime(TimeOnly.MinValue) })).ToHashSet();

    public async Task<WatermarkIdentity> IdentityAsync(long tenantId, long companyId, long userId)
    {
        var row = await FirstAsync<(string? FullName, string? Email, string? CompanyName, string? TenantName)>("""
            SELECT u.FullName, u.Email,
                   (SELECT c.CompanyName FROM core.Company c WHERE c.Id = @companyId AND c.TenantId = @tenantId) AS CompanyName,
                   (SELECT t.TenantName FROM core.Tenant t WHERE t.Id = @tenantId) AS TenantName
            FROM core.AppUser u WHERE u.Id = @userId AND u.TenantId = @tenantId
            """, new { tenantId, companyId, userId });
        return new WatermarkIdentity(userId, row.FullName, row.Email, row.CompanyName, row.TenantName, null, null, tenantId);
    }

    public async Task<IReadOnlyList<WatermarkOption>> RolesAsync(long tenantId) => await Q<WatermarkOption>("""
        SELECT CAST(Id AS nvarchar(20)) AS Code, RoleName AS Label FROM core.Role WHERE TenantId = @tenantId AND IsDeleted = 0 ORDER BY RoleName
        """, new { tenantId });

    public async Task<bool> RoleExistsAsync(long tenantId, long roleId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.Role WHERE Id = @roleId AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, roleId }) > 0;

    public async Task<bool> UserExistsAsync(long tenantId, long userId) =>
        await ScalarAsync<int>("SELECT COUNT(*) FROM core.AppUser WHERE Id = @userId AND TenantId = @tenantId AND IsDeleted = 0", new { tenantId, userId }) > 0;

    public async Task<IReadOnlyList<WatermarkAssetDto>> AssetsAsync(long tenantId) => await Q<WatermarkAssetDto>("""
        SELECT a.Id, a.AssetName, a.AssetKind, a.ContentType, a.FileSize, a.Width, a.Height, a.IsArchived, a.CreatedAt, u.FullName AS CreatedByName
        FROM sec.WatermarkAsset a LEFT JOIN core.AppUser u ON u.Id = a.CreatedBy
        WHERE a.TenantId = @tenantId ORDER BY a.IsArchived, a.Id DESC
        """, new { tenantId });

    public Task<WatermarkAssetRow?> AssetAsync(long tenantId, long id) => FirstAsync<WatermarkAssetRow>(
        "SELECT Id, ContentType, StorageKey, IsArchived FROM sec.WatermarkAsset WHERE Id = @id AND TenantId = @tenantId", new { tenantId, id });

    public Task<long> InsertAssetAsync(long tenantId, string name, string kind, string contentType, int size, int width, int height, StoredFile file, long userId) =>
        ScalarAsync<long>("""
            INSERT sec.WatermarkAsset (TenantId, AssetName, AssetKind, ContentType, FileSize, Width, Height, Sha256, StorageKey, CreatedBy)
            OUTPUT inserted.Id VALUES (@tenantId, @name, @kind, @contentType, @size, @width, @height, @Sha256, @StorageKey, @userId)
            """, new { tenantId, name, kind, contentType, size, width, height, file.Sha256, file.StorageKey, userId });

    public async Task<bool> SetAssetArchivedAsync(long tenantId, long id, bool archived) =>
        await ExecAsync("UPDATE sec.WatermarkAsset SET IsArchived = @archived WHERE Id = @id AND TenantId = @tenantId", new { tenantId, id, archived }) > 0;

    public async Task<byte[]?> AssetBytesAsync(long tenantId, long id)
    {
        var key = $"wm:asset:{tenantId}:{id}";
        if (cache.TryGetValue(key, out byte[]? hit) && hit is not null) return hit;
        var asset = await AssetAsync(tenantId, id);
        if (asset is null) return null;
        try
        {
            await using var s = await storage.OpenReadAsync(asset.StorageKey, CancellationToken.None);
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms);
            var bytes = ms.ToArray();
            cache.Set(key, bytes, new MemoryCacheEntryOptions { SlidingExpiration = TimeSpan.FromMinutes(30) });
            return bytes;
        }
        catch (IOException)
        {
            return null; // file missing in storage: the decision carries a note, the export continues without the logo
        }
    }
}
