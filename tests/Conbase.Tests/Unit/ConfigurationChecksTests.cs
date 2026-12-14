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
        Assert.Empty(ConfigurationChecks.Review(Config(new()), new Env("Development")));
    }
}
