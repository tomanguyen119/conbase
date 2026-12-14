namespace Conbase.Api.Infrastructure;

/// <summary>
/// Startup review of security-relevant settings outside Development. Only WARNS (never stops a running system, never changes
/// configuration) and never logs a value – only the setting's name.
/// </summary>
public static class ConfigurationChecks
{
    public static IReadOnlyList<string> Review(IConfiguration c, IHostEnvironment env)
    {
        var w = new List<string>();
        if (env.IsDevelopment()) return w;
        if (string.IsNullOrWhiteSpace(c["Security:SecretKey"]))
            w.Add("Security:SecretKey is not set: stored secrets are encrypted with a key derived from Jwt:SigningKey. Set a separate 32-byte key (docs/12-security.md §7.3).");
        // Separate accounts are configured either way: the migration login given to this process, or (recommended) only to the
        // deployment step, with Database:RuntimeUser naming the least-privileged login this process runs as.
        if (string.IsNullOrWhiteSpace(c["Database:MigrationConnectionString"]) && string.IsNullOrWhiteSpace(c["Database:RuntimeUser"]))
            w.Add("Database:MigrationConnectionString / Database:RuntimeUser are not set: migrations and the application share one account. Use a separate runtime login (docs/12-security.md §7.1).");
        if (c.GetValue("Database:AutoMigrate", true))
            w.Add("Database:AutoMigrate is on: prefer running `--migrate` as a deployment step with the migration account.");
        var root = c["Storage:RootPath"] ?? "storage";
        if (!Path.IsPathRooted(root))
            w.Add("Storage:RootPath is relative (inside the application folder): use an absolute path on a separate, backed-up volume outside the web root (FILE-5).");
        if (c.GetValue("Swagger:Enabled", false))
            w.Add("Swagger:Enabled is on outside Development: the API description is public.");
        if (c.GetValue("Seed:Enabled", false))
            w.Add("Seed:Enabled is on outside Development.");
        if ((c["Security:Identity:AppUrl"] ?? "") is { Length: > 0 } appUrl && !appUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            w.Add("Security:Identity:AppUrl is not https: links in e-mails and QR approvals would travel in clear text.");
        // CFG-4: values copied from appsettings.Development.json (named only, never echoed)
        foreach (var key in new[] { "Jwt:SigningKey", "Security:SecretKey", "Benchmark:PoolKey" })
            if ((c[key] ?? "") is { Length: > 0 } v && (v.Contains("dev-only", StringComparison.OrdinalIgnoreCase) || v.Contains("change-me", StringComparison.OrdinalIgnoreCase)))
                w.Add($"{key} is a development placeholder: generate a new random key and keep it in a secret store (docs/13-deployment-guide.md).");
        foreach (var key in new[] { "Database:ConnectionString", "Database:MigrationConnectionString" })
            if (UsesSa(c[key]))
                w.Add($"{key} signs in as 'sa': the application must not run as sysadmin/db_owner (docs/12-security.md §7.1).");
        if (c.GetValue("Seed:Enabled", false) && (c["Seed:AdminPassword"] ?? "") == "Admin@123456")
            w.Add("Seed:AdminPassword is the documented development password.");
        if ((c["AllowedHosts"] ?? "*") == "*")
            w.Add("AllowedHosts is '*': restrict it to the public host name(s).");
        return w;
    }

    private static bool UsesSa(string? cs)
    {
        if (string.IsNullOrWhiteSpace(cs)) return false;
        try
        {
            var b = new System.Data.Common.DbConnectionStringBuilder { ConnectionString = cs };
            foreach (var k in new[] { "User Id", "UID", "User", "Username" })
                if (b.TryGetValue(k, out var u) && string.Equals(u?.ToString()?.Trim(), "sa", StringComparison.OrdinalIgnoreCase)) return true;
        }
        catch (ArgumentException) { }
        return false;
    }

    public static void Warn(IConfiguration c, IHostEnvironment env, ILogger log)
    {
        foreach (var m in Review(c, env)) log.LogWarning("Configuration: {Message}", m);
    }
}
