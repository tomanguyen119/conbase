using System.Security.Cryptography;
using Conbase.Api.Infrastructure;
using Conbase.Application.Documents;
using Conbase.Application.Security;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Conbase.Tests.Unit;

/// <summary>
/// Streaming of stored files through the export helper (docs/26 §7): byte-identical output, SHA-256 of exactly what was written, one byte range,
/// 416 outside the file, client abort / storage failure reported honestly to the audit hook, and no whole-file buffer (memory sanity check).
/// </summary>
public class ExportStreamingTests(Xunit.Abstractions.ITestOutputHelper output)
{
    private sealed class Probe : ControllerBase;

    private static byte[] Data(int n) => Enumerable.Range(0, n).Select(i => (byte)(i * 7 + 3)).ToArray();
    private static string Sha(ReadOnlySpan<byte> b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static ExportFile Streamed(Stream s, string name = "Model.ifc") =>
        new([], "application/octet-stream", name) { Source = new ExportFileSource(s.Length, _ => Task.FromResult(s)) };

    private static (ExportActionResult Result, List<ExportDeliveryOutcome> Outcomes) Send(ExportFile file, bool range = true)
    {
        var outcomes = new List<ExportDeliveryOutcome>();
        var result = new ExportResult(file, null, "CONFIDENTIAL", false, ["ghi chú"])
        {
            Delivery = new ExportDelivery(o => { outcomes.Add(o); return Task.FromResult<long?>(42); }),
        };
        return (new Probe().SendExport(result, range), outcomes);
    }

    private static DefaultHttpContext Http(Stream body, string? rangeHeader = null, string? ifRange = null)
    {
        var http = new DefaultHttpContext { RequestServices = new ServiceCollection().BuildServiceProvider() };
        http.Request.Method = "GET";
        http.Response.Body = body;
        if (rangeHeader is not null) http.Request.Headers.Range = rangeHeader;
        if (ifRange is not null) http.Request.Headers.IfRange = ifRange;
        return http;
    }

    private static Task Run(ExportActionResult r, HttpContext http) => r.ExecuteResultAsync(new ActionContext(http, new RouteData(), new ActionDescriptor()));

    [Fact]
    public async Task A_streamed_file_is_sent_byte_identical_with_the_export_headers_and_its_hash_reported()
    {
        var data = Data(300_000);
        var (r, outcomes) = Send(Streamed(new MemoryStream(data), "Mô hình kết cấu.ifc"));
        var body = new MemoryStream();
        var http = Http(body);
        await Run(r, http);

        Assert.Equal(data, body.ToArray());
        Assert.Equal(200, http.Response.StatusCode);
        Assert.Equal(data.Length, http.Response.ContentLength);
        var h = http.Response.Headers;
        Assert.Equal("private, no-store", h.CacheControl.ToString());
        Assert.Equal("nosniff", h["X-Content-Type-Options"].ToString());
        Assert.Equal("", h[ExportResults.AuditIdHeader].ToString()); // written after the last byte
        Assert.Equal(http.TraceIdentifier, h[ExportResults.AuditRefHeader].ToString());
        Assert.Equal("stream", h[ExportResults.DeliveryHeader].ToString());
        Assert.Equal("bytes", h.AcceptRanges.ToString());
        Assert.StartsWith("attachment;", h.ContentDisposition.ToString());
        Assert.Contains("filename*=UTF-8''M%C3%B4", h.ContentDisposition.ToString());

        var o = Assert.Single(outcomes);
        Assert.Equal((ExportDeliveryStatus.Completed, (long)data.Length, Sha(data), (long)data.Length, false), (o.Status, o.BytesSent, o.Sha256, o.TotalLength, o.IsPartial));
    }

    [Theory]
    [InlineData("bytes=10-19", 10, 19)]
    [InlineData("bytes=-5", 995, 999)]
    [InlineData("bytes=990-", 990, 999)]
    [InlineData("bytes=995-5000", 995, 999)]
    public async Task One_byte_range_is_served_as_206_and_only_its_bytes_are_hashed(string header, int from, int to)
    {
        var data = Data(1000);
        var (r, outcomes) = Send(Streamed(new MemoryStream(data)));
        var body = new MemoryStream();
        var http = Http(body, header);
        await Run(r, http);

        var slice = data[from..(to + 1)];
        Assert.Equal(206, http.Response.StatusCode);
        Assert.Equal($"bytes {from}-{to}/1000", http.Response.Headers.ContentRange.ToString());
        Assert.Equal(slice, body.ToArray());
        var o = Assert.Single(outcomes);
        Assert.Equal((ExportDeliveryStatus.Completed, (long)slice.Length, Sha(slice), (long?)from, (long?)to), (o.Status, o.BytesSent, o.Sha256, o.RangeFrom, o.RangeTo));
    }

    [Theory]
    [InlineData("bytes=1000-")]
    [InlineData("bytes=-0")]
    public async Task A_range_outside_the_file_is_416_and_sends_nothing(string header)
    {
        var (r, outcomes) = Send(Streamed(new MemoryStream(Data(1000))));
        var body = new MemoryStream();
        var http = Http(body, header);
        await Run(r, http);
        Assert.Equal(416, http.Response.StatusCode);
        Assert.Equal("bytes */1000", http.Response.Headers.ContentRange.ToString());
        Assert.Equal(0, body.Length);
        Assert.Equal((ExportDeliveryStatus.RangeNotSatisfiable, 0L, (string?)null), (outcomes[0].Status, outcomes[0].BytesSent, outcomes[0].Sha256));
    }

    [Theory]
    [InlineData("bytes=0-1,5-6", null, true)]   // several ranges: whole file (as ASP.NET's file results)
    [InlineData("items=0-1", null, true)]       // unknown unit
    [InlineData("bytes=0-1", "\"x\"", true)]    // If-Range without validators on the export
    [InlineData("bytes=0-1", null, false)]      // range processing off for this endpoint
    public async Task Other_range_forms_get_the_whole_file(string header, string? ifRange, bool rangeOn)
    {
        var data = Data(500);
        var (r, outcomes) = Send(Streamed(new MemoryStream(data)), rangeOn);
        var body = new MemoryStream();
        var http = Http(body, header, ifRange);
        await Run(r, http);
        Assert.Equal(200, http.Response.StatusCode);
        Assert.Equal(data, body.ToArray());
        Assert.False(outcomes[0].IsPartial);
        Assert.Equal(rangeOn ? "bytes" : "", http.Response.Headers.AcceptRanges.ToString());
    }

    /// <summary>Response body that accepts <paramref name="limit"/> bytes, then fails like a disconnected client.</summary>
    private sealed class DisconnectingBody(int limit) : MemoryStream
    {
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default)
        {
            if (Length + buffer.Length > limit) throw new OperationCanceledException("client gone");
            return base.WriteAsync(buffer, ct);
        }
    }

    [Fact]
    public async Task A_client_abort_is_reported_as_aborted_with_the_bytes_really_sent_and_no_hash()
    {
        var (r, outcomes) = Send(Streamed(new MemoryStream(Data(1_000_000))));
        var http = Http(new DisconnectingBody(200_000));
        await Run(r, http); // no exception to the server pipeline (the client is gone)
        var o = Assert.Single(outcomes);
        Assert.Equal(ExportDeliveryStatus.Aborted, o.Status);
        Assert.Null(o.Sha256);
        Assert.Equal(0, o.BytesSent % 81920); // whole buffers only, never more than was written
        Assert.True(o.BytesSent is > 0 and <= 200_000, $"sent {o.BytesSent}");
    }

    private sealed class BrokenStorage(long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new IOException("disk error");
        public override long Seek(long offset, SeekOrigin origin) => Position = offset;
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task A_storage_failure_is_reported_as_failed_and_rethrown()
    {
        var (r, outcomes) = Send(Streamed(new BrokenStorage(5000)));
        await Assert.ThrowsAsync<IOException>(() => Run(r, Http(new MemoryStream())));
        Assert.Equal((ExportDeliveryStatus.Failed, 0L, "IOException"), (outcomes[0].Status, outcomes[0].BytesSent, outcomes[0].Error));
    }

    [Fact]
    public async Task The_audit_hook_runs_once_only()
    {
        var calls = 0;
        var d = new ExportDelivery(_ => { calls++; return Task.FromResult<long?>(1); });
        Assert.Equal(1, await d.CompleteAsync(new ExportDeliveryOutcome(ExportDeliveryStatus.Completed, 1, "x", 1)));
        Assert.Null(await d.CompleteAsync(new ExportDeliveryOutcome(ExportDeliveryStatus.Aborted, 0, null, 1)));
        Assert.Equal(1, calls);
        Assert.True(d.IsCompleted);
    }

    [Fact]
    public async Task Stored_files_are_described_without_being_read_and_loaded_only_on_request()
    {
        var data = Data(4096);
        var s = new MemoryStream(data);
        s.Position = 100;
        var f = await ExportFiles.StoredAsync(new FileDownload(s, "a.pdf", "application/pdf"));
        Assert.True(f.IsStreamed);
        Assert.Empty(f.Content);
        Assert.Equal((4096L, 100L), (f.Length, s.Position)); // nothing read yet
        var loaded = await ExportFiles.MaterializeAsync(f);
        Assert.False(loaded.IsStreamed);
        Assert.Equal(data, loaded.Content);
        await Assert.ThrowsAsync<InvalidOperationException>(() => f.Source!.OpenAsync(default)); // a stored stream is opened once

        // a stream that cannot seek has no known length: read into memory as before
        var plain = await ExportFiles.StoredAsync(new FileDownload(new NonSeekable(data), "b.bin", "application/octet-stream"));
        Assert.False(plain.IsStreamed);
        Assert.Equal(data, plain.Content);
    }

    private sealed class NonSeekable(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;
    }

    [Fact]
    public void The_ifc_manifest_of_a_streamed_model_matches_the_in_memory_one()
    {
        var ifc = "ISO-10303-21;\nHEADER;\nENDSEC;"u8.ToArray();
        var d = new WatermarkDecision(true, "MẬT – Nguyễn An", null, null, WatermarkStyle.Default, 1, 3, 2, [])
        {
            Classification = DocumentClassifications.Confidential, ExportedBy = "Nguyễn An", ExportedAt = new DateTime(2026, 12, 18, 3, 0, 0, DateTimeKind.Utc),
        };
        var applied = new Conbase.Infrastructure.Watermarks.WatermarkApplier().Apply(new ExportFile(ifc, "application/octet-stream", "M.ifc"), ExportFormats.Ifc, d);
        var inMemory = Assert.Single(applied.File.Sidecars!);
        var streamed = IfcManifest.Build("M.ifc", Sha(ifc), ifc.Length, d);
        Assert.Equal(inMemory.Content, streamed.Content);
        Assert.Equal(inMemory.FileName, streamed.FileName);
        Assert.Equal([IfcManifest.AppliedNote], applied.Notes);
    }

    /// <summary>Generates <paramref name="length"/> deterministic bytes without holding them; every call completes synchronously.</summary>
    private sealed class GeneratedFile(long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get; set; }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var n = (int)Math.Min(buffer.Length, length - Position);
            for (var i = 0; i < n; i++) buffer[i] = (byte)((Position + i) * 31);
            Position += n;
            return n;
        }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) => new(Read(buffer.Span));
        public override long Seek(long offset, SeekOrigin origin) => Position = offset;
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    /// <summary>Counts and hashes what the response receives, keeps nothing.</summary>
    private sealed class CountingBody : Stream
    {
        public readonly IncrementalHash Hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        public long Count;
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => Count;
        public override long Position { get => Count; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override void Write(ReadOnlySpan<byte> buffer) { Hash.AppendData(buffer); Count += buffer.Length; }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken ct = default) { Write(buffer.Span); return default; }
    }

    [Fact]
    public void A_200_MB_file_is_streamed_without_a_whole_file_allocation()
    {
        const long size = 200L * 1024 * 1024;
        var body = new CountingBody();
        var (r, outcomes) = Send(Streamed(new GeneratedFile(size)));
        var http = Http(body);
        var before = GC.GetAllocatedBytesForCurrentThread();
        var task = Run(r, http);
        var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        // every await completed synchronously, so the whole copy ran on this thread and the per-thread counter saw all of it
        Assert.True(task.IsCompletedSuccessfully, "the copy must complete synchronously for the measurement to be meaningful");
        Assert.Equal(size, body.Count);
        var o = Assert.Single(outcomes);
        Assert.Equal((ExportDeliveryStatus.Completed, size), (o.Status, o.BytesSent));
        Assert.Equal(Convert.ToHexString(body.Hash.GetHashAndReset()).ToLowerInvariant(), o.Sha256);
        output.WriteLine($"allocated {allocated:N0} bytes on the copying thread while streaming {size:N0} bytes");
        Assert.True(allocated < 4L * 1024 * 1024, $"allocated {allocated:N0} bytes while streaming {size:N0} bytes");
    }
}
