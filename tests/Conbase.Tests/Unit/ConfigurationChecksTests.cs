using Conbase.Api.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace Conbase.Tests.Unit;

public class ConfigurationChecksTests
{
    private sealed class Env(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Conbase.Api";
        public string ContentRootPath { get; set; } = "/app";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private static IConfiguration Config(Dictionary<string, string?> v) => new ConfigurationBuilder().AddInMemoryCollection(v).Build();

    [Fact]
    public void Production_defaults_are_flagged_by_setting_name_only()
    {
        const string secret = "Server=db;Password=Sup3rSecret!";
        var w = ConfigurationChecks.Review(Config(new() { ["Database:ConnectionString"] = secret, ["Storage:RootPath"] = "storage", ["Swagger:Enabled"] = "true" }), new Env("Production"));
        Assert.Contains(w, m => m.StartsWith("Storage:RootPath"));
        Assert.Contains(w, m => m.StartsWith("Security:SecretKey"));
        Assert.Contains(w, m => m.StartsWith("Database:MigrationConnectionString"));
        Assert.Contains(w, m => m.StartsWith("Swagger:Enabled"));
        Assert.DoesNotContain(w, m => m.Contains("Sup3rSecret"));
    }

    [Fact]
    public void A_hardened_configuration_and_development_raise_nothing()
    {
        var hardened = Config(new()
        {
            ["Security:SecretKey"] = "x", ["Database:MigrationConnectionString"] = "x", ["Database:AutoMigrate"] = "false",
            ["Storage:RootPath"] = "/var/lib/conbase/storage", ["Security:Identity:AppUrl"] = "https://erp.example.vn", ["AllowedHosts"] = "erp.example.vn",
        });
        Assert.Empty(ConfigurationChecks.Review(hardened, new Env("Production")));
        // the migration login only in the deployment step (deploy/windows-iis): the runtime process names its own login instead
        var runtimeOnly = Config(new()
        {
            ["Security:SecretKey"] = "x", ["Database:RuntimeUser"] = "conbase_app", ["Database:AutoMigrate"] = "false",
            ["Storage:RootPath"] = "/var/lib/conbase/storage", ["Security:Identity:AppUrl"] = "https://erp.example.vn", ["AllowedHosts"] = "erp.example.vn",
        });
        Assert.Empty(ConfigurationChecks.Review(runtimeOnly, new Env("Production")));
        Assert.Empty(ConfigurationChecks.Review(Config(new()), new Env("Development")));
    }

    [Fact]
    public void Development_values_copied_to_production_are_named_without_their_value()
    {
        var w = ConfigurationChecks.Review(Config(new()
        {
            ["Jwt:SigningKey"] = "dev-only-signing-key-change-me-0123456789abcdef",
            ["Database:ConnectionString"] = "Server=db;Database=Conbase;User Id=sa;Password=Conbase@Dev2026",
            ["Seed:Enabled"] = "true", ["Seed:AdminPassword"] = "Admin@123456",
        }), new Env("Production"));
        Assert.Contains(w, m => m.StartsWith("Jwt:SigningKey is a development placeholder"));
        Assert.Contains(w, m => m.StartsWith("Database:ConnectionString signs in as 'sa'"));
        Assert.Contains(w, m => m.StartsWith("Seed:AdminPassword"));
        Assert.DoesNotContain(w, m => m.Contains("dev-only-signing") || m.Contains("Conbase@Dev2026") || m.Contains("Admin@123456"));

        // a least-privilege login whose name merely contains "sa" is not flagged
        var ok = ConfigurationChecks.Review(Config(new() { ["Database:ConnectionString"] = "Server=db;User Id=conbase_app;Password=x" }), new Env("Production"));
        Assert.DoesNotContain(ok, m => m.Contains("signs in as 'sa'"));
    }
}
