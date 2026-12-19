using System.Text.RegularExpressions;

namespace Conbase.Infrastructure.Data;

/// <summary>
/// Runs the released migrations on SQL Server 2014 (see <see cref="SqlCompat"/>). The scripts themselves never change – the checksum recorded in
/// dbo.SchemaVersion is still the one of the original file – only the batches sent to a SQL Server 2014 database are rewritten:
/// <list type="bullet">
/// <item><c>CREATE OR ALTER VIEW|FUNCTION|TRIGGER|PROCEDURE</c> (SQL 2016 SP1) → a stub is created when the object is missing, then <c>ALTER</c>;</item>
/// <item><c>ISJSON(x)</c> (SQL 2016) in CHECK constraints → <c>dbo.ConbaseIsJson(x)</c>: the value must start and end like a JSON object or array
/// (lighter than ISJSON, which also parses the content; the application only ever writes serialized JSON there);</item>
/// <item>the measure-definition snapshot built with <c>FOR JSON PATH, WITHOUT_ARRAY_WRAPPER</c> (V019, V068, V087) → the same JSON built by concatenation.</item>
/// </list>
/// Anything else that SQL Server 2014 rejects fails the migration (inside its transaction) and must be handled here explicitly.
/// </summary>
public static partial class LegacyMigrationRewriter
{
    /// <summary>Helper functions the rewritten batches use (created once, owned by dbo; only on SQL Server 2014 databases).</summary>
    public static readonly string[] Prelude =
    [
        """
        IF OBJECT_ID(N'dbo.ConbaseIsJson', N'FN') IS NULL EXEC (N'
        CREATE FUNCTION dbo.ConbaseIsJson (@s nvarchar(max)) RETURNS int WITH SCHEMABINDING AS
        BEGIN
            -- SQL Server 2014 stand-in for ISJSON (CHECK constraints): NULL stays NULL, a JSON object or array gives 1.
            IF @s IS NULL RETURN NULL;
            DECLARE @t nvarchar(max) = LTRIM(RTRIM(REPLACE(REPLACE(REPLACE(@s, NCHAR(9), N'' ''), NCHAR(10), N'' ''), NCHAR(13), N'' '')));
            IF (LEFT(@t, 1) = N''{'' AND RIGHT(@t, 1) = N''}'') OR (LEFT(@t, 1) = N''['' AND RIGHT(@t, 1) = N'']'') RETURN 1;
            RETURN 0;
        END')
        """,
        """
        IF OBJECT_ID(N'dbo.ConbaseJsonString', N'FN') IS NULL EXEC (N'
        CREATE FUNCTION dbo.ConbaseJsonString (@s nvarchar(max)) RETURNS nvarchar(max) WITH SCHEMABINDING AS
        BEGIN
            -- SQL Server 2014 stand-in for FOR JSON string escaping: NULL stays NULL (the property is then left out, as FOR JSON does).
            IF @s IS NULL RETURN NULL;
            SET @s = REPLACE(REPLACE(@s, N''\'', N''\\''), N''"'', N''\"'');
            SET @s = REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(@s, NCHAR(8), N''\b''), NCHAR(12), N''\f''), NCHAR(10), N''\n''), NCHAR(13), N''\r''), NCHAR(9), N''\t''), N''/'', N''\/'');
            RETURN N''"'' + @s + N''"'';
        END')
        """,
    ];

    [GeneratedRegex(@"^(?<lead>(?:\s+|--[^\n]*\n|/\*.*?\*/)*)CREATE\s+OR\s+ALTER\s+(?<kind>VIEW|FUNCTION|TRIGGER|PROCEDURE|PROC)\s+(?<name>[\w\[\]]+(?:\.[\w\[\]]+)?)",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex CreateOrAlter();

    [GeneratedRegex(@"\G\s*(?:\([^)]*\))?\s*ON\s+(?<table>[\w\[\]]+(?:\.[\w\[\]]+)?)", RegexOptions.IgnoreCase)] private static partial Regex TriggerTable();
    [GeneratedRegex(@"\bRETURNS\s+TABLE\b", RegexOptions.IgnoreCase)] private static partial Regex ReturnsTable();
    [GeneratedRegex(@"\bRETURNS\s+@\w+\s+TABLE\b", RegexOptions.IgnoreCase)] private static partial Regex ReturnsTableVariable();
    [GeneratedRegex(@"\bISJSON\s*\(", RegexOptions.IgnoreCase)] private static partial Regex IsJson();

    [GeneratedRegex(@"\(SELECT\s+m\.Kind\s+AS\s+kind,\s*m\.DataSourceId\s+AS\s+dataSourceId,\s*m\.FieldId\s+AS\s+fieldId,\s*m\.Aggregate\s+AS\s+aggregate,\s*m\.FilterJson\s+AS\s+filterJson,\s*m\.Expression\s+AS\s+expression,\s*m\.Unit\s+AS\s+unit,\s*m\.NullRule\s+AS\s+nullRule\s+FOR\s+JSON\s+PATH,\s*WITHOUT_ARRAY_WRAPPER\)",
        RegexOptions.IgnoreCase)]
    private static partial Regex MeasureDefinitionJson();

    /// <summary>Same object as FOR JSON PATH, WITHOUT_ARRAY_WRAPPER: properties in order, NULL properties left out, bigint unquoted.</summary>
    private const string MeasureDefinitionLegacy =
        "(SELECT STUFF(CONCAT(N',\"kind\":' + dbo.ConbaseJsonString(m.Kind), N',\"dataSourceId\":' + CAST(m.DataSourceId AS nvarchar(20)), " +
        "N',\"fieldId\":' + CAST(m.FieldId AS nvarchar(20)), N',\"aggregate\":' + dbo.ConbaseJsonString(m.Aggregate), " +
        "N',\"filterJson\":' + dbo.ConbaseJsonString(m.FilterJson), N',\"expression\":' + dbo.ConbaseJsonString(m.Expression), " +
        "N',\"unit\":' + dbo.ConbaseJsonString(m.Unit), N',\"nullRule\":' + dbo.ConbaseJsonString(m.NullRule)), 1, 1, N'{') + N'}')";

    [GeneratedRegex(@"\b(OPENJSON|JSON_VALUE|JSON_QUERY|JSON_MODIFY|STRING_SPLIT|STRING_AGG|FOR\s+JSON|TRIM\s*\(|TRANSLATE\s*\(|CONCAT_WS|DROP\s+\w+\s+IF\s+EXISTS|AT\s+TIME\s+ZONE|CREATE\s+OR\s+ALTER|ISJSON\s*\()",
        RegexOptions.IgnoreCase)]
    private static partial Regex Unsupported();

    /// <summary>The batches to run on SQL Server 2014 in place of <paramref name="batch"/>.</summary>
    public static IReadOnlyList<string> Rewrite(string batch)
    {
        var result = new List<string>();
        var m = CreateOrAlter().Match(batch);
        if (m.Success)
        {
            var kind = m.Groups["kind"].Value.ToUpperInvariant();
            var name = m.Groups["name"].Value;
            var stub = kind switch
            {
                "VIEW" => $"CREATE VIEW {name} AS SELECT 1 AS StubColumn",
                "PROCEDURE" or "PROC" => $"CREATE PROCEDURE {name} AS RETURN 0",
                "TRIGGER" => $"CREATE TRIGGER {name} ON {TriggerTableName(batch, m)} AFTER INSERT AS RETURN",
                _ when ReturnsTable().IsMatch(batch) => $"CREATE FUNCTION {name}() RETURNS TABLE AS RETURN SELECT 1 AS StubColumn",
                _ when ReturnsTableVariable().IsMatch(batch) => $"CREATE FUNCTION {name}() RETURNS @t TABLE (StubColumn int) AS BEGIN RETURN END",
                _ => $"CREATE FUNCTION {name}() RETURNS int AS BEGIN RETURN 0 END",
            };
            result.Add($"IF OBJECT_ID(N'{name.Replace("'", "''")}') IS NULL EXEC (N'{stub.Replace("'", "''")}')");
            batch = m.Groups["lead"].Value + "ALTER " + kind + " " + name + batch[(m.Index + m.Length)..];
        }
        batch = IsJson().Replace(batch, "dbo.ConbaseIsJson(");
        batch = MeasureDefinitionJson().Replace(batch, MeasureDefinitionLegacy);
        result.Add(batch);
        return result;
    }

    /// <summary>First SQL Server 2016+ construct still present after rewriting (null when none) – for the test that every migration is covered.</summary>
    public static string? FindUnsupported(string batch)
    {
        var u = Unsupported().Match(StripComments(batch));
        return u.Success ? u.Value : null;
    }

    private static string TriggerTableName(string batch, Match m)
    {
        var t = TriggerTable().Match(batch, m.Index + m.Length);
        if (!t.Success) throw new NotSupportedException("SQL Server 2014: cannot find the table of a CREATE OR ALTER TRIGGER.");
        return t.Groups["table"].Value;
    }

    [GeneratedRegex(@"--[^\n]*|/\*.*?\*/|N?'(?:[^']|'')*'", RegexOptions.Singleline)] private static partial Regex CommentsAndStrings();

    // strings are kept (dynamic SQL in EXEC (N'…') is checked too); only comments are removed – a string is matched first so "--" inside one is not a comment
    private static string StripComments(string sql) => CommentsAndStrings().Replace(sql, m => m.Value.StartsWith('-') || m.Value.StartsWith('/') ? " " : m.Value);
}
