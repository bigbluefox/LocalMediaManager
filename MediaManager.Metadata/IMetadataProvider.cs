using MediaManager.Core.Services;

namespace MediaManager.Metadata;

public interface IMetadataProvider
{
    string Name { get; }
    Task<MetadataResult> ExtractAsync(string path, CancellationToken cancellationToken = default);
}
