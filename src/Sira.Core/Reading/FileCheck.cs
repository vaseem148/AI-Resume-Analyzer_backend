using System.IO.Compression;
using System.Xml;

namespace Sira.Core.Reading;

/// <summary>Decides from the content what a file is, and refuses files that are made to hurt.</summary>
public static class FileCheck
{
    public const int MaxBytes = 4 * 1024 * 1024;
    private const int MaxEntries = 800;
    private const long MaxUnpacked = 40L * 1024 * 1024;
    private const long MaxXml = 8L * 1024 * 1024;
    private const int MaxDepth = 120;

    public static FileKind Detect(byte[] file)
    {
        if (file.Length == 0) throw new UnreadableFileException("file.empty");
        if (file.Length > MaxBytes) throw new UnreadableFileException("file.size");
        var head = file.AsSpan(0, Math.Min(1024, file.Length));
        if (head.IndexOf("%PDF-"u8) >= 0) return FileKind.Pdf;
        if (head.StartsWith("PK\u0003\u0004"u8)) return CheckDocx(file);
        if (head.StartsWith(new byte[] { 0xD0, 0xCF, 0x11, 0xE0 })) throw new UnreadableFileException("file.oldWord");
        throw new UnreadableFileException("file.type");
    }

    /// <summary>
    /// Unpacks every part into nothing and counts what comes out. The sizes that the archive states about itself are
    /// not believed, and unpacking stops as soon as a limit is passed.
    /// </summary>
    private static FileKind CheckDocx(byte[] file)
    {
        try
        {
            using var zip = new ZipArchive(new MemoryStream(file, false), ZipArchiveMode.Read);
            if (zip.Entries.Count > MaxEntries) throw new UnreadableFileException("file.bomb");
            if (zip.GetEntry("word/document.xml") is null) throw new UnreadableFileException("file.type");
            long total = 0;
            var buffer = new byte[64 * 1024];
            foreach (var entry in zip.Entries)
            {
                var xml = entry.FullName.EndsWith(".xml", StringComparison.OrdinalIgnoreCase)
                    || entry.FullName.EndsWith(".rels", StringComparison.OrdinalIgnoreCase);
                long size = 0;
                using (var stream = entry.Open())
                {
                    int read;
                    while ((read = stream.Read(buffer)) > 0)
                    {
                        size += read;
                        total += read;
                        if (total > MaxUnpacked || xml && size > MaxXml) throw new UnreadableFileException("file.bomb");
                    }
                }
                if (xml) CheckXml(entry);
            }
            return FileKind.Docx;
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or NotSupportedException or IOException or ArgumentException)
        {
            throw new UnreadableFileException("file.damaged");
        }
    }

    /// <summary>No document type (entities that grow without end), no nesting that would exhaust the stack later.</summary>
    private static void CheckXml(ZipArchiveEntry entry)
    {
        using var stream = entry.Open();
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        while (reader.Read())
        {
            if (reader.Depth > MaxDepth) throw new UnreadableFileException("file.bomb");
        }
    }
}

public static class CvReader
{
    /// <summary>Reads a file of either kind. Whatever is wrong with it ends in an <see cref="UnreadableFileException"/>.</summary>
    public static ReadResult Read(byte[] file, CancellationToken stop = default)
    {
        try
        {
            var result = FileCheck.Detect(file) == FileKind.Pdf ? new ReadResult(PdfReader.Read(file, stop), null) : DocxReader.Read(file);
            if (!result.Document.Visible.Any()) throw new UnreadableFileException("file.empty");
            return result;
        }
        catch (Exception e) when (e is not (UnreadableFileException or OperationCanceledException))
        {
            // The libraries throw anything from KeyNotFoundException to OverflowException on damaged files.
            throw new UnreadableFileException("file.damaged");
        }
    }
}
