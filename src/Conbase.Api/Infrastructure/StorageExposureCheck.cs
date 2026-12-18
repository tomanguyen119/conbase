namespace Conbase.Api.Infrastructure;

/// <summary>
/// Stored files (documents, attachments, IFC models, report exports) must never be reachable as static files: they are served only through
/// authenticated actions that re-check permission and tenant and go through the Export Security Pipeline. The API refuses to start when the
/// storage root lies inside the web root (or is the web root), whatever the environment.
/// </summary>
public static class StorageExposureCheck
{
    public static string? Problem(string storageRoot, string? webRoot, string contentRoot)
    {
        static string Full(string p) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(p)) + Path.DirectorySeparatorChar;
        var storage = Full(Path.IsPathRooted(storageRoot) ? storageRoot : Path.Combine(Directory.GetCurrentDirectory(), storageRoot));
        var web = Full(webRoot ?? Path.Combine(contentRoot, "wwwroot"));
        return storage.StartsWith(web, StringComparison.OrdinalIgnoreCase)
            ? "Storage:RootPath nằm trong thư mục web công khai (wwwroot) – tệp lưu trữ sẽ tải được không cần đăng nhập. Đặt Storage:RootPath ra ngoài wwwroot."
            : null;
    }

    public static void Ensure(string storageRoot, string? webRoot, string contentRoot)
    {
        if (Problem(storageRoot, webRoot, contentRoot) is { } p) throw new InvalidOperationException(p);
    }
}
