using Conbase.Application.Accounting;
using Xunit;

namespace Conbase.Tests.Unit;

public class GlPostingRulesTests
{
    private static readonly DateOnly Day = new(2026, 3, 10);

    private static readonly Dictionary<string, GlAccountRef> Roles = new()
    {
        ["BANK"] = new(1, "1121", "TGNH", true, true, false, false),
        ["AR"] = new(2, "131", "Phải thu", true, true, true, false),
        ["REVENUE"] = new(3, "5112", "Doanh thu", true, true, false, true),
        ["VAT_OUT"] = new(4, "33311", "VAT ra", true, true, false, false),
        ["SUMMARY"] = new(5, "511", "Tổng hợp", false, true, false, false),
    };

    private static GlSourceLine L(long id, string role, decimal amount, string key = "POST", bool fx = false, long? project = null) =>
        new("AR_INVOICE", id, key, Day, "HD" + id, "Hóa đơn " + id, role, amount, 7, project, null, fx);

    [Fact]
    public void Rows_of_one_document_make_one_balanced_entry_with_signed_sides()
    {
        var (drafts, issues) = GlPostingRules.Build([L(1, "AR", 110), L(1, "REVENUE", -100, project: 9), L(1, "VAT_OUT", -10)], Roles);
        Assert.Empty(issues);
        var d = Assert.Single(drafts);
        Assert.Equal((110m, "AUTO", "131"), (d.Total, d.Kind, d.Lines[0].AccountCode));
        Assert.Equal(d.Lines.Sum(l => l.Debit), d.Lines.Sum(l => l.Credit));
        Assert.Equal(9, d.Lines.Single(l => l.AccountCode == "5112").ProjectId);
        Assert.All(d.Lines, l => Assert.True((l.Debit > 0) != (l.Credit > 0)));
    }

    [Fact]
    public void Zero_lines_are_dropped_and_an_all_zero_document_posts_nothing()
    {
        var (drafts, issues) = GlPostingRules.Build([L(1, "AR", 10), L(1, "REVENUE", 0), L(1, "VAT_OUT", -10), L(2, "AR", 0), L(2, "VAT_OUT", 0)], Roles);
        Assert.Empty(issues);
        Assert.Equal(2, Assert.Single(drafts).Lines.Count);
    }

    [Fact]
    public void Unbalanced_unmapped_summary_and_foreign_documents_become_issues_not_entries()
    {
        var (drafts, issues) = GlPostingRules.Build(
        [
            L(1, "AR", 100), L(1, "REVENUE", -90),
            L(2, "AR", 100), L(2, "NOPE", -100),
            L(3, "AR", 100), L(3, "SUMMARY", -100),
            L(4, "AR", 100, fx: true), L(4, "REVENUE", -100),
            L(5, "AR", 50), L(5, "REVENUE", -50),
        ], Roles);
        Assert.Equal(5, Assert.Single(drafts).SourceId);
        Assert.Equal([GlIssueCode.Unbalanced, GlIssueCode.RoleMissing, GlIssueCode.RoleMissing, GlIssueCode.Foreign], issues.Select(i => i.Code));
    }

    [Fact]
    public void Keys_of_one_document_are_separate_entries_and_a_reversal_swaps_sides_on_the_cancel_date()
    {
        var (drafts, _) = GlPostingRules.Build([L(1, "BANK", 100), L(1, "AR", -100), L(1, "AR", 30, "AL5"), L(1, "REVENUE", -30, "AL5")], Roles);
        Assert.Equal(["POST", "AL5"], drafts.Select(d => d.SourceKey).OrderByDescending(k => k));
        var post = drafts.Single(d => d.SourceKey == "POST");
        var rev = GlPostingRules.Reverse(new GlReversible(42, "AR_INVOICE", 1, "POST", Day, "HD1", "Hóa đơn 1", Day.AddDays(-3)), post.Lines);
        Assert.Equal(("XPOST", "REVERSAL", 42L, Day), (rev.SourceKey, rev.Kind, rev.ReversesId!.Value, rev.EntryDate));
        Assert.Equal(100m, rev.Lines.Single(l => l.AccountCode == "131").Debit);
        Assert.Equal(100m, rev.Lines.Single(l => l.AccountCode == "1121").Credit);
        Assert.StartsWith("Hủy: ", rev.Description);
        Assert.Equal(20, GlPostingRules.ReversalKey(new string('A', 25)).Length);
    }

    [Fact]
    public void Default_chart_and_roles_are_consistent()
    {
        var codes = GlChart.Default.Select(a => a.Code).ToList();
        Assert.Equal(codes.Count, codes.Distinct().Count());
        var parents = codes.Where(c => codes.Any(o => o != c && o.StartsWith(c))).ToHashSet();
        foreach (var r in GlRoles.All)
        {
            Assert.Contains(r.DefaultAccount, codes);
            Assert.DoesNotContain(r.DefaultAccount, parents); // every role defaults to a detail (postable) account
        }
        Assert.Equal("111", GlChart.ParentOf("1111", codes));
        Assert.Equal("3331", GlChart.ParentOf("33311", codes));
        Assert.Null(GlChart.ParentOf("131", codes));
    }

    [Fact]
    public void Trial_balance_splits_two_sided_accounts_by_partner_and_rolls_up_to_parents()
    {
        GlAccountDto A(long id, string code, string? parent, string nature, bool postable = true) =>
            new(id, code, code, parent, nature, postable, true, true, false, false, null, false, null);
        var accounts = new[] { A(1, "131", null, GlNature.Both), A(2, "112", null, GlNature.Debit, false), A(3, "1121", "112", GlNature.Debit), A(4, "511", null, GlNature.Credit) };
        var sums = new[]
        {
            new GlAccountSums(1, 10, 0, 500, 200),   // customer 10 owes 300
            new GlAccountSums(1, 11, 0, 0, 100),     // customer 11 paid 100 in advance
            new GlAccountSums(3, null, 1_000, 100, 0),
            new GlAccountSums(4, null, -1_000, 0, 300),
        };
        var tb = GlReports.TrialBalance(new(2026, 1, 1), new(2026, 1, 31), accounts, sums);
        var ar = tb.Rows.Single(r => r.Code == "131");
        Assert.Equal((300m, 100m), (ar.ClosingDebit, ar.ClosingCredit));
        var bank = tb.Rows.Single(r => r.Code == "112");
        Assert.Equal((1_000m, 100m, 1_100m, 1), (bank.OpeningDebit, bank.PeriodDebit, bank.ClosingDebit, bank.Level));
        Assert.Equal(2, tb.Rows.Single(r => r.Code == "1121").Level);
        Assert.True(tb.Balanced);
        Assert.Equal(tb.Total.ClosingDebit, tb.Total.ClosingCredit);
    }
}
