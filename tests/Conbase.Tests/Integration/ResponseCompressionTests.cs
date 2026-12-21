using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using Conbase.Tests.Infrastructure;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// BAD-032 (R-D402-1): API JSON is compressed when the client accepts it (brotli preferred, gzip otherwise), and the responses that
/// carry tokens (/api/auth, portals) are never compressed (BREACH). Checked through the real pipeline with a raw client that does not
/// decompress, so the wire bytes are what is asserted.
/// </summary>
[Collection("api")]
public sealed class ResponseCompressionTests(ConbaseFactory f)
{
    private async Task<HttpClient> RawAuthorizedClientAsync()
    {
        var api = await f.LoginAsync();
        var http = f.CreateClient();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", api.Tokens!.AccessToken);
        return http;
    }

    [Theory]
    [InlineData("br")]
    [InlineData("gzip")]
    public async Task Api_json_is_compressed_with_the_encoding_the_client_accepts(string encoding)
    {
        var http = await RawAuthorizedClientAsync();
        using var req = new HttpRequestMessage(HttpMethod.Get, "/api/projects");
        req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue(encoding));
        using var res = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal(encoding, Assert.Single(res.Content.Headers.ContentEncoding));

        await using var raw = await res.Content.ReadAsStreamAsync();
        await using Stream body = encoding == "br" ? new BrotliStream(raw, CompressionMode.Decompress) : new GZipStream(raw, CompressionMode.Decompress);
        using var reader = new StreamReader(body, Encoding.UTF8);
        var json = await reader.ReadToEndAsync();
        Assert.StartsWith("{", json);
        Assert.Contains("\"success\":true", json);
    }

    [Fact]
    public async Task Without_accept_encoding_the_response_is_plain()
    {
        var http = await RawAuthorizedClientAsync();
        using var res = await http.GetAsync("/api/projects");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Empty(res.Content.Headers.ContentEncoding);
    }

    [Fact]
    public async Task Token_bearing_auth_responses_are_never_compressed()
    {
        var http = f.CreateClient();
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { tenantCode = "T1", userName = "admin", password = ConbaseFactory.AdminPassword }),
        };
        req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        req.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        using var res = await http.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Empty(res.Content.Headers.ContentEncoding);
        Assert.Contains("accessToken", await res.Content.ReadAsStringAsync());
    }
}
