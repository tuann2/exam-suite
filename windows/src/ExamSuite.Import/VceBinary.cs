using System.Buffers.Binary;
using System.Text;

namespace ExamSuite.Import;

/// <summary>Lỗi cấu trúc khi đọc <c>.vce</c> (ADR 0009): ở mức file thành <see cref="ImportException.UnreadableVce"/>; ở mức câu bỏ câu.</summary>
internal sealed class VceFormatException(VceProblem problem) : Exception(problem.LogMessage)
{
    public VceProblem Problem { get; } = problem;

    public static VceFormatException Truncated(VceField field) => new(new VceProblem.Truncated(field));
    public static VceFormatException BadLength(VceField field, int length) => new(new VceProblem.BadLength(field, length));
}

/// <summary>Đọc tuần tự có kiểm biên trên một vùng byte <c>.vce</c>.</summary>
internal sealed class VceByteReader(byte[] bytes, int start, int end)
{
    public int Position { get; private set; } = start;
    public int End { get; } = end;
    public int Remaining => End - Position;
    public bool IsAtEnd => Position >= End;

    public VceByteReader(byte[] bytes) : this(bytes, 0, bytes.Length) { }

    public byte U8(VceField what)
    {
        if (Remaining < 1) throw VceFormatException.Truncated(what);
        return bytes[Position++];
    }

    public int I32(VceField what)
    {
        if (Remaining < 4) throw VceFormatException.Truncated(what);
        var value = BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(Position, 4));
        Position += 4;
        return value;
    }

    public ReadOnlyMemory<byte> Take(int count, VceField what)
    {
        if (count < 0 || Remaining < count) throw VceFormatException.Truncated(what);
        var slice = bytes.AsMemory(Position, count);
        Position += count;
        return slice;
    }

    public void Skip(int count, VceField what) => _ = Take(count, what);

    public ReadOnlyMemory<byte> Blob(VceField what)
    {
        var length = I32(new VceField.LengthOf(what));
        if (length < 0 || length > Remaining) throw VceFormatException.BadLength(what, length);
        return Take(length, what);
    }

    public byte[] XStr(VceField what)
    {
        var raw = Blob(what).Span;
        if (raw.Length == 0) return [];
        if (raw.Length < 2 || raw[0] != 0xFF || raw[1] != 0xFF) throw new VceFormatException(new VceProblem.BadString(what));
        return VceMask.Unmask(raw[2..]);
    }
}

internal static class VceMask
{
    public static byte[] Unmask(ReadOnlySpan<byte> bytes)
    {
        var output = new byte[bytes.Length];
        for (var i = 0; i < bytes.Length; i++) output[i] = (byte)(bytes[i] ^ (byte)i);
        return output;
    }
}

internal static class Windows1252
{
    public static (string Text, bool UsedNonAscii) Decode(ReadOnlySpan<byte> bytes)
    {
        var sb = new StringBuilder(bytes.Length);
        var nonAscii = false;
        foreach (var b in bytes)
        {
            if (b >= 0x80) nonAscii = true;
            sb.Append(MojibakeRepair.RuneForWindows1252(b).ToString());
        }
        return (sb.ToString(), nonAscii);
    }
}
