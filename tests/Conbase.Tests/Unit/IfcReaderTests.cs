using System.Diagnostics;
using System.Text;
using Conbase.Application.Bim;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// S5 – the streaming IFC reader on real hand-built IFC4 fixtures (tests/fixtures/bim), broken files ("File BIM lỗi"), string decoding, IFC2x3, and a
/// generated model with one million elements ("IFC có hàng triệu cấu kiện") read as a stream without holding the file in memory.
/// </summary>
public class IfcReaderTests
{
    internal static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", "bim", name);

    private static IfcReadResult ReadText(string text, IfcReadOptions? o = null) =>
        IfcStepReader.Read(new MemoryStream(Encoding.UTF8.GetBytes(text)), o);

    private const string Head = "ISO-10303-21;\nHEADER;\nFILE_DESCRIPTION((''),'2;1');\nFILE_NAME('x','2026-01-01T00:00:00',(''),(''),'','','');\nFILE_SCHEMA(('IFC2X3'));\nENDSEC;\nDATA;\n";
    private const string Tail = "ENDSEC;\nEND-ISO-10303-21;\n";

    [Fact]
    public void Reads_the_fixture_elements_storeys_properties_quantities_and_materials()
    {
        using var fs = File.OpenRead(Fixture("building-v1.ifc"));
        var r = IfcStepReader.Read(fs);
        Assert.Equal(IfcSchemas.Ifc4, r.Schema);
        Assert.Equal(14, r.Elements.Count);
        Assert.Equal(["Tầng 1", "Tầng 2"], r.Storeys.Select(s => s.Name));
        Assert.Equal(3.2m, r.Storeys[1].Elevation); // 3200 mm → metres
        Assert.Equal("mm", r.LengthUnit);
        Assert.Empty(r.Warnings);

        var wall = r.Elements.Single(e => e.Tag == "W11");
        Assert.Equal("IFCWALL", wall.IfcType);
        Assert.Equal("Tường T1-1", wall.Name); // \X2\ decoding
        Assert.Equal("Basic Wall:200mm", wall.ObjectType);
        Assert.Equal("Bê tông B25", wall.Material);
        Assert.Equal(r.Storeys[0].ExpressId, wall.StoreyExpressId);
        Assert.Equal(10m, wall.Length); // 10000 mm → 10 m
        Assert.Equal(6m, wall.Volume);
        Assert.Equal(30m, wall.Area);
        Assert.True(IfcStepReader.IsValidGlobalId(wall.GlobalId));

        var props = r.Properties().Where(p => p.ElementExpressId == wall.ExpressId).ToList();
        Assert.Contains(props, p => p is { SetName: "Pset_WallCommon", Name: "FireRating", Value: "REI 120", Kind: 'P' });
        Assert.Contains(props, p => p is { SetName: "Pset_WallCommon", Name: "IsExternal", Value: "TRUE" });
        Assert.Contains(props, p => p is { SetName: "Qto_WallBaseQuantities", Name: "Length", Number: 10m, Kind: 'Q' });

        var cols = r.Elements.Where(e => e.IfcType == "IFCCOLUMN").ToList();
        Assert.Equal(4, cols.Count);
        Assert.All(cols, c => Assert.Equal(0.48m, c.Volume));
        // a pset shared by several elements is attached to each of them
        Assert.Equal(4, r.Properties().Count(p => p.SetName == "Pset_ColumnCommon"));
    }

    [Fact]
    public void Version_two_differs_exactly_where_the_model_changed()
    {
        IfcReadResult Load(string f) { using var s = File.OpenRead(Fixture(f)); return IfcStepReader.Read(s); }
        var v1 = Load("building-v1.ifc").Elements.ToDictionary(e => e.GlobalId);
        var v2 = Load("building-v2.ifc").Elements.ToDictionary(e => e.GlobalId);
        var removed = v1.Keys.Except(v2.Keys).ToList();
        var added = v2.Keys.Except(v1.Keys).ToList();
        var changed = v1.Keys.Intersect(v2.Keys).Where(g => !v1[g].Signature.SequenceEqual(v2[g].Signature)).ToList();
        Assert.Equal("C4", Assert.Single(removed.Select(g => v1[g].Tag)));
        Assert.Equal("B21", Assert.Single(added.Select(g => v2[g].Tag)));
        Assert.Equal("W11", Assert.Single(changed.Select(g => v1[g].Tag))); // FireRating REI 120 → REI 90
        Assert.Equal("Thép CB400", v2[added[0]].Material);
        Assert.Equal(600m, v2[added[0]].Weight);
    }

    [Theory]
    [InlineData("This is a PDF, not IFC", "Không phải tệp IFC")]
    [InlineData("ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('IFC2X3'));\nENDSEC;\nDATA;\n#1=IFCWALL('0aaaaaaaaaaaaaaaaaaaaa',$,'W',$,$,$,$,$);\n", "ENDSEC")]
    [InlineData("ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('IFC2X3'));\nENDSEC;\nDATA;\n#1=IFCWALL('0aaaaaaaaa", "Chuỗi ký tự không được đóng")]
    [InlineData("ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('CIS2'));\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;", "không được hỗ trợ")]
    [InlineData("ISO-10303-21;\nHEADER;\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;", "FILE_SCHEMA")]
    [InlineData("ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('IFC4'));\nENDSEC;\nDATA;\n#1=IFCWALL('0aaaaaaaaaaaaaaaaaaaaa',$,'W',$,$,$,$,$);\n#1=IFCSLAB('0aaaaaaaaaaaaaaaaaaaab',$,'S',$,$,$,$,$);\nENDSEC;\nEND-ISO-10303-21;", "bị trùng")]
    [InlineData("ISO-10303-21;\nHEADER;\nFILE_SCHEMA(('IFC4'));\nENDSEC;\nDATA;\nENDSEC;\n", "END-ISO-10303-21")]
    public void Broken_files_are_rejected_with_a_reason(string text, string expected)
    {
        var ex = Assert.Throws<IfcFormatException>(() => ReadText(text));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public void A_few_malformed_records_are_skipped_with_warnings_but_too_many_reject_the_file()
    {
        var body = "#1=IFCWALL('0aaaaaaaaaaaaaaaaaaaaa',$,'W1',$,$,$,$,'T1');\n#2=IFCWALL('0aaaaaaaaaaaaaaaaaaaab',$,'W2',$,$,$,$,'T2',,);\n"
                   + "garbage line;\n#3=IFCSLAB('not-a-guid',$,'S',$,$,$,$,$);\n#4=IFCWALL('0aaaaaaaaaaaaaaaaaaaaa',$,'dup',$,$,$,$,$);\n";
        var r = ReadText(Head + body + Tail);
        Assert.Equal(IfcSchemas.Ifc2x3, r.Schema);
        Assert.Equal("W1", Assert.Single(r.Elements).Name);
        Assert.Contains(r.Warnings, w => w.Contains("dòng"));
        Assert.Contains(r.Warnings, w => w.Contains("GlobalId 'not-a-guid'"));
        Assert.Contains(r.Warnings, w => w.Contains("xuất hiện nhiều lần"));

        var many = string.Concat(Enumerable.Range(0, 20).Select(i => $"#{i + 10}=IFCWALL(;\n"));
        var ex = Assert.Throws<IfcFormatException>(() => ReadText(Head + many + Tail, new IfcReadOptions { MaxMalformedRecords = 5 }));
        Assert.Contains("quá nhiều bản ghi lỗi", ex.Message);
    }

    [Fact]
    public void Strings_comments_and_escapes_are_decoded()
    {
        Assert.Equal("Bê tông", IfcStepReader.DecodeString("B\\X2\\00EA\\X0\\ t\\X2\\00F4\\X0\\ng"));
        Assert.Equal("é", IfcStepReader.DecodeString("\\X\\E9"));
        Assert.Equal("a\\b", IfcStepReader.DecodeString("a\\\\b"));
        Assert.Equal("😀", IfcStepReader.DecodeString("\\X4\\0001F600\\X0\\"));
        var body = "/* comment; with ' quote */\n#1=IFCWALL('0aaaaaaaaaaaaaaaaaaaaa',$,'It''s; a wall',$,$,$,$,\n'T1');\n";
        var r = ReadText(Head + body + Tail);
        Assert.Equal("It's; a wall", Assert.Single(r.Elements).Name);
        Assert.Equal("T1", r.Elements[0].Tag);
    }

    [Fact]
    public void Property_rows_are_capped_and_reported()
    {
        using var fs = File.OpenRead(Fixture("building-v1.ifc"));
        var r = IfcStepReader.Read(fs, new IfcReadOptions { MaxPropertyRows = 10 });
        Assert.Equal(10, r.Properties().Count());
        Assert.True(r.PropertyRowsAvailable > 10);
        Assert.Contains(r.Warnings, w => w.Contains("chỉ lưu 10"));
    }

    /// <summary>A text stream produced on the fly (never materialised): <paramref name="lines"/> is enumerated as the reader pulls bytes.</summary>
    internal sealed class GeneratedStream(IEnumerable<string> lines) : Stream
    {
        private readonly IEnumerator<string> _lines = lines.GetEnumerator();
        private byte[] _chunk = [];
        private int _pos;
        public long Produced { get; private set; }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var written = 0;
            while (written < count)
            {
                if (_pos >= _chunk.Length)
                {
                    if (!_lines.MoveNext()) break;
                    _chunk = Encoding.ASCII.GetBytes(_lines.Current + "\n");
                    _pos = 0;
                }
                var n = Math.Min(count - written, _chunk.Length - _pos);
                Buffer.BlockCopy(_chunk, _pos, buffer, offset + written, n);
                _pos += n;
                written += n;
            }
            Produced += written;
            return written;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => Produced; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private const string Alphabet = "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz_$";

    internal static string Guid22(long n)
    {
        var c = new char[22];
        c[0] = '1';
        for (var i = 21; i >= 1; i--) { c[i] = Alphabet[(int)(n % 64)]; n /= 64; }
        return new string(c);
    }

    /// <summary>
    /// A model with <paramref name="elements"/> elements on 10 storeys, each with geometry-like filler records (placements, points), a shared property set
    /// per 1 000 elements and its own quantity set.
    /// </summary>
    internal static IEnumerable<string> LargeModel(int elements)
    {
        yield return "ISO-10303-21;";
        yield return "HEADER;FILE_DESCRIPTION((''),'2;1');FILE_NAME('large.ifc','2026-01-01T00:00:00',(''),(''),'','','');FILE_SCHEMA(('IFC4'));ENDSEC;";
        yield return "DATA;";
        yield return "#1=IFCSIUNIT(*,.LENGTHUNIT.,.MILLI.,.METRE.);";
        yield return "#2=IFCSIUNIT(*,.VOLUMEUNIT.,$,.CUBIC_METRE.);";
        yield return "#3=IFCUNITASSIGNMENT((#1,#2));";
        const int storeys = 10;
        for (var s = 0; s < storeys; s++)
            yield return $"#{10 + s}=IFCBUILDINGSTOREY('{Guid22(10 + s)}',$,'Storey {s + 1}',$,$,$,$,$,.ELEMENT.,{s * 3000}.);";
        var id = 100;
        var perStorey = elements / storeys;
        var storeyMembers = new List<int>[storeys];
        for (var s = 0; s < storeys; s++) storeyMembers[s] = [];
        var group = new List<int>();
        for (var e = 0; e < elements; e++)
        {
            var point = id++;
            yield return $"#{point}=IFCCARTESIANPOINT(({e % 1000}.,{e / 1000}.,0.));";
            var placement = id++;
            yield return $"#{placement}=IFCLOCALPLACEMENT($,#{point});";
            var q = id++;
            yield return $"#{q}=IFCQUANTITYVOLUME('NetVolume',$,$,{(e % 7) + 1}.5,$);";
            var qs = id++;
            yield return $"#{qs}=IFCELEMENTQUANTITY('{Guid22(5_000_000L + e)}',$,'Qto',$,$,(#{q}));";
            var el = id++;
            var type = (e % 3) switch { 0 => "IFCWALL", 1 => "IFCSLAB", _ => "IFCCOLUMN" };
            yield return $"#{el}={type}('{Guid22(1_000_000L + e)}',$,'E{e}',$,$,#{placement},$,'T{e}',$);";
            yield return $"#{id++}=IFCRELDEFINESBYPROPERTIES('{Guid22(9_000_000L + e)}',$,$,$,(#{el}),#{qs});";
            storeyMembers[Math.Min(e / Math.Max(perStorey, 1), storeys - 1)].Add(el);
            group.Add(el);
            if (group.Count == 1000 || e == elements - 1)
            {
                var p = id++;
                yield return $"#{p}=IFCPROPERTYSINGLEVALUE('Batch',$,IFCLABEL('B{e / 1000}'),$);";
                var ps = id++;
                yield return $"#{ps}=IFCPROPERTYSET('{Guid22(20_000_000L + e)}',$,'Pset_Batch',$,(#{p}));";
                yield return $"#{id++}=IFCRELDEFINESBYPROPERTIES('{Guid22(30_000_000L + e)}',$,$,$,({string.Join(",", group.Select(g => "#" + g))}),#{ps});";
                group.Clear();
            }
        }
        for (var s = 0; s < storeys; s++)
            yield return $"#{id++}=IFCRELCONTAINEDINSPATIALSTRUCTURE('{Guid22(40_000_000L + s)}',$,$,$,({string.Join(",", storeyMembers[s].Select(g => "#" + g))}),#{10 + s});";
        yield return "ENDSEC;";
        yield return "END-ISO-10303-21;";
    }

    [Fact]
    public void One_million_elements_are_read_as_a_stream()
    {
        const int n = 1_000_000;
        var stream = new GeneratedStream(LargeModel(n));
        var sw = Stopwatch.StartNew();
        var r = IfcStepReader.Read(stream, new IfcReadOptions { MaxPropertyRows = 3_000_000 });
        sw.Stop();
        Assert.Equal(n, r.Elements.Count);
        Assert.Equal(10, r.Storeys.Count);
        Assert.True(r.EntityCount > 6L * n);
        Assert.True(stream.Produced > 300L * 1024 * 1024, $"generated {stream.Produced:N0} bytes"); // a file of several hundred MB
        Assert.All(r.Elements.Take(1000), e => Assert.NotNull(e.StoreyExpressId));
        Assert.Equal(2.5m, r.Elements[1].Volume);
        Assert.Equal(2L * n, r.PropertyRowsAvailable);
        // the property rows are produced lazily; counting them streams through all of them
        Assert.Equal(2L * n, r.Properties().LongCount());
        Assert.True(sw.Elapsed < TimeSpan.FromMinutes(3), $"read took {sw.Elapsed}");
    }
}
