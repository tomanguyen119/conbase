using System.Data;
using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using Conbase.Application.Abstractions;
using Dapper;
using Microsoft.Data.SqlClient;

namespace Conbase.Infrastructure.Data;

/// <summary>
/// Large row sets sent to SQL Server with SqlBulkCopy into a session temp table instead of JSON / XML parameters (D4-02: 300 000 estimate resources
/// took ~70 s as XML on SQL Server 2014). The temp table has exactly the column types of the <c>OPENJSON … WITH</c> list it replaces, and every value is
/// converted in C# the way SQL Server converts the JSON / XML text: decimals rounded half away from zero to the column scale, text cut to the column
/// length. The caller then runs the same INSERT … SELECT as before, from the temp table. Works on SQL Server 2014 and later, inside the session's
/// transaction; needs only INSERT on tempdb objects the session creates.
/// </summary>
public static partial class BulkStage
{
    private const int Batch = 20_000;

    private sealed record Column(string Name, string SqlType, Type ClrType, int Length, int Scale, PropertyInfo Property);

    [GeneratedRegex(@"^\s*(\w+)\s+(bigint|int|nvarchar\((\d+|max)\)|decimal\((\d+)\s*,\s*(\d+)\))\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex ColumnDef();

    /// <summary>
    /// Creates (or empties) <paramref name="table"/> (a <c>#name</c>) with <paramref name="columns"/> ("Name type, …" as for OPENJSON WITH, types bigint,
    /// int, nvarchar(n) and decimal(p,s)) and copies <paramref name="rows"/> into it; each column takes the property of <typeparamref name="T"/> of the same name.
    /// </summary>
    public static async Task CopyAsync<T>(IDbSession db, string table, string columns, IReadOnlyCollection<T> rows)
    {
        if (!table.StartsWith('#')) throw new ArgumentException("Only session temp tables are staged.", nameof(table));
        var cols = Parse<T>(columns);
        await db.Connection.ExecuteAsync($"IF OBJECT_ID(N'tempdb..{table}') IS NOT NULL DROP TABLE {table}; CREATE TABLE {table} ({columns});",
            transaction: db.Transaction);
        if (rows.Count == 0) return;

        var data = new DataTable();
        foreach (var c in cols) data.Columns.Add(c.Name, c.ClrType);
        using var copy = new SqlBulkCopy((SqlConnection)db.Connection, SqlBulkCopyOptions.Default, (SqlTransaction?)db.Transaction)
        {
            DestinationTableName = table, BulkCopyTimeout = 0, BatchSize = Batch,
        };
        foreach (var c in cols) copy.ColumnMappings.Add(c.Name, c.Name);
        var values = new object[cols.Count];
        foreach (var row in rows)
        {
            for (var k = 0; k < cols.Count; k++) values[k] = Convert(cols[k], cols[k].Property.GetValue(row));
            data.Rows.Add(values);
            if (data.Rows.Count < Batch) continue;
            await copy.WriteToServerAsync(data); // in batches: the whole set as a DataTable would hold every value boxed at once
            data.Clear();
        }
        if (data.Rows.Count > 0) await copy.WriteToServerAsync(data);
    }

    public static Task DropAsync(IDbSession db, string table) =>
        db.Connection.ExecuteAsync($"IF OBJECT_ID(N'tempdb..{table}') IS NOT NULL DROP TABLE {table};", transaction: db.Transaction);

    private static object Convert(Column c, object? v)
    {
        if (v is null) return DBNull.Value;
        return c.SqlType switch
        {
            "nvarchar" => v.ToString() is var s && c.Length > 0 && s!.Length > c.Length ? s[..c.Length] : v.ToString()!,
            "decimal" => Math.Round(System.Convert.ToDecimal(v, CultureInfo.InvariantCulture), c.Scale, MidpointRounding.AwayFromZero),
            "bigint" => System.Convert.ToInt64(v, CultureInfo.InvariantCulture),
            _ => System.Convert.ToInt32(v, CultureInfo.InvariantCulture),
        };
    }

    private static List<Column> Parse<T>(string columns)
    {
        var props = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var list = new List<Column>();
        foreach (var part in columns.Split(',').Aggregate(new List<string>(), (acc, p) =>
                 {
                     // "decimal(19,4)" contains a comma: glue the scale back to its type
                     if (acc.Count > 0 && acc[^1].Contains('(') && !acc[^1].Contains(')')) acc[^1] += "," + p; else acc.Add(p);
                     return acc;
                 }))
        {
            var m = ColumnDef().Match(part);
            if (!m.Success) throw new InvalidOperationException($"Unsupported staging column '{part.Trim()}'.");
            var name = m.Groups[1].Value;
            if (!props.TryGetValue(name, out var prop)) throw new InvalidOperationException($"{typeof(T).Name} has no property {name}.");
            var type = m.Groups[2].Value.ToLowerInvariant();
            list.Add(type switch
            {
                "bigint" => new Column(name, "bigint", typeof(long), 0, 0, prop),
                "int" => new Column(name, "int", typeof(int), 0, 0, prop),
                _ when type.StartsWith("nvarchar") => new Column(name, "nvarchar", typeof(string),
                    m.Groups[3].Value.Equals("max", StringComparison.OrdinalIgnoreCase) ? 0 : int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture), 0, prop),
                _ => new Column(name, "decimal", typeof(decimal), 0, int.Parse(m.Groups[5].Value, CultureInfo.InvariantCulture), prop),
            });
        }
        return list;
    }
}
