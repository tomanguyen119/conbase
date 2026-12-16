using Conbase.Application.Accounting;
using Conbase.Shared;
using Microsoft.AspNetCore.Mvc;

namespace Conbase.Api.Controllers;

public sealed record GlEnableInput(DateOnly? StartDate, bool Confirm);

public sealed record GlPreviewInput(DateOnly? StartDate);

/// <summary>General ledger (sổ cái TT99): setup, automatic posting, manual entries and books. Company of the request (X-Company-Id).</summary>
[Route("api/gl")]
public sealed class GlController(GlService svc) : ApiControllerBase
{
    [HttpGet("setting")] public async Task<ActionResult<ApiResponse<GlSettingDto>>> Setting() => Ok(await svc.SettingAsync());
    [HttpPut("setting/options")] public async Task<ActionResult<ApiResponse<GlSettingDto>>> SetOptions(GlOptionsInput input) => Ok(await svc.SetOptionsAsync(input));

    [HttpGet("accounts")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GlAccountDto>>>> Accounts() => Ok(await svc.AccountsAsync());
    /// <summary>Adds the default TT99 accounts that are missing and maps unmapped posting roles to their default account. Existing accounts are kept.</summary>
    [HttpPost("accounts/seed")] public async Task<ActionResult<ApiResponse<int>>> Seed() => Ok(await svc.SeedChartAsync());
    [HttpPost("accounts")] public async Task<ActionResult<ApiResponse<GlAccountDto>>> CreateAccount(GlAccountInput input) => Ok(await svc.CreateAccountAsync(input));
    [HttpPut("accounts/{id:long}")] public async Task<ActionResult<ApiResponse<GlAccountDto>>> UpdateAccount(long id, GlAccountInput input) => Ok(await svc.UpdateAccountAsync(id, input));

    [HttpGet("roles")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GlRoleDto>>>> Roles() => Ok(await svc.RolesAsync());
    [HttpPut("roles")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GlRoleDto>>>> SetRoles(IReadOnlyList<GlRoleInput> input) => Ok(await svc.SetRolesAsync(input));

    /// <summary>Read-only: what enabling from the start date would post, issues and the reconciliation after it.</summary>
    [HttpPost("preview")] public async Task<ActionResult<ApiResponse<GlPreview>>> Preview(GlPreviewInput input) => Ok(await svc.PreviewAsync(input.StartDate));
    /// <summary>Enables automatic posting and posts the history from the start date (needs Confirm after the preview).</summary>
    [HttpPost("enable")] public async Task<ActionResult<ApiResponse<GlRunDto>>> Enable(GlEnableInput input) => Ok(await svc.EnableAsync(input.StartDate, input.Confirm));
    [HttpPost("disable")] public async Task<ActionResult<ApiResponse<GlSettingDto>>> Disable() { await svc.DisableAsync(); return Ok(await svc.SettingAsync()); }
    [HttpPost("run")] public async Task<ActionResult<ApiResponse<GlRunDto>>> Run() => Ok(await svc.RunNowAsync());
    [HttpGet("runs")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GlRunDto>>>> Runs() => Ok(await svc.RunsAsync());
    [HttpGet("issues")] public async Task<ActionResult<ApiResponse<PagedResult<GlIssueDto>>>> Issues([FromQuery] ListQuery q) => Ok(await svc.IssuesAsync(q));
    [HttpGet("reconciliation")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GlReconItem>>>> Reconciliation() => Ok(await svc.ReconciliationAsync());

    [HttpGet("entries")] public async Task<ActionResult<ApiResponse<PagedResult<GlEntryListItem>>>> Entries([FromQuery] GlEntryQuery q) => Ok(await svc.EntriesAsync(q));
    [HttpGet("entries/{id:long}")] public async Task<ActionResult<ApiResponse<GlEntryDetail>>> Entry(long id) => Ok(await svc.EntryAsync(id));
    [HttpPost("entries")] public async Task<ActionResult<ApiResponse<GlEntryDetail>>> CreateEntry(GlEntryInput input) => Ok(await svc.CreateEntryAsync(input));
    [HttpPost("entries/{id:long}/reverse")] public async Task<ActionResult<ApiResponse<GlEntryDetail>>> Reverse(long id, GlReverseInput input) => Ok(await svc.ReverseEntryAsync(id, input));
    [HttpGet("opening-suggestion")] public async Task<ActionResult<ApiResponse<GlOpeningSuggestion>>> OpeningSuggestion() => Ok(await svc.OpeningSuggestionAsync());

    [HttpGet("reports/trial-balance")]
    public async Task<ActionResult<ApiResponse<GlTrialBalance>>> TrialBalance([FromQuery] DateOnly from, [FromQuery] DateOnly to) => Ok(await svc.TrialBalanceAsync(from, to));

    [HttpGet("reports/account-ledger")]
    public async Task<ActionResult<ApiResponse<GlAccountLedger>>> AccountLedger([FromQuery] long accountId, [FromQuery] DateOnly from, [FromQuery] DateOnly to,
        [FromQuery] long? partnerId, [FromQuery] long? projectId) => Ok(await svc.AccountLedgerAsync(accountId, from, to, partnerId, projectId));

    [HttpGet("closings")] public async Task<ActionResult<ApiResponse<IReadOnlyList<GlClosingDto>>>> Closings() => Ok(await svc.ClosingsAsync());
    /// <summary>Read-only: the period-end closing entries (COGS, VAT offset, CIT, P&amp;L to 911, result to 421) that a closing would post.</summary>
    [HttpPost("closings/preview")] public async Task<ActionResult<ApiResponse<GlClosingPreview>>> PreviewClosing(GlClosingInput input) => Ok(await svc.PreviewClosingAsync(input));
    [HttpPost("closings")] public async Task<ActionResult<ApiResponse<GlClosingDto>>> Close(GlClosingInput input) => Ok(await svc.CloseAsync(input));
    [HttpPost("closings/{id:long}/cancel")]
    public async Task<ActionResult<ApiResponse<GlClosingDto>>> CancelClosing(long id, GlCancelClosingInput input) => Ok(await svc.CancelClosingAsync(id, input));

    /// <summary>B01 balance sheet at a date, with the start of the year as comparative.</summary>
    [HttpGet("statements/b01")] public async Task<ActionResult<ApiResponse<GlStatement>>> BalanceSheet([FromQuery] DateOnly asOf) => Ok(await svc.BalanceSheetAsync(asOf));
    /// <summary>Long-term part of short-term B01 lines at a date (presentation only, no journal entry).</summary>
    [HttpGet("statements/b01/reclass")] public async Task<ActionResult<ApiResponse<GlReclassView>>> Reclass([FromQuery] DateOnly asOf) => Ok(await svc.ReclassAsync(asOf));
    [HttpPut("statements/b01/reclass")] public async Task<ActionResult<ApiResponse<GlReclassView>>> SaveReclass(GlReclassInput input) => Ok(await svc.SaveReclassAsync(input));
    [HttpGet("statements/b02")]
    public async Task<ActionResult<ApiResponse<GlStatement>>> IncomeStatement([FromQuery] DateOnly from, [FromQuery] DateOnly to) => Ok(await svc.IncomeStatementAsync(from, to));
    [HttpGet("statements/b03")]
    public async Task<ActionResult<ApiResponse<GlStatement>>> CashFlow([FromQuery] DateOnly from, [FromQuery] DateOnly to) => Ok(await svc.CashFlowAsync(from, to));

    // ---- foreign currency (V057)
    /// <summary>Exchange rates and the ledger's foreign-currency balances at a date with their revaluation at that date's rate.</summary>
    [HttpGet("fx")]
    public async Task<ActionResult<ApiResponse<GlFxView>>> Fx([FromQuery] DateOnly? asOf, [FromQuery] string? currency) => Ok(await svc.FxAsync(asOf, currency));
    [HttpPut("fx/rates")] public async Task<ActionResult<ApiResponse<GlRateDto>>> SaveRate(GlRateInput input) => Ok(await svc.SaveRateAsync(input));
    [HttpDelete("fx/rates/{id:long}")] public async Task<ActionResult<ApiResponse<bool>>> DeleteRate(long id) { await svc.DeleteRateAsync(id); return Ok(true); }
}
