using System.Text;

namespace Conbase.Application.Processes;

/// <summary>
/// Renders docs/conbase-audit/workflows/*.md from <see cref="ProcessCatalog"/> (one Mermaid flowchart per module + an index). The files are generated, never
/// edited by hand: ProcessCatalogTests fails when they differ from the catalog; regenerate with
/// <c>CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter "FullyQualifiedName~ProcessCatalogTests"</c>.
/// </summary>
public static class ProcessMermaid
{
    public const string RegenerateCommand = "CONBASE_WRITE_WORKFLOWS=1 dotnet test tests/Conbase.Tests --filter \"FullyQualifiedName~ProcessCatalogTests\"";

    /// <summary>File name → content of every generated file.</summary>
    public static IReadOnlyDictionary<string, string> Files()
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal) { ["README.md"] = Index() };
        foreach (var m in ProcessCatalog.Modules.Where(m => !m.LinkOnly)) files[$"{m.Key}.md"] = Module(m);
        return files;
    }

    private static void Header(StringBuilder sb, string title)
    {
        sb.Append("# ").Append(title).Append('\n').Append('\n');
        sb.Append("> Tệp sinh tự động từ `src/Conbase.Application/Processes/ProcessCatalog.cs` – không sửa tay. Sinh lại: `").Append(RegenerateCommand).Append("`\n\n");
    }

    private static string Index()
    {
        var sb = new StringBuilder();
        Header(sb, "Sơ đồ quy trình nghiệp vụ");
        sb.Append("Chuỗi giá trị (cấp 1 của Trung tâm quy trình, `/process-center`):\n\n```mermaid\nflowchart LR\n");
        var chain = ProcessCatalog.Modules.Where(m => !m.LinkOnly).OrderBy(m => m.Order).ToList();
        foreach (var m in chain) sb.Append("  ").Append(Id(m.Key)).Append("[\"").Append(Label(m.Name)).Append("\"]\n");
        for (var i = 1; i < chain.Count; i++) sb.Append("  ").Append(Id(chain[i - 1].Key)).Append(" --> ").Append(Id(chain[i].Key)).Append('\n');
        sb.Append("```\n\n| Phân hệ | Bước | Chưa hỗ trợ | Tệp |\n|---|---|---|---|\n");
        foreach (var m in chain)
        {
            var steps = m.Steps.Select(p => ProcessCatalog.Step(p.Step)!).ToList();
            sb.Append("| ").Append(m.Name).Append(" | ").Append(steps.Count).Append(" | ").Append(steps.Count(s => !s.Supported))
                .Append(" | [").Append(m.Key).Append(".md](").Append(m.Key).Append(".md) |\n");
        }
        sb.Append("\nPhân hệ chỉ có liên kết (không có sơ đồ cấp 2): ");
        sb.Append(string.Join(", ", ProcessCatalog.Modules.Where(m => m.LinkOnly).OrderBy(m => m.Order).Select(m => $"{m.Name} (`{m.LinkRoute}`)")));
        sb.Append(".\n");
        return sb.ToString();
    }

    private static string Module(ProcessModuleDef m)
    {
        var sb = new StringBuilder();
        Header(sb, $"Quy trình: {m.Name}");
        sb.Append(m.Description).Append("\n\n```mermaid\nflowchart LR\n");
        foreach (var p in m.Steps)
        {
            var s = ProcessCatalog.Step(p.Step)!;
            var label = Label(s.Name);
            if (s.Module != m.Key) label += "<br/><i>(" + Label(ProcessCatalog.Module(s.Module)!.Name) + ")</i>";
            if (!s.Supported) label += "<br/><i>chưa hỗ trợ</i>";
            sb.Append("  ").Append(Id(s.Key)).Append("[\"").Append(label).Append("\"]\n");
        }
        foreach (var e in m.Edges)
        {
            sb.Append("  ").Append(Id(e.From));
            sb.Append(e.Label is null ? " --> " : $" -->|\"{Label(e.Label)}\"| ");
            sb.Append(Id(e.To)).Append('\n');
        }
        var unsupported = m.Steps.Select(p => ProcessCatalog.Step(p.Step)!).Where(s => !s.Supported).ToList();
        if (unsupported.Count > 0)
        {
            sb.Append("  classDef unsupported stroke-dasharray: 5 5,fill:#f4f4f5,color:#71717a\n");
            sb.Append("  class ").Append(string.Join(",", unsupported.Select(s => Id(s.Key)))).Append(" unsupported\n");
        }
        sb.Append("```\n\n## Các bước\n\n| Bước | Mã | Duyệt (loại chứng từ) | Trạng thái | Kiểm soát (mã lỗi) |\n|---|---|---|---|---|\n");
        foreach (var p in m.Steps)
        {
            var s = ProcessCatalog.Step(p.Step)!;
            sb.Append("| ").Append(Cell(s.Name)).Append(s.Supported ? "" : " *(chưa hỗ trợ)*").Append(" | `").Append(s.Key).Append("` | ")
                .Append(s.DocType is null ? "–" : $"`{s.DocType}`").Append(" | ")
                .Append(s.Statuses.Length == 0 ? "–" : string.Join(", ", s.Statuses.Select(x => $"`{x.Code}`"))).Append(" | ")
                .Append(s.Rules.Length == 0 ? "–" : string.Join(", ", s.Rules.Select(r => $"`{r.Code}`"))).Append(" |\n");
        }
        return sb.ToString();
    }

    private static string Id(string key) => new(key.Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
    private static string Label(string text) => text.Replace("\"", "#quot;");
    private static string Cell(string text) => text.Replace("|", "\\|");
}
