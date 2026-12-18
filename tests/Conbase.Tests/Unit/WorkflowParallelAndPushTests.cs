using System.Security.Cryptography;
using System.Text;
using Conbase.Application.Notifications;
using Conbase.Application.Workflow;
using Conbase.Infrastructure.Services;
using Conbase.Shared;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>V095 – parallel branches (validation, route, route state) and Web Push (subscription validation, RFC 8291 encryption, VAPID).</summary>
public class WorkflowParallelAndPushTests
{
    private static readonly IReadOnlyList<ConditionField> Fields = WorkflowConditions.BuiltIn;
    private static StepInput Step() => new(0, "x", "ANY", "DEPARTMENT_HEAD", null, null, null, 24, true, null);
    private static GraphNode A(string id, double x, double y) => new(id, GraphRules.Approval, x, y, id, Step());
    private static GraphNode N(string id, string type, double x, double y) => new(id, type, x, y, null);
    private static GraphNode P(string id, double x, double y, params string[] branches) =>
        new(id, GraphRules.Parallel, x, y, id, Branches: branches.Select(b => new GraphBranch(b, "Nhánh " + b, null)).ToList());
    private static GraphEdge E(string s, string t, string? h = null) => new(s, h, t);

    /// <summary>s → p (x: a1 ; y: c? → a2 | else a3) ; a1, a2, a3 → j → a4 → ok.</summary>
    private static WorkflowGraph Sample() => new(
    [
        N("s", "start", 0, 0), P("p", 0, 100, "x", "y"), A("a1", -200, 200), A("a2", 100, 300), A("a3", 300, 300),
        new GraphNode("c", GraphRules.Condition, 200, 200, "c", Branches: [new GraphBranch("big", "Lớn", [new StepCondition("amount", "ge", ["1000"])])]),
        N("j", "join", 0, 400), A("a4", 0, 500), N("ok", "approved", 0, 600),
    ],
    [E("s", "p"), E("p", "a1", "x"), E("p", "c", "y"), E("c", "a2", "big"), E("c", "a3", "else"), E("a1", "j"), E("a2", "j"), E("a3", "j"), E("j", "a4"), E("a4", "ok")]);

    private static Dictionary<string, string?> Amount(decimal v) => new() { ["amount"] = v.ToString(System.Globalization.CultureInfo.InvariantCulture) };

    private static string Fail(WorkflowGraph g) => Assert.Throws<ValidationException>(() => GraphRules.Validate(g, Fields)).Message;

    [Fact]
    public void A_parallel_diagram_validates_and_numbers_steps_topologically()
    {
        var (graph, order) = GraphRules.Validate(Sample(), Fields);
        Assert.Equal(["a1", "a2", "a3", "a4"], order.Select(n => n.Id));
        Assert.Equal(["x", "y"], graph.Nodes!.Single(n => n.Id == "p").Branches!.Select(b => b.Id));
        Assert.All(graph.Nodes!.Single(n => n.Id == "p").Branches!, b => Assert.Null(b.Conditions));
    }

    [Theory]
    [InlineData(5000, "a2")]
    [InlineData(10, "a3")]
    public void The_route_takes_every_parallel_branch_and_one_branch_per_condition(decimal amount, string taken)
    {
        var route = GraphRules.Route(GraphRules.Validate(Sample(), Fields).Graph, Amount(amount));
        Assert.Equal("APPROVED", route.Outcome);
        Assert.Equal(new[] { "s", "p", "a1", "c", taken, "j", "a4", "ok" }, route.Steps.Select(s => s.NodeId));
        var state = GraphRules.NewState(route);
        // the join waits for both branches, along the taken edges only
        Assert.Equal(new[] { "a1", taken }.Order(), state.Predecessors("j").Order());
        state.Done.UnionWith(["s", "p", "c", "a1"]);
        Assert.False(state.Ready("j"));
        Assert.True(state.Ready(taken));
        state.Done.Add(taken);
        Assert.True(state.Ready("j"));

        var round = GraphRules.ParseRoute(GraphRules.SerializeRoute(state))!;
        Assert.Equal(state.Nodes, round.Nodes);
        Assert.Equal(state.Edges, round.Edges);
        Assert.True(round.Done.SetEquals(state.Done));
        Assert.False(round.Legacy);
    }

    [Fact]
    public void A_V094_route_list_is_still_read()
    {
        var legacy = GraphRules.ParseRoute("[\"s\",\"c\",\"a1\",\"ok\"]")!;
        Assert.True(legacy.Legacy);
        Assert.Equal([new RouteEdge("s", "c"), new RouteEdge("c", "a1"), new RouteEdge("a1", "ok")], legacy.Edges);
        Assert.Null(GraphRules.ParseRoute(null));
        Assert.Null(GraphRules.ParseRoute("[]"));
    }

    [Fact]
    public void Broken_parallel_regions_are_refused()
    {
        var g = Sample();
        WorkflowGraph With(IEnumerable<GraphNode>? nodes = null, IEnumerable<GraphEdge>? edges = null) => new((nodes ?? g.Nodes!).ToList(), (edges ?? g.Edges!).ToList());

        // one branch only
        Assert.Contains("từ 2 đến", Fail(With(g.Nodes!.Select(n => n.Id == "p" ? P("p", 0, 100, "x") : n), g.Edges!.Where(e => e.SourceHandle != "y" && e.Source is not "c"))));
        // a branch going to the approved end instead of the join
        Assert.Contains("Gộp nhánh", Fail(With(edges: g.Edges!.Select(e => e.Source == "a1" ? E("a1", "ok") : e))));
        // straight from the split into the join
        Assert.Contains("nối thẳng", Fail(With(edges: g.Edges!.Select(e => e.Source == "p" && e.SourceHandle == "x" ? E("p", "j", "x") : e).Where(e => e.Source != "a1"))
            with { Nodes = g.Nodes!.Where(n => n.Id != "a1").ToList() }));
        // an edge from outside into a branch
        var outside = With(g.Nodes!.Append(A("z", 500, 0)), g.Edges!.Where(e => e.Source != "s").Append(E("s", "z")).Append(E("z", "p")).Append(E("a4", "a1"))
            .Where(e => !(e.Source == "a4" && e.Target == "ok")).Append(E("a4", "ok")));
        Assert.Throws<ValidationException>(() => GraphRules.Validate(outside, Fields));
        // a join without a split
        Assert.Contains("không gộp nhánh", Fail(new WorkflowGraph(
            [N("s", "start", 0, 0), A("a1", 0, 100), N("j", "join", 0, 200), N("ok", "approved", 0, 300)],
            [E("s", "a1"), E("a1", "j"), E("j", "ok")])));
        // nested parallel
        var nested = new WorkflowGraph(
            [N("s", "start", 0, 0), P("p", 0, 100, "x", "y"), P("q", 0, 200, "u", "v"), A("a1", 0, 300), A("a2", 100, 300), A("a3", 200, 300),
             N("j", "join", 0, 400), N("k", "join", 0, 500), N("ok", "approved", 0, 600)],
            [E("s", "p"), E("p", "q", "x"), E("p", "a3", "y"), E("q", "a1", "u"), E("q", "a2", "v"), E("a1", "k"), E("a2", "k"), E("k", "j"), E("a3", "j"), E("j", "ok")]);
        Assert.Contains("bên trong", Fail(nested));
        // a join without an output
        Assert.Contains("chưa nối", Fail(With(edges: g.Edges!.Where(e => e.Source != "j"))));
    }

    // ------------------------------------------------------------------ Web Push

    private static PushOptions Options() => new() { VapidPublicKey = "x", VapidPrivateKey = "y", Subject = "mailto:ops@example.invalid" };

    private static (ECDiffieHellman Ua, byte[] Public, byte[] Auth) Browser()
    {
        var ua = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        return (ua, WebPushCrypto.Uncompressed(ua.ExportParameters(false).Q), RandomNumberGenerator.GetBytes(16));
    }

    [Fact]
    public void Subscriptions_must_point_to_an_allowed_https_push_service_with_valid_keys()
    {
        var (ua, pub, auth) = Browser();
        using var _ = ua;
        var good = new PushSubscribeInput("https://fcm.googleapis.com/fcm/send/abc", WebPushRules.ToBase64Url(pub), WebPushRules.ToBase64Url(auth), null);
        Assert.Equal("fcm.googleapis.com", WebPushRules.Validate(good, Options()).Endpoint.Host);
        Assert.Equal("wns2-par02p.notify.windows.com", WebPushRules.Validate(good with { Endpoint = "https://wns2-par02p.notify.windows.com/w/?token=1" }, Options()).Endpoint.Host);
        foreach (var endpoint in new[] { "http://fcm.googleapis.com/x", "https://evil.example.com/x", "https://notify.windows.com.evil.com/x", "https://127.0.0.1/x",
                     "https://u:p@fcm.googleapis.com/x", "https://fcm.googleapis.com:8443/x", "fcm.googleapis.com/x", "" })
            Assert.Throws<ValidationException>(() => WebPushRules.Validate(good with { Endpoint = endpoint }, Options()));
        Assert.Throws<ValidationException>(() => WebPushRules.Validate(good with { P256dh = WebPushRules.ToBase64Url(pub[..64]) }, Options()));
        Assert.Throws<ValidationException>(() => WebPushRules.Validate(good with { Auth = WebPushRules.ToBase64Url(auth[..8]) }, Options()));
        Assert.Throws<ValidationException>(() => WebPushRules.Validate(good with { P256dh = "!!!" }, Options()));
        var notOnCurve = (byte[])pub.Clone();
        notOnCurve[40] ^= 0xFF;
        Assert.Throws<ValidationException>(() => WebPushRules.Validate(good with { P256dh = WebPushRules.ToBase64Url(notOnCurve) }, Options()));
    }

    /// <summary>The browser side of RFC 8291, written from the RFC independently of the sender: it must recover the payload.</summary>
    [Fact]
    public void An_encrypted_message_decrypts_on_the_browser_side()
    {
        var (ua, pub, auth) = Browser();
        using var _ = ua;
        var payload = Encoding.UTF8.GetBytes("{\"title\":\"Chờ phê duyệt: Dự toán móng\",\"url\":\"/approvals\"}");
        var body = WebPushCrypto.Encrypt(pub, auth, payload);

        var salt = body[..16];
        var rs = (body[16] << 24) | (body[17] << 16) | (body[18] << 8) | body[19];
        Assert.Equal(4096, rs);
        Assert.Equal(65, body[20]);
        var asPublic = body[21..86];
        using var sender = ECDiffieHellman.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = asPublic[1..33], Y = asPublic[33..] } });
        var secret = ua.DeriveRawSecretAgreement(sender.PublicKey);
        var (cek, nonce) = WebPushCrypto.DeriveKeys(secret, auth, pub, asPublic, salt);
        var cipher = body[86..^16];
        var plain = new byte[cipher.Length];
        using (var gcm = new AesGcm(cek, 16)) gcm.Decrypt(nonce, cipher, body[^16..], plain);
        Assert.Equal(0x02, plain[^1]);
        Assert.Equal(payload, plain[..^1]);

        // a fresh key and salt every time; a tampered byte fails authentication
        Assert.NotEqual(body[..86], WebPushCrypto.Encrypt(pub, auth, payload)[..86]);
        body[100] ^= 1;
        using var gcm2 = new AesGcm(cek, 16);
        Assert.ThrowsAny<CryptographicException>(() => gcm2.Decrypt(nonce, body[86..^16], body[^16..], new byte[cipher.Length]));
        Assert.Throws<ArgumentException>(() => WebPushCrypto.Encrypt(pub, auth, new byte[WebPushCrypto.MaxPlaintext + 1]));
    }

    [Fact]
    public void Vapid_tokens_are_ES256_signed_for_the_push_service_origin()
    {
        var (pub, priv) = WebPushCrypto.GenerateVapidKeys();
        var options = Options();
        options.VapidPublicKey = pub;
        options.VapidPrivateKey = priv;
        using var key = WebPushCrypto.LoadVapidKey(options);
        var now = DateTimeOffset.FromUnixTimeSeconds(1_800_000_000);
        var header = WebPushCrypto.VapidAuthorization(new Uri("https://fcm.googleapis.com/fcm/send/abc"), key, pub, options.Subject!, now);
        Assert.EndsWith($", k={pub}", header);
        var jwt = header["vapid t=".Length..header.IndexOf(',')].Split('.');
        var claims = System.Text.Json.JsonDocument.Parse(WebPushRules.FromBase64Url(jwt[1])).RootElement;
        Assert.Equal("https://fcm.googleapis.com", claims.GetProperty("aud").GetString());
        Assert.Equal(now.AddHours(12).ToUnixTimeSeconds(), claims.GetProperty("exp").GetInt64());
        Assert.Equal("mailto:ops@example.invalid", claims.GetProperty("sub").GetString());
        var q = WebPushRules.FromBase64Url(pub);
        using var verifier = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = q[1..33], Y = q[33..] } });
        Assert.True(verifier.VerifyData(Encoding.ASCII.GetBytes(jwt[0] + "." + jwt[1]), WebPushRules.FromBase64Url(jwt[2]), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));

        // a public key that does not belong to the private key is rejected
        options.VapidPublicKey = WebPushCrypto.GenerateVapidKeys().PublicKey;
        Assert.ThrowsAny<CryptographicException>(() => WebPushCrypto.LoadVapidKey(options));
        Assert.True(new PushOptions().HostAllowed("fcm.googleapis.com"));
        Assert.False(new PushOptions().Enabled);
    }
}
