using System.Text.Json;
using MediaManager.Core.Services;

namespace MediaManager.Metadata.Providers;

public sealed class ImageMetadataProvider : IMetadataProvider
{
    public string Name => "Image";

    public Task<MetadataResult> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        var result = new MetadataResult();
        cancellationToken.ThrowIfCancellationRequested();

        try
        {
            var (width, height, error) = ImageHeaderReader.Read(path);
            if (error != null)
            {
                result.MetadataJson = Error(error);
                return Task.FromResult(result);
            }

            result.Width = width;
            result.Height = height;
            return Task.FromResult(result);
        }
        catch (Exception ex)
        {
            result.MetadataJson = Error($"{ex.GetType().Name}: {ex.Message}");
            return Task.FromResult(result);
        }
    }

    private string Error(string message)
        => JsonSerializer.Serialize(new { provider = Name, error = message });
}
