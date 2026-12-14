using System.IO.Compression;
using Conbase.Shared;

namespace Conbase.Infrastructure.Contracts;

/// <summary>Zip-bomb pre-scan for Office Open XML packages, before the Open XML SDK inflates any part. The stream must be seekable; it is rewound.</summary>
public static class ZipGuard
{
    public const int MaxEntries = 2000;
    public const long MaxUncompressed = 100L * 1024 * 1024;
    public const long MaxRatio = 200;

    public static void Check(Stream content)
    {
        var start = content.Position;
        try
        {
            using var zip = new ZipArchive(content, ZipArchiveMode.Read, leaveOpen: true);
            if (zip.Entries.Count > MaxEntries) throw ValidationException.For("file", "Tệp có quá nhiều thành phần nén.");
            long total = 0;
            foreach (var e in zip.Entries)
            {
                total += e.Length;
                if (total > MaxUncompressed) throw ValidationException.For("file", "Tệp giải nén quá lớn.");
                if (e.CompressedLength > 0 && e.Length / e.CompressedLength > MaxRatio && e.Length > 1024 * 1024)
                    throw ValidationException.For("file", "Tệp có tỷ lệ nén bất thường.");
            }
        }
        catch (InvalidDataException) { throw ValidationException.For("file", "Tệp hỏng (không giải nén được)."); }
        finally { content.Position = start; }
    }
}
