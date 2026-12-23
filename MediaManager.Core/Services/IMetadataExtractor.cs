using MediaManager.Core.Configuration;

namespace MediaManager.Core.Services;

public sealed class MetadataResult
{
    public long? DurationMs { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public double? FrameRate { get; set; }
    public string? Codec { get; set; }
    public long? Bitrate { get; set; }
    public int? SampleRate { get; set; }
    public int? Channels { get; set; }
    public int? PageCount { get; set; }
    public string? Title { get; set; }
    public string? Author { get; set; }
    public string? MetadataJson { get; set; }
}

public interface IMetadataExtractor
{
    Task<MetadataResult> ExtractAsync(string path, FileTypeRule rule, CancellationToken cancellationToken = default);
}
