using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace ExamSuite.Import;

/// <summary>Đọc văn bản trong một khối RVF (RichView Format) của file <c>.vce</c> theo đặc tả RVF công khai.</summary>
internal static class RvfReader
{
    public sealed class Result
    {
        public List<string> Paragraphs { get; } = [];
        public List<RvfSkip> Skipped { get; } = [];
        public bool AssumedEncoding { get; set; }
        public bool DroppedFormatting { get; set; }
    }

    public const int MaxHeaderLength = 4096;
    public const ushort ParagraphSeparator = 0x2029;

    private static readonly Encoding Utf16Le = new UnicodeEncoding(bigEndian: false, byteOrderMark: false, throwOnInvalidBytes: false);

    public static Result Read(ReadOnlySpan<byte> block)
    {
        var parser = new Parser(block);
        parser.Run();
        return parser.Result;
    }

    private ref struct Parser(ReadOnlySpan<byte> block)
    {
        private readonly ReadOnlySpan<byte> _block = block;
        private int _pos;

        public Result Result { get; } = new();

        public void Run()
        {
            while (_pos < _block.Length)
            {
                if (ReadHeader() is not { } fields)
                {
                    Stop(RvfSkipItemKind.UnknownData);
                    return;
                }
                var type = fields[0];
                var count = fields.Count > 1 ? fields[1] : 0;
                if (count < 0)
                {
                    Stop(RvfSkipItemKind.NegativeLineCount);
                    return;
                }
                if (type == -8) continue;
                if (type == -9)
                {
                    if (!SkipOrStop(count, RvfSkipItemKind.DocumentProperties)) return;
                }
                else if (type >= 0)
                {
                    if (fields.Count < 5)
                    {
                        Stop(RvfSkipItemKind.TextMissingFields);
                        return;
                    }
                    if (!ReadTextItem(type, count, fields[2], fields[3], fields[4])) return;
                }
                else
                {
                    if (!ReadNonTextItem(type, count, fields.Count >= 5 ? fields[4] : 0)) return;
                }
            }
        }

        private void Stop(RvfSkipItemKind item, int itemArg = 0, RvfSkipCauseKind cause = RvfSkipCauseKind.None, int causeArg = 0)
        {
            Result.Skipped.Add(new RvfSkip(item, itemArg, cause, causeArg, Stopped: true));
            _pos = _block.Length;
        }

        private bool ReadTextItem(int style, int count, int paragraph, int options, int query)
        {
            var unicode = (options & 8) != 0;
            if (query != 0)
            {
                var kind = query == 3 ? RvfSkipItemKind.HexUnicodeText : RvfSkipItemKind.UnsupportedTextStorage;
                var arg = query == 3 ? 0 : query;
                if (query is 1 or 3)
                {
                    if (!SkipOrStop(count, kind, arg)) return false;
                }
                else
                {
                    Stop(kind, arg);
                    return false;
                }
                Result.Skipped.Add(new RvfSkip(kind, arg));
                return true;
            }
            if (style != 0 && count > 0) Result.DroppedFormatting = true;
            for (var i = 0; i < count; i++)
            {
                if (_pos >= _block.Length)
                {
                    Stop(RvfSkipItemKind.TextShorterThanDeclared);
                    return false;
                }
                string line;
                if (unicode)
                {
                    line = ReadUnicodeLine();
                }
                else
                {
                    var (text, nonAscii) = Windows1252.Decode(ReadAnsiLine());
                    if (nonAscii) Result.AssumedEncoding = true;
                    line = text;
                }
                if (i == 0 && Result.Paragraphs.Count > 0 && (paragraph == -1 || (options & 1) != 0 || (options & 4) != 0))
                {
                    Result.Paragraphs[^1] += ((options & 4) != 0 ? "\n" : "") + line;
                }
                else
                {
                    Result.Paragraphs.Add(line);
                }
            }
            return true;
        }

        private bool ReadNonTextItem(int type, int count, int query)
        {
            var minLines = type switch { -3 => 3, -4 or -6 => 1, _ => 0 };
            if (count < minLines)
            {
                Stop(RvfSkipItemKind.NonText, type, RvfSkipCauseKind.FewerLinesThanSpecification, count);
                return false;
            }
            if (query == 2)
            {
                if (count < 1 || !SkipOrStop(count - 1, RvfSkipItemKind.NonText, type)) return false;
                if (_block.Length - _pos < 4)
                {
                    Stop(RvfSkipItemKind.NonText, type);
                    return false;
                }
                var size = BinaryPrimitives.ReadInt32LittleEndian(_block.Slice(_pos, 4));
                if (size < 0 || size > _block.Length - _pos - 4)
                {
                    Stop(RvfSkipItemKind.NonText, type);
                    return false;
                }
                _pos += 4 + size;
                if (_block.Length - _pos >= 2 && _block[_pos] == 0x0D && _block[_pos + 1] == 0x0A) _pos += 2;
            }
            else
            {
                if (!SkipOrStop(count, RvfSkipItemKind.NonText, type)) return false;
            }
            Result.Skipped.Add(new RvfSkip(RvfSkipItemKind.NonText, type));
            return true;
        }

        private List<int>? ReadHeader()
        {
            var limit = Math.Min(_block.Length, _pos + MaxHeaderLength);
            var index = _pos;
            while (index + 1 < limit && !(_block[index] == 0x0D && _block[index + 1] == 0x0A)) index++;
            if (index + 1 >= limit) return null;
            var line = _block[_pos..index];
            var fields = new List<int>(5);
            var p = 0;
            while (p < line.Length && fields.Count < 5)
            {
                while (p < line.Length && line[p] == 0x20) p++;
                if (p >= line.Length) break;
                var start = p;
                while (p < line.Length && line[p] != 0x20) p++;
                var token = line[start..p];
                if (!TryParseAsciiInt(token, out var value)) return null;
                fields.Add(value);
            }
            if (fields.Count == 0) return null;
            _pos = index + 2;
            return fields;
        }

        private ReadOnlySpan<byte> ReadAnsiLine()
        {
            var start = _pos;
            while (_pos < _block.Length)
            {
                if (_block[_pos] == 0x0D && _pos + 1 < _block.Length && _block[_pos + 1] == 0x0A)
                {
                    var slice = _block[start.._pos];
                    _pos += 2;
                    return slice;
                }
                _pos++;
            }
            return _block[start..];
        }

        private string ReadUnicodeLine()
        {
            var start = _pos;
            while (_block.Length - _pos >= 2)
            {
                var unit = BinaryPrimitives.ReadUInt16LittleEndian(_block.Slice(_pos, 2));
                if (unit == ParagraphSeparator)
                {
                    var textBytes = _block[start.._pos];
                    _pos += 2;
                    if (_block.Length - _pos >= 2 && _block[_pos] == 0x0D && _block[_pos + 1] == 0x0A) _pos += 2;
                    return Utf16Le.GetString(textBytes);
                }
                _pos += 2;
            }
            var endEven = start + ((_block.Length - start) & ~1);
            _pos = _block.Length;
            return Utf16Le.GetString(_block[start..endEven]);
        }

        private bool SkipOrStop(int count, RvfSkipItemKind item, int itemArg = 0)
        {
            var remaining = count;
            while (remaining > 0)
            {
                if (_pos >= _block.Length)
                {
                    Stop(item, itemArg, RvfSkipCauseKind.BlockEndedEarly);
                    return false;
                }
                var start = _pos;
                var lineEnd = -1;
                while (_pos + 1 < _block.Length)
                {
                    if (_block[_pos] == 0x0D && _block[_pos + 1] == 0x0A)
                    {
                        lineEnd = _pos;
                        _pos += 2;
                        break;
                    }
                    _pos++;
                }
                if (lineEnd < 0)
                {
                    Stop(item, itemArg, RvfSkipCauseKind.BlockEndedEarly);
                    return false;
                }
                if (IsRecordHeader(_block[start..lineEnd]))
                {
                    _pos = start;
                    Stop(item, itemArg, RvfSkipCauseKind.CrossedNextRecord);
                    return false;
                }
                remaining--;
            }
            return true;
        }

        private static bool TryParseAsciiInt(ReadOnlySpan<byte> token, out int value)
        {
            value = 0;
            if (token.Length is 0 or > 11) return false;
            foreach (var b in token)
            {
                if (b != 0x2D && b is < 0x30 or > 0x39) return false;
            }
            return int.TryParse(Encoding.ASCII.GetString(token), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        }

        private static bool IsRecordHeader(ReadOnlySpan<byte> line)
        {
            if (line.Length > MaxHeaderLength) return false;
            var nums = new int[5];
            var p = 0;
            for (var i = 0; i < 5; i++)
            {
                while (p < line.Length && line[p] == 0x20) p++;
                if (p >= line.Length) return false;
                var start = p;
                while (p < line.Length && line[p] != 0x20) p++;
                var tok = line[start..p];
                var digits = tok.Length > 0 && tok[0] == 0x2D ? tok[1..] : tok;
                if (digits.Length is 0 or > 10) return false;
                foreach (var b in digits)
                {
                    if (b is < 0x30 or > 0x39) return false;
                }
                if (!int.TryParse(Encoding.ASCII.GetString(tok), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out nums[i]))
                    return false;
            }
            while (p < line.Length && line[p] == 0x20) p++;
            if (p >= line.Length) return false;
            var tagStart = p;
            while (p < line.Length && line[p] != 0x20) p++;
            var tag = line[tagStart..p];
            var tagIsNum = true;
            foreach (var b in tag)
            {
                if (b != 0x2D && b is < 0x30 or > 0x39) { tagIsNum = false; break; }
            }
            return nums[0] >= -20 && nums[1] >= 0 && nums[2] >= -1 && nums[3] is >= 0 and <= 0xFFFF && nums[4] is >= 0 and <= 3
                && (tagIsNum || tag[0] == 0x22);
        }
    }
}
