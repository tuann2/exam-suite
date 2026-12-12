using System.Text;

namespace ExamSuite.Core.Packaging;

/// <summary>Vùng byte <c>[Start, End)</c> của một trường độ dài, tính từ đầu file.</summary>
internal readonly record struct ByteRange(int Start, int End)
{
    public int Size => End - Start;
}

/// <summary>
/// Đọc dây Protobuf (https://protobuf.dev/programming-guides/encoding/) có kiểm biên, cho file <c>.oef</c>
/// (docs/product/exam-format.md, mục File <c>.oef</c>). Cùng luật với <c>ProtobufReader</c> của bản macOS và lõi Kotlin;
/// tự viết vì ADR thư viện không cho thêm gói. Mọi độ dài được so với phần còn lại của thông điệp; sai lệch nào cũng là
/// <see cref="OefProblem.Malformed"/> với vị trí byte tính từ đầu file.
/// </summary>
internal sealed class ProtobufReader
{
    public enum WireType
    {
        Varint,
        Fixed64,
        LengthDelimited,
        Fixed32,
    }

    /// <summary><c>Offset</c>: vị trí byte đầu của khoá trong file.</summary>
    public readonly record struct Tag(int Field, WireType WireType, int Offset);

    private readonly ReadOnlyMemory<byte> _bytes;

    public ProtobufReader(ReadOnlyMemory<byte> bytes, int start, int end)
    {
        _bytes = bytes;
        Position = start;
        End = end;
    }

    public int Position { get; private set; }

    public int End { get; }

    public bool IsAtEnd => Position >= End;

    /// <summary>Khoá kế tiếp; null khi hết. Kiểu dây nhóm (3, 4), 6, 7 và số trường 0 hay quá 2^29 − 1 là dây hỏng.</summary>
    public Tag? NextTag()
    {
        if (IsAtEnd) return null;
        var offset = Position;
        var key = ReadVarint();
        var wireType = (key & 7) switch
        {
            0 => WireType.Varint,
            1 => WireType.Fixed64,
            2 => WireType.LengthDelimited,
            5 => WireType.Fixed32,
            _ => throw Malformed(offset),
        };
        var field = key >> 3;
        if (field == 0 || field > 0x1FFF_FFFF) throw Malformed(offset);
        return new Tag((int)field, wireType, offset);
    }

    /// <summary>Varint tối đa 10 byte; byte thứ 10 chỉ được mang bit cuối của số 64 bit. Giá trị 64 bit không dấu.</summary>
    public ulong ReadVarint()
    {
        var start = Position;
        ulong value = 0;
        var shift = 0;
        var span = _bytes.Span;
        while (true)
        {
            if (Position >= End) throw Malformed(start);
            var b = span[Position];
            Position += 1;
            if (shift == 63 && b > 1) throw Malformed(start);
            value |= (ulong)(b & 0x7F) << shift;
            if ((b & 0x80) == 0) return value;
            shift += 7;
            if (shift > 63) throw Malformed(start);
        }
    }

    public ulong ReadFixed64()
    {
        if (End - Position < 8) throw Malformed(Position);
        var value = System.Buffers.Binary.BinaryPrimitives.ReadUInt64LittleEndian(_bytes.Span.Slice(Position, 8));
        Position += 8;
        return value;
    }

    /// <summary>Vùng byte của một trường độ dài; con trỏ nhảy qua vùng đó.</summary>
    public ByteRange ReadLengthDelimited()
    {
        var start = Position;
        var length = ReadVarint();
        if (length > (ulong)(End - Position)) throw Malformed(start);
        var span = new ByteRange(Position, Position + (int)length);
        Position = span.End;
        return span;
    }

    /// <summary>Bỏ qua giá trị của trường (trường lạ).</summary>
    public void Skip(WireType wireType)
    {
        switch (wireType)
        {
            case WireType.Varint:
                ReadVarint();
                break;
            case WireType.Fixed64:
                ReadFixed64();
                break;
            case WireType.LengthDelimited:
                ReadLengthDelimited();
                break;
            case WireType.Fixed32:
                if (End - Position < 4) throw Malformed(Position);
                Position += 4;
                break;
        }
    }

    private static readonly UTF8Encoding StrictUtf8 = new(false, true);

    /// <summary>Chuỗi UTF-8 hợp lệ trong vùng; không hợp lệ là dây hỏng tại đầu vùng.</summary>
    public string String(ByteRange span)
    {
        try
        {
            return StrictUtf8.GetString(_bytes.Span.Slice(span.Start, span.Size));
        }
        catch (DecoderFallbackException)
        {
            throw Malformed(span.Start);
        }
    }

    /// <summary>Bộ đọc cho thông điệp con nằm trong vùng.</summary>
    public ProtobufReader Nested(ByteRange span) => new(_bytes, span.Start, span.End);

    private static ExamFileError Malformed(int offset) => new ExamFileError.Oef(new OefProblem.Malformed(offset));
}
