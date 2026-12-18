using System.Reflection;
using Conbase.Api.Controllers;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Routing;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// Phase 3 API review as an invariant: every controller requires an authenticated caller, and the only anonymous actions are the
/// reviewed sign-in / recovery endpoints and the public vendor registration – a new [AllowAnonymous] fails this test until reviewed.
/// </summary>
public class ApiSurfaceTests
{
    private static readonly string[] ReviewedAnonymous =
    [
        "AuthController.Login", "AuthController.Refresh", "AuthController.Logout", "AuthController.VerifyMfa", "AuthController.SendMfaEmail",
        "AuthController.MfaPasskeyOptions", "AuthController.PasskeyOptions", "AuthController.PasskeyLogin", "AuthController.QrStart",
        "AuthController.QrPoll", "AuthController.QrCancel", "AuthController.Forgot", "AuthController.Reset", "AuthController.Site",
        "PublicController.Register",
        // SePay webhook: authenticated by the per-connection API key (SHA-256 hash lookup), rate limited, optional IP allowlist.
        "SePayWebhookController.Receive", "SePayWebhookController.ReceiveSigned",
        // Signed download link (V091): the short-lived HMAC token bound to one user / tenant / file is the credential; the user's rights are re-checked.
        "SignedDownloadController.Download",
    ];

    private static IEnumerable<Type> Controllers() =>
        typeof(ApiControllerBase).Assembly.GetTypes().Where(t => !t.IsAbstract && typeof(ControllerBase).IsAssignableFrom(t));

    private static IEnumerable<MethodInfo> Actions(Type t) =>
        t.GetMethods(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly).Where(m => m.GetCustomAttributes<HttpMethodAttribute>().Any());

    [Fact]
    public void Every_controller_requires_authentication_unless_explicitly_reviewed()
    {
        var controllers = Controllers().ToList();
        Assert.True(controllers.Count > 50);
        var unguarded = controllers.Where(t => t.GetCustomAttribute<AuthorizeAttribute>(inherit: true) is null
                                               && t.GetCustomAttribute<AllowAnonymousAttribute>() is null).Select(t => t.Name);
        Assert.Empty(unguarded);
    }

    [Fact]
    public void Anonymous_actions_are_exactly_the_reviewed_ones()
    {
        var anonymous = Controllers().SelectMany(t =>
                t.GetCustomAttribute<AllowAnonymousAttribute>() is not null
                    ? Actions(t)
                    : Actions(t).Where(m => m.GetCustomAttribute<AllowAnonymousAttribute>() is not null))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}").OrderBy(x => x).ToList();
        Assert.Equal(ReviewedAnonymous.OrderBy(x => x), anonymous);
    }
}
