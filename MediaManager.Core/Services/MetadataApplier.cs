using MediaManager.Core.Models;

namespace MediaManager.Core.Services;

public static class MetadataApplier
{
    public static void Apply(MediaFile file, MetadataResult result)
    {
        file.DurationMs = result.DurationMs ?? file.DurationMs;
        file.Width = result.Width ?? file.Width;
        file.Height = result.Height ?? file.Height;
        file.FrameRate = result.FrameRate ?? file.FrameRate;
        file.Codec = result.Codec ?? file.Codec;
        file.Bitrate = result.Bitrate ?? file.Bitrate;
        file.SampleRate = result.SampleRate ?? file.SampleRate;
        file.Channels = result.Channels ?? file.Channels;
        file.PageCount = result.PageCount ?? file.PageCount;
        file.Title = result.Title ?? file.Title;
        file.Author = result.Author ?? file.Author;
        file.MetadataJson = result.MetadataJson ?? file.MetadataJson;
    }
}
