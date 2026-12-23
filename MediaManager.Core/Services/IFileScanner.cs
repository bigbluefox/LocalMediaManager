namespace MediaManager.Core.Services;

public sealed record ScanProgress(int Total, int Processed, string CurrentPath);

public interface IFileScanner
{
    Task<ScanSummary> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default);
}

public sealed record ScanSummary(int Added, int Updated, int Missing, int Errors, TimeSpan Elapsed, int Skipped = 0);
