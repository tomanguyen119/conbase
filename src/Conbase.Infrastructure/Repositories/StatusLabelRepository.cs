using Conbase.Application.Abstractions;
using Conbase.Application.BusinessConfig;
using Conbase.Infrastructure.Data;

namespace Conbase.Infrastructure.Repositories;

/// <summary>Đợt 7 – tenant-level core.Setting rows (CompanyId NULL) of status display labels. Removing a label soft-deletes its row.</summary>
public sealed class StatusLabelRepository(IDbSession db) : RepositoryBase(db), IStatusLabelRepository
{
    private static long? NullIfZero(long v) => v == 0 ? null : v;

    public async Task<IReadOnlyList<(string Key, string? Value)>> TenantSettingsAsync(long tenantId, string prefix) =>
        (await QueryAsync<(string, string?)>("""
            SELECT SettingKey, SettingValue FROM core.Setting
            WHERE TenantId = @tenantId AND CompanyId IS NULL AND IsDeleted = 0 AND SettingKey LIKE @pattern
            """, new { tenantId, pattern = prefix.Replace("[", "[[]").Replace("%", "[%]").Replace("_", "[_]") + "%" })).ToList();

    public async Task<long> UpsertTenantSettingAsync(long tenantId, string key, string value, long userId)
    {
        var p = new { tenantId, key, value, userId = NullIfZero(userId) };
        var id = await ScalarAsync<long?>("""
            SELECT Id FROM core.Setting WITH (UPDLOCK, HOLDLOCK) WHERE TenantId = @tenantId AND CompanyId IS NULL AND SettingKey = @key AND IsDeleted = 0
            """, p);
        if (id is { } existing)
        {
            await ExecAsync("UPDATE core.Setting SET SettingValue = @value, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId WHERE Id = @existing",
                new { value, userId = NullIfZero(userId), existing });
            return existing;
        }
        return await ScalarAsync<long>("""
            INSERT core.Setting (TenantId, CompanyId, SettingKey, SettingValue, CreatedBy) OUTPUT inserted.Id VALUES (@tenantId, NULL, @key, @value, @userId)
            """, p);
    }

    public Task<int> SoftDeleteTenantSettingAsync(long tenantId, string key, long userId) => ExecAsync("""
        UPDATE core.Setting SET IsDeleted = 1, UpdatedAt = SYSUTCDATETIME(), UpdatedBy = @userId
        WHERE TenantId = @tenantId AND CompanyId IS NULL AND SettingKey = @key AND IsDeleted = 0
        """, new { tenantId, key, userId = NullIfZero(userId) });
}
