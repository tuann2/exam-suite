using System.IO.Compression;
using System.Text;

namespace ExamSuite.Import;

/// <summary>CRC-32 IEEE (dùng chung cho kiểm zip <c>.docx</c> và đuôi file <c>.vce</c>).</summary>
internal static class ImportCrc32
{
    private static readonly uint[] Table = BuildTable();

    private static uint[] BuildTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            var c = i;
            for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            t[i] = c;
        }
        return t;
    }

    public static uint Update(uint current, ReadOnlySpan<byte> data)
    {
        var c = ~current;
        foreach (var b in data) c = Table[(c ^ b) & 0xFF] ^ (c >> 8);
        return ~c;
    }

    public static uint Compute(ReadOnlySpan<byte> data) => Update(0u, data);
}

/// <summary>Đọc gói zip <c>.docx</c> có giới hạn, tự kiểm CRC-32, chống zip bomb nói dối kích thước và entry trùng tên.</summary>
internal sealed class DocxArchive : IDisposable
{
    private readonly Stream _stream;
    private readonly ZipArchive _zip;
    private readonly ImportLimits _limits;
    private readonly Dictionary<string, ZipArchiveEntry> _entries = new(StringComparer.Ordinal);
    private readonly HashSet<string> _duplicates = new(StringComparer.Ordinal);
    private long _usedBytes;

    public DocxArchive(Stream stream, ImportLimits limits)
    {
        _stream = stream;
        _limits = limits;
        try
        {
            _zip = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: Encoding.Latin1);
            var count = 0;
            foreach (var entry in _zip.Entries)
            {
                if (++count > limits.EntryCount) throw new ImportException.TooLarge(ImportSizeLimit.Entries, limits.EntryCount);
                if (IsSkipped(entry)) continue;
                if (!_entries.TryAdd(entry.FullName, entry)) _duplicates.Add(entry.FullName);
            }
        }
        catch (ImportException)
        {
            Dispose();
            throw;
        }
        catch (Exception e) when (e is InvalidDataException or ArgumentException or NotSupportedException or IOException)
        {
            Dispose();
            throw new ImportException.NotADocx();
        }
    }

    private static bool IsSkipped(ZipArchiveEntry entry)
    {
        if (entry.FullName.EndsWith('/')) return true;
        var unixType = ((uint)entry.ExternalAttributes >> 16) & 0xF000u;
        return unixType is 0xA000u or 0x4000u;
    }

    public byte[]? ReadPart(string path, long limit, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (!_entries.TryGetValue(path, out var entry)) return null;
        if (_duplicates.Contains(path)) throw new ImportException.CorruptedPart(path);
        long declared;
        uint expectedCrc;
        try
        {
            declared = entry.Length;
            expectedCrc = entry.Crc32;
        }
        catch (Exception e) when (e is InvalidDataException or InvalidOperationException)
        {
            throw new ImportException.CorruptedPart(path);
        }
        if (declared < 0) throw new ImportException.CorruptedPart(path);
        if (declared > limit) throw new ImportException.TooLarge(new ImportSizeLimit.DocxPart(path), limit);
        if (declared > _limits.TotalUncompressedBytes - _usedBytes)
            throw new ImportException.TooLarge(ImportSizeLimit.Total, _limits.TotalUncompressedBytes);

        using var output = new MemoryStream((int)Math.Min(declared, 64 * 1024));
        var crc = 0u;
        long total = 0;
        try
        {
            using var input = entry.Open();
            var buffer = new byte[64 * 1024];
            while (true)
            {
                ct.ThrowIfCancellationRequested();
                var n = input.Read(buffer, 0, buffer.Length);
                if (n <= 0) break;
                total += n;
                if (total > declared) throw new ImportException.CorruptedPart(path);
                crc = ImportCrc32.Update(crc, buffer.AsSpan(0, n));
                output.Write(buffer, 0, n);
            }
        }
        catch (ImportException)
        {
            throw;
        }
        catch (Exception e) when (e is InvalidDataException or IOException or NotSupportedException)
        {
            throw new ImportException.CorruptedPart(path);
        }
        if (total != declared || crc != expectedCrc) throw new ImportException.CorruptedPart(path);
        _usedBytes += total;
        return output.ToArray();
    }

    public void Dispose()
    {
        _zip?.Dispose();
        _stream.Dispose();
    }
}

/// <summary>Đường dẫn trong gói OPC (<c>.docx</c>).</summary>
internal static class PackagePath
{
    public static string? Resolve(string target, string relativeTo)
    {
        var decoded = Uri.UnescapeDataString(target);
        var components = new List<string>();
        if (!decoded.StartsWith('/'))
        {
            var sourceParts = relativeTo.Split('/', StringSplitOptions.RemoveEmptyEntries);
            for (var i = 0; i < sourceParts.Length - 1; i++) components.Add(sourceParts[i]);
        }
        foreach (var part in decoded.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (part == ".") continue;
            if (part == "..")
            {
                if (components.Count == 0) return null;
                components.RemoveAt(components.Count - 1);
            }
            else
            {
                components.Add(part);
            }
        }
        return components.Count == 0 ? null : string.Join("/", components);
    }

    public static string RelationshipsOf(string part)
    {
        var parts = part.Split('/');
        var name = parts[^1];
        return parts.Length == 1
            ? "_rels/" + name + ".rels"
            : string.Join("/", parts[..^1]) + "/_rels/" + name + ".rels";
    }
}
