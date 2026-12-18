using System.Text;
using Conbase.Application.Security;
using SkiaSharp;

namespace Conbase.Infrastructure.Watermarks;

/// <summary>
/// PNG/JPG watermark with SkiaSharp (MIT; native builds for Linux and Windows/IIS, no System.Drawing). The picture keeps its size; text and logo
/// are drawn with the template's opacity. EXIF orientation is applied to the pixels (the re-encoded file carries no EXIF, so the picture would
/// otherwise turn); other EXIF data (camera, GPS) is dropped. JPEG is re-encoded at quality 92. The invisible mark is a PNG tEXt chunk /
/// JPEG comment segment – plain metadata that survives copying the file but not a screenshot or re-saving in an editor.
/// </summary>
internal static class ImageWatermarker
{
    private const long MaxPixels = 60_000_000;
    private static readonly Lazy<SKTypeface> Typeface = new(() => SKTypeface.FromStream(new MemoryStream(WatermarkApplier.Bold.Value)));

    public static (int Width, int Height)? Size(byte[] image)
    {
        using var codec = SKCodec.Create(new MemoryStream(image));
        return codec is null ? null : (codec.Info.Width, codec.Info.Height);
    }

    public static WatermarkApplication Apply(ExportFile file, WatermarkDecision d)
    {
        using var codec = SKCodec.Create(new MemoryStream(file.Content));
        if (codec is null) return new(file, false, ["Ảnh không đọc được – tệp giữ nguyên, không có watermark."]);
        var format = codec.EncodedFormat;
        if (format is not (SKEncodedImageFormat.Png or SKEncodedImageFormat.Jpeg))
            return new(file, false, [$"Ảnh định dạng {format} không hỗ trợ watermark – tệp giữ nguyên."]);
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels) return new(file, false, ["Ảnh quá lớn để đóng watermark – tệp giữ nguyên."]);

        using var decoded = SKBitmap.Decode(codec, codec.Info.WithColorType(SKColorType.Rgba8888).WithAlphaType(
            format == SKEncodedImageFormat.Png ? SKAlphaType.Unpremul : SKAlphaType.Opaque));
        if (decoded is null) return new(file, false, ["Ảnh không đọc được – tệp giữ nguyên, không có watermark."]);
        using var bitmap = Oriented(decoded, codec.EncodedOrigin);
        using (var canvas = new SKCanvas(bitmap)) Draw(canvas, bitmap.Width, bitmap.Height, d);

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(format, format == SKEncodedImageFormat.Jpeg ? 92 : 100);
        var bytes = data.ToArray();
        if (d.Invisible && d.InvisibleMark is { } mark) bytes = format == SKEncodedImageFormat.Png ? PngText(bytes, mark) : JpegComment(bytes, mark);
        var notes = new List<string>();
        if (format == SKEncodedImageFormat.Jpeg) notes.Add("Ảnh JPG được nén lại (chất lượng 92) và không giữ dữ liệu EXIF.");
        if (d.Style.Layer == WatermarkLayers.Background) notes.Add("Ảnh không có lớp nền – watermark được vẽ trên ảnh.");
        return new(file with { Content = bytes }, true, notes);
    }

    /// <summary>Applies the EXIF orientation to the pixels (all eight cases).</summary>
    private static SKBitmap Oriented(SKBitmap src, SKEncodedOrigin origin)
    {
        if (origin == SKEncodedOrigin.TopLeft) return src.Copy();
        var swap = origin is SKEncodedOrigin.LeftTop or SKEncodedOrigin.RightTop or SKEncodedOrigin.RightBottom or SKEncodedOrigin.LeftBottom;
        var dst = new SKBitmap(new SKImageInfo(swap ? src.Height : src.Width, swap ? src.Width : src.Height, src.ColorType, src.AlphaType));
        using var c = new SKCanvas(dst);
        float w = src.Width, h = src.Height;
        switch (origin)
        {
            case SKEncodedOrigin.TopRight: c.Scale(-1, 1, dst.Width / 2f, 0); break;
            case SKEncodedOrigin.BottomRight: c.RotateDegrees(180, dst.Width / 2f, dst.Height / 2f); break;
            case SKEncodedOrigin.BottomLeft: c.Scale(1, -1, 0, dst.Height / 2f); break;
            case SKEncodedOrigin.LeftTop: c.RotateDegrees(90); c.Scale(1, -1); break;
            case SKEncodedOrigin.RightTop: c.Translate(h, 0); c.RotateDegrees(90); break;
            case SKEncodedOrigin.RightBottom: c.Translate(h, 0); c.RotateDegrees(90); c.Scale(-1, 1); c.Translate(-w, 0); break;
            case SKEncodedOrigin.LeftBottom: c.Translate(0, w); c.RotateDegrees(-90); break;
        }
        c.DrawBitmap(src, 0, 0);
        return dst;
    }

    private static SKColor Color(string hex, double opacity)
    {
        var (r, g, b) = WatermarkApplier.Rgb(hex);
        return new SKColor(r, g, b, (byte)Math.Round(Math.Clamp(opacity, 0, 1) * 255));
    }

    internal static void Draw(SKCanvas canvas, int width, int height, WatermarkDecision d)
    {
        var s = d.Style;
        // sizes are designed for an A4 page in points (595 wide): scale to the picture so the mark looks the same on any resolution
        var scale = (float)Math.Max(0.4, width / 595.0);
        var pattern = s.Position == WatermarkPositions.FullPagePattern;
        using var font = new SKFont(Typeface.Value, (float)((pattern ? Math.Max(8, s.FontSize * 0.6) : s.FontSize) * scale));
        using var paint = new SKPaint { Color = Color(s.ColorHex, s.Opacity), IsAntialias = true };
        var textWidth = font.MeasureText(d.Text);
        var size = font.Size;

        void TextAt(float x, float y, float dx)
        {
            canvas.Save();
            canvas.Translate(x, y);
            canvas.RotateDegrees((float)s.RotationDegrees);
            canvas.DrawText(d.Text, dx, size / 3, SKTextAlign.Left, font, paint);
            canvas.Restore();
        }

        using var logo = s.Logo is { } lb ? SKBitmap.Decode(lb) : null;
        void LogoAt(float x, float y, float side)
        {
            if (logo is null) return;
            var (lw, lh) = logo.Width >= logo.Height ? (side, side * logo.Height / logo.Width) : (side * logo.Width / logo.Height, side);
            using var lp = new SKPaint { Color = SKColors.White.WithAlpha((byte)Math.Round(Math.Clamp(s.Opacity, 0, 1) * 255)) };
            using var img = SKImage.FromBitmap(logo);
            canvas.DrawImage(img, new SKRect(x, y, x + lw, y + lh), new SKSamplingOptions(SKFilterMode.Linear), lp);
        }

        if (WatermarkPositions.IsRepeat(s.Position))
        {
            var stepX = Math.Max(textWidth + 40 * scale, (float)s.SpacingX * scale * (pattern ? 0.6f : 1f));
            var stepY = Math.Max(size * 2.2f, (float)s.SpacingY * scale * (pattern ? 0.5f : 1f));
            canvas.Save();
            canvas.Translate(width / 2f, height / 2f);
            canvas.RotateDegrees((float)s.RotationDegrees);
            foreach (var (x, y) in WatermarkApplier.Tiles(width, height, stepX, stepY, pattern))
                canvas.DrawText(d.Text, (float)x - textWidth / 2, (float)y + size / 3, SKTextAlign.Left, font, paint);
            canvas.Restore();
            LogoAt(width / 2f - width * 0.15f, height / 2f - width * 0.15f, width * 0.3f);
        }
        else
        {
            var limit = (float)WatermarkApplier.SingleLimit(width, height, s.RotationDegrees * Math.PI / 180, s.Position == WatermarkPositions.Center);
            if (textWidth > limit) { font.Size *= limit / textWidth; size = font.Size; textWidth = limit; }
            var margin = 24 * scale;
            var (x, y, dx) = s.Position switch
            {
                WatermarkPositions.TopLeft => (margin, margin + size, 0f),
                WatermarkPositions.TopRight => (width - margin, margin + size, -textWidth),
                WatermarkPositions.BottomLeft => (margin, height - margin - size, 0f),
                WatermarkPositions.BottomRight => (width - margin, height - margin - size, -textWidth),
                _ => (width / 2f, height / 2f, -textWidth / 2),
            };
            TextAt(x, y, dx);
            var side = s.Position == WatermarkPositions.Center ? width * 0.25f : 48 * scale;
            var lx = s.Position is WatermarkPositions.TopRight or WatermarkPositions.BottomRight ? width - margin - side
                : s.Position is WatermarkPositions.TopLeft or WatermarkPositions.BottomLeft ? margin : width / 2f - side / 2;
            var ly = s.Position is WatermarkPositions.TopLeft or WatermarkPositions.TopRight ? y + size
                : s.Position is WatermarkPositions.BottomLeft or WatermarkPositions.BottomRight ? y - size * 1.5f - side : height / 2f + size * 1.5f;
            LogoAt(lx, ly, side);
        }

        // header / footer: small readable lines at the top and bottom edges
        using var small = new SKFont(Typeface.Value, Math.Max(9, 8 * scale));
        using var framePaint = new SKPaint { Color = Color(s.ColorHex, Math.Max(0.6, s.Opacity)), IsAntialias = true };
        if (d.HeaderText is { Length: > 0 } header) canvas.DrawText(header, 8 * scale, small.Size + 4 * scale, SKTextAlign.Left, small, framePaint);
        if (d.FooterText is { Length: > 0 } footer) canvas.DrawText(footer, 8 * scale, height - 6 * scale, SKTextAlign.Left, small, framePaint);
    }

    // ------------------------------------------------------------ invisible marks (metadata)
    private static readonly uint[] CrcTable = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in data) c = CrcTable[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }

    /// <summary>Inserts a tEXt chunk "Comment" right after IHDR.</summary>
    internal static byte[] PngText(byte[] png, string text)
    {
        const int ihdrEnd = 8 + 4 + 4 + 13 + 4;
        if (png.Length < ihdrEnd) return png;
        var payload = Encoding.Latin1.GetBytes("Comment\0" + text);
        var chunk = new byte[12 + payload.Length];
        System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(chunk, payload.Length);
        Encoding.ASCII.GetBytes("tEXt").CopyTo(chunk, 4);
        payload.CopyTo(chunk, 8);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(chunk.AsSpan(8 + payload.Length), Crc(chunk.AsSpan(4, 4 + payload.Length)));
        return [.. png.AsSpan(0, ihdrEnd), .. chunk, .. png.AsSpan(ihdrEnd)];
    }

    /// <summary>Inserts a COM segment right after SOI.</summary>
    internal static byte[] JpegComment(byte[] jpg, string text)
    {
        if (jpg.Length < 2 || jpg[0] != 0xFF || jpg[1] != 0xD8) return jpg;
        var payload = Encoding.ASCII.GetBytes(text);
        var len = payload.Length + 2;
        return [0xFF, 0xD8, 0xFF, 0xFE, (byte)(len >> 8), (byte)(len & 0xFF), .. payload, .. jpg.AsSpan(2)];
    }

    /// <summary>A screen-like sample picture (title bar, table rows) for the designer preview.</summary>
    public static byte[] Sample()
    {
        const int w = 800, h = 520;
        using var bmp = new SKBitmap(w, h);
        using (var c = new SKCanvas(bmp))
        {
            c.Clear(SKColors.White);
            using var bar = new SKPaint { Color = new SKColor(30, 64, 175) };
            c.DrawRect(0, 0, w, 48, bar);
            using var titleFont = new SKFont(Typeface.Value, 18);
            using var white = new SKPaint { Color = SKColors.White, IsAntialias = true };
            c.DrawText("Màn hình mẫu – xem trước watermark", 20, 31, SKTextAlign.Left, titleFont, white);
            using var line = new SKPaint { Color = new SKColor(226, 232, 240) };
            using var text = new SKPaint { Color = new SKColor(51, 65, 85), IsAntialias = true };
            using var rowFont = new SKFont(SKTypeface.FromStream(new MemoryStream(WatermarkApplier.Regular.Value)), 14);
            for (var r = 0; r < 12; r++)
            {
                var y = 90 + r * 34;
                c.DrawRect(20, y + 10, w - 40, 1, line);
                c.DrawText($"Dòng dữ liệu minh họa {r + 1}", 28, y, SKTextAlign.Left, rowFont, text);
                c.DrawText("—", w - 120, y, SKTextAlign.Left, rowFont, text);
            }
        }
        using var img = SKImage.FromBitmap(bmp);
        using var data = img.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
