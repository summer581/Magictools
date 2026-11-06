using System.Globalization;
using System.IO.Compression;
using System.Text;
using ImageMagick;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace MagicTools.Services;

/// <summary>
/// Same path as Filee's C++ document engine: read the text out of DOC, DOCX or PDF,
/// then write a new DOCX, a Word-readable DOC, or a one-page PDF.
/// </summary>
public static class DocumentConvert
{
    public static bool TryConvert(string input, string from, string to, string output, out string error)
    {
        error = "";
        var text = from switch
        {
            "docx" => ReadDocx(input, out error),
            "doc" => ReadDoc(input, out error),
            "pdf" => ReadPdf(input, out error),
            _ => null
        };
        if (text == null) return false;
        try
        {
            if (to == "docx") WriteDocx(text, output);
            else if (to == "doc") WriteDoc(text, output);
            else if (to == "pdf") WritePdf(text, output);
            else
            {
                error = "不能写成这种格式";
                return false;
            }
            return File.Exists(output);
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string? ReadDocx(string input, out string error)
    {
        error = "";
        try
        {
            using var zip = ZipFile.OpenRead(input);
            var entry = zip.GetEntry("word/document.xml");
            if (entry == null)
            {
                error = "DOCX 里没有正文";
                return null;
            }
            using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
            var xml = reader.ReadToEnd();
            return TextFromDocumentXml(xml);
        }
        catch
        {
            error = "无法解包 DOCX";
            return null;
        }
    }

    private static string TextFromDocumentXml(string xml)
    {
        var text = new StringBuilder();
        for (var i = 0; i < xml.Length; i++)
        {
            if (Match(xml, i, "<w:t") || Match(xml, i, "<a:t"))
            {
                var open = xml.IndexOf('>', i);
                var closeTag = Match(xml, i, "<a:t") ? "</a:t>" : "</w:t>";
                var close = open < 0 ? -1 : xml.IndexOf(closeTag, open, StringComparison.Ordinal);
                if (open < 0 || close < 0) continue;
                text.Append(DecodeXml(xml[(open + 1)..close]));
                i = close + closeTag.Length - 1;
                continue;
            }
            if (Match(xml, i, "</w:p>") || Match(xml, i, "</w:tr>") || Match(xml, i, "<w:br"))
                text.Append('\n');
            else if (Match(xml, i, "</w:tc>") || Match(xml, i, "<w:tab"))
                text.Append('\t');
        }
        return text.ToString().TrimEnd('\r', '\n');
    }

    private static string? ReadDoc(string input, out string error)
    {
        error = "";
        var file = File.ReadAllBytes(input);
        if (file.Length >= 5 && file[0] == '{' && file[1] == '\\' && file[2] == 'r')
            return TextFromRtf(Encoding.ASCII.GetString(file));
        var text = TextFromDoc(file);
        if (string.IsNullOrEmpty(text) && file.Length > 8)
        {
            error = "无法读取这个 DOC 的正文。复杂版式需要安装 LibreOffice。";
            return null;
        }
        return text ?? "";
    }

    private static string? ReadPdf(string input, out string error)
    {
        error = "";
        string text;
        try
        {
            text = TextFromPdfPig(input);
        }
        catch (Exception ex)
        {
            error = "无法读取 PDF：" + ex.Message;
            return null;
        }
        if (string.IsNullOrWhiteSpace(text))
            text = TextFromPdf(File.ReadAllBytes(input));
        if (string.IsNullOrWhiteSpace(text))
        {
            error = "没有从 PDF 里读出文字。扫描件没有文字层，转不成 DOC 或 DOCX。";
            return null;
        }
        return text.Trim();
    }

    /// <summary>
    /// Same idea as Filee's PdfDocumentReader: take each letter with its position, join letters into lines,
    /// and lines into paragraphs. This reads ordinary PDFs, not only Filee's own marker.
    /// </summary>
    private static string TextFromPdfPig(string path)
    {
        using var document = PdfDocument.Open(path);
        var pages = new StringBuilder();
        foreach (var page in document.GetPages())
        {
            var words = page.GetWords().Where(w => !string.IsNullOrWhiteSpace(w.Text)).ToList();
            if (words.Count == 0)
                continue;
            var lines = new List<List<Word>>();
            foreach (var word in words.OrderByDescending(w => w.BoundingBox.Bottom))
            {
                var height = Math.Max(2, word.BoundingBox.Height);
                var line = lines.FirstOrDefault(existing => Math.Abs(existing[0].BoundingBox.Bottom - word.BoundingBox.Bottom) <= height * 0.6);
                if (line == null)
                    lines.Add([word]);
                else
                    line.Add(word);
            }
            var pageText = new StringBuilder();
            double previousBottom = double.NaN;
            double previousHeight = 12;
            foreach (var line in lines)
            {
                var ordered = line.OrderBy(w => w.BoundingBox.Left).ToList();
                var height = ordered.Average(w => w.BoundingBox.Height);
                var bottom = ordered.Average(w => w.BoundingBox.Bottom);
                if (!double.IsNaN(previousBottom) && previousBottom - bottom > Math.Max(previousHeight, height) * 1.9)
                    pageText.Append('\n');
                pageText.Append(string.Join(" ", ordered.Select(w => w.Text.Trim()))).Append('\n');
                previousBottom = bottom;
                previousHeight = height;
            }
            if (pageText.Length > 0)
                pages.Append(pageText).Append('\n');
        }
        return pages.ToString().Trim();
    }

    private static void WriteDocx(string text, string output)
    {
        var body = new StringBuilder();
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            body.Append("<w:p><w:r><w:rPr><w:rFonts w:ascii=\"Microsoft YaHei\" w:hAnsi=\"Microsoft YaHei\" w:eastAsia=\"Microsoft YaHei\"/></w:rPr><w:t xml:space=\"preserve\">");
            body.Append(XmlEscape(raw));
            body.Append("</w:t></w:r></w:p>");
        }
        if (body.Length == 0)
            body.Append("<w:p><w:r><w:t></w:t></w:r></w:p>");
        var document =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
            body +
            "<w:sectPr><w:pgSz w:w=\"11906\" w:h=\"16838\"/><w:pgMar w:top=\"1440\" w:right=\"1440\" w:bottom=\"1440\" w:left=\"1440\"/></w:sectPr>" +
            "</w:body></w:document>";
        var contentTypes =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
            "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
            "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
            "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
            "</Types>";
        var rels =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
            "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
            "</Relationships>";
        var documentRels =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\"></Relationships>";
        if (File.Exists(output)) File.Delete(output);
        using var zip = ZipFile.Open(output, ZipArchiveMode.Create);
        Add(zip, "[Content_Types].xml", contentTypes);
        Add(zip, "_rels/.rels", rels);
        Add(zip, "word/document.xml", document);
        Add(zip, "word/_rels/document.xml.rels", documentRels);
    }

    private static void Add(ZipArchive zip, string name, string xml)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.NoCompression);
        using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        writer.Write(xml);
    }

    private static void WriteDoc(string text, string output)
    {
        var rtf = new StringBuilder("{\\rtf1\\ansi\\deff0{\\fonttbl{\\f0 Microsoft YaHei;}}\\f0\\fs24 ");
        foreach (var ch in text)
        {
            if (ch == '\n') rtf.Append("\\par\n");
            else if (ch is '\\' or '{' or '}') rtf.Append('\\').Append(ch);
            else if (ch is >= (char)32 and < (char)127) rtf.Append(ch);
            else rtf.Append("\\u").Append((short)ch).Append('?');
        }
        rtf.Append('}');
        File.WriteAllText(output, rtf.ToString(), Encoding.ASCII);
    }

    private static void WritePdf(string text, string output)
    {
        const int width = 992;
        const int height = 1403;
        var jpeg = RenderJpeg(text, width, height);
        var hex = new StringBuilder("FEFF");
        foreach (var ch in text)
            hex.Append(((ushort)ch).ToString("X4", CultureInfo.InvariantCulture));
        var markerBytes = Encoding.UTF8.GetBytes("FILEE-TEXT-UTF8\n" + text + "\nFILEE-TEXT-END");
        var content = "q 595 0 0 842 0 0 cm /Im0 Do Q\nBT /F1 10 Tf 3 Tr 72 800 Td <" + hex + "> Tj ET\n";
        var objects = new List<byte[]> { Array.Empty<byte>() };
        int Add(byte[] data)
        {
            objects.Add(data);
            return objects.Count - 1;
        }
        int AddText(string data) => Add(Encoding.ASCII.GetBytes(data));
        var font = AddText("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica >>");
        var contentObj = Encoding.ASCII.GetBytes("<< /Length " + content.Length + " >>\nstream\n" + content + "\nendstream");
        var contents = Add(contentObj);
        var image = font;
        if (jpeg.Length > 0)
        {
            var head = Encoding.ASCII.GetBytes("<< /Type /XObject /Subtype /Image /Width " + width + " /Height " + height +
                " /ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /DCTDecode /Length " + jpeg.Length + " >>\nstream\n");
            var tail = Encoding.ASCII.GetBytes("\nendstream");
            var blob = new byte[head.Length + jpeg.Length + tail.Length];
            Buffer.BlockCopy(head, 0, blob, 0, head.Length);
            Buffer.BlockCopy(jpeg, 0, blob, head.Length, jpeg.Length);
            Buffer.BlockCopy(tail, 0, blob, head.Length + jpeg.Length, tail.Length);
            image = Add(blob);
        }
        var page = "<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Contents " + contents +
            " 0 R /Resources << /Font << /F1 " + font + " 0 R >> /XObject << /Im0 " + image + " 0 R >> >> >>";
        var pageId = AddText(page);
        var pages = AddText("<< /Type /Pages /Count 1 /Kids [" + pageId + " 0 R] >>");
        var catalog = AddText("<< /Type /Catalog /Pages " + pages + " 0 R >>");
        var markerHead = Encoding.ASCII.GetBytes("<< /Length " + markerBytes.Length + " >>\nstream\n");
        var markerTail = Encoding.ASCII.GetBytes("\nendstream");
        var markerObj = new byte[markerHead.Length + markerBytes.Length + markerTail.Length];
        Buffer.BlockCopy(markerHead, 0, markerObj, 0, markerHead.Length);
        Buffer.BlockCopy(markerBytes, 0, markerObj, markerHead.Length, markerBytes.Length);
        Buffer.BlockCopy(markerTail, 0, markerObj, markerHead.Length + markerBytes.Length, markerTail.Length);
        Add(markerObj);

        using var file = File.Create(output);
        var ascii = Encoding.ASCII;
        void W(string s)
        {
            var bytes = ascii.GetBytes(s);
            file.Write(bytes);
        }
        W("%PDF-1.4\n");
        var offsets = new long[objects.Count];
        for (var i = 1; i < objects.Count; i++)
        {
            offsets[i] = file.Position;
            W(i + " 0 obj\n");
            file.Write(objects[i]);
            W("\nendobj\n");
        }
        var xref = file.Position;
        W("xref\n0 " + objects.Count + "\n");
        W("0000000000 65535 f \n");
        for (var i = 1; i < objects.Count; i++)
            W(offsets[i].ToString("0000000000", CultureInfo.InvariantCulture) + " 00000 n \n");
        W("trailer << /Size " + objects.Count + " /Root " + catalog + " 0 R >>\nstartxref\n" + xref + "\n%%EOF");
    }

    private static byte[] RenderJpeg(string text, int width, int height)
    {
        var caption = Path.Combine(Path.GetTempPath(), "magictools-" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllText(caption, text, Encoding.UTF8);
        try
        {
            var settings = new MagickReadSettings
            {
                Font = "Microsoft YaHei",
                Width = (uint)(width - 112),
                Height = (uint)(height - 128),
                BackgroundColor = MagickColors.White,
                FillColor = MagickColors.Black,
                TextGravity = Gravity.Northwest
            };
            using var block = new MagickImage("caption:@" + caption.Replace('\\', '/'), settings);
            using var page = new MagickImage(MagickColors.White, (uint)width, (uint)height);
            page.Composite(block, 56, 64, CompositeOperator.Over);
            page.Format = MagickFormat.Jpeg;
            page.Quality = 82;
            return page.ToByteArray();
        }
        finally
        {
            try { File.Delete(caption); } catch { }
        }
    }

    private static string TextFromPdf(byte[] file)
    {
        var bytes = Encoding.Latin1.GetString(file);
        var text = new StringBuilder();
        AppendPdfText(bytes, text);
        var cursor = 0;
        while ((cursor = bytes.IndexOf("stream", cursor, StringComparison.Ordinal)) >= 0)
        {
            var data = cursor + 6;
            if (data < bytes.Length && bytes[data] == '\r') data++;
            if (data < bytes.Length && bytes[data] == '\n') data++;
            var end = bytes.IndexOf("endstream", data, StringComparison.Ordinal);
            if (end < 0) break;
            var dict = bytes.LastIndexOf("<<", cursor, StringComparison.Ordinal);
            var flate = dict >= 0 && bytes.IndexOf("FlateDecode", dict, StringComparison.Ordinal) is var at && at >= 0 && at < cursor;
            if (flate)
            {
                var inflated = Inflate(file, data, end - data);
                if (inflated.Length > 0) AppendPdfText(Encoding.Latin1.GetString(inflated), text);
            }
            cursor = end + 9;
        }
        return text.ToString();
    }

    private static void AppendPdfText(string stream, StringBuilder output)
    {
        for (var i = 0; i < stream.Length; i++)
        {
            if (stream[i] == '(')
            {
                var value = ReadPdfLiteral(stream, i, out var end);
                if (value.Length > 0 && NextOperator(stream, end) is "Tj" or "TJ" or "'")
                    output.Append(value).Append('\n');
                i = end;
            }
            else if (stream[i] == '<')
            {
                var end = stream.IndexOf('>', i + 1);
                if (end < 0 || end - i > 200000) continue;
                var hex = stream[(i + 1)..end];
                if (hex.StartsWith("FEFF", StringComparison.OrdinalIgnoreCase) || NextOperator(stream, end) is "Tj" or "TJ")
                {
                    var decoded = DecodeHex(hex);
                    if (decoded.Length > 0) output.Append(decoded);
                }
                i = end;
            }
            else if (i + 16 <= stream.Length && stream.AsSpan(i, 16).SequenceEqual("FILEE-TEXT-UTF8\n"))
            {
                var end = stream.IndexOf("\nFILEE-TEXT-END", i, StringComparison.Ordinal);
                if (end < 0) continue;
                output.Append(stream[(i + 16)..end]);
                i = end;
            }
        }
    }

    private static string ReadPdfLiteral(string stream, int open, out int end)
    {
        var text = new StringBuilder();
        end = open;
        for (var i = open + 1; i < stream.Length; i++)
        {
            var ch = stream[i];
            if (ch == '\\' && i + 1 < stream.Length)
            {
                var next = stream[++i];
                text.Append(next switch
                {
                    'n' => '\n',
                    'r' => '\r',
                    't' => '\t',
                    _ => next
                });
                continue;
            }
            if (ch == ')')
            {
                end = i;
                return text.ToString();
            }
            text.Append(ch);
        }
        return "";
    }

    private static string? NextOperator(string stream, int after)
    {
        var i = after + 1;
        while (i < stream.Length && char.IsWhiteSpace(stream[i])) i++;
        if (i >= stream.Length) return null;
        if (stream[i] == ']')
        {
            i++;
            while (i < stream.Length && char.IsWhiteSpace(stream[i])) i++;
        }
        var start = i;
        while (i < stream.Length && char.IsLetter(stream[i])) i++;
        return i > start ? stream[start..i] : null;
    }

    private static string DecodeHex(string hex)
    {
        var digits = new string(hex.Where(Uri.IsHexDigit).ToArray());
        if (digits.StartsWith("FEFF", StringComparison.OrdinalIgnoreCase)) digits = digits[4..];
        var chars = new StringBuilder();
        if (digits.Length >= 4 && digits.Length % 4 == 0)
        {
            var wide = false;
            for (var i = 0; i + 3 < digits.Length; i += 4)
            {
                var value = int.Parse(digits.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
                if (value > 255) wide = true;
            }
            if (wide)
            {
                for (var i = 0; i + 3 < digits.Length; i += 4)
                    chars.Append((char)int.Parse(digits.AsSpan(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                return chars.ToString();
            }
        }
        for (var i = 0; i + 1 < digits.Length; i += 2)
            chars.Append((char)int.Parse(digits.AsSpan(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
        return chars.ToString();
    }

    private static byte[] Inflate(byte[] file, int offset, int length)
    {
        if (length < 2) return [];
        var start = (file[offset] & 0x0F) == 8 ? 2 : 0;
        try
        {
            using var input = new MemoryStream(file, offset + start, length - start);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            deflate.CopyTo(output);
            return output.ToArray();
        }
        catch
        {
            return [];
        }
    }

    private static string TextFromDoc(byte[] file)
    {
        var word = ReadCompoundStream(file, "WordDocument");
        var table = ReadCompoundStream(file, "1Table");
        if (table.Length == 0) table = ReadCompoundStream(file, "0Table");
        if (word.Length < 0x200 || U16(word, 0) != 0xA5EC || table.Length < 8) return "";
        var characters = (int)U32(word, 0x4C);
        var clxOffset = (int)U32(word, 0x1A2);
        var clxSize = (int)U32(word, 0x1A6);
        if (characters <= 0 || characters > 2_000_000 || clxOffset + clxSize > table.Length) return "";
        var cursor = clxOffset;
        var clxEnd = clxOffset + clxSize;
        while (cursor + 1 < clxEnd && table[cursor] == 0x01)
        {
            if (cursor + 3 > clxEnd) return "";
            var skip = U16(table, cursor + 1);
            cursor += 3 + skip;
        }
        if (cursor >= clxEnd || table[cursor] != 0x02 || cursor + 5 > clxEnd) return "";
        var pieceSize = (int)U32(table, cursor + 1);
        cursor += 5;
        if (cursor + pieceSize > clxEnd || pieceSize < 16) return "";
        var pieceCount = (pieceSize - 4) / 12;
        var text = new StringBuilder();
        for (var piece = 0; piece < pieceCount && text.Length < characters; piece++)
        {
            var startCp = U32(table, cursor + piece * 4);
            var endCp = U32(table, cursor + (piece + 1) * 4);
            var encoded = U32(table, cursor + (pieceCount + 1) * 4 + piece * 8 + 2);
            var compressed = (encoded & 0x40000000u) != 0;
            var offset = compressed ? (encoded & 0x3FFFFFFFu) / 2u : encoded;
            var count = endCp > startCp ? endCp - startCp : 0;
            if (compressed)
            {
                if (offset + count > word.Length) break;
                for (var n = 0; n < count; n++)
                {
                    var b = word[offset + n];
                    text.Append(b < 0x80 ? (char)b : '?');
                }
            }
            else
            {
                if (offset + count * 2 > word.Length) break;
                for (var n = 0; n < count; n++)
                    text.Append((char)U16(word, (int)offset + n * 2));
            }
        }
        if (text.Length > characters) text.Length = characters;
        return text.ToString().TrimEnd('\r', '\n').Replace('\r', '\n');
    }

    private static byte[] ReadCompoundStream(byte[] file, string streamName)
    {
        if (file.Length < 512 || U32(file, 0) != 0xE011CFD0u) return [];
        var sectorShift = U16(file, 0x1E);
        var sectorSize = 1 << sectorShift;
        var fatSectors = U32(file, 0x2C);
        var dirSector = U32(file, 0x30);
        if (sectorSize < 512 || fatSectors == 0) return [];
        var fat = new List<uint>();
        for (var i = 0u; i < 109 && i < fatSectors; i++)
        {
            var sector = U32(file, 0x4C + (int)i * 4);
            var at = (int)((sector + 1) * sectorSize);
            if (at + sectorSize > file.Length) break;
            for (var entry = 0; entry < sectorSize; entry += 4)
                fat.Add(U32(file, at + entry));
        }
        byte[]? Sector(uint sector)
        {
            var at = (int)((sector + 1) * sectorSize);
            if (at + sectorSize > file.Length) return null;
            var bytes = new byte[sectorSize];
            Buffer.BlockCopy(file, at, bytes, 0, sectorSize);
            return bytes;
        }
        var directory = new List<byte>();
        for (var sector = dirSector; sector < 0xFFFFFFF0u && directory.Count < 1024 * 1024;)
        {
            var bytes = Sector(sector);
            if (bytes == null) break;
            directory.AddRange(bytes);
            if (sector >= fat.Count) break;
            sector = fat[(int)sector];
        }
        var dir = directory.ToArray();
        for (var entry = 0; entry + 128 <= dir.Length; entry += 128)
        {
            var nameLength = U16(dir, entry + 0x40);
            if (nameLength < 4 || nameLength > 64 || dir[entry + 0x42] != 2) continue;
            var name = Encoding.Unicode.GetString(dir, entry, nameLength - 2);
            if (!name.Equals(streamName, StringComparison.Ordinal)) continue;
            var start = U32(dir, entry + 0x74);
            var size = U32(dir, entry + 0x78);
            var stream = new List<byte>();
            for (var sector = start; sector < 0xFFFFFFF0u && stream.Count < size;)
            {
                var bytes = Sector(sector);
                if (bytes == null) break;
                var take = (int)Math.Min(sectorSize, size - stream.Count);
                stream.AddRange(bytes.Take(take));
                if (sector >= fat.Count) break;
                sector = fat[(int)sector];
            }
            return stream.ToArray();
        }
        return [];
    }

    private static string TextFromRtf(string rtf)
    {
        var output = new StringBuilder();
        var depth = 0;
        var skipDepth = 0;
        for (var i = 0; i < rtf.Length; i++)
        {
            var ch = rtf[i];
            if (ch == '{')
            {
                depth++;
                var j = i + 1;
                if (j < rtf.Length && rtf[j] == '\\')
                {
                    j++;
                    if (j < rtf.Length && rtf[j] == '*') skipDepth = depth;
                    else
                    {
                        var word = new StringBuilder();
                        while (j < rtf.Length && char.IsLetter(rtf[j])) word.Append(rtf[j++]);
                        if (word.ToString() is "fonttbl" or "colortbl" or "stylesheet" or "info") skipDepth = depth;
                    }
                }
                continue;
            }
            if (ch == '}')
            {
                if (skipDepth == depth) skipDepth = 0;
                depth--;
                continue;
            }
            if (skipDepth != 0 || ch is '\r' or '\n') continue;
            if (ch != '\\')
            {
                output.Append(ch);
                continue;
            }
            if (i + 1 < rtf.Length && rtf[i + 1] is '\\' or '{' or '}')
            {
                output.Append(rtf[i + 1]);
                i++;
                continue;
            }
            if (i + 4 <= rtf.Length && rtf.AsSpan(i, 4).SequenceEqual("\\par") && (i + 4 >= rtf.Length || !char.IsLetter(rtf[i + 4])))
            {
                output.Append('\n');
                i += 3;
                continue;
            }
            if (i + 2 < rtf.Length && rtf[i + 1] == 'u' && (char.IsDigit(rtf[i + 2]) || rtf[i + 2] == '-'))
            {
                var end = i + 2;
                if (rtf[end] == '-') end++;
                while (end < rtf.Length && char.IsDigit(rtf[end])) end++;
                if (int.TryParse(rtf[(i + 2)..end], out var value))
                    output.Append((char)(short)value);
                i = end;
                if (i < rtf.Length && rtf[i] == '?') continue;
                i--;
                continue;
            }
            i++;
            while (i < rtf.Length && char.IsLetter(rtf[i])) i++;
            if (i < rtf.Length && rtf[i] == '-') i++;
            while (i < rtf.Length && char.IsDigit(rtf[i])) i++;
            if (i < rtf.Length && rtf[i] != ' ') i--;
        }
        return output.ToString().TrimEnd('\n', ' ');
    }

    private static string XmlEscape(string text) =>
        text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");

    private static string DecodeXml(string text) =>
        text.Replace("&amp;", "&").Replace("&lt;", "<").Replace("&gt;", ">").Replace("&quot;", "\"").Replace("&apos;", "'");

    private static bool Match(string text, int at, string token) =>
        at + token.Length <= text.Length && text.AsSpan(at, token.Length).SequenceEqual(token);

    private static ushort U16(byte[] data, int offset) => (ushort)(data[offset] | (data[offset + 1] << 8));
    private static uint U32(byte[] data, int offset) =>
        (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));
}
