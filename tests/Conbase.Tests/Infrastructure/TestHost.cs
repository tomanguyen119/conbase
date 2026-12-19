using Microsoft.AspNetCore.Builder;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Dapper;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Data.SqlClient;
using Xunit;

namespace Conbase.Tests.Infrastructure;

/// <summary>
/// Boots the real API against a throw-away SQL Server database (migrations run on startup) – no mocks.
/// SQL Server comes from CONBASE_TEST_SQL (default: local Docker instance).
/// </summary>
public sealed class ConbaseFactory : WebApplicationFactory<Program>, IAsyncLifetime
{
    public const string AdminPassword = "Admin@Test12345";
    public static string ServerConnection =>
        Environment.GetEnvironmentVariable("CONBASE_TEST_SQL")
        ?? "Server=localhost,1433;User Id=sa;Password=Conbase@Dev2026;TrustServerCertificate=true;Encrypt=true";

    public string DatabaseName { get; } = "ConbaseTest_" + Guid.NewGuid().ToString("N")[..12];
    /// <summary>Privileged connection for test set-up and assertions (and for migrations, as the deployment account would).</summary>
    public string ConnectionString => new SqlConnectionStringBuilder(ServerConnection) { InitialCatalog = DatabaseName }.ConnectionString;

    /// <summary>The application itself runs as a least-privilege login (role conbase_runtime, migration V027) – never sa / db_owner.</summary>
    public const string RuntimeLogin = "conbase_test_app";
    private const string RuntimePassword = "Runtime#Test2026x";
    public string RuntimeConnectionString => new SqlConnectionStringBuilder(ServerConnection)
    {
        InitialCatalog = DatabaseName, UserID = RuntimeLogin, Password = RuntimePassword, IntegratedSecurity = false,
    }.ConnectionString;

    private static void EnsureRuntimeLogin()
    {
        using var conn = new SqlConnection(ServerConnection);
        conn.Open();
        conn.Execute($"IF SUSER_ID(N'{RuntimeLogin}') IS NULL CREATE LOGIN [{RuntimeLogin}] WITH PASSWORD = N'{RuntimePassword}', CHECK_POLICY = OFF");
    }
    private readonly string _storage = Path.Combine(Path.GetTempPath(), "conbase-test-" + Guid.NewGuid().ToString("N"));

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        EnsureRuntimeLogin();
        var settings = new Dictionary<string, string?>
        {
            ["Database:ConnectionString"] = RuntimeConnectionString,
            ["Database:MigrationConnectionString"] = ConnectionString,
            ["Database:RuntimeUser"] = RuntimeLogin,
            ["Database:AutoMigrate"] = "true",
            ["Jwt:SigningKey"] = "test-signing-key-0123456789-abcdefghijklmnop",
            ["Seed:Enabled"] = "true",
            ["Seed:TenantCode"] = "T1",
            ["Seed:AdminUserName"] = "admin",
            ["Seed:AdminEmail"] = "admin@t1.test",
            ["Seed:AdminPassword"] = AdminPassword,
            ["Storage:RootPath"] = _storage,
            ["Jobs:Enabled"] = "false",
            ["Benchmark:PoolKey"] = "test-benchmark-pool-key-0123456789-abcdefghijkl",
            ["RateLimit:AuthPerMinute"] = "10000",
            ["RateLimit:RefreshPerMinute"] = "10000",
            ["RateLimit:PerMinute"] = "100000",
            ["RateLimit:QrPollPerMinute"] = "100000",
            ["Security:Identity:AppUrl"] = "https://conbase.test",
            ["Security:Identity:QrStartsPerIpPer10Min"] = "100000",
            ["Security:WebAuthn:RpId"] = "conbase.test",
            ["Security:WebAuthn:Origins:0"] = "https://conbase.test",
        };
        // CONBASE_TEST_SQLCOMPAT=legacy runs the SQL Server 2014 statements on any server (docs/13-deployment-guide.md, "SQL Server 2014")
        if (Environment.GetEnvironmentVariable("CONBASE_TEST_SQLCOMPAT") is { Length: > 0 } compat) settings["Database:SqlCompatibility"] = compat;
        foreach (var (key, value) in settings) builder.UseSetting(key, value);
        // the AI provider is never called for real in tests
        builder.ConfigureTestServices(s =>
        {
            s.AddHttpClient("llm").ConfigurePrimaryHttpMessageHandler(() => new ScriptedLlmHandler(Llm));
            s.AddHttpClient("hronline").ConfigurePrimaryHttpMessageHandler(() => new FakeHrOnlineHandler(Hr)); // HrOnline is never called for real
            s.AddHttpClient("bankapi").ConfigurePrimaryHttpMessageHandler(() => new FakeBankApiHandler(Bank)); // no bank is ever called
            s.AddSingleton<Conbase.Application.Identity.ISecurityMailer>(Mail); // codes and reset links are captured, never sent
            s.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, TestClientIpFilter>(); // TestServer has no client address
            ExportRecorder.Decorate(s, Exports); // export inventory (docs/27): every file a test downloads is recorded as a pipeline call
        });
    }

    public ScriptedLlm Llm { get; } = new();
    public FakeHrOnline Hr { get; } = new();
    public FakeBankApi Bank { get; } = new();
    public CapturingMailer Mail { get; } = new();
    public ExportRecorder Exports { get; } = new();

    public Task InitializeAsync()
    {
        _ = Server; // triggers startup: migrations + bootstrap
        return Task.CompletedTask;
    }

    async Task IAsyncLifetime.DisposeAsync()
    {
        Dispose();
        SqlConnection.ClearAllPools();
        await using var conn = new SqlConnection(ServerConnection);
        await conn.ExecuteAsync($"IF DB_ID('{DatabaseName}') IS NOT NULL BEGIN ALTER DATABASE [{DatabaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{DatabaseName}]; END");
        if (Directory.Exists(_storage)) Directory.Delete(_storage, true);
    }

    public SqlConnection OpenDb()
    {
        var c = new SqlConnection(ConnectionString);
        c.Open();
        return c;
    }

    public async Task<ApiClient> LoginAsync(string user = "admin", string password = AdminPassword, string tenant = "T1")
    {
        var api = new ApiClient(CreateClient());
        await api.LoginAsync(tenant, user, password);
        return api;
    }
}

[CollectionDefinition("api")]
public sealed class ApiCollection : ICollectionFixture<ConbaseFactory>;

public sealed record ErrorBody(string Code, string Message, Dictionary<string, string[]>? Details);
public sealed record Tokens(string AccessToken, DateTime AccessTokenExpiresAt, string RefreshToken, DateTime RefreshTokenExpiresAt);

/// <summary>Thin typed client over the real HTTP pipeline.</summary>
public sealed class ApiClient(HttpClient http)
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public HttpClient Http { get; } = http;
    public Tokens? Tokens { get; private set; }

    public async Task LoginAsync(string tenant, string user, string password)
    {
        var res = await PostAsync<Tokens>("/api/auth/login", new { tenantCode = tenant, userName = user, password });
        Assert.True(res.Status == HttpStatusCode.OK, $"login failed: {res.Body}");
        UseTokens(res.Data!);
    }

    public void UseTokens(Tokens t)
    {
        Tokens = t;
        Http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", t.AccessToken);
    }

    public void UseCompany(long companyId)
    {
        Http.DefaultRequestHeaders.Remove("X-Company-Id");
        Http.DefaultRequestHeaders.Add("X-Company-Id", companyId.ToString());
    }

    public sealed record Result<T>(HttpStatusCode Status, T? Data, ErrorBody? Error, string Body);

    public Task<Result<T>> GetAsync<T>(string url) => SendAsync<T>(new HttpRequestMessage(HttpMethod.Get, url));
    public Task<Result<T>> PostAsync<T>(string url, object? body) => SendAsync<T>(new HttpRequestMessage(HttpMethod.Post, url) { Content = JsonContent.Create(body) });
    public Task<Result<T>> PutAsync<T>(string url, object body) => SendAsync<T>(new HttpRequestMessage(HttpMethod.Put, url) { Content = JsonContent.Create(body) });
    public Task<Result<T>> DeleteAsync<T>(string url) => SendAsync<T>(new HttpRequestMessage(HttpMethod.Delete, url));
    public Task<Result<T>> SendFormAsync<T>(string url, MultipartFormDataContent form) => SendAsync<T>(new HttpRequestMessage(HttpMethod.Post, url) { Content = form });

    public async Task<Result<T>> SendAsync<T>(HttpRequestMessage req)
    {
        using var res = await Http.SendAsync(req);
        var body = await res.Content.ReadAsStringAsync();
        T? data = default;
        ErrorBody? error = null;
        if (body.StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.TryGetProperty("error", out var e) && e.ValueKind == JsonValueKind.Object)
                error = e.Deserialize<ErrorBody>(Json);
            if (doc.RootElement.TryGetProperty("data", out var d) && d.ValueKind != JsonValueKind.Null)
                data = d.Deserialize<T>(Json);
        }
        return new Result<T>(res.StatusCode, data, error, body);
    }

    public async Task<T> OkAsync<T>(Task<Result<T>> call)
    {
        var r = await call;
        Assert.True(r.Status is HttpStatusCode.OK or HttpStatusCode.Created, $"Expected success but got {(int)r.Status}: {r.Body}");
        return r.Data!;
    }
}

/// <summary>Captures security e-mails (one-time codes, reset links) so tests can read them.</summary>
public sealed class CapturingMailer : Conbase.Application.Identity.ISecurityMailer
{
    private readonly List<(string To, string Subject, string Body)> _sent = [];
    public bool Configured { get; set; } = true;

    public Task SendAsync(string to, string subject, string body, CancellationToken ct = default)
    {
        lock (_sent) _sent.Add((to, subject, body));
        return Task.CompletedTask;
    }

    public (string To, string Subject, string Body)? Last(string to)
    {
        lock (_sent) return _sent.LastOrDefault(m => m.To == to) is { To: not null } m ? m : null;
    }

    public int Count(string to)
    {
        lock (_sent) return _sent.Count(m => m.To == to);
    }
}

/// <summary>Test-only: TestServer requests carry no client address. A test that needs one (IP-based detection rules) sends it in
/// X-Test-Client-Ip; this filter runs before the application's own middleware. It exists only in the test host.</summary>
public sealed class TestClientIpFilter : Microsoft.AspNetCore.Hosting.IStartupFilter
{
    public const string Header = "X-Test-Client-Ip";

    public Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> Configure(Action<Microsoft.AspNetCore.Builder.IApplicationBuilder> next) => app =>
    {
        app.Use(async (ctx, nxt) =>
        {
            if (ctx.Request.Headers.TryGetValue(Header, out var v) && System.Net.IPAddress.TryParse(v.ToString(), out var ip))
                ctx.Connection.RemoteIpAddress = ip;
            await nxt();
        });
        next(app);
    };
}
