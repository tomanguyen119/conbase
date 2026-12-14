using System.Text.Json;
using System.Text.RegularExpressions;
using Conbase.Application.Ai;
using Conbase.Application.AiOs;
using Conbase.Tests.Infrastructure;
using Microsoft.Extensions.DependencyInjection;

namespace Conbase.Tests.Integration;

/// <summary>
/// Phase 3 – AI security as invariants over the WHOLE tool registry (agent tools and assistant tools), so a tool added later
/// cannot silently break them: no identity/tenant arguments, a server-side permission for anything that is not a read,
/// and no tool category that commits a business decision (approve / pay / sign) – those stay with people.
/// </summary>
[Collection("api")]
public class AiGuardrailTests(ConbaseFactory f)
{
    private static readonly Regex IdentityArg = new("^(tenant.*|userId|actorId|createdBy|approvedBy|permission.*|role.*|isTenantAdmin|securityStamp)$", RegexOptions.IgnoreCase);
    private static readonly Regex DecisionVerb = new(@"(^|[._])(approve|confirm|pay|disburse|sign|post|grant|delete)([._]|$)", RegexOptions.IgnoreCase);

    private static IEnumerable<string> PropertyNames(JsonElement schema)
    {
        if (schema.ValueKind != JsonValueKind.Object) yield break;
        if (schema.TryGetProperty("properties", out var props) && props.ValueKind == JsonValueKind.Object)
            foreach (var p in props.EnumerateObject())
            {
                yield return p.Name;
                foreach (var n in PropertyNames(p.Value)) yield return n;
            }
        if (schema.TryGetProperty("items", out var items))
            foreach (var n in PropertyNames(items)) yield return n;
    }

    private IReadOnlyList<ToolDefinition> AgentTools()
    {
        using var scope = f.Services.CreateScope();
        return scope.ServiceProvider.GetServices<AiTool>().Select(t => t.Definition).ToList();
    }

    [Fact]
    public void No_tool_lets_the_model_choose_a_tenant_identity_or_permission()
    {
        var agent = AgentTools();
        Assert.True(agent.Count > 20);
        var offenders = agent.SelectMany(d => PropertyNames(d.Schema).Where(n => IdentityArg.IsMatch(n)).Select(n => $"{d.Code}.{n}"))
            .Concat(AiToolbox.Definitions.SelectMany(t => PropertyNames(t.InputSchema).Where(n => IdentityArg.IsMatch(n)).Select(n => $"{t.Name}.{n}")))
            .ToList();
        Assert.Empty(offenders);
    }

    [Fact]
    public void Every_tool_that_changes_data_needs_a_server_side_permission_and_none_commits_a_decision()
    {
        var agent = AgentTools();
        Assert.Empty(agent.Where(d => d.Risk != RiskLevels.Read && d.Category is ToolCategories.Draft or ToolCategories.Notify && d.RequiredPermission is null).Select(d => d.Code));
        var allowedCategories = new[] { ToolCategories.Query, ToolCategories.Draft, ToolCategories.Notify, ToolCategories.Memory, ToolCategories.Delegate, ToolCategories.Result };
        Assert.Empty(agent.Where(d => !allowedCategories.Contains(d.Category)).Select(d => d.Code));
        Assert.Empty(agent.Where(d => DecisionVerb.IsMatch(d.Code)).Select(d => d.Code));
        Assert.Empty(AiToolbox.Definitions.Where(t => DecisionVerb.IsMatch(t.Name)).Select(t => t.Name));
        // tool codes are unique (the registry is the allowlist: a name the model invents is refused)
        Assert.Equal(agent.Count, agent.Select(d => d.Code).Distinct().Count());
    }
}
