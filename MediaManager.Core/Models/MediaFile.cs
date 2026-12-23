using System.ComponentModel.DataAnnotations.Schema;

namespace MediaManager.Core.Models;

public enum FileCategory
{
    Other,
    Video,
    Audio,
    Image,
    Document,
    Archive,
    EBook
}

public sealed class MediaFile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Path { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Extension { get; set; } = "";
    public FileCategory Category { get; set; }
    public long SizeBytes { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime ModifiedAt { get; set; }
    public DateTime LastScannedAt { get; set; }
    public string? Hash { get; set; }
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
    public string? ArchiveId { get; set; }
    public bool IsArchived { get; set; }
    public string Status { get; set; } = "Normal";
    public string? ErrorMessage { get; set; }

    [NotMapped]
    public double SizeMb => SizeBytes / 1024.0 / 1024.0;

    [NotMapped]
    public double? DurationSeconds => DurationMs.HasValue ? DurationMs.Value / 1000.0 : null;

    [NotMapped]
    public double? BitrateKbps => Bitrate.HasValue ? Bitrate.Value / 1000.0 : null;

    [NotMapped]
    public string? Resolution => Width.HasValue && Height.HasValue ? $"{Width.Value}x{Height.Value}" : null;
}
