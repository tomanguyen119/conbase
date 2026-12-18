using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Conbase.Application.Abstractions;
using Conbase.Application.Bim;
using Conbase.Application.Documents;
using Conbase.Application.Security;
using Conbase.Infrastructure.Jobs;
using Conbase.Shared;
using Conbase.Tests.Infrastructure;
using Dapper;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Conbase.Tests.Integration;

/// <summary>
/// Streaming of stored files through the Export Security Pipeline (docs/26 §7): an IFC model / document / attachment whose bytes nothing changes is sent
/// straight from storage (never loaded into memory), byte-identical, with range requests; the audit row is written after the last byte with the SHA-256
/// of what was sent (FAILED when the client went away); max file size is enforced on the known length before any byte is read; a file that would
/// need a watermark but exceeds the in-memory cap is refused with EXPORT_TOO_LARGE_FOR_WATERMARK; other tenants still get 404.
/// </summary>
[Collection("api")]
public class StreamedExportTests(ConbaseFactory f)
{
    private sealed record AuditRow(long Id, string Result, string? ReasonCode, string FileName, long? FileSize, string? FileSha256, bool Watermarked,
        string? Notes, string? CorrelationId, long? EntityId, string Module, string Purpose);

    private async Task<List<AuditRow>> AuditAsync(long tenantId, string module, long? entityId = null)
    {
        await using var db = f.OpenDb();
        return (await db.QueryAsync<AuditRow>("""
            SELECT Id, Result, ReasonCode, FileName, FileSize, FileSha256, Watermarked, Notes, CorrelationId, EntityId, Module, Purpose
            FROM sec.ExportAuditLog WHERE TenantId = @tenantId AND Module = @module AND (@entityId IS NULL OR EntityId = @entityId) ORDER BY Id
            """, new { tenantId, module, entityId })).ToList();
    }

    private static string Sha(byte[] b) => Convert.ToHexString(SHA256.HashData(b)).ToLowerInvariant();

    private static string Header(HttpResponseMessage r, string name) =>
        r.Headers.TryGetValues(name, out var v) ? string.Join(",", v) : r.Content.Headers.TryGetValues(name, out var c) ? string.Join(",", c) : "";

    private static async Task<long> TenantOfAsync(ConbaseFactory f, long modelId)
    {
        await using var db = f.OpenDb();
        return await db.ExecuteScalarAsync<long>("SELECT TenantId FROM bim.Model WHERE Id = @modelId", new { modelId });
    }

    [Fact]
    public async Task An_ifc_model_is_streamed_unchanged_hashed_audited_after_the_last_byte_and_range_requests_work()
    {
        var admin = await f.LoginAsync();
        var director = await Commercial.DirectorAsync(f, admin);
        var project = await Fin.ActiveProjectAsync(f, admin, director);
        var model = await admin.OkAsync(admin.PostAsync<BimModelDto>($"/api/projects/{project.Id}/bim/models",
            new { modelCode = TestData.Unique("M"), modelName = "Mô hình streaming", discipline = "STRUCTURE", description = (string?)null }));
        var ifc = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "fixtures", "bim", "building-v1.ifc"));
        var form = new MultipartFormDataContent();
        var part = new ByteArrayContent(ifc);
        part.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(part, "file", "building-v1.ifc");
        var version = await admin.OkAsync(admin.SendFormAsync<ModelVersionDto>($"/api/bim/models/{model.Id}/versions", form));
        await new BimProcessingWorker(f.Services.GetRequiredService<IServiceScopeFactory>(), new JobOptions(), new BimOptions(),
            NullLogger<BimProcessingWorker>.Instance).RunOnceAsync(CancellationToken.None);
        var tenantId = await TenantOfAsync(f, model.Id);
        var url = $"/api/bim/models/{model.Id}/versions/{version.Id}/file";

        // 1. whole file: byte-identical, sent from storage, audit row written after the last byte with the hash of what was sent
        using (var res = await admin.Http.GetAsync(url))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            var body = await res.Content.ReadAsByteArrayAsync();
            Assert.Equal(ifc, body);
            Assert.Equal(ifc.Length, res.Content.Headers.ContentLength);
            Assert.Equal("stream", Header(res, "X-Export-Delivery"));
            Assert.Equal("", Header(res, "X-Export-Audit-Id"));
            Assert.Equal("bytes", Header(res, "Accept-Ranges"));
            Assert.True(res.Headers.CacheControl!.NoStore && res.Headers.CacheControl.Private);
            var row = Assert.Single(await AuditAsync(tenantId, "BIM", version.Id));
            Assert.Equal(("SUCCESS", (long?)ifc.Length, Sha(ifc), "DOWNLOAD"), (row.Result, row.FileSize, row.FileSha256, row.Purpose));
            Assert.Equal(Header(res, "X-Export-Audit-Ref"), row.CorrelationId); // the response names the request its row is recorded under
        }
        var call = f.Exports.For("BIM", version.Id).Last();
        Assert.True(call.Streamed);
        Assert.Equal(ifc.Length, call.Bytes);

        // 2. the IFC viewer's range request: 206 with exactly those bytes; the row records the range and the hash of the part sent
        var get = new HttpRequestMessage(HttpMethod.Get, url);
        get.Headers.Range = new RangeHeaderValue(100, 1123);
        using (var res = await admin.Http.SendAsync(get))
        {
            Assert.Equal(HttpStatusCode.PartialContent, res.StatusCode);
            Assert.Equal($"bytes 100-1123/{ifc.Length}", res.Content.Headers.ContentRange!.ToString());
            Assert.Equal(ifc[100..1124], await res.Content.ReadAsByteArrayAsync());
        }
        var ranged = (await AuditAsync(tenantId, "BIM", version.Id))[^1];
        Assert.Equal(("SUCCESS", (long?)1024, Sha(ifc[100..1124])), (ranged.Result, ranged.FileSize, ranged.FileSha256));
        Assert.Contains($"byte 100–1123 / {ifc.Length}", ranged.Notes);

        // 3. a range outside the model: 416, nothing sent, recorded as FAILED
        var outside = new HttpRequestMessage(HttpMethod.Get, url);
        outside.Headers.Range = new RangeHeaderValue(ifc.Length + 10, null);
        using (var res = await admin.Http.SendAsync(outside))
            Assert.Equal(HttpStatusCode.RequestedRangeNotSatisfiable, res.StatusCode);
        var refused = (await AuditAsync(tenantId, "BIM", version.Id))[^1];
        Assert.Equal(("FAILED", "EXPORT_RANGE_NOT_SATISFIABLE", (long?)0, (string?)null), (refused.Result, refused.ReasonCode, refused.FileSize, refused.FileSha256));

        // 4. another tenant: 404 (the module's checks run first), never reaches the pipeline
        var (other, _, _) = await IdentityKit.NewTenantAsync(f);
        var before = f.Exports.For("BIM", version.Id).Count;
        using (var res = await other.Http.GetAsync(url))
        {
            Assert.Equal(HttpStatusCode.NotFound, res.StatusCode);
            Assert.StartsWith("application/json", res.Content.Headers.ContentType!.MediaType);
        }
        Assert.Equal(before, f.Exports.For("BIM", version.Id).Count);
        Assert.Equal(3, (await AuditAsync(tenantId, "BIM", version.Id)).Count);
    }

    private static MultipartFormDataContent Doc(byte[] bytes, string name)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(bytes);
        file.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        form.Add(file, "file", name);
        form.Add(new StringContent("Tài liệu " + name), "title");
        form.Add(new StringContent("CONTRACT"), "category");
        form.Add(new StringContent("INTERNAL"), "confidentiality");
        return form;
    }

    private static byte[] Pdf(int size)
    {
        var head = "%PDF-1.7\n1 0 obj<<>>endobj\n%"u8.ToArray();
        var tail = "\ntrailer<<>>\n%%EOF"u8.ToArray();
        return [.. head, .. Enumerable.Repeat((byte)'x', size - head.Length - tail.Length), .. tail];
    }

    [Fact]
    public async Task Document_downloads_stream_until_a_watermark_is_needed_and_size_limits_refuse_before_reading()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var big = Pdf(1_600_000);
        var small = Pdf(20_000);
        var bigDoc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Doc(big, "ban-ve-lon.pdf")));
        var smallDoc = await admin.OkAsync(admin.SendFormAsync<DocumentDetail>("/api/documents", Doc(small, "bien-ban.pdf")));

        // 1. no watermark decided: the 1.6 MB file is streamed byte-identical whatever the in-memory cap
        using (var res = await admin.Http.GetAsync($"/api/documents/{bigDoc.Id}/download"))
        {
            Assert.Equal(HttpStatusCode.OK, res.StatusCode);
            Assert.Equal(big, await res.Content.ReadAsByteArrayAsync());
            Assert.Equal("stream", Header(res, "X-Export-Delivery"));
        }
        var ok = Assert.Single(await AuditAsync(tenantId, "DOCUMENT", bigDoc.Id));
        Assert.Equal(("SUCCESS", (long?)big.Length, Sha(big)), (ok.Result, ok.FileSize, ok.FileSha256));

        // 2. max file size (policy) – checked on the stored length before the file is read
        await admin.OkAsync(admin.PostAsync<ExportPolicyDto>("/api/security/exports/policies",
            new { policyName = "Tài liệu tối đa 1 MB", policyAction = "MAX_FILE_SIZE", module = "DOCUMENT", limitValue = 1_000_000, isActive = true }));
        var tooLarge = await admin.GetAsync<object>($"/api/documents/{bigDoc.Id}/download");
        Assert.Equal(((HttpStatusCode)422, "EXPORT_TOO_LARGE"), (tooLarge.Status, tooLarge.Error!.Code));
        Assert.DoesNotContain("%PDF", tooLarge.Body);
        Assert.Equal(("DENIED", "EXPORT_TOO_LARGE"), ((await AuditAsync(tenantId, "DOCUMENT", bigDoc.Id))[^1].Result, (await AuditAsync(tenantId, "DOCUMENT", bigDoc.Id))[^1].ReasonCode));

        // 3. the tenant turns watermarks on: files are loaded into memory to be marked – up to the cap; above it a clear 422 instead of exhausting memory
        var view = await admin.OkAsync(admin.GetAsync<WatermarkSettingsView>("/api/security/watermark"));
        await admin.OkAsync(admin.PutAsync<WatermarkSettingsView>("/api/security/watermark", new
        {
            settings = new { copyrightText = "© Test", allowUserEmail = false, allowIpAddress = false, allowSessionId = false, uiScreens = new[] { "ALL" }, uiTemplateKey = (string?)null },
            templates = new[]
            {
                new
                {
                    templateKey = "STD", templateName = "Mẫu chuẩn", contentText = "NỘI BỘ – {USER_NAME}", headerText = (string?)null, footerText = "Không phát tán",
                    fontFamily = "Arial", fontSize = 26, colorHex = "#334155", opacity = 0.2, rotationDegrees = -35, position = "DIAGONAL_REPEAT", spacingX = 260,
                    spacingY = 180, logoAssetId = (long?)null, layer = "OVERLAY",
                },
            },
            rules = new[]
            {
                new
                {
                    sortOrder = 0, scopeType = "TENANT", scopeValue = (string?)null, format = (string?)null, purpose = (string?)null, enableWatermark = (bool?)true,
                    enableUi = (bool?)null, enableDocument = (bool?)null, enableExport = (bool?)true, enablePrint = (bool?)null, enableDynamic = (bool?)null,
                    enableInvisible = (bool?)null, enableConfidential = (bool?)null, enableAudit = (bool?)null, templateKey = "STD", note = (string?)null,
                },
            },
            changeNote = "Bật watermark (streaming test)", rowVersion = view.RowVersion,
        }));
        var options = f.Services.GetRequiredService<ExportSecurityOptions>();
        var cap = options.MaxInMemoryBytes;
        options.MaxInMemoryBytes = 1024 * 1024; // the smallest allowed cap; the collection runs serially, restored below
        try
        {
            using (var res = await admin.Http.GetAsync($"/api/documents/{smallDoc.Id}/download"))
            {
                Assert.Equal(HttpStatusCode.OK, res.StatusCode);
                Assert.Equal("memory", Header(res, "X-Export-Delivery"));
                Assert.NotEqual("", Header(res, "X-Export-Audit-Id")); // audited before it is sent, as every in-memory export
            }
            var r = await admin.GetAsync<object>($"/api/documents/{bigDoc.Id}/download");
            Assert.Equal(((HttpStatusCode)422, "EXPORT_TOO_LARGE_FOR_WATERMARK"), (r.Status, r.Error!.Code));
            Assert.DoesNotContain("%PDF", r.Body);
            var row = (await AuditAsync(tenantId, "DOCUMENT", bigDoc.Id))[^1];
            Assert.Equal(("DENIED", "EXPORT_TOO_LARGE_FOR_WATERMARK", (string?)null), (row.Result, row.ReasonCode, row.FileSha256));
        }
        finally { options.MaxInMemoryBytes = cap; }
    }

    // ---- the pipeline itself (real repository and audit table, test doubles for identity and watermark) ------------------------------------

    private sealed class FakeMe(long tenantId, long companyId, long userId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public long UserId => userId;
        public long TenantId => tenantId;
        public long CompanyId => companyId;
        public bool IsTenantAdmin => false;
        public string? IpAddress => "203.0.113.7";
        public string? CorrelationId => "stream-test";
    }

    private sealed class Watermarks(bool apply) : IWatermarkService
    {
        public int Applied;
        public Task<WatermarkDecision> ResolveAsync(WatermarkScope scope) => Task.FromResult(apply
            ? new WatermarkDecision(true, "MẬT – test", null, null, WatermarkStyle.Default, 11, 2, 5, [])
            {
                Classification = scope.Classification, ExportedBy = "Người thử", ExportedAt = scope.ExportedAt,
            }
            : WatermarkDecision.None());
        public ExportFile Apply(ExportFile file, string format, WatermarkDecision decision)
        {
            Applied++;
            Assert.False(file.IsStreamed); // a watermark is only ever applied to bytes in memory
            return file with { Content = [.. file.Content, .. "WM"u8.ToArray()] };
        }
        public Task<UiWatermark?> ForUiAsync() => Task.FromResult<UiWatermark?>(null);
    }

    private sealed class Opened
    {
        public int Count;
    }

    private static ExportFile Stored(byte[] data, string name, Opened opened) =>
        new([], "application/octet-stream", name)
        {
            Source = new ExportFileSource(data.Length, _ => { opened.Count++; return Task.FromResult<Stream>(new MemoryStream(data)); }),
        };

    [Fact]
    public async Task The_pipeline_streams_ifc_with_its_manifest_audits_aborts_honestly_and_refuses_large_files_before_opening_them()
    {
        var (admin, _, tenantId) = await IdentityKit.NewTenantAsync(f);
        var companyId = await TestData.CompanyIdAsync(admin);
        var user = await TestData.CreateUserAsync(f, admin, "strm", [("VIEWER", "TENANT", null)]);
        using var scope = f.Services.CreateScope();
        var me = new FakeMe(tenantId, companyId, user.Id);
        var smallCap = new ExportSecurityOptions { MaxInMemoryBytes = 1 }; // clamped to 1 MiB
        ExportSecurityPipeline Pipeline(bool watermark, out Watermarks wm) =>
            ActivatorUtilities.CreateInstance<ExportSecurityPipeline>(scope.ServiceProvider, me, wm = new Watermarks(watermark), smallCap);
        var ifc = "ISO-10303-21;\nHEADER;\nENDSEC;\nDATA;\nENDSEC;\nEND-ISO-10303-21;"u8.ToArray();
        var ifcRequest = new ExportRequest("BIM", "IFC_MODEL", ExportFormats.Ifc, "Model.ifc", EntityId: 1, Purpose: ExportPurposes.Download);

        // 1. IFC with a watermark decided: still streamed (its watermark is a manifest), audited only when the delivery completes
        var opened = new Opened();
        var r = await Pipeline(true, out var wm1).ExportAsync(ifcRequest, () => Task.FromResult(Stored(ifc, "Model.ifc", opened)));
        Assert.True(r.File.IsStreamed);
        Assert.Equal((0, 0, true), (opened.Count, wm1.Applied, r.Watermarked));
        Assert.Null(r.AuditId);
        Assert.Contains(IfcManifest.AppliedNote, r.Notes);
        Assert.Empty(await AuditAsync(tenantId, "BIM"));
        var id = await r.Delivery!.CompleteAsync(new ExportDeliveryOutcome(ExportDeliveryStatus.Completed, ifc.Length, Sha(ifc), ifc.Length));
        Assert.Null(await r.Delivery.CompleteAsync(new ExportDeliveryOutcome(ExportDeliveryStatus.Aborted, 0, null, ifc.Length))); // once only
        var row = Assert.Single(await AuditAsync(tenantId, "BIM"));
        Assert.Equal((id, "SUCCESS", Sha(ifc), (long?)ifc.Length, true), ((long?)row.Id, row.Result, row.FileSha256, row.FileSize, row.Watermarked));
        Assert.Contains("Manifest Model.ifc.manifest.json", row.Notes);
        Assert.Contains(Sha(ifc), row.Notes!.Split("Manifest")[1]); // the manifest carries the hash computed while streaming

        // 2. the client went away: FAILED / EXPORT_ABORTED with the bytes really sent, no hash
        var r2 = await Pipeline(false, out _).ExportAsync(ifcRequest, () => Task.FromResult(Stored(ifc, "Model.ifc", new Opened())));
        await r2.Delivery!.CompleteAsync(new ExportDeliveryOutcome(ExportDeliveryStatus.Aborted, 12, null, ifc.Length));
        var aborted = (await AuditAsync(tenantId, "BIM"))[^1];
        Assert.Equal(("FAILED", "EXPORT_ABORTED", (long?)12, (string?)null, false), (aborted.Result, aborted.ReasonCode, aborted.FileSize, aborted.FileSha256, aborted.Watermarked));
        Assert.Contains("12 /", aborted.Notes);

        // 3. a PDF that must be watermarked is loaded into memory (below the cap) and marked; the stream is opened exactly once
        var pdf = "%PDF-1.7 nhỏ"u8.ToArray();
        var o3 = new Opened();
        var r3 = await Pipeline(true, out var wm3).ExportAsync(new ExportRequest("DOCUMENT", "DOCUMENT", ExportFormats.Pdf, "a.pdf", Purpose: ExportPurposes.Download),
            () => Task.FromResult(Stored(pdf, "a.pdf", o3)));
        Assert.False(r3.File.IsStreamed);
        Assert.Null(r3.Delivery);
        Assert.Equal((1, 1), (o3.Count, wm3.Applied));
        Assert.Equal([.. pdf, .. "WM"u8.ToArray()], r3.File.Content);

        // 4. above the cap: EXPORT_TOO_LARGE_FOR_WATERMARK (422), the file is never opened
        var o4 = new Opened();
        var huge = new ExportFile([], "application/pdf", "lon.pdf")
        {
            Source = new ExportFileSource(2L * 1024 * 1024 * 1024, _ => { o4.Count++; throw new InvalidOperationException("must not be opened"); }),
        };
        var e4 = await Assert.ThrowsAsync<ExportBlockedException>(() => Pipeline(true, out _).ExportAsync(
            new ExportRequest("DOCUMENT", "DOCUMENT", ExportFormats.Pdf, "lon.pdf", Purpose: ExportPurposes.Download), () => Task.FromResult(huge)));
        Assert.Equal(("EXPORT_TOO_LARGE_FOR_WATERMARK", 422, 0), (e4.Code, e4.StatusCode, o4.Count));

        // 5. a MAX_FILE_SIZE policy refuses a streamed file on its known length, before it is opened
        await admin.OkAsync(admin.PostAsync<ExportPolicyDto>("/api/security/exports/policies",
            new { policyName = "IFC tối đa 10 byte", policyAction = "MAX_FILE_SIZE", module = "BIM", limitValue = 10, isActive = true }));
        var o5 = new Opened();
        var e5 = await Assert.ThrowsAsync<ExportBlockedException>(() => Pipeline(false, out _).ExportAsync(ifcRequest,
            () => Task.FromResult(Stored(ifc, "Model.ifc", o5))));
        Assert.Equal(("EXPORT_TOO_LARGE", 0), (e5.Code, o5.Count));
        Assert.Equal(["SUCCESS", "FAILED", "DENIED"], (await AuditAsync(tenantId, "BIM")).Select(x => x.Result).ToArray());
        var docRows = await AuditAsync(tenantId, "DOCUMENT");
        Assert.Equal([("SUCCESS", (string?)null), ("DENIED", "EXPORT_TOO_LARGE_FOR_WATERMARK")], docRows.Select(x => (x.Result, x.ReasonCode)).ToArray());
    }
}
