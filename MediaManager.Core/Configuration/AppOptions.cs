using MediaManager.Core.Models;

namespace MediaManager.Core.Configuration;

public sealed class FileTypeRule
{
    public string Name { get; set; } = "";
    public string[] Extensions { get; set; } = [];
    public FileCategory Category { get; set; } = FileCategory.Other;
    public string Provider { get; set; } = "None";
    public bool Enabled { get; set; } = true;
}

public sealed class AppOptions
{
    public string DatabasePath { get; set; } = "media.db";
    public string ArchiveRoot { get; set; } = "Archive";
    public string LogDirectory { get; set; } = "logs";
    public int PageSize { get; set; } = 100;
    public string? FfprobePath { get; set; }
    public bool CalculateHash { get; set; } = true;
    public bool SkipUnlistedFiles { get; set; } = true;
    public long HashMaxBytes { get; set; } = 512L * 1024 * 1024;
    public string[] ExcludedDirectories { get; set; } =
    [
        "bin", "obj", "node_modules", ".git", ".svn", "$RECYCLE.BIN", "System Volume Information"
    ];

    public List<FileTypeRule> FileTypes { get; set; } = [];

    public static AppOptions CreateDefault()
    {
        var options = new AppOptions();
        options.FileTypes.AddRange(
        [
            new FileTypeRule { Name = "视频", Extensions = [".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".m4v", ".webm"], Category = FileCategory.Video, Provider = "Ffprobe" },
            new FileTypeRule { Name = "音频", Extensions = [".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma"], Category = FileCategory.Audio, Provider = "Ffprobe" },
            new FileTypeRule { Name = "图片", Extensions = [".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic"], Category = FileCategory.Image, Provider = "Image" },
            new FileTypeRule { Name = "文档", Extensions = [".pdf"], Category = FileCategory.Document, Provider = "Pdf" },
            new FileTypeRule { Name = "Office 文档", Extensions = [".docx", ".xlsx", ".pptx"], Category = FileCategory.Document, Provider = "OpenXml" },
            new FileTypeRule { Name = "旧版 Office/WPS", Extensions = [".doc", ".xls", ".ppt", ".wps", ".et", ".dps"], Category = FileCategory.Document, Provider = "None" },
            new FileTypeRule { Name = "电子书", Extensions = [".epub", ".mobi", ".azw3"], Category = FileCategory.EBook, Provider = "None" },
            new FileTypeRule { Name = "压缩包", Extensions = [".zip", ".rar", ".7z", ".tar", ".gz"], Category = FileCategory.Archive, Provider = "None" }
        ]);
        return options;
    }

    public FileTypeRule? FindRule(string extension)
    {
        if (string.IsNullOrWhiteSpace(extension)) return null;
        return FileTypes.FirstOrDefault(r =>
            r.Enabled && r.Extensions.Any(e => string.Equals(e, extension, StringComparison.OrdinalIgnoreCase)));
    }
}
