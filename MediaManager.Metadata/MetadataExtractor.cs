using System.Text.Json;
using MediaManager.Core.Configuration;
using MediaManager.Core.Services;
using MediaManager.Metadata.Providers;

namespace MediaManager.Metadata;

public sealed class MetadataExtractor : IMetadataExtractor
{
    private readonly AppOptions _options;
    private readonly Dictionary<string, IMetadataProvider> _providers;

    public MetadataExtractor(AppOptions options)
    {
        _options = options;
        _providers = new Dictionary<string, IMetadataProvider>(StringComparer.OrdinalIgnoreCase)
        {
            ["Image"] = new ImageMetadataProvider(),
            ["Pdf"] = new PdfMetadataProvider(),
            ["OpenXml"] = new OpenXmlMetadataProvider(),
            ["Ffprobe"] = new FfprobeMetadataProvider(options)
        };
    }

    public async Task<MetadataResult> ExtractAsync(string path, FileTypeRule rule, CancellationToken cancellationToken = default)
    {
        if (!_providers.TryGetValue(rule.Provider, out var provider))
        {
            return new MetadataResult();
        }

        try
        {
            return await provider.ExtractAsync(path, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            return new MetadataResult
            {
                MetadataJson = JsonSerializer.Serialize(new { provider = provider.Name, error = ex.Message })
            };
        }
    }
}
