using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Conbase.Application.Intelligence;

/// <summary>
/// Global AI command box: understands a short Vietnamese request (accents optional) as one of a fixed set of READ intents and the project it is
/// about. Deterministic – no model, no query language: the request can only open a screen or read through the normal services, never change data.
/// </summary>
public static partial class CommandParser
{
    public const string Overview = "PROJECT_OVERVIEW", Profit = "PROFIT", Contract = "CONTRACT_RISK", Benchmark = "BENCHMARK", Cash = "CASH",
        ProgressField = "PROGRESS_FIELD", Portfolio = "PORTFOLIO_RISK", Carbon = "CARBON", Bim = "BIM", Client = "CLIENT_PORTAL", Unknown = "UNKNOWN";

    public static string Label(string intent) => intent switch
    {
        Overview => "Đánh giá tổng hợp dự án", Profit => "Phân tích lợi nhuận", Contract => "Rủi ro hợp đồng", Benchmark => "So sánh với dự án tương tự",
        Cash => "Dòng tiền / nguy cơ thiếu tiền", ProgressField => "Tiến độ & hiện trường", Portfolio => "Rủi ro danh mục dự án", Carbon => "Phát thải carbon",
        Bim => "Mô hình BIM / Digital Twin", Client => "Cổng chủ đầu tư", _ => "Chưa hiểu yêu cầu",
    };

    /// <summary>Intents that are about one project (the others work for the whole company).</summary>
    public static bool NeedsProject(string intent) => intent is Overview or Profit or Contract or Benchmark or ProgressField or Bim or Client;

    private static readonly (string Intent, string[] Words)[] Lexicon =
    [
        (Profit, ["loi nhuan", "lai lo", "bien loi", "bien lai", "margin", "lo lai", "eac", "chi phi", "vuot ngan sach"]),
        (Cash, ["thieu tien", "dong tien", "hut tien", "thanh khoan", "funding", "cashflow", "ung von", "thu tien", "cong no"]),
        (Contract, ["hop dong", "khieu nai", "nghia vu", "thong bao", "dieu khoan", "claim"]),
        (ProgressField, ["tien do", "hien truong", "su co", "cham", "nhat ky", "ncr", "van de"]),
        (Benchmark, ["so sanh", "tuong tu", "tuong dong", "benchmark", "chuan"]),
        (Carbon, ["carbon", "phat thai", "co2", "esg", "ben vung"]),
        (Bim, ["bim", "mo hinh", "3d", "digital twin", "ifc"]),
        (Client, ["chu dau tu", "cdt", "cong khach hang", "cong cdt"]),
    ];

    private static readonly string[] OverviewWords = ["danh gia", "tinh trang", "tong quan", "tinh hinh", "rui ro", "suc khoe", "360", "tai chinh"];
    private static readonly string[] PortfolioWords = ["du an nao", "cong trinh nao", "cac du an", "cac cong trinh", "danh muc", "toan cong ty", "tat ca du an"];

    public static string Normalize(string text)
    {
        var s = text.Trim().ToLowerInvariant().Replace('đ', 'd');
        var formD = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var ch in formD)
            if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        return Spaces().Replace(NonWord().Replace(sb.ToString().Normalize(NormalizationForm.FormC), " "), " ").Trim();
    }

    public sealed record Parsed(string Intent, IReadOnlyList<string> Hits, bool Portfolio);

    public static Parsed Parse(string text)
    {
        var n = " " + Normalize(text) + " ";
        var hits = Lexicon.Where(l => l.Words.Any(w => n.Contains(" " + w + " ") || n.Contains(" " + w))).Select(l => l.Intent).Distinct().ToList();
        var overview = OverviewWords.Any(w => n.Contains(" " + w));
        var portfolio = PortfolioWords.Any(w => n.Contains(" " + w + " "));
        var core = hits.Where(h => h is Profit or Cash or Contract or ProgressField).ToList();
        string intent;
        // "compare X with similar projects" is a benchmark of one project even though it names other projects (and usually mentions cost)
        if (hits.Contains(Benchmark)) intent = Benchmark;
        else if (portfolio && hits.Contains(Cash)) intent = Cash;
        else if (portfolio) intent = Portfolio;
        else if (core.Count >= 2 || (hits.Count == 0 && overview)) intent = Overview;
        else if (hits.Count > 0) intent = hits[0];
        else intent = Unknown;
        return new Parsed(intent, hits, portfolio);
    }

    private static readonly HashSet<string> Generic = ["du", "an", "cong", "trinh", "toa", "nha", "khu", "goi", "thau", "the", "cua", "va", "cho", "toi"];

    /// <summary>
    /// Projects named in the text: an exact project code wins; otherwise the projects whose full name appears, otherwise those sharing the most
    /// distinctive name words (at least two, or one long word). Several equally good matches are returned so the person can choose.
    /// </summary>
    public static IReadOnlyList<CommandCandidate> MatchProjects(string text, IReadOnlyList<CommandCandidate> projects)
    {
        var n = " " + Normalize(text) + " ";
        var byCode = projects.Where(p => n.Contains(" " + Normalize(p.ProjectCode) + " ")).ToList();
        if (byCode.Count > 0) return byCode;
        var byName = projects.Where(p => Normalize(p.ProjectName).Length >= 4 && n.Contains(" " + Normalize(p.ProjectName) + " ")).ToList();
        if (byName.Count > 0) return byName.OrderByDescending(p => p.ProjectName.Length).Take(byName.Count == 1 ? 1 : 5).ToList();
        var words = n.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
        var scored = projects.Select(p =>
        {
            var tokens = Normalize(p.ProjectName).Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t.Length >= 2 && !Generic.Contains(t)).Distinct().ToList();
            var matched = tokens.Where(words.Contains).ToList();
            var score = matched.Count >= 2 || matched.Any(m => m.Length >= 5) ? matched.Count * 10 + matched.Sum(m => m.Length) : 0;
            return (p, score);
        }).Where(x => x.score > 0).OrderByDescending(x => x.score).ToList();
        if (scored.Count == 0) return [];
        var best = scored[0].score;
        return scored.Where(x => x.score == best).Take(5).Select(x => x.p).ToList();
    }

    public static readonly IReadOnlyList<string> Examples =
    [
        "Phân tích lợi nhuận dự án <mã dự án>",
        "Đánh giá rủi ro hợp đồng dự án <mã dự án>",
        "So sánh chi phí công trình <mã dự án> với các công trình tương tự",
        "Dự án nào có nguy cơ thiếu tiền trong 30 ngày tới?",
        "Phân tích tiến độ và các vấn đề hiện trường của công trình <mã dự án>",
        "Đánh giá tình trạng tài chính và tiến độ công trình <mã dự án>",
    ];

    [GeneratedRegex(@"[^\p{L}\p{Nd}]+")] private static partial Regex NonWord();
    [GeneratedRegex(@"\s+")] private static partial Regex Spaces();
}
