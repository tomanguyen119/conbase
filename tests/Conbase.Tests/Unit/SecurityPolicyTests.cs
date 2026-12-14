using System.IO.Compression;
using System.Net;
using Conbase.Application.Security;
using Conbase.Infrastructure.Contracts;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

public class SecurityPolicyTests
{
    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("10.20.30.40", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.255", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.0.1", true)]
    [InlineData("169.254.169.254", true)]
    [InlineData("100.64.0.1", true)]
    [InlineData("0.0.0.0", true)]
    [InlineData("224.0.0.1", true)]
    [InlineData("255.255.255.255", true)]
    [InlineData("8.8.8.8", false)]
    [InlineData("1.1.1.1", false)]
    [InlineData("::1", true)]
    [InlineData("fe80::1", true)]
    [InlineData("fd12:3456::1", true)]
    [InlineData("::ffff:10.0.0.1", true)]
    [InlineData("::ffff:8.8.8.8", false)]
    [InlineData("64:ff9b::a00:1", true)]
    [InlineData("2002:a00:1::1", true)]
    [InlineData("2606:4700:4700::1111", false)]
    public void Address_classification(string ip, bool blocked) => Assert.Equal(blocked, OutboundPolicy.IsBlocked(IPAddress.Parse(ip)));

    [Fact]
    public void Operator_allow_list_and_private_network_mode_are_explicit()
    {
        var strict = new OutboundOptions();
        Assert.NotNull(OutboundPolicy.Reject(new Uri("https://llm.lan.local/v1"), strict));
        Assert.NotNull(OutboundPolicy.Reject(new Uri("http://llm.example.com/v1"), strict));
        Assert.Null(OutboundPolicy.Reject(new Uri("https://api.example.com/v1"), strict));

        var onPrem = new OutboundOptions { AllowedHosts = ["llm.lan.local"] };
        Assert.Null(OutboundPolicy.Reject(new Uri("http://llm.lan.local/v1"), onPrem));
        Assert.NotNull(OutboundPolicy.Reject(new Uri("https://other.lan.local/v1"), onPrem));
        Assert.Null(OutboundPolicy.Reject(new Uri("https://10.0.0.5/v1"), new OutboundOptions { AllowPrivateNetworks = true }));
    }

    [Fact]
    public void Credential_audience_is_scheme_host_and_port()
    {
        Assert.Equal(OutboundPolicy.CredentialAudience("https://LLM.test/v1", "X"), OutboundPolicy.CredentialAudience("https://llm.test/v2", "X"));
        Assert.NotEqual(OutboundPolicy.CredentialAudience("https://llm.test/v1", "X"), OutboundPolicy.CredentialAudience("https://llm.test:8443/v1", "X"));
        Assert.NotEqual(OutboundPolicy.CredentialAudience(null, "OPENAI"), OutboundPolicy.CredentialAudience(null, "ANTHROPIC"));
    }

    [Fact]
    public void Zip_guard_refuses_bombs_and_accepts_normal_packages()
    {
        static MemoryStream Zip(int entries, int bytesEach)
        {
            var ms = new MemoryStream();
            using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
                for (var i = 0; i < entries; i++)
                {
                    using var s = zip.CreateEntry($"p{i}.xml", CompressionLevel.SmallestSize).Open();
                    s.Write(new byte[bytesEach]);
                }
            ms.Position = 0;
            return ms;
        }
        ZipGuard.Check(Zip(5, 1000));
        Assert.Throws<ValidationException>(() => ZipGuard.Check(Zip(ZipGuard.MaxEntries + 1, 1)));
        var bomb = Zip(1, 20 * 1024 * 1024); // 20 MB of zeros compresses ~1000:1
        Assert.Throws<ValidationException>(() => ZipGuard.Check(bomb));
        Assert.Throws<ValidationException>(() => ZipGuard.Check(new MemoryStream("not a zip"u8.ToArray())));
    }

    [Fact]
    public void Huge_page_numbers_are_clamped_instead_of_overflowing_the_offset()
    {
        var q = new ListQuery { Page = int.MaxValue, PageSize = 200 };
        Assert.True(q.Offset > 0);
    }
}
