using Conbase.Application.Identity;
using Xunit;

namespace Conbase.Tests.Unit;

public class SecurityDetectionTests
{
    [Theory]
    [InlineData("203.0.113.77", "203.0.113.0/24")]
    [InlineData("::ffff:198.51.100.9", "198.51.100.0/24")]
    [InlineData("2001:db8:abcd:12::1", "20010db8abcd::/48")]
    [InlineData("127.0.0.1", null)]
    [InlineData("::1", null)]
    [InlineData("not-an-ip", null)]
    [InlineData(null, null)]
    public void Known_network_is_a_24_or_48_prefix_and_loopback_is_ignored(string? ip, string? expected) =>
        Assert.Equal(expected, SecurityDetector.Network(ip));

    [Theory]
    [InlineData("OPEN", "CONTAINED", true)]
    [InlineData("OPEN", "RESOLVED", true)]
    [InlineData("OPEN", "CLOSED", false)]
    [InlineData("CONTAINED", "RESOLVED", true)]
    [InlineData("CONTAINED", "OPEN", false)]
    [InlineData("RESOLVED", "CLOSED", true)]
    [InlineData("RESOLVED", "OPEN", true)]
    [InlineData("CLOSED", "OPEN", false)]
    [InlineData("CLOSED", "RESOLVED", false)]
    public void Incident_life_cycle_only_moves_forward_or_reopens_a_resolved_incident(string from, string to, bool allowed) =>
        Assert.Equal(allowed, IncidentStatuses.CanMove(from, to));

    [Theory]
    [InlineData("sec.monitor.view", true)]
    [InlineData("core.user.manage", true)]
    [InlineData("pay.order.confirm", true)]
    [InlineData("ai.provider.manage", true)]
    [InlineData("inv.stock.view", false)]
    [InlineData("prj.project.view", false)]
    public void Sensitive_permissions_are_administration_finance_and_configuration(string permission, bool sensitive) =>
        Assert.Equal(sensitive, SecurityDetector.IsSensitive(permission));
}
