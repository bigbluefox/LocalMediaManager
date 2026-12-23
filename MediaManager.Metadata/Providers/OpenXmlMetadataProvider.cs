using DocumentFormat.OpenXml.Packaging;
using MediaManager.Core.Services;

namespace MediaManager.Metadata.Providers;

public sealed class OpenXmlMetadataProvider : IMetadataProvider
{
    public string Name => "OpenXml";

    public Task<MetadataResult> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new MetadataResult();
        var (title, author) = ReadProperties(path, Path.GetExtension(path).ToLowerInvariant());
        result.Title = title;
        result.Author = author;

        return Task.FromResult(result);
    }

    private static (string? Title, string? Author) ReadProperties(string path, string extension)
    {
        switch (extension)
        {
            case ".docx":
                using (var document = WordprocessingDocument.Open(path, false))
                {
                    return (document.PackageProperties.Title, document.PackageProperties.Creator);
                }
            case ".xlsx":
                using (var document = SpreadsheetDocument.Open(path, false))
                {
                    return (document.PackageProperties.Title, document.PackageProperties.Creator);
                }
            case ".pptx":
                using (var document = PresentationDocument.Open(path, false))
                {
                    return (document.PackageProperties.Title, document.PackageProperties.Creator);
                }
            default:
                throw new NotSupportedException($"不支持的 OpenXml 类型：{extension}");
        }
    }
}
