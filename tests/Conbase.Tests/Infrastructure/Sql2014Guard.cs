using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace Conbase.Tests.Infrastructure;

/// <summary>
/// With CONBASE_TEST_SQLCOMPAT=legacy the suite runs the SQL Server 2014 statements on a newer server, which still knows JSON_VALUE,
/// TRIM, STRING_AGG… at compatibility level 120 – a 2016+ function left in a statement would pass here and fail on a real 2014 server,
/// which compiles the whole statement even when that part never runs. This guard makes such a statement fail here too: every command
/// SqlClient sends is checked before it leaves. String literals (dynamic SQL run only on newer servers) and comments are not checked.
/// </summary>
internal static partial class Sql2014Guard
{
    [ModuleInitializer]
    internal static void Install()
    {
        if (!string.Equals(Environment.GetEnvironmentVariable("CONBASE_TEST_SQLCOMPAT"), "legacy", StringComparison.OrdinalIgnoreCase)) return;
        DiagnosticListener.AllListeners.Subscribe(new Listeners());
    }

    /// <summary>The 2016+ construct in <paramref name="sql"/>, or null.</summary>
    internal static string? Find(string sql)
    {
        var m = Unsupported().Match(CommentsAndStrings().Replace(sql, " "));
        return m.Success ? m.Value : null;
    }

    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/|N?'(?:[^']|'')*'", RegexOptions.Singleline)] private static partial Regex CommentsAndStrings();

    [GeneratedRegex(@"\b(OPENJSON|JSON_VALUE|JSON_QUERY|JSON_MODIFY|ISJSON|STRING_SPLIT|STRING_AGG|STRING_ESCAPE|FOR\s+JSON|TRIM\s*\(|TRANSLATE\s*\(|CONCAT_WS|DATEDIFF_BIG|SESSION_CONTEXT|GREATEST\s*\(|LEAST\s*\(|DROP\s+\w+\s+IF\s+EXISTS|AT\s+TIME\s+ZONE|CREATE\s+OR\s+ALTER)\b",
        RegexOptions.IgnoreCase)]
    private static partial Regex Unsupported();

    private sealed class Listeners : IObserver<DiagnosticListener>
    {
        public void OnNext(DiagnosticListener l) { if (l.Name == "SqlClientDiagnosticListener") l.Subscribe(new Commands()); }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }

    private sealed class Commands : IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(KeyValuePair<string, object?> e)
        {
            if (!e.Key.EndsWith("WriteCommandBefore", StringComparison.Ordinal) || e.Value is null) return;
            var cmd = e.Value.GetType().GetProperty("Command")?.GetValue(e.Value) as System.Data.Common.DbCommand;
            if (cmd?.CommandText is { } sql && Find(sql) is { } bad)
                throw new NotSupportedException($"SQL Server 2014 does not have {bad}: {sql[..Math.Min(sql.Length, 400)]}");
        }
        public void OnCompleted() { }
        public void OnError(Exception error) { }
    }
}
