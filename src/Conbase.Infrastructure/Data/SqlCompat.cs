using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Xml;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Data;

/// <summary>
/// SQL Server 2014 support (docs/13-deployment-guide.md, "SQL Server 2014").
/// SQL Server 2016+ (database compatibility level 130+) keeps the original statements unchanged: every helper below returns exactly the text it replaces.
/// On SQL Server 2014 (major version 12) – or a database below compatibility level 130 – JSON is not available, so:
/// <list type="bullet">
/// <item>lists and row sets that the application sends as JSON are converted to XML in C# (<see cref="Json"/>, <see cref="Csv"/>) and read with
/// <c>nodes()</c> (<see cref="OpenJson(string)"/>, <see cref="OpenJson(string, string)"/>, <see cref="SplitCsv"/>);</item>
/// <item>migrations are rewritten by <see cref="LegacyMigrationRewriter"/>.</item>
/// </list>
/// The mode is decided once at start-up (<see cref="DetectAsync"/>); <c>Database:SqlCompatibility</c> = <c>legacy</c> forces the SQL Server 2014 statements
/// on a newer server (used by the test suite), <c>modern</c> forces the original ones.
/// </summary>
public static class SqlCompat
{
    /// <summary>True when the SQL Server 2014 statements are in use.</summary>
    public static bool Legacy { get; private set; }

    public static void Configure(bool legacy) => Legacy = legacy;

    /// <summary>Reads the server version and the database compatibility level (both needed: a SQL 2016+ server can host a level-120 database).</summary>
    public static async Task<bool> DetectAsync(string connectionString, string? mode, CancellationToken ct = default)
    {
        switch (mode?.Trim().ToLowerInvariant())
        {
            case "legacy": return true;
            case "modern": return false;
            case null or "" or "auto": break;
            default: throw new InvalidOperationException("Database:SqlCompatibility must be auto, legacy or modern.");
        }
        await using var conn = new SqlConnection(connectionString);
        await conn.OpenAsync(ct);
        var (major, level) = await conn.QuerySingleAsync<(int, int)>("""
            SELECT CAST(PARSENAME(CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(128)), 4) AS int),
                   CAST((SELECT compatibility_level FROM sys.databases WHERE name = DB_NAME()) AS int)
            """);
        return major < 13 || level < 130;
    }

    // ------------------------------------------------------------------ parameters

    /// <summary>
    /// A JSON array (as produced by <see cref="JsonSerializer"/>) to send as a parameter: the string unchanged on SQL 2016+; on SQL 2014 an
    /// <c>xml</c>-typed parameter (<see cref="XmlParameter"/>) – typed, so the statement reads it with <c>@p.nodes()</c> without re-parsing it per row.
    /// </summary>
    public static ListParameter Json(string? json) => new(json is null || !Legacy ? json : JsonToXml(json));

    /// <summary>Serializes <paramref name="value"/> exactly as <c>JsonSerializer.Serialize(value)</c> does, then applies <see cref="Json(string)"/>.</summary>
    public static ListParameter ToJson<T>(T value) => Json(JsonSerializer.Serialize(value));

    /// <summary>A comma-separated list for <see cref="SplitCsv"/>: the string unchanged on SQL 2016+, an <c>xml</c> parameter on SQL 2014.</summary>
    public static ListParameter Csv(string? csv)
    {
        if (csv is null || !Legacy) return new(csv);
        var sb = new StringBuilder("<a>");
        var k = 0;
        foreach (var part in csv.Split(','))
            sb.Append("<i ").Append(KeyAttribute).Append("=\"").Append(k++.ToString(CultureInfo.InvariantCulture)).Append("\">").Append(Escape(part)).Append("</i>");
        return new(sb.Append("</a>").ToString());
    }

    /// <summary>A NULL list parameter: plain null on SQL 2016+, a NULL of type xml on SQL 2014 (an untyped NULL cannot be read with <c>nodes()</c>).</summary>
    public static ListParameter NullList => new(null);

    /// <summary>SQL type of a list parameter, for dynamic SQL that re-declares it (<c>sp_executesql</c>).</summary>
    public static string ListParameterType => Legacy ? "xml" : "nvarchar(max)";

    /// <summary>
    /// Index attribute of each item. Not a valid C# / JSON property name of the application's payloads (they are PascalCase or camelCase identifiers),
    /// so it cannot collide with an object's own attributes.
    /// </summary>
    internal const string KeyAttribute = "_k";

    /// <summary>
    /// A list sent to SQL Server: <c>nvarchar(max)</c> (JSON / comma-separated text) on SQL 2016+, <c>xml</c> on SQL 2014 – typed, so the statement reads
    /// it with <c>@p.nodes()</c> and SQL Server parses it once (an nvarchar cast to xml inside the statement is parsed again for every row read).
    /// One type for both, so Dapper always sees the declared member type (it does not look at the runtime type of members declared as object).
    /// </summary>
    public sealed class ListParameter(string? value) : SqlMapper.ICustomQueryParameter
    {
        public string? Value { get; } = value;

        public void AddParameter(System.Data.IDbCommand command, string name)
        {
            var p = Legacy
                ? new SqlParameter(name, System.Data.SqlDbType.Xml)
                : new SqlParameter(name, System.Data.SqlDbType.NVarChar, -1);
            p.Value = (object?)Value ?? DBNull.Value;
            command.Parameters.Add(p);
        }

        public override string? ToString() => Value;
    }

    // ------------------------------------------------------------------ SQL fragments (a table source: the caller adds the alias)

    /// <summary><c>OPENJSON(@p)</c> over an array of scalars: columns <c>[key]</c> and <c>[value]</c>.</summary>
    public static string OpenJson(string param) => !Legacy
        ? $"OPENJSON({param})"
        : $"(SELECT x.n.value('@{KeyAttribute}', 'nvarchar(4000)') AS [key], x.n.value('(./text())[1]', 'nvarchar(max)') AS [value] FROM {param}.nodes('/a/*') x(n))";

    /// <summary><c>OPENJSON(@p) WITH (...)</c> over an array of objects (or of scalars with the path <c>'$'</c>).</summary>
    public static string OpenJson(string param, string with)
    {
        if (!Legacy) return $"OPENJSON({param}) WITH ({with})";
        var cols = SplitColumns(with).Select(c =>
        {
            var (name, type, path) = ParseColumn(c);
            var xpath = path switch
            {
                null => "@" + name.Trim('[', ']'),
                "$" => "(./text())[1]",
                _ when path.StartsWith("$.", StringComparison.Ordinal) && path.IndexOfAny(['.', '['], 2) < 0 => "@" + path[2..],
                _ => throw new NotSupportedException($"SQL Server 2014: unsupported OPENJSON path '{path}'."),
            };
            return $"x.n.value('{xpath}', '{type}') AS {name}";
        });
        return $"(SELECT {string.Join(", ", cols)} FROM {param}.nodes('/a/*') x(n))";
    }

    /// <summary><c>STRING_SPLIT(@p, ',')</c>: column <c>[value]</c>.</summary>
    public static string SplitCsv(string param) => !Legacy
        ? $"STRING_SPLIT({param}, ',')"
        // ISNULL: an empty item is '' as with STRING_SPLIT (a NULL would empty a NOT IN list)
        : $"(SELECT ISNULL(x.n.value('(./text())[1]', 'nvarchar(4000)'), N'') AS [value] FROM {param}.nodes('/a/i') x(n))";

    /// <summary>Kind of a <see cref="JsonObject"/> property on SQL Server 2014 (how the value is written).</summary>
    public enum JsonKind { Number, String, Date, DateTime }

    /// <summary>
    /// A JSON object built from columns of the current row: <c>(SELECT expr AS name, … FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)</c> on SQL 2016+;
    /// on SQL 2014 the same object by string concatenation (null properties left out, as FOR JSON does; strings escaped by <c>dbo.ConbaseJsonString</c>,
    /// which the migration prelude creates).
    /// </summary>
    public static string JsonObject(params (string Name, string Expr, JsonKind Kind)[] props)
    {
        if (!Legacy)
            return "(SELECT " + string.Join(", ", props.Select(p => $"{p.Expr} AS {p.Name}")) + " FOR JSON PATH, WITHOUT_ARRAY_WRAPPER)";
        var parts = props.Select(p => $"N',\"{p.Name}\":' + " + (p.Kind switch
        {
            JsonKind.Number => $"CAST({p.Expr} AS nvarchar(60))",
            JsonKind.String => $"dbo.ConbaseJsonString({p.Expr})",
            JsonKind.Date => $"N'\"' + CONVERT(nvarchar(10), {p.Expr}, 23) + N'\"'",
            _ => $"N'\"' + CONVERT(nvarchar(33), {p.Expr}, 126) + N'\"'",
        }));
        return "ISNULL(STUFF(CONCAT(" + string.Join(", ", parts) + "), 1, 1, N'{') + N'}', N'{}')";
    }

    // ------------------------------------------------------------------ helpers

    /// <summary>
    /// JSON array → <c>&lt;a&gt;</c> with one <c>&lt;i k="index"&gt;text&lt;/i&gt;</c> per scalar and one <c>&lt;o k="index" prop="…"/&gt;</c> per object
    /// (nested objects/arrays keep their JSON text). null values become missing text/attributes, i.e. NULL in SQL, as with OPENJSON.
    /// </summary>
    public static string JsonToXml(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new NotSupportedException("SQL Server 2014: only JSON arrays can be sent as a list.");
        var sb = new StringBuilder();
        using (var w = XmlWriter.Create(sb, new XmlWriterSettings { OmitXmlDeclaration = true, ConformanceLevel = ConformanceLevel.Fragment }))
        {
            w.WriteStartElement("a");
            var k = 0;
            foreach (var e in doc.RootElement.EnumerateArray())
            {
                if (e.ValueKind == JsonValueKind.Object)
                {
                    w.WriteStartElement("o");
                    w.WriteAttributeString(KeyAttribute, k.ToString(CultureInfo.InvariantCulture));
                    foreach (var p in e.EnumerateObject())
                        if (Scalar(p.Value) is { } v) w.WriteAttributeString(p.Name, v);
                    w.WriteEndElement();
                }
                else
                {
                    w.WriteStartElement("i");
                    w.WriteAttributeString(KeyAttribute, k.ToString(CultureInfo.InvariantCulture));
                    if (Scalar(e) is { } v) w.WriteString(v);
                    w.WriteEndElement();
                }
                k++;
            }
            w.WriteEndElement();
        }
        return sb.ToString();
    }

    private static string? Scalar(JsonElement e) => e.ValueKind switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined => null,
        JsonValueKind.String => XmlSafe(e.GetString()!),
        JsonValueKind.True => "true",
        JsonValueKind.False => "false",
        JsonValueKind.Number => Number(e.GetRawText()),
        _ => XmlSafe(e.GetRawText()), // nested object / array: its JSON text
    };

    /// <summary>xs:decimal has no exponent: 1E-05 (a double) becomes 0.00001.</summary>
    private static string Number(string raw) =>
        raw.IndexOfAny(['e', 'E']) < 0 ? raw : decimal.Parse(raw, NumberStyles.Float, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);

    /// <summary>XML 1.0 cannot carry most control characters (JSON can): they are dropped.</summary>
    private static string XmlSafe(string s)
    {
        foreach (var ch in s)
            if (!XmlConvert.IsXmlChar(ch) && !char.IsSurrogate(ch)) return new string(s.Where(c => XmlConvert.IsXmlChar(c) || char.IsSurrogate(c)).ToArray());
        return s;
    }

    private static string Escape(string s) => SecurityElementEscape(XmlSafe(s));
    private static string SecurityElementEscape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>Splits a WITH column list on top-level commas (decimal(19,4) keeps its comma).</summary>
    private static IEnumerable<string> SplitColumns(string with)
    {
        var depth = 0; var quote = false; var start = 0;
        for (var i = 0; i < with.Length; i++)
        {
            var ch = with[i];
            if (ch == '\'') quote = !quote;
            else if (quote) continue;
            else if (ch == '(') depth++;
            else if (ch == ')') depth--;
            else if (ch == ',' && depth == 0) { yield return with[start..i]; start = i + 1; }
        }
        if (start < with.Length && !string.IsNullOrWhiteSpace(with[start..])) yield return with[start..];
    }

    /// <summary>"Name type [COLLATE x] ['path']" → (Name, type, path).</summary>
    private static (string Name, string Type, string? Path) ParseColumn(string column)
    {
        var c = column.Trim();
        string? path = null;
        if (c.EndsWith('\''))
        {
            var q = c.LastIndexOf('\'', c.Length - 2);
            path = c[(q + 1)..^1];
            c = c[..q].TrimEnd();
        }
        var sp = c.IndexOfAny([' ', '\t', '\r', '\n']);
        if (sp < 0) throw new NotSupportedException($"SQL Server 2014: cannot read OPENJSON column '{column}'.");
        var type = c[(sp + 1)..].Trim();
        if (type.Contains(" AS JSON", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("SQL Server 2014: OPENJSON AS JSON columns are not supported.");
        var collate = type.IndexOf(" COLLATE ", StringComparison.OrdinalIgnoreCase);
        if (collate >= 0) type = type[..collate].Trim(); // value() returns the database collation; callers COLLATE in the outer query when needed
        return (c[..sp], type, path);
    }
}
