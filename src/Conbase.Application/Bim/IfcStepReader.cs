using System.Buffers;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Conbase.Application.Bim;

// ====================================================================== S5 – IFC (ISO 10303-21 / STEP physical file) reader
// Pure C#, no geometry and no third-party runtime: the server only needs the business view of a model (elements, GlobalId, type, storey, property sets,
// quantities, material, type object). Geometry is rendered in the browser from the same IFC file (web-ifc, MPL-2.0, unmodified).
//
// The reader streams the file once through a fixed buffer: geometry records (the bulk of any IFC file) are skipped without being parsed, and only the
// records needed for the business view are kept, in compact form (interned strings, int references). It never holds the file text in memory.

/// <summary>The file is not a readable IFC file. <see cref="Line"/> is the 1-based line where the problem was found (0 = whole file).</summary>
public sealed class IfcFormatException(string message, long line = 0) : Exception(line > 0 ? $"{message} (dòng {line})" : message)
{
    public long Line { get; } = line;
}

public sealed record IfcReadOptions
{
    /// <summary>Upper bound of property rows produced for one model version (instance + type + quantities). Rows past the cap are not stored – the viewer
    /// still reads every property directly from the IFC file – and the version carries a warning.</summary>
    public int MaxPropertyRows { get; init; } = 5_000_000;
    /// <summary>Malformed records tolerated (skipped with a warning) before the file is rejected as broken.</summary>
    public int MaxMalformedRecords { get; init; } = 100;
}

public sealed record IfcStoreyRow(int ExpressId, string GlobalId, string? Name, decimal? Elevation, int SortOrder);

public sealed record IfcElementRow(int ExpressId, string GlobalId, string IfcType, string? Name, string? ObjectType, string? Tag, int? StoreyExpressId,
    string? TypeName, string? Material, decimal? Length, decimal? Area, decimal? Volume, decimal? Weight, decimal? Count, byte[] Signature);

/// <summary>Kind: P = instance property, T = property inherited from the element type, Q = quantity (base quantities).</summary>
public sealed record IfcPropertyRow(int ElementExpressId, string SetName, string Name, string? Value, decimal? Number, char Kind);

public static class IfcSchemas
{
    public const string Ifc2x3 = "IFC2X3", Ifc4 = "IFC4", Ifc4x3 = "IFC4X3";
    public static readonly string[] All = [Ifc2x3, Ifc4, Ifc4x3];

    /// <summary>Maps the FILE_SCHEMA identifier to a supported schema, or null.</summary>
    public static string? Normalize(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var s = id.Trim().ToUpperInvariant();
        if (s.StartsWith("IFC2X3", StringComparison.Ordinal)) return Ifc2x3;
        if (s.StartsWith("IFC4X3", StringComparison.Ordinal)) return Ifc4x3;
        if (s == "IFC4" || s.StartsWith("IFC4_", StringComparison.Ordinal)) return Ifc4;
        return null;
    }
}

public sealed class IfcReadResult
{
    public required string Schema { get; init; }
    public required IReadOnlyList<IfcStoreyRow> Storeys { get; init; }
    public required IReadOnlyList<IfcElementRow> Elements { get; init; }
    public required long EntityCount { get; init; }
    public required IReadOnlyList<string> Warnings { get; init; }
    public required string LengthUnit { get; init; }
    /// <summary>Total property rows the model holds (before the cap).</summary>
    public long PropertyRowsAvailable { get; internal set; }
    internal Func<IEnumerable<IfcPropertyRow>> PropertySource { get; init; } = () => [];

    /// <summary>Property rows in element order, produced lazily (never materialised as one list); stops at <see cref="IfcReadOptions.MaxPropertyRows"/>.</summary>
    public IEnumerable<IfcPropertyRow> Properties() => PropertySource();
}

/// <summary>Streaming IFC reader. Thread-compatible: one instance reads one file.</summary>
public sealed class IfcStepReader
{
    // ---------------------------------------------------------------- entity classification
    private static readonly HashSet<string> Spatial = new(StringComparer.Ordinal)
    {
        "IFCPROJECT", "IFCSITE", "IFCBUILDING", "IFCBUILDINGSTOREY", "IFCSPACE", "IFCEXTERNALSPATIALELEMENT", "IFCSPATIALZONE", "IFCFACILITY", "IFCFACILITYPART",
        "IFCBRIDGE", "IFCBRIDGEPART", "IFCROAD", "IFCROADPART", "IFCRAILWAY", "IFCRAILWAYPART", "IFCMARINEFACILITY", "IFCMARINEPART", "IFCPROJECTLIBRARY",
    };

    /// <summary>Products that are not physical building elements (annotation, grids, ports, openings, analysis model, alignment …).</summary>
    private static readonly HashSet<string> NotElements = new(StringComparer.Ordinal)
    {
        "IFCANNOTATION", "IFCGRID", "IFCPORT", "IFCDISTRIBUTIONPORT", "IFCOPENINGELEMENT", "IFCOPENINGSTANDARDCASE", "IFCVOIDINGFEATURE", "IFCPROJECTIONELEMENT",
        "IFCSURFACEFEATURE", "IFCVIRTUALELEMENT", "IFCPROXY", "IFCALIGNMENT", "IFCALIGNMENTHORIZONTAL", "IFCALIGNMENTVERTICAL", "IFCALIGNMENTCANT",
        "IFCALIGNMENTSEGMENT", "IFCREFERENT", "IFCLINEARPOSITIONINGELEMENT", "IFCPOSITIONINGELEMENT", "IFCLINEARELEMENT", "IFCCAMERA", "IFCLIGHTSOURCE",
        "IFCPROPERTYSET", "IFCELEMENTQUANTITY", "IFCPERMIT", "IFCCOSTITEM", "IFCCOSTSCHEDULE", "IFCWORKPLAN", "IFCWORKSCHEDULE", "IFCTASK", "IFCPROCEDURE",
        "IFCEVENT", "IFCGROUP", "IFCSYSTEM", "IFCZONE", "IFCDISTRIBUTIONSYSTEM", "IFCDISTRIBUTIONCIRCUIT", "IFCBUILDINGSYSTEM", "IFCSTRUCTURALANALYSISMODEL",
        "IFCACTOR", "IFCOCCUPANT", "IFCPERFORMANCEHISTORY", "IFCACTIONREQUEST", "IFCPROJECTORDER", "IFCWORKCALENDAR", "IFCCONSTRUCTIONEQUIPMENTRESOURCE",
        "IFCLABORRESOURCE", "IFCCREWRESOURCE", "IFCSUBCONTRACTRESOURCE", "IFCCONSTRUCTIONMATERIALRESOURCE", "IFCCONSTRUCTIONPRODUCTRESOURCE",
    };

    private static readonly HashSet<string> MaterialTypes = new(StringComparer.Ordinal)
    {
        "IFCMATERIAL", "IFCMATERIALLAYERSETUSAGE", "IFCMATERIALLAYERSET", "IFCMATERIALLAYER", "IFCMATERIALLAYERWITHOFFSETS", "IFCMATERIALLIST",
        "IFCMATERIALCONSTITUENTSET", "IFCMATERIALCONSTITUENT", "IFCMATERIALPROFILESETUSAGE", "IFCMATERIALPROFILESETUSAGETAPERING", "IFCMATERIALPROFILESET",
        "IFCMATERIALPROFILE", "IFCMATERIALPROFILEWITHOFFSETS",
    };

    private static readonly HashSet<string> Quantities = new(StringComparer.Ordinal)
    {
        "IFCQUANTITYLENGTH", "IFCQUANTITYAREA", "IFCQUANTITYVOLUME", "IFCQUANTITYCOUNT", "IFCQUANTITYWEIGHT", "IFCQUANTITYTIME", "IFCQUANTITYNUMBER",
    };

    private const byte KText = 0, KLength = 1, KArea = 2, KVolume = 3, KCount = 4, KWeight = 5, KOther = 6;

    private readonly IfcReadOptions _options;

    // ---------------------------------------------------------------- compact state
    private readonly List<string> _pool = [];
    private readonly Dictionary<string, int> _poolIndex = new(StringComparer.Ordinal);
    private int Intern(string? s)
    {
        if (s is null) return -1;
        if (_poolIndex.TryGetValue(s, out var i)) return i;
        i = _pool.Count;
        _pool.Add(s);
        _poolIndex[s] = i;
        return i;
    }
    private string? Str(int i) => i < 0 ? null : _pool[i];

    private sealed class ElemRaw
    {
        public required string Type;
        public required string Guid;
        public int Name = -1, ObjectType = -1, Tag = -1;
        public int Order;
    }
    private readonly record struct SpatialRaw(string Type, string Guid, int Name, decimal? Elevation, int Order);
    private readonly record struct PsetRaw(int Name, int[] Items, bool IsQuantity);
    private readonly record struct PropRaw(int Name, int Value, byte Kind, double? Number, int Unit);
    private readonly record struct MatRaw(string Type, int Name, int[] Refs);
    private readonly record struct TypeRaw(int Name, int[] Psets);
    private readonly record struct UnitRaw(string UnitType, double Scale, bool Known);

    private readonly Dictionary<int, ElemRaw> _elements = [];
    private readonly Dictionary<int, SpatialRaw> _spatial = [];
    private readonly Dictionary<int, int> _containedIn = [];
    private readonly Dictionary<int, int> _aggregateParent = [];
    private readonly List<long> _elementPsets = []; // (element << 32) | pset
    private readonly Dictionary<int, int> _elementType = [];
    private readonly Dictionary<int, int> _elementMaterial = [];
    private readonly Dictionary<int, PsetRaw> _psets = [];
    private readonly Dictionary<int, PropRaw> _props = [];
    private readonly Dictionary<int, MatRaw> _materials = [];
    private readonly Dictionary<int, TypeRaw> _types = [];
    private readonly Dictionary<int, UnitRaw> _units = [];
    private int[] _unitAssignment = [];
    private readonly HashSet<int> _ids = [];
    private readonly List<string> _warnings = [];
    private int _malformed, _badGuid, _dupGuid, _order;
    private long _entities;

    public IfcStepReader(IfcReadOptions? options = null) => _options = options ?? new IfcReadOptions();

    public static IfcReadResult Read(Stream stream, IfcReadOptions? options = null, CancellationToken ct = default) =>
        new IfcStepReader(options).ReadAll(stream, ct);

    // ================================================================ lexer: one record at a time, through a fixed buffer
    private sealed class RecordLexer(Stream stream)
    {
        private readonly StreamReader _reader = new(stream, new UTF8Encoding(false, false), detectEncodingFromByteOrderMarks: true, bufferSize: 1 << 16);
        private readonly char[] _buf = new char[1 << 16];
        private int _pos, _len;
        public long Line { get; private set; } = 1;
        public long RecordLine { get; private set; }
        public char[] Record = new char[1024];
        public int RecordLength;

        private int Next()
        {
            if (_pos >= _len)
            {
                _len = _reader.Read(_buf, 0, _buf.Length);
                _pos = 0;
                if (_len <= 0) return -1;
            }
            return _buf[_pos++];
        }

        private void Append(char c)
        {
            if (RecordLength == Record.Length) Array.Resize(ref Record, Record.Length * 2);
            Record[RecordLength++] = c;
        }

        /// <summary>Reads the next record (without the terminating ';'), outside comments, whitespace collapsed outside strings. False at end of file.</summary>
        public bool Read()
        {
            RecordLength = 0;
            RecordLine = 0;
            var inString = false;
            while (true)
            {
                var c = Next();
                if (c < 0)
                {
                    if (inString) throw new IfcFormatException("Chuỗi ký tự không được đóng – tệp bị cắt cụt hoặc hỏng", RecordLine);
                    if (RecordLength > 0 && new string(Record, 0, RecordLength).Trim().Length > 0)
                        throw new IfcFormatException("Bản ghi cuối không kết thúc bằng dấu ';' – tệp bị cắt cụt", RecordLine);
                    return false;
                }
                if (c == '\n') Line++;
                if (inString)
                {
                    if (c is '\n' or '\r') continue; // a line break inside a string is not part of the value (STEP wraps long lines)
                    Append((char)c);
                    if (c == '\'')
                    {
                        // '' is an escaped quote: look ahead
                        var n = Next();
                        if (n == '\'') { Append('\''); continue; }
                        inString = false;
                        if (n < 0) continue;
                        if (n == '\n') Line++;
                        c = n;
                    }
                    else continue;
                }
                if (c == '/')
                {
                    var n = Next();
                    if (n == '*')
                    {
                        // comment
                        var prev = 0;
                        while (true)
                        {
                            var x = Next();
                            if (x < 0) throw new IfcFormatException("Chú thích không được đóng – tệp bị cắt cụt", Line);
                            if (x == '\n') Line++;
                            if (prev == '*' && x == '/') break;
                            prev = x;
                        }
                        continue;
                    }
                    if (RecordLength == 0) RecordLine = Line;
                    Append('/');
                    if (n < 0) continue;
                    if (n == '\n') { Line++; continue; }
                    c = n;
                }
                if (c is ' ' or '\t' or '\r' or '\n') continue;
                if (c == ';') return true;
                if (RecordLength == 0) RecordLine = Line;
                Append((char)c);
                if (c == '\'') inString = true;
            }
        }
    }

    // ================================================================ values
    private readonly record struct Ref(int Id);
    private readonly record struct Enum(string Value);
    private sealed record Typed(string Type, object? Value);
    private static readonly object Derived = new();

    /// <summary>Parses the argument list starting at <paramref name="i"/> (just after '('). Returns the values; <paramref name="i"/> ends after ')'.</summary>
    private static List<object?> ParseList(ReadOnlySpan<char> s, ref int i, long line, int depth = 0)
    {
        if (depth > 64) throw new IfcFormatException("Danh sách lồng nhau quá sâu", line);
        var list = new List<object?>();
        if (i < s.Length && s[i] == ')') { i++; return list; }
        while (true)
        {
            list.Add(ParseValue(s, ref i, line, depth));
            if (i >= s.Length) throw new IfcFormatException("Danh sách tham số không được đóng", line);
            var c = s[i++];
            if (c == ')') return list;
            if (c != ',') throw new IfcFormatException($"Ký tự không hợp lệ '{c}' trong danh sách tham số", line);
        }
    }

    private static object? ParseValue(ReadOnlySpan<char> s, ref int i, long line, int depth)
    {
        if (i >= s.Length) throw new IfcFormatException("Thiếu giá trị tham số", line);
        var c = s[i];
        switch (c)
        {
            case '$': i++; return null;
            case '*': i++; return Derived;
            case '\'':
            {
                var start = ++i;
                var sb = new StringBuilder();
                while (true)
                {
                    if (i >= s.Length) throw new IfcFormatException("Chuỗi ký tự không được đóng", line);
                    if (s[i] == '\'')
                    {
                        if (i + 1 < s.Length && s[i + 1] == '\'') { sb.Append(s[start..(i + 1)]); i += 2; start = i; continue; }
                        sb.Append(s[start..i]);
                        i++;
                        return DecodeString(sb.ToString(), line);
                    }
                    i++;
                }
            }
            case '#':
            {
                i++;
                var n = 0L;
                var st = i;
                while (i < s.Length && char.IsAsciiDigit(s[i])) { n = n * 10 + (s[i] - '0'); i++; if (n > int.MaxValue) throw new IfcFormatException("Số hiệu thực thể quá lớn", line); }
                if (i == st) throw new IfcFormatException("Tham chiếu '#' không có số hiệu", line);
                return new Ref((int)n);
            }
            case '.':
            {
                var end = s[(i + 1)..].IndexOf('.');
                if (end < 0) throw new IfcFormatException("Giá trị liệt kê không được đóng", line);
                var v = s.Slice(i + 1, end).ToString();
                i += end + 2;
                return new Enum(v);
            }
            case '(':
                i++;
                return ParseList(s, ref i, line, depth + 1);
            case '"':
            {
                var end = s[(i + 1)..].IndexOf('"');
                if (end < 0) throw new IfcFormatException("Giá trị nhị phân không được đóng", line);
                i += end + 2;
                return null; // binary values are irrelevant for the business view
            }
            default:
                if (char.IsAsciiDigit(c) || c is '-' or '+')
                {
                    var st = i;
                    i++;
                    while (i < s.Length && (char.IsAsciiDigit(s[i]) || s[i] is '.' or 'E' or 'e' or '-' or '+')) i++;
                    var t = s[st..i];
                    if (double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return d;
                    throw new IfcFormatException($"Số không hợp lệ '{t.ToString()}'", line);
                }
                if (char.IsAsciiLetter(c))
                {
                    var st = i;
                    while (i < s.Length && (char.IsAsciiLetterOrDigit(s[i]) || s[i] == '_')) i++;
                    var type = s[st..i].ToString().ToUpperInvariant();
                    if (i >= s.Length || s[i] != '(') throw new IfcFormatException($"Giá trị có kiểu '{type}' thiếu dấu '('", line);
                    i++;
                    var inner = ParseList(s, ref i, line, depth + 1);
                    return new Typed(type, inner.Count == 1 ? inner[0] : inner);
                }
                throw new IfcFormatException($"Ký tự không hợp lệ '{c}'", line);
        }
    }

    /// <summary>Decodes ISO 10303-21 string escapes: \X2\…\X0\ (UTF-16), \X4\…\X0\ (UTF-32), \X\hh (ISO-8859-1), \S\c, \\, \P?\ page switches.</summary>
    public static string DecodeString(string raw, long line = 0)
    {
        if (raw.IndexOf('\\') < 0) return raw;
        var sb = new StringBuilder(raw.Length);
        var i = 0;
        while (i < raw.Length)
        {
            var c = raw[i];
            if (c != '\\') { sb.Append(c); i++; continue; }
            if (raw.AsSpan(i).StartsWith("\\\\")) { sb.Append('\\'); i += 2; continue; }
            if (raw.AsSpan(i).StartsWith("\\X2\\") || raw.AsSpan(i).StartsWith("\\X4\\"))
            {
                var width = raw[i + 2] == '2' ? 4 : 8;
                var end = raw.IndexOf("\\X0\\", i + 4, StringComparison.Ordinal);
                if (end < 0) throw new IfcFormatException("Mã hoá \\X2\\ không có \\X0\\ kết thúc", line);
                var hex = raw.AsSpan(i + 4, end - i - 4);
                if (hex.Length % width != 0) throw new IfcFormatException("Mã hoá \\X2\\/\\X4\\ có độ dài không hợp lệ", line);
                for (var k = 0; k < hex.Length; k += width)
                {
                    if (!int.TryParse(hex.Slice(k, width), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var cp))
                        throw new IfcFormatException("Mã hoá \\X2\\/\\X4\\ chứa ký tự không phải hệ 16", line);
                    if (width == 4) sb.Append((char)cp);
                    else if (cp is >= 0 and <= 0x10FFFF) sb.Append(char.ConvertFromUtf32(cp));
                }
                i = end + 4;
                continue;
            }
            if (raw.AsSpan(i).StartsWith("\\X\\") && i + 5 <= raw.Length
                && int.TryParse(raw.AsSpan(i + 3, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var b))
            { sb.Append((char)b); i += 5; continue; }
            if (raw.AsSpan(i).StartsWith("\\S\\") && i + 3 < raw.Length) { sb.Append((char)(raw[i + 3] + 128)); i += 4; continue; }
            if (raw.AsSpan(i).StartsWith("\\P") && i + 3 < raw.Length && raw[i + 3] == '\\') { i += 4; continue; }
            sb.Append(c);
            i++;
        }
        return sb.ToString();
    }

    private const string GuidAlphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

    /// <summary>IFC GlobalId: 22 characters of the IFC base-64 alphabet, first character 0–3 (128 bits).</summary>
    public static bool IsValidGlobalId(string? g) =>
        g is { Length: 22 } && g[0] is >= '0' and <= '3' && g.All(ch => GuidAlphabet.Contains(ch));

    // ================================================================ reading
    private IfcReadResult ReadAll(Stream stream, CancellationToken ct)
    {
        var lexer = new RecordLexer(stream);
        // ---- header
        bool first;
        try { first = lexer.Read(); }
        catch (IfcFormatException) { first = false; }
        if (!first || !Span(lexer).SequenceEqual("ISO-10303-21"))
            throw new IfcFormatException("Không phải tệp IFC: tệp phải bắt đầu bằng 'ISO-10303-21;'", 1);
        if (!lexer.Read() || !Span(lexer).SequenceEqual("HEADER")) throw new IfcFormatException("Thiếu phần HEADER", lexer.Line);
        string? schemaId = null;
        while (true)
        {
            if (!lexer.Read()) throw new IfcFormatException("Phần HEADER không kết thúc – tệp bị cắt cụt", lexer.Line);
            var rec = Span(lexer);
            if (rec.SequenceEqual("ENDSEC")) break;
            if (rec.StartsWith("FILE_SCHEMA(", StringComparison.OrdinalIgnoreCase))
            {
                var i = "FILE_SCHEMA(".Length;
                var args = ParseList(rec, ref i, lexer.RecordLine);
                schemaId = args.Count > 0 && args[0] is List<object?> l && l.Count > 0 ? l[0] as string : null;
            }
        }
        if (schemaId is null) throw new IfcFormatException("Thiếu FILE_SCHEMA trong phần HEADER", lexer.Line);
        var schema = IfcSchemas.Normalize(schemaId)
                     ?? throw new IfcFormatException($"Phiên bản IFC '{schemaId}' không được hỗ trợ (chỉ nhận IFC2X3, IFC4, IFC4X3)");
        if (!lexer.Read() || !Span(lexer).SequenceEqual("DATA")) throw new IfcFormatException("Thiếu phần DATA", lexer.Line);

        // ---- data
        var ended = false;
        while (lexer.Read())
        {
            var rec = Span(lexer);
            if (rec.SequenceEqual("ENDSEC")) { ended = true; break; }
            if ((++_entities & 0xFFFF) == 0) ct.ThrowIfCancellationRequested();
            Record(rec, lexer.RecordLine);
        }
        if (!ended) throw new IfcFormatException("Phần DATA không có ENDSEC – tệp bị cắt cụt", lexer.Line);
        if (!lexer.Read() || !Span(lexer).SequenceEqual("END-ISO-10303-21"))
            throw new IfcFormatException("Thiếu dòng kết thúc 'END-ISO-10303-21;' – tệp bị cắt cụt", lexer.Line);

        return Build(schema, ct);
    }

    private static ReadOnlySpan<char> Span(RecordLexer l) => l.Record.AsSpan(0, l.RecordLength);

    private void Malformed(string message, long line)
    {
        _malformed++;
        if (_warnings.Count < 50) _warnings.Add($"Bỏ qua bản ghi lỗi ở dòng {line}: {message}");
        if (_malformed > _options.MaxMalformedRecords)
            throw new IfcFormatException($"Tệp có quá nhiều bản ghi lỗi (hơn {_options.MaxMalformedRecords}) – tệp IFC bị hỏng", line);
    }

    private void Record(ReadOnlySpan<char> rec, long line)
    {
        // #id=TYPE(args)
        if (rec.Length < 4 || rec[0] != '#') { Malformed("bản ghi không bắt đầu bằng '#'", line); return; }
        var eq = rec.IndexOf('=');
        if (eq < 2 || !int.TryParse(rec[1..eq], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0)
        { Malformed("số hiệu thực thể không hợp lệ", line); return; }
        if (!_ids.Add(id)) throw new IfcFormatException($"Số hiệu thực thể #{id} bị trùng", line);
        if (eq + 1 < rec.Length && rec[eq + 1] == '(') return; // complex entity instance (units/measures combinations): not needed
        var open = rec.IndexOf('(');
        if (open <= eq + 1 || rec[^1] != ')') { Malformed($"#{id}: thiếu tên kiểu hoặc danh sách tham số", line); return; }
        var typeSpan = rec[(eq + 1)..open];
        // fast path: most records are geometry – decide from the type name before parsing any argument
        var type = Classify(typeSpan, rec[(open + 1)..]);
        if (type is null) return;
        List<object?> args;
        try
        {
            var i = open + 1;
            args = ParseList(rec, ref i, line);
            if (i != rec.Length) throw new IfcFormatException("Có ký tự thừa sau danh sách tham số", line);
        }
        catch (IfcFormatException ex)
        {
            Malformed($"#{id} {type}: {ex.Message}", line);
            return;
        }
        Store(id, type, args, line);
    }

    /// <summary>Returns the upper-case type name when the record matters for the business view, else null (skipped unparsed).</summary>
    private static string? Classify(ReadOnlySpan<char> typeSpan, ReadOnlySpan<char> argStart)
    {
        if (typeSpan.Length < 4) return null;
        // geometry / presentation / representation: never relevant
        if (typeSpan.StartsWith("IFCCARTESIAN", StringComparison.OrdinalIgnoreCase) || typeSpan.StartsWith("IFCPOLY", StringComparison.OrdinalIgnoreCase)
            || typeSpan.StartsWith("IFCDIRECTION", StringComparison.OrdinalIgnoreCase) || typeSpan.StartsWith("IFCAXIS2", StringComparison.OrdinalIgnoreCase)
            || typeSpan.StartsWith("IFCFACE", StringComparison.OrdinalIgnoreCase) || typeSpan.StartsWith("IFCINDEXED", StringComparison.OrdinalIgnoreCase))
            return null;
        var type = typeSpan.ToString().ToUpperInvariant();
        if (type.StartsWith("IFCREL", StringComparison.Ordinal))
            return type is "IFCRELCONTAINEDINSPATIALSTRUCTURE" or "IFCRELAGGREGATES" or "IFCRELDEFINESBYPROPERTIES" or "IFCRELDEFINESBYTYPE"
                or "IFCRELASSOCIATESMATERIAL" or "IFCRELNESTS" ? type : null;
        if (type is "IFCPROPERTYSET" or "IFCELEMENTQUANTITY" or "IFCPROPERTYSINGLEVALUE" or "IFCPROPERTYENUMERATEDVALUE" or "IFCUNITASSIGNMENT"
            or "IFCSIUNIT" or "IFCCONVERSIONBASEDUNIT" or "IFCCONVERSIONBASEDUNITWITHOFFSET") return type;
        if (Quantities.Contains(type) || MaterialTypes.Contains(type) || Spatial.Contains(type)) return type;
        // rooted objects start with a GlobalId string
        if (argStart.Length < 24 || argStart[0] != '\'') return null;
        if (NotElements.Contains(type) || type.StartsWith("IFCSTRUCTURAL", StringComparison.Ordinal)) return null;
        return type;
    }

    private static string? S(List<object?> a, int i) => i < a.Count ? a[i] as string : null;
    private static int R(List<object?> a, int i) => i < a.Count && a[i] is Ref r ? r.Id : 0;
    private static int[] Refs(List<object?> a, int i) =>
        i < a.Count && a[i] is List<object?> l ? l.OfType<Ref>().Select(r => r.Id).ToArray() : [];
    private static bool RefOrNull(List<object?> a, int i) => i < a.Count && a[i] is null or Ref;

    private void Store(int id, string type, List<object?> a, long line)
    {
        switch (type)
        {
            case "IFCRELCONTAINEDINSPATIALSTRUCTURE":
            {
                var structure = R(a, 5);
                foreach (var e in Refs(a, 4)) _containedIn.TryAdd(e, structure);
                return;
            }
            case "IFCRELAGGREGATES":
            case "IFCRELNESTS":
            {
                var parent = R(a, 4);
                foreach (var e in Refs(a, 5)) _aggregateParent.TryAdd(e, parent);
                return;
            }
            case "IFCRELDEFINESBYPROPERTIES":
            {
                // IFC4 allows a set of property definitions; IFC2x3 one
                var single = R(a, 5);
                var defs = a.Count > 5 && a[5] is List<object?> l ? l.OfType<Ref>().Select(r => r.Id).ToArray()
                    : single > 0 ? new[] { single } : Array.Empty<int>();
                foreach (var e in Refs(a, 4))
                    foreach (var p in defs) _elementPsets.Add(((long)e << 32) | (uint)p);
                return;
            }
            case "IFCRELDEFINESBYTYPE":
            {
                var t = R(a, 5);
                foreach (var e in Refs(a, 4)) _elementType.TryAdd(e, t);
                return;
            }
            case "IFCRELASSOCIATESMATERIAL":
            {
                var m = R(a, 5);
                foreach (var e in Refs(a, 4)) _elementMaterial.TryAdd(e, m);
                return;
            }
            case "IFCPROPERTYSET":
                _psets[id] = new PsetRaw(Intern(S(a, 2) ?? "(không tên)"), Refs(a, 4), false);
                return;
            case "IFCELEMENTQUANTITY":
                _psets[id] = new PsetRaw(Intern(S(a, 2) ?? "(không tên)"), Refs(a, 5), true);
                return;
            case "IFCPROPERTYSINGLEVALUE":
            {
                var (text, num, kind) = PropertyValue(a.Count > 2 ? a[2] : null);
                _props[id] = new PropRaw(Intern(S(a, 0) ?? "?"), Intern(text), kind, num, R(a, 3));
                return;
            }
            case "IFCPROPERTYENUMERATEDVALUE":
            {
                var values = a.Count > 2 && a[2] is List<object?> l ? string.Join(", ", l.Select(v => PropertyValue(v).Text).Where(v => v is not null)) : null;
                _props[id] = new PropRaw(Intern(S(a, 0) ?? "?"), Intern(values), KText, null, 0);
                return;
            }
            case "IFCUNITASSIGNMENT":
                _unitAssignment = Refs(a, 0);
                return;
            case "IFCSIUNIT":
            {
                var unitType = a.Count > 1 && a[1] is Enum ut ? ut.Value : "";
                var prefix = a.Count > 2 && a[2] is Enum p ? p.Value : null;
                var name = a.Count > 3 && a[3] is Enum n ? n.Value : "";
                _units[id] = SiUnit(unitType, prefix, name);
                return;
            }
            case "IFCCONVERSIONBASEDUNIT":
            case "IFCCONVERSIONBASEDUNITWITHOFFSET":
            {
                var unitType = a.Count > 1 && a[1] is Enum ut ? ut.Value : "";
                var name = (S(a, 2) ?? "").Trim().ToUpperInvariant();
                double? scale = name switch
                {
                    "FOOT" or "FEET" => 0.3048, "INCH" => 0.0254, "YARD" => 0.9144, "MILE" => 1609.344,
                    "SQUARE FOOT" or "SQUARE FEET" => 0.09290304, "SQUARE INCH" => 0.00064516, "SQUARE YARD" => 0.83612736, "ACRE" => 4046.8564224,
                    "CUBIC FOOT" or "CUBIC FEET" => 0.028316846592, "CUBIC INCH" => 0.000016387064, "CUBIC YARD" => 0.764554857984, "GALLON" => 0.003785411784,
                    "POUND" => 0.45359237, "TON" or "SHORT TON" => 907.18474, "LONG TON" => 1016.0469088, "TONNE" or "METRIC TON" => 1000,
                    _ => null,
                };
                _units[id] = new UnitRaw(unitType, scale ?? 1, scale is not null);
                return;
            }
        }
        if (Quantities.Contains(type))
        {
            var kind = type switch
            {
                "IFCQUANTITYLENGTH" => KLength, "IFCQUANTITYAREA" => KArea, "IFCQUANTITYVOLUME" => KVolume, "IFCQUANTITYCOUNT" => KCount,
                "IFCQUANTITYWEIGHT" => KWeight, _ => KOther,
            };
            double? num = a.Count > 3 && a[3] is double d ? d : a.Count > 3 && a[3] is Typed { Value: double td } ? td : null;
            _props[id] = new PropRaw(Intern(S(a, 0) ?? "?"), Intern(num is { } x ? Num(x) : null), kind, num, R(a, 2));
            return;
        }
        if (MaterialTypes.Contains(type))
        {
            _materials[id] = type switch
            {
                "IFCMATERIAL" => new MatRaw(type, Intern(S(a, 0)), []),
                "IFCMATERIALLAYERSETUSAGE" or "IFCMATERIALPROFILESETUSAGE" or "IFCMATERIALPROFILESETUSAGETAPERING" => new MatRaw(type, -1, [R(a, 0)]),
                "IFCMATERIALLAYERSET" => new MatRaw(type, Intern(S(a, 1)), Refs(a, 0)),
                "IFCMATERIALLAYER" or "IFCMATERIALLAYERWITHOFFSETS" => new MatRaw(type, -1, [R(a, 0)]),
                "IFCMATERIALLIST" => new MatRaw(type, -1, Refs(a, 0)),
                "IFCMATERIALCONSTITUENTSET" or "IFCMATERIALPROFILESET" => new MatRaw(type, Intern(S(a, 0)), Refs(a, 2)),
                _ => new MatRaw(type, -1, [R(a, 2)]), // constituent / profile → material
            };
            return;
        }
        var guid = S(a, 0);
        if (Spatial.Contains(type))
        {
            if (guid is null) { Malformed($"#{id} {type}: thiếu GlobalId", line); return; }
            decimal? elevation = type == "IFCBUILDINGSTOREY" && a.Count > 9 && a[9] is double el ? (decimal)el : null;
            _spatial[id] = new SpatialRaw(type, guid, Intern(S(a, 2)), elevation, _order++);
            return;
        }
        if (type.EndsWith("TYPE", StringComparison.Ordinal) || type.EndsWith("STYLE", StringComparison.Ordinal))
        {
            // IfcTypeObject: GlobalId, OwnerHistory, Name, Description, ApplicableOccurrence, HasPropertySets …
            _types[id] = new TypeRaw(Intern(S(a, 2)), Refs(a, 5));
            return;
        }
        // IfcProduct shape: GlobalId, OwnerHistory, Name, Description, ObjectType, ObjectPlacement, Representation[, Tag …]
        if (a.Count < 7 || !RefOrNull(a, 5) || !RefOrNull(a, 6)) return;
        if (!IsValidGlobalId(guid))
        {
            _badGuid++;
            if (_badGuid <= 10) _warnings.Add($"Bỏ qua cấu kiện #{id} ({type}) ở dòng {line}: GlobalId '{guid}' không hợp lệ.");
            return;
        }
        _elements[id] = new ElemRaw
        {
            Type = type, Guid = guid!, Name = Intern(Cut(S(a, 2), 255)), ObjectType = Intern(Cut(S(a, 4), 255)), Tag = Intern(Cut(S(a, 7), 100)),
            Order = _order++,
        };
    }

    private static string? Cut(string? s, int n) => s is null ? null : s.Length <= n ? s : s[..n];

    private static UnitRaw SiUnit(string unitType, string? prefix, string name)
    {
        var p = prefix switch
        {
            "EXA" => 1e18, "PETA" => 1e15, "TERA" => 1e12, "GIGA" => 1e9, "MEGA" => 1e6, "KILO" => 1e3, "HECTO" => 1e2, "DECA" => 1e1,
            "DECI" => 1e-1, "CENTI" => 1e-2, "MILLI" => 1e-3, "MICRO" => 1e-6, "NANO" => 1e-9, _ => 1.0,
        };
        var scale = name switch
        {
            "SQUARE_METRE" => p * p,
            "CUBIC_METRE" => p * p * p,
            "GRAM" => p / 1000.0, // to kg
            _ => p,
        };
        return new UnitRaw(unitType, scale, true);
    }

    private static string Num(double d) => d.ToString("0.############", CultureInfo.InvariantCulture);

    /// <summary>Typed property value → (text, numeric value, measure kind).</summary>
    private static (string? Text, double? Number, byte Kind) PropertyValue(object? v)
    {
        switch (v)
        {
            case null: return (null, null, KText);
            case Typed t:
            {
                var kind = t.Type switch
                {
                    "IFCLENGTHMEASURE" or "IFCPOSITIVELENGTHMEASURE" or "IFCNONNEGATIVELENGTHMEASURE" => KLength,
                    "IFCAREAMEASURE" => KArea,
                    "IFCVOLUMEMEASURE" => KVolume,
                    "IFCMASSMEASURE" => KWeight,
                    "IFCCOUNTMEASURE" => KCount,
                    _ => KText,
                };
                var (text, num, _) = PropertyValue(t.Value);
                return (text, num, kind);
            }
            case string s: return (Cut(s, 1000), null, KText);
            case double d: return (Num(d), d, KText);
            case Enum e: return (e.Value switch { "T" => "TRUE", "F" => "FALSE", "U" => "UNKNOWN", _ => e.Value }, null, KText);
            case List<object?> l: return (Cut(string.Join(", ", l.Select(x => PropertyValue(x).Text).Where(x => x is not null)), 1000), null, KText);
            default: return (null, null, KText);
        }
    }

    // ================================================================ assembly
    private double Scale(string unitType, int explicitUnit)
    {
        if (explicitUnit > 0 && _units.TryGetValue(explicitUnit, out var u)) return u.Scale;
        foreach (var r in _unitAssignment)
            if (_units.TryGetValue(r, out var x) && x.UnitType == unitType) return x.Scale;
        return 1;
    }

    private string? MaterialName(int id, int depth = 0)
    {
        if (id <= 0 || depth > 6 || !_materials.TryGetValue(id, out var m)) return null;
        if (m.Type == "IFCMATERIAL") return Str(m.Name);
        var names = m.Refs.Select(r => MaterialName(r, depth + 1)).Where(n => !string.IsNullOrWhiteSpace(n)).Distinct().ToList();
        if (names.Count == 0) return Str(m.Name);
        return string.Join(" / ", names);
    }

    private int? StoreyOf(int element)
    {
        var current = element;
        for (var depth = 0; depth < 32; depth++)
        {
            if (_containedIn.TryGetValue(current, out var s))
            {
                // contained in a storey, or in a space/zone that is itself part of a storey
                for (var up = 0; up < 32 && s > 0; up++)
                {
                    if (_spatial.TryGetValue(s, out var sp) && sp.Type == "IFCBUILDINGSTOREY") return s;
                    if (!_aggregateParent.TryGetValue(s, out s)) break;
                }
                return null;
            }
            if (!_aggregateParent.TryGetValue(current, out var parent)) return null;
            if (_spatial.TryGetValue(parent, out var ps) && ps.Type == "IFCBUILDINGSTOREY") return parent;
            current = parent;
        }
        return null;
    }

    private readonly record struct Prop(string Set, string Name, string? Value, double? Number, byte Kind, char Source, int Unit);

    /// <summary>Properties of one element: instance property sets and quantities, then type property sets not already present by name.</summary>
    private IEnumerable<Prop> PropsOf(int element, int[] psetIds)
    {
        var seenSets = new HashSet<int>();
        foreach (var psetId in psetIds)
        {
            if (!_psets.TryGetValue(psetId, out var ps)) continue;
            seenSets.Add(ps.Name);
            foreach (var pid in ps.Items)
                if (_props.TryGetValue(pid, out var p))
                    yield return new Prop(_pool[ps.Name], _pool[p.Name], Str(p.Value), p.Number, p.Kind, ps.IsQuantity ? 'Q' : 'P', p.Unit);
        }
        if (_elementType.TryGetValue(element, out var t) && _types.TryGetValue(t, out var type))
            foreach (var psetId in type.Psets)
            {
                if (!_psets.TryGetValue(psetId, out var ps) || seenSets.Contains(ps.Name)) continue;
                foreach (var pid in ps.Items)
                    if (_props.TryGetValue(pid, out var p))
                        yield return new Prop(_pool[ps.Name], _pool[p.Name], Str(p.Value), p.Number, p.Kind, ps.IsQuantity ? 'Q' : 'T', p.Unit);
            }
    }

    private static readonly string[] VolumeNames = ["NetVolume", "GrossVolume", "Volume"];
    private static readonly string[] AreaNames = ["NetArea", "NetSideArea", "GrossArea", "GrossSideArea", "NetFootprintArea", "GrossFootprintArea", "Area"];
    private static readonly string[] WeightNames = ["NetWeight", "GrossWeight", "Weight", "Mass"];

    private static Prop? Pick(List<Prop> props, byte kind, string[] preferred, Func<string, bool>? fallbackName = null)
    {
        foreach (var name in preferred)
            foreach (var p in props)
                if (p.Kind == kind && p.Number is not null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
        foreach (var p in props)
            if (p.Kind == kind && p.Number is not null && (fallbackName is null || fallbackName(p.Name))) return p;
        return null;
    }

    private static string UnitTypeOf(byte kind) => kind switch
    {
        KLength => "LENGTHUNIT", KArea => "AREAUNIT", KVolume => "VOLUMEUNIT", KWeight => "MASSUNIT", _ => "",
    };

    private static decimal? Dec(double? v)
    {
        if (v is null || double.IsNaN(v.Value) || double.IsInfinity(v.Value)) return null;
        var r = Math.Round(v.Value, 6);
        return Math.Abs(r) >= 1e13 ? null : (decimal)r;
    }

    private IfcReadResult Build(string schema, CancellationToken ct)
    {
        // pairs element → property definition, grouped by element
        var pairs = _elementPsets.ToArray();
        _elementPsets.Clear();
        Array.Sort(pairs);
        var psetIndex = new Dictionary<int, (int Start, int Count)>();
        for (var i = 0; i < pairs.Length;)
        {
            var e = (int)(pairs[i] >> 32);
            var j = i;
            while (j < pairs.Length && (int)(pairs[j] >> 32) == e) j++;
            psetIndex[e] = (i, j - i);
            i = j;
        }
        int[] PsetsOf(int e)
        {
            if (!psetIndex.TryGetValue(e, out var r)) return [];
            var a = new int[r.Count];
            for (var k = 0; k < r.Count; k++) a[k] = (int)(pairs[r.Start + k] & 0xFFFFFFFF);
            return a;
        }

        var lengthScale = Scale("LENGTHUNIT", 0);
        var lengthUnit = Math.Abs(lengthScale - 1) < 1e-12 ? "m" : Math.Abs(lengthScale - 0.001) < 1e-12 ? "mm" : Math.Abs(lengthScale - 0.01) < 1e-12 ? "cm"
            : Math.Abs(lengthScale - 0.3048) < 1e-9 ? "ft" : lengthScale.ToString(CultureInfo.InvariantCulture) + " m";

        // storeys in elevation order
        var storeys = _spatial.Where(kv => kv.Value.Type == "IFCBUILDINGSTOREY")
            .OrderBy(kv => kv.Value.Elevation ?? decimal.MaxValue).ThenBy(kv => kv.Value.Order)
            .Select((kv, i) => new IfcStoreyRow(kv.Key, kv.Value.Guid, Str(kv.Value.Name),
                kv.Value.Elevation is { } el ? Dec((double)el * lengthScale) : null, i + 1))
            .ToList();
        var storeyGuid = storeys.ToDictionary(s => s.ExpressId, s => s.GlobalId);

        var seenGuids = new HashSet<string>(StringComparer.Ordinal);
        var elements = new List<IfcElementRow>(_elements.Count);
        var props = new List<Prop>();
        var sb = new StringBuilder();
        long propRows = 0;
        var n = 0;
        foreach (var (id, e) in _elements.OrderBy(kv => kv.Value.Order))
        {
            if ((++n & 0x3FFF) == 0) ct.ThrowIfCancellationRequested();
            if (!seenGuids.Add(e.Guid))
            {
                _dupGuid++;
                if (_dupGuid <= 10) _warnings.Add($"GlobalId {e.Guid} xuất hiện nhiều lần – chỉ giữ cấu kiện đầu tiên, bỏ qua #{id}.");
                continue;
            }
            props.Clear();
            props.AddRange(PropsOf(id, PsetsOf(id)));
            propRows += props.Count;
            // quantities: base quantities first; measures written as properties (common in Revit exports) as fallback
            var q = props.Where(p => p.Source == 'Q').ToList();
            double? Qty(byte kind, string[] names, Func<string, bool>? fb)
            {
                var p = Pick(q, kind, names, fb) ?? Pick(props, kind, names, fb);
                if (p is not { Number: { } v }) return null;
                var unitType = UnitTypeOf(kind);
                return unitType.Length == 0 ? v : v * Scale(unitType, p.Value.Unit);
            }
            var volume = Qty(KVolume, VolumeNames, null);
            var area = Qty(KArea, AreaNames, null);
            var length = Qty(KLength, ["Length", "NetLength", "GrossLength"], name => name.Contains("Length", StringComparison.OrdinalIgnoreCase));
            var weight = Qty(KWeight, WeightNames, null);
            var count = Qty(KCount, ["Count"], null);
            var storey = StoreyOf(id);
            string? typeName = _elementType.TryGetValue(id, out var t) && _types.TryGetValue(t, out var tr) ? Cut(Str(tr.Name), 255) : null;
            var material = Cut(MaterialName(_elementMaterial.TryGetValue(id, out var m) ? m : 0), 255);
            if (material is null && _elementType.TryGetValue(id, out var t2)) material = Cut(MaterialName(_elementMaterial.TryGetValue(t2, out var m2) ? m2 : 0), 255);

            // signature: what a person would call "the element changed" (attributes, location, type, material, quantities, properties)
            sb.Clear();
            sb.Append(e.Type).Append('|').Append(Str(e.Name)).Append('|').Append(Str(e.ObjectType)).Append('|').Append(Str(e.Tag)).Append('|')
              .Append(storey is { } st && storeyGuid.TryGetValue(st, out var sg) ? sg : "").Append('|').Append(typeName).Append('|').Append(material).Append('|');
            foreach (var p in props.OrderBy(p => p.Set, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Value, StringComparer.Ordinal))
                sb.Append(p.Set).Append('.').Append(p.Name).Append('=').Append(p.Value).Append(';');
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString()))[..16];

            elements.Add(new IfcElementRow(id, e.Guid, e.Type, Str(e.Name), Str(e.ObjectType), Str(e.Tag), storey, typeName, material,
                Dec(length), Dec(area), Dec(volume), Dec(weight), Dec(count), hash));
        }

        if (_badGuid > 10) _warnings.Add($"Tổng cộng {_badGuid} cấu kiện bị bỏ qua vì GlobalId không hợp lệ.");
        if (_dupGuid > 10) _warnings.Add($"Tổng cộng {_dupGuid} cấu kiện bị bỏ qua vì GlobalId trùng.");
        if (elements.Count == 0) _warnings.Add("Tệp không có cấu kiện xây dựng nào (chỉ có hình học/chú thích hoặc tệp rỗng).");
        if (storeys.Count == 0 && elements.Count > 0) _warnings.Add("Mô hình không có tầng (IfcBuildingStorey) – không lọc được theo tầng.");
        if (_unitAssignment.Any(r => _units.TryGetValue(r, out var u) && !u.Known))
            _warnings.Add("Mô hình dùng đơn vị quy đổi không nhận diện được – khối lượng của đơn vị đó được giữ nguyên số trong tệp.");
        var max = _options.MaxPropertyRows;
        if (propRows > max)
            _warnings.Add($"Mô hình có {propRows:N0} dòng thuộc tính; chỉ lưu {max:N0} dòng đầu để tìm kiếm. Trình xem vẫn đọc đầy đủ thuộc tính trực tiếp từ tệp IFC.");

        var order = elements.Select(x => x.ExpressId).ToArray();
        IEnumerable<IfcPropertyRow> Source()
        {
            long emitted = 0;
            foreach (var id in order)
                foreach (var p in PropsOf(id, PsetsOf(id)))
                {
                    if (emitted++ >= max) yield break;
                    var unitType = UnitTypeOf(p.Kind);
                    var scale = unitType.Length == 0 ? 1 : Scale(unitType, p.Unit);
                    yield return new IfcPropertyRow(id, Cut(p.Set, 255)!, Cut(p.Name, 255)!, p.Value,
                        p.Number is { } num && p.Kind != KText ? Dec(num * scale) : p.Number is { } plain ? Dec(plain) : null, p.Source);
                }
        }

        return new IfcReadResult
        {
            Schema = schema, Storeys = storeys, Elements = elements, EntityCount = _entities, Warnings = _warnings.ToList(), LengthUnit = lengthUnit,
            PropertyRowsAvailable = propRows, PropertySource = Source,
        };
    }
}
