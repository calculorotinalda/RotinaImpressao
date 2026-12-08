using System.Globalization;
using System.Text;

namespace RotinaImpressao.Services;

/// <summary>
/// Pure managed PDF 1.4 writer for technical diagnostic reports with A4 multi-page support,
/// WinAnsi Portuguese character encoding, colored banners, badges, and wrapped paragraphs.
/// </summary>
public sealed class PdfDocumentBuilder
{
    private const float PageWidth = 595.28f;  // A4 pt
    private const float PageHeight = 841.89f; // A4 pt
    private const float Margin = 42f;
    private const float ContentWidth = PageWidth - (Margin * 2);

    private readonly List<StringBuilder> _pages = new();
    private StringBuilder _current = new();
    private float _cursorY;

    public PdfDocumentBuilder()
    {
        StartNewPage();
    }

    public void StartNewPage()
    {
        _current = new StringBuilder();
        _pages.Add(_current);
        _cursorY = PageHeight - Margin;
    }

    private void EnsureSpace(float neededHeight)
    {
        if (_cursorY - neededHeight < Margin + 24f)
        {
            StartNewPage();
        }
    }

    public void AddHeaderBanner(string title, string subtitle, string rightMeta)
    {
        const float bannerHeight = 68f;
        float topY = PageHeight - Margin;
        float rectY = topY - bannerHeight;

        // Dark navy banner (#0B192C)
        AppendRect(Margin, rectY, ContentWidth, bannerHeight, 0.043f, 0.098f, 0.173f, fill: true);
        // Electric blue bottom accent stripe (#00A8FF)
        AppendRect(Margin, rectY, ContentWidth, 3.5f, 0.0f, 0.659f, 1.0f, fill: true);

        AppendText(title, Margin + 16, topY - 27, 17, bold: true, 1f, 1f, 1f);
        AppendText(subtitle, Margin + 16, topY - 45, 9.5f, bold: false, 0.65f, 0.85f, 1f);
        AppendText(rightMeta, Margin + ContentWidth - 165, topY - 27, 8.5f, bold: false, 0.82f, 0.90f, 0.98f);

        _cursorY = rectY - 18f;
    }

    public void AddSectionTitle(string title)
    {
        EnsureSpace(30f);
        _cursorY -= 4f;
        AppendText(title, Margin, _cursorY, 12f, bold: true, 0.05f, 0.14f, 0.28f);
        _cursorY -= 5f;
        AppendLine(Margin, _cursorY, Margin + ContentWidth, _cursorY, 0.0f, 0.55f, 0.95f, 1.0f);
        _cursorY -= 14f;
    }

    public void AddKpiRow(params (string Label, string Value, (float R, float G, float B) Accent)[] items)
    {
        if (items.Length == 0) return;
        const float boxHeight = 46f;
        const float gap = 8f;
        EnsureSpace(boxHeight + 12f);

        float boxWidth = (ContentWidth - gap * (items.Length - 1)) / items.Length;
        float y = _cursorY - boxHeight;

        for (int i = 0; i < items.Length; i++)
        {
            float x = Margin + i * (boxWidth + gap);
            AppendRect(x, y, boxWidth, boxHeight, 0.95f, 0.97f, 0.99f, fill: true);
            AppendRect(x, y + boxHeight - 3f, boxWidth, 3f, items[i].Accent.R, items[i].Accent.G, items[i].Accent.B, fill: true);
            AppendText(Truncate(items[i].Label, 24), x + 8, y + boxHeight - 16, 8f, bold: false, 0.35f, 0.42f, 0.52f);
            AppendText(Truncate(items[i].Value, 22), x + 8, y + 11, 12.5f, bold: true, 0.07f, 0.12f, 0.20f);
        }

        _cursorY = y - 14f;
    }

    public void AddKeyValueLine(string label, string value)
    {
        EnsureSpace(16f);
        AppendText(label + ":", Margin, _cursorY, 9.2f, bold: true, 0.20f, 0.27f, 0.36f);
        var wrapped = WrapText(value, 74);
        for (int i = 0; i < wrapped.Count; i++)
        {
            if (i > 0) EnsureSpace(13f);
            AppendText(wrapped[i], Margin + 140, _cursorY, 9.2f, bold: false, 0.12f, 0.16f, 0.22f);
            _cursorY -= 13.5f;
        }
    }

    public void AddCheckRow(string checkName, bool passed, string status, string details)
    {
        var detailLines = WrapText(details, 62);
        float rowHeight = Math.Max(20f, 12f + detailLines.Count * 11f);
        EnsureSpace(rowHeight + 6f);

        float badgeY = _cursorY - 11f;
        if (passed)
            AppendRect(Margin, badgeY, 44f, 13f, 0.08f, 0.62f, 0.36f, fill: true);
        else
            AppendRect(Margin, badgeY, 44f, 13f, 0.84f, 0.22f, 0.24f, fill: true);

        AppendText(passed ? "OK" : "ALERTA", Margin + (passed ? 14f : 6f), badgeY + 3.5f, 7.5f, bold: true, 1f, 1f, 1f);
        AppendText(Truncate(checkName, 36), Margin + 52f, _cursorY - 8f, 9.2f, bold: true, 0.10f, 0.15f, 0.24f);
        AppendText(Truncate(status, 30), Margin + 250f, _cursorY - 8f, 8.8f, bold: false, 0.25f, 0.33f, 0.44f);

        _cursorY -= 19f;
        foreach (var line in detailLines)
        {
            AppendText(line, Margin + 52f, _cursorY, 8.3f, bold: false, 0.36f, 0.42f, 0.50f);
            _cursorY -= 11f;
        }
        AppendLine(Margin, _cursorY + 3f, Margin + ContentWidth, _cursorY + 3f, 0.88f, 0.91f, 0.95f, 0.5f);
        _cursorY -= 6f;
    }

    public void AddFindingCard(string severity, string category, string title, string description, string cause, string solution)
    {
        var descLines = WrapText(description, 88);
        var causeLines = WrapText("Causa provavel: " + cause, 88);
        var solLines = WrapText("Solucao recomendada: " + solution, 88);

        float cardHeight = 26f + (descLines.Count + causeLines.Count + solLines.Count) * 11.5f + 12f;
        EnsureSpace(cardHeight + 10f);

        float bottomY = _cursorY - cardHeight;
        var (r, g, b) = severity.ToUpperInvariant() switch
        {
            "CRITICAL" => (0.85f, 0.15f, 0.18f),
            "HIGH" => (0.90f, 0.36f, 0.10f),
            "MEDIUM" => (0.85f, 0.60f, 0.05f),
            _ => (0.05f, 0.48f, 0.85f)
        };

        AppendRect(Margin, bottomY, ContentWidth, cardHeight, 0.97f, 0.98f, 0.995f, fill: true);
        AppendRect(Margin, bottomY, 4f, cardHeight, r, g, b, fill: true);

        float y = _cursorY - 15f;
        AppendText($"[{severity.ToUpperInvariant()} | {category}]  {Truncate(title, 72)}", Margin + 12f, y, 9.5f, bold: true, r, g, b);
        y -= 14f;

        foreach (var l in descLines)
        {
            AppendText(l, Margin + 12f, y, 8.5f, bold: false, 0.15f, 0.20f, 0.28f);
            y -= 11.5f;
        }
        foreach (var l in causeLines)
        {
            AppendText(l, Margin + 12f, y, 8.4f, bold: false, 0.35f, 0.40f, 0.48f);
            y -= 11.5f;
        }
        foreach (var l in solLines)
        {
            AppendText(l, Margin + 12f, y, 8.5f, bold: true, 0.06f, 0.38f, 0.24f);
            y -= 11.5f;
        }

        _cursorY = bottomY - 10f;
    }

    public void AddParagraph(string text)
    {
        var lines = WrapText(text, 94);
        foreach (var l in lines)
        {
            EnsureSpace(14f);
            AppendText(l, Margin, _cursorY, 9.2f, bold: false, 0.16f, 0.22f, 0.30f);
            _cursorY -= 13f;
        }
        _cursorY -= 4f;
    }

    public byte[] BuildBytes()
    {
        // Add consistent footers to every page
        for (int i = 0; i < _pages.Count; i++)
        {
            var page = _pages[i];
            var footerY = 24f;
            page.AppendFormat(CultureInfo.InvariantCulture, "0.82 0.86 0.92 RG 0.5 w {0:F2} {1:F2} m {2:F2} {1:F2} l S\n", Margin, footerY + 11f, Margin + ContentWidth);
            AppendTextTo(page, "RotinaImpressao - Professional Printer Management | Relatorio Tecnico de Diagnostico", Margin, footerY, 7.8f, false, 0.45f, 0.50f, 0.58f);
            AppendTextTo(page, $"Pagina {i + 1} de {_pages.Count}", Margin + ContentWidth - 65f, footerY, 7.8f, false, 0.45f, 0.50f, 0.58f);
        }

        // Assemble PDF objects
        // Obj 1: Catalog
        // Obj 2: Pages
        // Obj 3: Font F1 (Helvetica / WinAnsiEncoding)
        // Obj 4: Font F2 (Helvetica-Bold / WinAnsiEncoding)
        // For each page i:
        //   Page obj = 5 + i*2
        //   Content stream obj = 6 + i*2
        var objects = new List<byte[]>();
        objects.Add(Ascii("<< /Type /Catalog /Pages 2 0 R >>"));

        var kids = string.Join(" ", Enumerable.Range(0, _pages.Count).Select(i => $"{5 + i * 2} 0 R"));
        objects.Add(Ascii($"<< /Type /Pages /Kids [ {kids} ] /Count {_pages.Count} >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>"));

        for (int i = 0; i < _pages.Count; i++)
        {
            int contentObjId = 6 + i * 2;
            objects.Add(Ascii(
                $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {PageWidth.ToString("F2", CultureInfo.InvariantCulture)} {PageHeight.ToString("F2", CultureInfo.InvariantCulture)}] " +
                $"/Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents {contentObjId} 0 R >>"));

            var streamBytes = Encoding.GetEncoding(1252).GetBytes(_pages[i].ToString());
            var header = Ascii($"<< /Length {streamBytes.Length} >>\nstream\n");
            var footer = Ascii("\nendstream");
            var combined = new byte[header.Length + streamBytes.Length + footer.Length];
            Buffer.BlockCopy(header, 0, combined, 0, header.Length);
            Buffer.BlockCopy(streamBytes, 0, combined, header.Length, streamBytes.Length);
            Buffer.BlockCopy(footer, 0, combined, header.Length + streamBytes.Length, footer.Length);
            objects.Add(combined);
        }

        using var ms = new MemoryStream();
        WriteAscii(ms, "%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        var offsets = new List<long> { 0 };
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            WriteAscii(ms, $"{i + 1} 0 obj\n");
            ms.Write(objects[i], 0, objects[i].Length);
            WriteAscii(ms, "\nendobj\n");
        }

        long xrefOffset = ms.Position;
        WriteAscii(ms, $"xref\n0 {objects.Count + 1}\n");
        WriteAscii(ms, "0000000000 65535 f \n");
        for (int i = 1; i <= objects.Count; i++)
        {
            WriteAscii(ms, $"{offsets[i]:D10} 00000 n \n");
        }

        WriteAscii(ms, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefOffset}\n%%EOF\n");
        return ms.ToArray();
    }

    static PdfDocumentBuilder()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
    }

    private void AppendRect(float x, float y, float w, float h, float r, float g, float b, bool fill)
    {
        _current.AppendFormat(CultureInfo.InvariantCulture,
            "{0:F3} {1:F3} {2:F3} rg {3:F2} {4:F2} {5:F2} {6:F2} re {7}\n",
            r, g, b, x, y, w, h, fill ? "f" : "S");
    }

    private void AppendLine(float x1, float y1, float x2, float y2, float r, float g, float b, float width)
    {
        _current.AppendFormat(CultureInfo.InvariantCulture,
            "{0:F3} {1:F3} {2:F3} RG {3:F2} w {4:F2} {5:F2} m {6:F2} {7:F2} l S\n",
            r, g, b, width, x1, y1, x2, y2);
    }

    private void AppendText(string text, float x, float y, float size, bool bold, float r, float g, float b) =>
        AppendTextTo(_current, text, x, y, size, bold, r, g, b);

    private static void AppendTextTo(StringBuilder sb, string text, float x, float y, float size, bool bold, float r, float g, float b)
    {
        var escaped = EscapePdfText(text);
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "BT {0} {1:F1} Tf {2:F3} {3:F3} {4:F3} rg {5:F2} {6:F2} Td ({7}) Tj ET\n",
            bold ? "/F2" : "/F1", size, r, g, b, x, y, escaped);
    }

    private static string EscapePdfText(string input)
    {
        if (string.IsNullOrEmpty(input)) return string.Empty;
        var win1252 = Encoding.GetEncoding(1252);
        var bytes = win1252.GetBytes(input);
        var sb = new StringBuilder(bytes.Length + 16);
        foreach (var b in bytes)
        {
            if (b == '(' || b == ')' || b == '\\')
            {
                sb.Append('\\').Append((char)b);
            }
            else if (b >= 32 && b <= 126)
            {
                sb.Append((char)b);
            }
            else if (b >= 128)
            {
                sb.Append('\\').Append(Convert.ToString(b, 8).PadLeft(3, '0'));
            }
            else
            {
                sb.Append(' ');
            }
        }
        return sb.ToString();
    }

    private static List<string> WrapText(string text, int maxCharsPerLine)
    {
        var result = new List<string>();
        if (string.IsNullOrWhiteSpace(text)) return result;

        var words = text.Replace("\r", "").Replace("\n", " ").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var current = new StringBuilder();
        foreach (var word in words)
        {
            if (current.Length + word.Length + 1 > maxCharsPerLine && current.Length > 0)
            {
                result.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) current.Append(' ');
            current.Append(word);
        }
        if (current.Length > 0) result.Add(current.ToString());
        return result;
    }

    private static string Truncate(string s, int max) =>
        s.Length <= max ? s : s[..(max - 1)] + "...";

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static void WriteAscii(Stream s, string text)
    {
        var bytes = Encoding.ASCII.GetBytes(text);
        s.Write(bytes, 0, bytes.Length);
    }
}
