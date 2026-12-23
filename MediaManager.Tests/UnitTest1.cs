using System.IO.Compression;
using DocumentFormat.OpenXml.Packaging;
using MediaManager.Core.Configuration;
using MediaManager.Core.Models;
using MediaManager.Core.Services;
using MediaManager.Metadata;
using MediaManager.Metadata.Providers;

namespace MediaManager.Tests;

public class UnitTest1
{
    [Fact]
    public void FindRule_ReturnsVideoRule()
    {
        var options = AppOptions.CreateDefault();
        var rule = options.FindRule(".MP4");

        Assert.NotNull(rule);
        Assert.Equal(FileCategory.Video, rule.Category);
        Assert.Equal("Ffprobe", rule.Provider);
    }

    [Fact]
    public void MetadataApplier_KeepsExistingValuesWhenResultIsEmpty()
    {
        var file = new MediaFile { Width = 1920, Height = 1080 };

        MetadataApplier.Apply(file, new MetadataResult());

        Assert.Equal(1920, file.Width);
        Assert.Equal(1080, file.Height);
    }

    [Fact]
    public async Task ImageProvider_ReturnsErrorResultForInvalidImage()
    {
        var path = Path.Combine(Path.GetTempPath(), $"invalid-{Guid.NewGuid():N}.jpg");
        await File.WriteAllTextAsync(path, "not a valid jpeg image");

        try
        {
            var result = await new ImageMetadataProvider().ExtractAsync(path);

            Assert.Null(result.Width);
            Assert.Null(result.Height);
            Assert.Contains("error", result.MetadataJson ?? "", StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ImageProvider_ReadsJpegDimensionsFromHeader()
    {
        var path = Path.Combine(Path.GetTempPath(), $"valid-{Guid.NewGuid():N}.jpg");
        byte[] bytes =
        [
            0xFF, 0xD8,
            0xFF, 0xE0, 0x00, 0x10,
            0x4A, 0x46, 0x49, 0x46, 0x00, 0x01, 0x01, 0x00, 0x00, 0x01, 0x00, 0x01, 0x00, 0x00,
            0xFF, 0xC0, 0x00, 0x0B, 0x08, 0x00, 0x64, 0x00, 0xC8, 0x01, 0x01, 0x11, 0x00,
            0xFF, 0xD9
        ];
        await File.WriteAllBytesAsync(path, bytes);

        try
        {
            var result = await new ImageMetadataProvider().ExtractAsync(path);

            Assert.Equal(200, result.Width);
            Assert.Equal(100, result.Height);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task DocumentReader_ReadsDocxText()
    {
        var path = Path.Combine(Path.GetTempPath(), $"doc-{Guid.NewGuid():N}.docx");
        using (var document = WordprocessingDocument.Create(
            path, DocumentFormat.OpenXml.WordprocessingDocumentType.Document))
        {
            var mainPart = document.AddMainDocumentPart();
            mainPart.Document = new DocumentFormat.OpenXml.Wordprocessing.Document(
                new DocumentFormat.OpenXml.Wordprocessing.Body(
                    new DocumentFormat.OpenXml.Wordprocessing.Paragraph(
                        new DocumentFormat.OpenXml.Wordprocessing.Run(
                            new DocumentFormat.OpenXml.Wordprocessing.Text("hello docx")))));
        }

        try
        {
            var result = await DocumentReader.ReadAsync(path);

            Assert.Null(result.Error);
            Assert.Contains("hello docx", result.Text, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task DocumentReader_ReadsEpubText()
    {
        var path = Path.Combine(Path.GetTempPath(), $"book-{Guid.NewGuid():N}.epub");
        using (var stream = File.Create(path))
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        {
            AddEntry(archive, "META-INF/container.xml",
                "<?xml version=\"1.0\"?><container version=\"1.0\" xmlns=\"urn:oasis:names:tc:opendocument:xmlns:container\"><rootfiles><rootfile full-path=\"content.opf\" media-type=\"application/oebps-package+xml\"/></rootfiles></container>");
            AddEntry(archive, "content.opf",
                "<?xml version=\"1.0\"?><package xmlns=\"http://www.idpf.org/2007/opf\" version=\"2.0\"><manifest><item id=\"ch1\" href=\"OEBPS/ch1.xhtml\" media-type=\"application/xhtml+xml\"/></manifest><spine><itemref idref=\"ch1\"/></spine></package>");
            AddEntry(archive, "OEBPS/ch1.xhtml",
                "<html><body><p>hello epub</p></body></html>");
        }

        try
        {
            var result = await DocumentReader.ReadAsync(path);

            Assert.Null(result.Error);
            Assert.Contains("hello epub", result.Text, StringComparison.OrdinalIgnoreCase);
            Assert.Equal(1, result.PageCount);
        }
        finally
        {
            File.Delete(path);
        }
    }

    private static void AddEntry(ZipArchive archive, string name, string content)
    {
        var entry = archive.CreateEntry(name);
        using var writer = new StreamWriter(entry.Open());
        writer.Write(content);
    }
}
