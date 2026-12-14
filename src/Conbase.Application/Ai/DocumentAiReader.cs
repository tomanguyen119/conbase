using System.Text;
using System.Text.Json;
using Conbase.Application.Abstractions;
using Conbase.Application.Admin;

namespace Conbase.Application.Ai;

/// <summary>Outcome of reading a document's pages with the tenant's AI provider in batches.</summary>
/// <param name="ProviderConfigured">False when the tenant has no active AI provider: nothing was sent.</param>
/// <param name="Read">Batches whose answer was parsed.</param>
/// <param name="Total">Batches that were planned (after the cap).</param>
/// <param name="Error">Why reading stopped or a batch failed (budget, provider error, refusal, bad format), if anything went wrong.</param>
/// <param name="BudgetStop">Reading stopped because the monthly AI budget is missing or used up.</param>
/// <param name="Notes">Notes for the user (e.g. "only the first n parts were read").</param>
public sealed record AiReadOutcome(bool ProviderConfigured, string? Model, int TokensIn, int TokensOut, int Read, int Total, string? Error, bool BudgetStop,
    IReadOnlyList<string> Notes)
{
    /// <summary>ANALYZED / TEXT_ONLY / FAILED, the same status vocabulary for every reader (contract S2, tender S4).</summary>
    public string Status => !ProviderConfigured ? "TEXT_ONLY" : Read > 0 || Error is null ? "ANALYZED" : BudgetStop ? "TEXT_ONLY" : "FAILED";
}

/// <summary>
/// The shared "read pages with AI" loop used by the contract reader (S2) and the tender reader (S4): split the page texts into batches marked
/// "=== TRANG n ===", check the monthly AI budget before every call, record usage, and hand each answer (tool arguments, else text) to the caller's
/// parser. The caller does the hard verbatim-quote check afterwards – this class never decides what is true.
/// </summary>
public sealed class DocumentAiReader(IAiRepository ai, ILlmClient llm, ISecretProtector secrets, ICurrentUser me, IClock clock)
{
    public const int BatchChars = 18_000;

    public static IReadOnlyList<(int FirstPage, int LastPage, string Text)> Batches(IReadOnlyList<string> pages, int batchChars = BatchChars)
    {
        var result = new List<(int, int, string)>();
        var sb = new StringBuilder();
        var first = 1;
        for (var i = 0; i < pages.Count; i++)
        {
            var block = $"=== TRANG {i + 1} ===\n{pages[i]}\n";
            if (sb.Length > 0 && sb.Length + block.Length > batchChars)
            {
                result.Add((first, i, sb.ToString()));
                sb.Clear();
                first = i + 1;
            }
            sb.Append(block);
        }
        if (sb.Length > 0) result.Add((first, pages.Count, sb.ToString()));
        return result;
    }

    /// <param name="accept">Parses one answer and keeps what it finds; a <see cref="JsonException"/> marks that batch as badly formatted.</param>
    public async Task<AiReadOutcome> ReadAsync(IReadOnlyList<string> pages, string systemPrompt, LlmTool tool, string usageFeature,
        Func<int, int, string, string> userMessage, Action<string> accept, int maxBatches, int maxOutputTokens, CancellationToken ct = default)
    {
        if (await ai.ActiveProviderAsync(me.TenantId) is not { } provider)
            return new AiReadOutcome(false, null, 0, 0, 0, 0, null, false, []);
        var notes = new List<string>();
        var period = AiAdminService.Period(clock);
        var endpoint = AiAdminService.Endpoint(provider, secrets);
        var model = provider.DefaultModel;
        var batches = Batches(pages);
        if (batches.Count > maxBatches)
        {
            notes.Add($"Văn bản dài: chỉ đọc bằng AI {maxBatches}/{batches.Count} phần đầu (đến trang {batches[maxBatches - 1].LastPage}).");
            batches = batches.Take(maxBatches).ToList();
        }
        int ok = 0, tokensIn = 0, tokensOut = 0;
        string? error = null;
        var budgetStop = false;
        foreach (var b in batches)
        {
            var budget = await ai.EnsureBudgetAsync(me.TenantId, period);
            if (budget is null || AiAdminService.Exhausted(budget))
            {
                error = budget is null ? "chưa thiết lập ngân sách AI" : "đã dùng hết ngân sách AI của tháng";
                budgetStop = true;
                break;
            }
            LlmResponse r;
            try
            {
                r = await llm.CompleteAsync(endpoint, new LlmRequest(model, systemPrompt,
                    [new LlmMessage("user", userMessage(b.FirstPage, b.LastPage, b.Text))], [tool], maxOutputTokens), ct);
            }
            catch (LlmException ex)
            {
                error = "nhà cung cấp AI không phản hồi (" + ex.Message + ")";
                break;
            }
            tokensIn += r.TokensIn;
            tokensOut += r.TokensOut;
            await ai.AddUsageAsync(me.TenantId, period, provider.Id, me.UserId, model, usageFeature, r.TokensIn, r.TokensOut,
                AiAdminService.Cost(provider, r.TokensIn, r.TokensOut));
            if (r.StopReason == "refusal") { error = "mô hình từ chối đọc một phần văn bản"; continue; }
            try
            {
                accept(r.ToolCalls.FirstOrDefault(t => t.Name == tool.Name)?.ArgumentsJson ?? r.Text ?? "");
                ok++;
            }
            catch (JsonException) { error = "kết quả của mô hình không đúng định dạng"; }
        }
        if (error is not null) notes.Add(ok > 0 ? $"Đọc được {ok}/{batches.Count} phần; phần còn lại: {error}." : $"Chưa đọc được bằng AI: {error}.");
        return new AiReadOutcome(true, model, tokensIn, tokensOut, ok, batches.Count, error, budgetStop, notes);
    }
}
