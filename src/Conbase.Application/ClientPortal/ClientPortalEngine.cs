using System.Globalization;
using System.Text;

namespace Conbase.Application.ClientPortal;

/// <summary>Pure calculations of the client portal: planned progress from the WBS plan, item states, and the question classifier of the
/// client assistant. Actual progress is never computed here – it is the confirmed progress stored on the WBS (verified progress entries only).</summary>
public static class ClientPortalEngine
{
    public const string Done = "DONE", OnTrack = "ON_TRACK", Delayed = "DELAYED", NotStarted = "NOT_STARTED", NoPlan = "NO_PLAN";

    /// <summary>Planned fraction (0–100) of a leaf on a day: linear between planned start and end (both inclusive); null without a plan.</summary>
    public static decimal? LeafPlanned(DateOnly? start, DateOnly? end, DateOnly asOf)
    {
        if (start is not { } s || end is not { } e || e < s) return null;
        if (asOf < s) return 0m;
        if (asOf >= e) return 100m;
        var total = e.DayNumber - s.DayNumber + 1;
        var done = asOf.DayNumber - s.DayNumber + 1;
        return Math.Round(100m * done / total, 2, MidpointRounding.AwayFromZero);
    }

    /// <summary>Planned percent of every WBS item and of the project: leaves are interpolated, parents are weighted like the confirmed progress
    /// roll-up (weights, or a plain average when all weights are 0). Items without a plan are left out of their parent's planned value.</summary>
    public static (decimal? Project, IReadOnlyDictionary<long, decimal?> Items) Planned(IReadOnlyList<WbsPlanRow> rows, DateOnly asOf)
    {
        var children = rows.ToLookup(r => r.ParentId);
        var result = new Dictionary<long, decimal?>();
        decimal? Of(WbsPlanRow r)
        {
            if (result.TryGetValue(r.Id, out var known)) return known;
            var kids = children[r.Id].ToList();
            var v = kids.Count == 0 ? LeafPlanned(r.PlannedStart, r.PlannedEnd, asOf) : Weighted(kids);
            result[r.Id] = v;
            return v;
        }
        decimal? Weighted(IReadOnlyList<WbsPlanRow> list)
        {
            var values = list.Select(k => (k.Weight, Value: Of(k))).Where(x => x.Value is not null).ToList();
            if (values.Count == 0) return null;
            var total = values.Sum(x => x.Weight);
            var v = total == 0 ? values.Average(x => x.Value!.Value) : values.Sum(x => x.Weight * x.Value!.Value) / total;
            return Math.Round(v, 2, MidpointRounding.AwayFromZero);
        }
        var roots = rows.Where(r => r.ParentId is null || rows.All(p => p.Id != r.ParentId)).ToList();
        var project = Weighted(roots);
        foreach (var r in rows) Of(r);
        return (project, result);
    }

    public static string State(decimal actual, decimal? planned, DateOnly? plannedEnd, DateOnly asOf)
    {
        if (actual >= 100m) return Done;
        if (planned is null) return NoPlan;
        if (plannedEnd is { } end && asOf > end) return Delayed;
        if (planned - actual > ClientPortalValues.DelayTolerancePoints) return Delayed;
        if (planned == 0m && actual == 0m) return NotStarted;
        return OnTrack;
    }

    public static ProgressDto Progress(IReadOnlyList<WbsPlanRow> rows, decimal projectActual, DateOnly asOf)
    {
        var (project, planned) = Planned(rows, asOf);
        var items = rows.OrderBy(r => r.SortOrder).ThenBy(r => r.WbsCode, StringComparer.Ordinal)
            .Select(r =>
            {
                var p = planned.GetValueOrDefault(r.Id);
                return new WbsProgressDto(r.Id, r.ParentId, r.WbsCode, r.WbsName, r.Level, r.PlannedStart, r.PlannedEnd, r.ActualStart, r.ActualEnd,
                    r.ProgressPercent, p, State(r.ProgressPercent, p, r.PlannedEnd, asOf), r.IsMilestone);
            }).ToList();
        var leafIds = rows.Where(r => rows.All(c => c.ParentId != r.Id)).Select(r => r.Id).ToHashSet();
        var delayed = items.Where(i => i.State == Delayed && leafIds.Contains(i.Id))
            .OrderByDescending(i => (i.PlannedPercent ?? 0) - i.ActualPercent).ToList();
        var summary = new ProgressSummary(projectActual, project, project is null ? null : Math.Round(projectActual - project.Value, 2), delayed.Count, asOf);
        return new ProgressDto(summary, items, delayed, ClientPortalValues.Disclaimer);
    }

    // ------------------------------------------------------------------ client assistant
    public const string AskProgress = "PROGRESS", AskDelayed = "DELAYED", AskApprovals = "PENDING_APPROVALS", AskIssues = "OPEN_ISSUES",
        AskMilestones = "UPCOMING_MILESTONES", AskAcceptances = "ACCEPTANCES", AskUnknown = "UNKNOWN";

    /// <summary>Lower-case, accents removed (đ → d), single spaces – so "Hạng mục nào đang CHẬM?" and "hang muc nao dang cham" match alike.</summary>
    public static string Normalize(string text)
    {
        var d = text.ToLowerInvariant().Replace('đ', 'd').Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(char.IsLetterOrDigit(c) || c == '%' ? c : ' ');
        return string.Join(' ', sb.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>Classifies a client's question into one of the read-only questions the portal can answer from published data.</summary>
    public static string Classify(string question)
    {
        var q = " " + Normalize(question) + " ";
        bool Has(params string[] words) => words.Any(w => q.Contains(" " + w + " ", StringComparison.Ordinal));
        if (Has("nghiem thu", "bien ban nghiem thu")) return AskAcceptances;
        if (Has("duyet", "phe duyet", "cho duyet", "approve", "approval")) return AskApprovals;
        if (Has("moc", "cot moc", "milestone", "tuan toi", "tuan sau", "sap toi")) return AskMilestones;
        if (Has("cham", "tre", "cham tre", "tre han", "delay", "cham tien do")) return AskDelayed;
        if (Has("van de", "su co", "ton tai", "chua xu ly", "dang xu ly", "issue")) return AskIssues;
        if (Has("phan tram", "%", "tien do", "hoan thanh", "progress")) return AskProgress;
        return AskUnknown;
    }
}
