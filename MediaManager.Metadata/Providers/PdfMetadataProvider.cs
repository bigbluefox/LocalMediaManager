using MediaManager.Core.Services;
using UglyToad.PdfPig;

namespace MediaManager.Metadata.Providers;

public sealed class PdfMetadataProvider : IMetadataProvider
{
    public string Name => "Pdf";

    public Task<MetadataResult> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var result = new MetadataResult();

        using var document = PdfDocument.Open(path);
        result.PageCount = document.NumberOfPages;
        result.Title = document.Information.Title;
        result.Author = document.Information.Author;

        return Task.FromResult(result);
    }
}
