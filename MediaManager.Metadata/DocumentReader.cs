using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Spreadsheet;
using DocumentFormat.OpenXml.Wordprocessing;
using UglyToad.PdfPig;

namespace MediaManager.Metadata;

public sealed record DocumentReadResult(string Text, int? PageCount, string? Error);

public static class DocumentReader
{
    private const int MaxCharacters = 500_000;
    private const int MaxPdfPages = 300;

    public static Task<DocumentReadResult> ReadAsync(string path, CancellationToken cancellationToken = default)
        => Task.Run(() => Read(path, cancellationToken), cancellationToken);

    private static DocumentReadResult Read(string path, CancellationToken cancellationToken)
    {
        if (!File.Exists(path)) return Error("文件不存在或已被移动。");

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".pdf" => ReadPdf(path, cancellationToken),
                ".docx" => ReadDocx(path, cancellationToken),
                ".xlsx" => ReadXlsx(path, cancellationToken),
                ".pptx" => ReadPptx(path, cancellationToken),
                ".epub" => ReadEpub(path, cancellationToken),
                _ => Error("该格式暂不支持内置阅读，可使用“用默认程序打开”。")
            };
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex)
        {
            return Error($"读取失败：{ex.Message}");
        }
    }

    private static DocumentReadResult ReadPdf(string path, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var truncated = false;
        var pageCount = 0;

        using var document = PdfDocument.Open(path);
        foreach (var page in document.GetPages().Take(MaxPdfPages))
        {
            cancellationToken.ThrowIfCancellationRequested();
            pageCount++;
            truncated |= Append(builder, page.Text);
        }

        return Finish(builder, pageCount, truncated);
    }

    private static DocumentReadResult ReadDocx(string path, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var truncated = false;

        using var document = WordprocessingDocument.Open(path, false);
        var body = document.MainDocumentPart?.Document?.Body;
        if (body == null) return Error("DOCX 文档内容为空或已损坏。");

        foreach (var paragraph in body.Descendants<Paragraph>())
        {
            cancellationToken.ThrowIfCancellationRequested();
            truncated |= Append(builder, paragraph.InnerText);
        }

        return Finish(builder, null, truncated);
    }

    private static DocumentReadResult ReadXlsx(string path, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var truncated = false;

        using var document = SpreadsheetDocument.Open(path, false);
        var workbookPart = document.WorkbookPart;
        if (workbookPart?.Workbook == null) return Error("XLSX 文档内容为空或已损坏。");

        var sharedStrings = workbookPart.SharedStringTablePart?.SharedStringTable
            ?.Elements<SharedStringItem>()
            .Select(item => item.InnerText)
            .ToList() ?? new List<string>();

        var sheets = workbookPart.Workbook.Sheets?.Elements<Sheet>().ToList()
            ?? new List<DocumentFormat.OpenXml.Spreadsheet.Sheet>();
        foreach (var sheet in sheets)
        {
            cancellationToken.ThrowIfCancellationRequested();
            truncated |= Append(builder, $"工作表：{sheet.Name?.Value ?? sheet.Id?.Value}");

            if (sheet.Id?.Value == null ||
                workbookPart.GetPartById(sheet.Id.Value) is not WorksheetPart worksheetPart)
            {
                continue;
            }

            if (worksheetPart.Worksheet == null) continue;

            foreach (var row in worksheetPart.Worksheet.Descendants<Row>())
            {
                cancellationToken.ThrowIfCancellationRequested();
                var values = new List<string>();
                foreach (var cell in row.Elements<Cell>())
                {
                    var value = GetCellValue(cell, sharedStrings);
                    if (!string.IsNullOrWhiteSpace(value)) values.Add(value);
                }

                if (values.Count > 0) truncated |= Append(builder, string.Join("\t", values));
            }
        }

        return Finish(builder, sheets.Count, truncated);
    }

    private static DocumentReadResult ReadPptx(string path, CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        var truncated = false;
        var slideCount = 0;

        using var document = PresentationDocument.Open(path, false);
        var slideParts = document.PresentationPart?.SlideParts ?? Array.Empty<DocumentFormat.OpenXml.Packaging.SlidePart>();
        foreach (var slidePart in slideParts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            slideCount++;
            truncated |= Append(builder, $"幻灯片 {slideCount}");

            if (slidePart.Slide == null) continue;

            foreach (var text in slidePart.Slide.Descendants<DocumentFormat.OpenXml.Drawing.Text>())
            {
                truncated |= Append(builder, text.Text);
            }
        }

        return Finish(builder, slideCount, truncated);
    }

    private static DocumentReadResult ReadEpub(string path, CancellationToken cancellationToken)
    {
        using var archive = ZipFile.OpenRead(path);
        var containerEntry = archive.GetEntry("META-INF/container.xml");
        if (containerEntry == null) return Error("EPUB 缺少 container.xml，无法解析。");

        string opfPath;
        using (var reader = new StreamReader(containerEntry.Open()))
        {
            var container = XDocument.Parse(reader.ReadToEnd());
            XNamespace containerNs = "urn:oasis:names:tc:opendocument:xmlns:container";
            opfPath = container.Descendants(containerNs + "rootfile")
                .FirstOrDefault()?.Attribute("full-path")?.Value ?? "";
        }

        if (string.IsNullOrWhiteSpace(opfPath)) return Error("EPUB 未声明内容文件（OPF）。");

        var opfEntry = archive.GetEntry(opfPath)
            ?? archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(Path.GetFileName(opfPath), StringComparison.OrdinalIgnoreCase));
        if (opfEntry == null) return Error($"EPUB 内容文件不存在：{opfPath}");

        XNamespace opfNs = "http://www.idpf.org/2007/opf";
        XDocument opf;
        using (var reader = new StreamReader(opfEntry.Open()))
        {
            opf = XDocument.Parse(reader.ReadToEnd());
        }

        var manifest = opf.Descendants(opfNs + "manifest")
            .Elements(opfNs + "item")
            .ToDictionary(
                item => item.Attribute("id")?.Value ?? "",
                item => item.Attribute("href")?.Value ?? "");

        var spine = opf.Descendants(opfNs + "spine")
            .Elements(opfNs + "itemref")
            .Select(item => item.Attribute("idref")?.Value ?? "")
            .Where(id => manifest.ContainsKey(id))
            .ToList();

        if (spine.Count == 0) return Error("EPUB 没有可阅读的章节。");

        var builder = new StringBuilder();
        var truncated = false;
        var baseDirectory = Path.GetDirectoryName(opfPath.Replace('\\', '/')) ?? "";

        foreach (var id in spine)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var href = Uri.UnescapeDataString(manifest[id].Split('#')[0]);
            var entryPath = CombineZipPath(baseDirectory, href);
            var entry = archive.GetEntry(entryPath)
                ?? archive.Entries.FirstOrDefault(e => e.FullName.EndsWith(entryPath, StringComparison.OrdinalIgnoreCase));
            if (entry == null) continue;

            using var reader = new StreamReader(entry.Open());
            truncated |= Append(builder, StripHtml(reader.ReadToEnd()));
        }

        return Finish(builder, spine.Count, truncated);
    }

    private static string GetCellValue(Cell cell, IReadOnlyList<string> sharedStrings)
    {
        var raw = cell.CellValue?.InnerText;
        if (string.IsNullOrWhiteSpace(raw)) return cell.InnerText;

        var dataType = cell.DataType?.Value;

        if (dataType == CellValues.SharedString && int.TryParse(raw, out var index))
            return index >= 0 && index < sharedStrings.Count ? sharedStrings[index] : raw;

        if (dataType == CellValues.InlineString) return cell.InnerText;

        return raw;
    }

    private static string CombineZipPath(string baseDirectory, string href)
    {
        var clean = href.Replace('\\', '/').TrimStart('/');
        return string.IsNullOrEmpty(baseDirectory) ? clean : $"{baseDirectory.TrimEnd('/')}/{clean}";
    }

    private static string StripHtml(string html)
    {
        var text = Regex.Replace(html, @"<(script|style)[^>]*>.*?</\1>", " ",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"</p>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, "<[^>]+>", " ");
        text = WebUtility.HtmlDecode(text);
        text = Regex.Replace(text, @"[ \t]+", " ");
        text = Regex.Replace(text, @"\s*\n\s*", "\n");
        return text.Trim();
    }

    private static bool Append(StringBuilder builder, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        if (builder.Length >= MaxCharacters) return true;

        var remaining = MaxCharacters - builder.Length;
        if (text.Length > remaining)
        {
            builder.Append(text, 0, remaining);
            builder.AppendLine();
            return true;
        }

        builder.AppendLine(text);
        return false;
    }

    private static DocumentReadResult Finish(StringBuilder builder, int? pageCount, bool truncated)
    {
        if (truncated)
            builder.AppendLine($"（内容超过 {MaxCharacters:N0} 字符，已截断）");

        return new DocumentReadResult(builder.ToString().Trim(), pageCount, null);
    }

    private static DocumentReadResult Error(string message)
        => new("", null, message);
}
