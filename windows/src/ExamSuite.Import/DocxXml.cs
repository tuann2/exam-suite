using System.Globalization;
using System.Text;
using System.Xml;

namespace ExamSuite.Import;

internal static class OoxmlNamespace
{
    public static readonly HashSet<string> Word = new(StringComparer.Ordinal)
    {
        "http://schemas.openxmlformats.org/wordprocessingml/2006/main",
        "http://purl.oclc.org/ooxml/wordprocessingml/main",
    };

    public static readonly HashSet<string> Drawing = new(StringComparer.Ordinal)
    {
        "http://schemas.openxmlformats.org/drawingml/2006/main",
        "http://purl.oclc.org/ooxml/drawingml/main",
    };

    public const string Vml = "urn:schemas-microsoft-com:vml";
    public const string MarkupCompatibility = "http://schemas.openxmlformats.org/markup-compatibility/2006";
}

internal interface IXmlEventHandler
{
    void Start(string localName, string ns, Dictionary<string, string> attributes);
    void End(string localName, string ns);
    void Text(string value);
}

/// <summary>Đọc XML bằng <see cref="XmlReader"/> an toàn: cấm DTD/thực thể, chặn độ sâu lồng và kiểm huỷ định kỳ.</summary>
internal static class LimitedXmlParser
{
    private static readonly byte[] DoctypeBytes = "<!DOCTYPE"u8.ToArray();
    private static readonly byte[] EntityBytes = "<!ENTITY"u8.ToArray();

    public static void Parse(byte[] data, string part, int maxDepth, IXmlEventHandler handler, CancellationToken ct)
    {
        var span = data.AsSpan();
        if (span.IndexOf(DoctypeBytes) >= 0 || span.IndexOf(EntityBytes) >= 0)
            throw new ImportException.InvalidXml(part, new XmlProblem.DeclaresDtd());

        var settings = new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            MaxCharactersFromEntities = 1,
        };
        try
        {
            using var ms = new MemoryStream(data, writable: false);
            using var reader = XmlReader.Create(ms, settings);
            var depth = 0;
            var elements = 0;
            while (reader.Read())
            {
                switch (reader.NodeType)
                {
                    case XmlNodeType.DocumentType or XmlNodeType.Entity or XmlNodeType.EntityReference:
                        throw new ImportException.InvalidXml(part, new XmlProblem.DeclaresDtd());
                    case XmlNodeType.Element:
                    {
                        var isEmpty = reader.IsEmptyElement;
                        depth++;
                        if (depth > maxDepth) throw new ImportException.TooDeep(part, maxDepth);
                        if (++elements % 2000 == 0) ct.ThrowIfCancellationRequested();
                        var local = reader.LocalName;
                        var ns = reader.NamespaceURI;
                        var attrs = new Dictionary<string, string>(StringComparer.Ordinal);
                        if (reader.MoveToFirstAttribute())
                        {
                            do
                            {
                                if (reader.NamespaceURI == "http://www.w3.org/2000/xmlns/" || reader.Name == "xmlns")
                                    continue;
                                if (reader.NamespaceURI == "http://schemas.openxmlformats.org/officeDocument/2006/relationships")
                                    attrs[reader.LocalName] = reader.Value;
                                else
                                    attrs.TryAdd(reader.LocalName, reader.Value);
                            }
                            while (reader.MoveToNextAttribute());
                            reader.MoveToElement();
                        }
                        handler.Start(local, ns, attrs);
                        if (isEmpty)
                        {
                            handler.End(local, ns);
                            depth--;
                        }
                        break;
                    }
                    case XmlNodeType.EndElement:
                        handler.End(reader.LocalName, reader.NamespaceURI);
                        depth--;
                        break;
                    case XmlNodeType.Text or XmlNodeType.CDATA or XmlNodeType.SignificantWhitespace:
                        handler.Text(reader.Value);
                        break;
                }
            }
        }
        catch (ImportException)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (XmlException e)
        {
            if (e.Message.Contains("DTD", StringComparison.OrdinalIgnoreCase))
                throw new ImportException.InvalidXml(part, new XmlProblem.DeclaresDtd());
            throw new ImportException.InvalidXml(part, new XmlProblem.Parser(e.Message));
        }
    }
}

internal sealed record Relationship(string Id, string Type, string Target, bool IsExternal);

internal sealed class RelationshipsHandler : IXmlEventHandler
{
    public Dictionary<string, Relationship> Relationships { get; } = new(StringComparer.Ordinal);

    public void Start(string localName, string ns, Dictionary<string, string> attributes)
    {
        if (localName != "Relationship") return;
        if (!attributes.TryGetValue("Id", out var id) || !attributes.TryGetValue("Target", out var target)) return;
        attributes.TryGetValue("Type", out var type);
        attributes.TryGetValue("TargetMode", out var mode);
        Relationships[id] = new Relationship(id, type ?? "", target, mode == "External");
    }

    public void End(string localName, string ns) { }
    public void Text(string value) { }
}

internal sealed class NumberingDefinitions
{
    public readonly record struct Level(string Format, int Start);

    public Dictionary<string, Dictionary<int, Level>> AbstractLevels { get; } = new(StringComparer.Ordinal);
    public Dictionary<int, string> NumAbstract { get; } = [];
    public Dictionary<int, Dictionary<int, Level>> Overrides { get; } = [];
    public Dictionary<int, Dictionary<int, int>> StartOverrides { get; } = [];
    public int InvalidStartCount { get; private set; }

    public static readonly NumberingDefinitions Empty = new();

    public int? ParseStart(string? raw)
    {
        if (raw is null) return null;
        if (raw.Length <= 6 && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value is >= 0 and <= 32767)
            return value;
        InvalidStartCount++;
        return null;
    }

    public Level? GetLevel(int numId, int ilvl)
    {
        Level? level = null;
        if (Overrides.TryGetValue(numId, out var ov) && ov.TryGetValue(ilvl, out var ovLevel)) level = ovLevel;
        else if (NumAbstract.TryGetValue(numId, out var abs) && AbstractLevels.TryGetValue(abs, out var absLevels) && absLevels.TryGetValue(ilvl, out var absLevel))
            level = absLevel;
        if (level is { } l && StartOverrides.TryGetValue(numId, out var so) && so.TryGetValue(ilvl, out var start))
            return l with { Start = start };
        return level;
    }
}

internal sealed class NumberingHandler : IXmlEventHandler
{
    public NumberingDefinitions Definitions { get; } = new();

    private string? _abstractId;
    private int? _numId;
    private int? _overrideLevel;
    private int? _level;
    private string _levelFormat = "decimal";
    private int _levelStart = 1;

    private static int? ParseInt(Dictionary<string, string> attrs, string key) =>
        attrs.TryGetValue(key, out var raw) && int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    public void Start(string localName, string ns, Dictionary<string, string> attributes)
    {
        if (!OoxmlNamespace.Word.Contains(ns)) return;
        attributes.TryGetValue("val", out var value);
        switch (localName)
        {
            case "abstractNum":
                attributes.TryGetValue("abstractNumId", out _abstractId);
                break;
            case "num":
                _numId = ParseInt(attributes, "numId");
                break;
            case "abstractNumId":
                if (_numId is { } nid && value is not null) Definitions.NumAbstract[nid] = value;
                break;
            case "lvlOverride":
                _overrideLevel = ParseInt(attributes, "ilvl");
                break;
            case "startOverride":
                if (_numId is { } nid2 && _overrideLevel is { } ovl && Definitions.ParseStart(value) is { } start)
                {
                    if (!Definitions.StartOverrides.TryGetValue(nid2, out var map)) Definitions.StartOverrides[nid2] = map = [];
                    map[ovl] = start;
                }
                break;
            case "lvl":
                _level = ParseInt(attributes, "ilvl");
                _levelFormat = "decimal";
                _levelStart = 1;
                break;
            case "numFmt":
                if (_level is not null && value is not null) _levelFormat = value;
                break;
            case "start":
                if (_level is not null && Definitions.ParseStart(value) is { } s) _levelStart = s;
                break;
        }
    }

    public void End(string localName, string ns)
    {
        if (!OoxmlNamespace.Word.Contains(ns)) return;
        switch (localName)
        {
            case "lvl":
                if (_level is { } lvl)
                {
                    var def = new NumberingDefinitions.Level(_levelFormat, _levelStart);
                    if (_numId is { } nid && _overrideLevel is { } ovl && ovl == lvl)
                    {
                        if (!Definitions.Overrides.TryGetValue(nid, out var map)) Definitions.Overrides[nid] = map = [];
                        map[lvl] = def;
                    }
                    else if (_abstractId is { } aid)
                    {
                        if (!Definitions.AbstractLevels.TryGetValue(aid, out var map)) Definitions.AbstractLevels[aid] = map = [];
                        map[lvl] = def;
                    }
                    _level = null;
                }
                break;
            case "lvlOverride":
                _overrideLevel = null;
                break;
            case "abstractNum":
                _abstractId = null;
                break;
            case "num":
                _numId = null;
                break;
        }
    }

    public void Text(string value) { }
}

internal readonly record struct DocxRun(string Text, bool Bold, bool Italic);

internal abstract record DocxBlockContent
{
    public sealed record Paragraph(IReadOnlyList<IReadOnlyList<DocxRun>> Lines, int? NumId, int Ilvl) : DocxBlockContent;
    public sealed record Table(IReadOnlyList<IReadOnlyList<string>> Rows) : DocxBlockContent;
}

internal sealed record DocxBlock(DocxBlockContent Content, IReadOnlyList<string> ImageRelationshipIds);

internal sealed class DocumentHandler : IXmlEventHandler
{
    private sealed class OpenRun
    {
        public readonly StringBuilder Text = new();
        public bool Bold;
        public bool Italic;
    }

    private static readonly HashSet<string> SkippedWordElements = new(StringComparer.Ordinal)
    {
        "del", "moveFrom", "instrText", "delText", "delInstrText", "pPrChange", "rPrChange", "numberingChange",
    };

    public List<DocxBlock> Blocks { get; } = [];

    private readonly Stack<(bool IsWord, string Name)> _stack = new();
    private int _skipDepth;

    private int _paragraphDepth;
    private List<List<DocxRun>> _lines = [[]];
    private List<string> _images = [];
    private int? _numId;
    private int _ilvl;
    private bool _inParagraphProperties;
    private bool _inNumberingProperties;

    private readonly List<OpenRun> _runs = [];
    private bool _inRunProperties;
    private bool _inText;

    private int _tableDepth;
    private int _tablesInsideParagraph;
    private List<IReadOnlyList<string>> _rows = [];
    private List<string> _row = [];
    private List<string> _cell = [];
    private List<string> _tableImages = [];

    public void Start(string localName, string ns, Dictionary<string, string> attributes)
    {
        if (_skipDepth > 0)
        {
            _skipDepth++;
            return;
        }
        var isWord = OoxmlNamespace.Word.Contains(ns);
        if (ns == OoxmlNamespace.MarkupCompatibility && localName == "Fallback")
        {
            _skipDepth = 1;
            return;
        }
        if (isWord && SkippedWordElements.Contains(localName))
        {
            _skipDepth = 1;
            return;
        }
        var parent = _stack.Count > 0 ? _stack.Peek() : (false, "");
        _stack.Push((isWord, localName));

        if (OoxmlNamespace.Drawing.Contains(ns) && localName == "blip")
        {
            if (attributes.TryGetValue("embed", out var id) || attributes.TryGetValue("link", out id)) AddImage(id);
            return;
        }
        if (ns == OoxmlNamespace.Vml && localName == "imagedata")
        {
            if (attributes.TryGetValue("id", out var id)) AddImage(id);
            return;
        }
        if (!isWord) return;

        switch (localName)
        {
            case "tbl":
                if (_paragraphDepth > 0 || _tablesInsideParagraph > 0) _tablesInsideParagraph++;
                else
                {
                    _tableDepth++;
                    if (_tableDepth == 1)
                    {
                        _rows = [];
                        _tableImages = [];
                    }
                }
                break;
            case "tr":
                if (_tableDepth == 1 && _tablesInsideParagraph == 0) _row = [];
                break;
            case "tc":
                if (_tableDepth == 1 && _tablesInsideParagraph == 0) _cell = [];
                break;
            case "p":
                _paragraphDepth++;
                if (_paragraphDepth == 1)
                {
                    _lines = [[]];
                    _images = [];
                    _numId = null;
                    _ilvl = 0;
                }
                else NewLine();
                break;
            case "pPr":
                _inParagraphProperties = _paragraphDepth == 1 && parent == (true, "p");
                break;
            case "numPr":
                _inNumberingProperties = _inParagraphProperties;
                break;
            case "ilvl":
                if (_inNumberingProperties && attributes.TryGetValue("val", out var iv) && int.TryParse(iv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var ilvl))
                    _ilvl = ilvl;
                break;
            case "numId":
                if (_inNumberingProperties && attributes.TryGetValue("val", out var nv) && int.TryParse(nv, NumberStyles.Integer, CultureInfo.InvariantCulture, out var nid))
                    _numId = nid;
                break;
            case "r":
                FlushRunText();
                _runs.Add(new OpenRun());
                break;
            case "rPr":
                _inRunProperties = parent == (true, "r");
                break;
            case "b":
                if (_inRunProperties && _runs.Count > 0) _runs[^1].Bold = IsOn(attributes);
                break;
            case "i":
                if (_inRunProperties && _runs.Count > 0) _runs[^1].Italic = IsOn(attributes);
                break;
            case "t":
                _inText = parent == (true, "r");
                break;
            case "tab":
                if (parent == (true, "r")) AppendText(" ");
                break;
            case "noBreakHyphen":
                if (parent == (true, "r")) AppendText("-");
                break;
            case "br" or "cr":
                if (parent == (true, "r"))
                {
                    FlushRunText();
                    NewLine();
                }
                break;
        }
    }

    public void End(string localName, string ns)
    {
        if (_skipDepth > 0)
        {
            _skipDepth--;
            return;
        }
        _stack.Pop();
        if (!OoxmlNamespace.Word.Contains(ns)) return;
        switch (localName)
        {
            case "t": _inText = false; break;
            case "rPr": _inRunProperties = false; break;
            case "r":
                FlushRunText();
                if (_runs.Count > 0) _runs.RemoveAt(_runs.Count - 1);
                break;
            case "numPr": _inNumberingProperties = false; break;
            case "pPr": _inParagraphProperties = false; break;
            case "p":
                _paragraphDepth--;
                if (_paragraphDepth == 0) FinishParagraph();
                break;
            case "tc":
                if (_tableDepth == 1 && _tablesInsideParagraph == 0)
                    _row.Add(string.Join(" ", _cell.Where(s => s.Length > 0)));
                break;
            case "tr":
                if (_tableDepth == 1 && _tablesInsideParagraph == 0) _rows.Add(_row);
                break;
            case "tbl":
                if (_tablesInsideParagraph > 0) _tablesInsideParagraph--;
                else
                {
                    if (_tableDepth == 1) Blocks.Add(new DocxBlock(new DocxBlockContent.Table(_rows), _tableImages));
                    _tableDepth--;
                }
                break;
        }
    }

    public void Text(string value)
    {
        if (_skipDepth == 0 && _inText) AppendText(value);
    }

    private static bool IsOn(Dictionary<string, string> attributes)
    {
        if (!attributes.TryGetValue("val", out var v)) return true;
        return v.ToLowerInvariant() is not ("0" or "false" or "off" or "none");
    }

    private void AppendText(string s)
    {
        if (_paragraphDepth > 0 && _runs.Count > 0) _runs[^1].Text.Append(s);
    }

    private void FlushRunText()
    {
        if (_paragraphDepth <= 0 || _runs.Count == 0 || _runs[^1].Text.Length == 0) return;
        var open = _runs[^1];
        _lines[^1].Add(new DocxRun(open.Text.ToString(), open.Bold, open.Italic));
        open.Text.Clear();
    }

    private void NewLine()
    {
        if (_paragraphDepth > 0 && _lines[^1].Count > 0) _lines.Add([]);
    }

    private void AddImage(string id)
    {
        if (_paragraphDepth > 0) _images.Add(id);
        else if (_tableDepth > 0) _tableImages.Add(id);
    }

    private void FinishParagraph()
    {
        FlushRunText();
        if (_tableDepth > 0)
        {
            var text = string.Join(" ", _lines.Select(l => string.Concat(l.Select(r => r.Text))));
            _cell.Add(TextNormalizer.TrimWhitespace(text));
            _tableImages.AddRange(_images);
        }
        else
        {
            while (_lines.Count > 1 && _lines[^1].Count == 0) _lines.RemoveAt(_lines.Count - 1);
            Blocks.Add(new DocxBlock(new DocxBlockContent.Paragraph(_lines, _numId == 0 ? null : _numId, _ilvl), _images));
        }
        _lines = [[]];
        _images = [];
    }
}
