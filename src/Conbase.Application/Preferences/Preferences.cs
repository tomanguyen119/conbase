using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Conbase.Shared;

namespace Conbase.Application.Preferences;

/// <summary>A saved preference. <see cref="Value"/> is null when the user has not saved one (the client then uses its defaults).</summary>
public sealed record UserPreferenceDto(string Key, JsonElement? Value, DateTime? UpdatedAt);

public sealed record StoredPreference(string PrefValue, DateTime? UpdatedAt);

/// <summary>The user's own menu: group order, renamed or added groups, which functions go where and which are hidden.
/// Only paths are stored: what a path opens, and whether the user may open it, is still decided by the app and the server.</summary>
public sealed record NavLayout(int Version, IReadOnlyList<NavLayoutGroup> Groups, IReadOnlyList<string> Hidden);
public sealed record NavLayoutGroup(string Key, string? Label, IReadOnlyList<string> Items);

/// <summary>V095: extra channels for the user's own notifications. EmailApproval: also e-mail me when a document waits for my approval
/// (and when my request is decided). Web Push is turned on per device (core.PushSubscription), not here.</summary>
public sealed record NotifyChannels(bool EmailApproval);

public interface IUserPreferenceRepository
{
    Task<StoredPreference?> GetAsync(long tenantId, long userId, string key);
    Task SaveAsync(long tenantId, long userId, string key, string json, DateTime now);
    Task<int> DeleteAsync(long tenantId, long userId, string key);
}

/// <summary>Per-user preferences. Tenant and user are always the authenticated caller's: a user reads and writes only their own rows.</summary>
public sealed partial class UserPreferenceService(IUserPreferenceRepository repo, ICurrentUser me, IClock clock)
{
    public const string NavLayoutKey = "nav.layout", NotifyChannelsKey = "notify.channels";
    public const int MaxGroups = 20, MaxItemsPerGroup = 60, MaxHidden = 200, MaxLabel = 60, MaxPath = 100, MaxBytes = 16_384;

    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    [GeneratedRegex("^[a-z0-9][a-z0-9-]{0,39}$")] private static partial Regex GroupKeyRx();
    [GeneratedRegex("^/([a-z0-9][a-z0-9/-]{0,98})?$")] private static partial Regex PathRx();

    public async Task<UserPreferenceDto> GetAsync(string key)
    {
        RequireKnown(key);
        var row = await repo.GetAsync(me.TenantId, me.UserId, key);
        if (row is null) return new UserPreferenceDto(key, null, null);
        using var doc = JsonDocument.Parse(row.PrefValue);
        return new UserPreferenceDto(key, doc.RootElement.Clone(), row.UpdatedAt);
    }

    public async Task<UserPreferenceDto> SaveAsync(string key, JsonElement value)
    {
        RequireKnown(key);
        if (value.ValueKind != JsonValueKind.Object) throw ValidationException.For("value", "Cấu hình phải là một đối tượng JSON.");
        if (value.GetRawText().Length > MaxBytes) throw ValidationException.For("value", "Cấu hình quá lớn.");
        string json;
        if (key == NotifyChannelsKey)
        {
            // only known fields, booleans only
            if (!value.TryGetProperty("emailApproval", out var email) || email.ValueKind is not (JsonValueKind.True or JsonValueKind.False))
                throw ValidationException.For("emailApproval", "Thiếu lựa chọn nhận email.");
            json = JsonSerializer.Serialize(new NotifyChannels(email.GetBoolean()), Json);
        }
        else
        {
            NavLayout? layout;
            try { layout = value.Deserialize<NavLayout>(Json); }
            catch (JsonException) { throw ValidationException.For("value", "Cấu hình menu không đúng định dạng."); }
            json = JsonSerializer.Serialize(CleanNavLayout(layout), Json);
        }
        var now = clock.UtcNow;
        await repo.SaveAsync(me.TenantId, me.UserId, key, json, now);
        using var doc = JsonDocument.Parse(json);
        return new UserPreferenceDto(key, doc.RootElement.Clone(), now);
    }

    public async Task<bool> ResetAsync(string key)
    {
        RequireKnown(key);
        return await repo.DeleteAsync(me.TenantId, me.UserId, key) > 0;
    }

    private static void RequireKnown(string key)
    {
        if (key is not (NavLayoutKey or NotifyChannelsKey)) throw ValidationException.For("key", "Loại cấu hình không được hỗ trợ.");
    }

    /// <summary>Checks the shape and limits and returns a normalized copy (trimmed labels, no duplicates). Unknown paths are kept:
    /// the client ignores paths it does not have, so a layout saved by a newer version does not break an older one.</summary>
    public static NavLayout CleanNavLayout(NavLayout? layout)
    {
        if (layout is null || layout.Groups is null) throw ValidationException.For("groups", "Thiếu danh sách nhóm menu.");
        if (layout.Version != 1) throw ValidationException.For("version", "Phiên bản cấu hình menu không được hỗ trợ.");
        if (layout.Groups.Count > MaxGroups) throw ValidationException.For("groups", $"Tối đa {MaxGroups} nhóm menu.");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var paths = new HashSet<string>(StringComparer.Ordinal);
        var groups = new List<NavLayoutGroup>();
        for (var i = 0; i < layout.Groups.Count; i++)
        {
            var g = layout.Groups[i];
            var field = $"groups[{i}]";
            if (g is null || g.Key is null || !GroupKeyRx().IsMatch(g.Key))
                throw ValidationException.For($"{field}.key", "Mã nhóm chỉ gồm chữ thường không dấu, số và dấu gạch ngang (tối đa 40 ký tự).");
            if (!keys.Add(g.Key)) throw ValidationException.For($"{field}.key", $"Nhóm '{g.Key}' bị trùng.");
            var label = string.IsNullOrWhiteSpace(g.Label) ? null : g.Label.Trim();
            if (label is not null && (label.Length > MaxLabel || label.Any(char.IsControl)))
                throw ValidationException.For($"{field}.label", $"Tên nhóm tối đa {MaxLabel} ký tự.");
            var items = g.Items ?? [];
            if (items.Count > MaxItemsPerGroup) throw ValidationException.For($"{field}.items", $"Mỗi nhóm tối đa {MaxItemsPerGroup} chức năng.");
            foreach (var p in items)
            {
                if (p is null || !PathRx().IsMatch(p)) throw ValidationException.For($"{field}.items", "Đường dẫn chức năng không hợp lệ.");
                if (!paths.Add(p)) throw ValidationException.For($"{field}.items", $"Chức năng '{p}' nằm ở nhiều nhóm.");
            }
            groups.Add(new NavLayoutGroup(g.Key, label, items.ToList()));
        }
        var hidden = layout.Hidden ?? [];
        if (hidden.Count > MaxHidden) throw ValidationException.For("hidden", $"Tối đa {MaxHidden} chức năng ẩn.");
        foreach (var p in hidden)
            if (p is null || !PathRx().IsMatch(p)) throw ValidationException.For("hidden", "Đường dẫn chức năng không hợp lệ.");
        return new NavLayout(1, groups, hidden.Distinct(StringComparer.Ordinal).ToList());
    }
}
