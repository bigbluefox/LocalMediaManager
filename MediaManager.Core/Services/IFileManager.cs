namespace MediaManager.Core.Services;

public interface IFileManager
{
    Task<bool> RenameAsync(string fileId, string newFileName, CancellationToken cancellationToken = default);
    Task<bool> MoveAsync(string fileId, string targetDirectory, CancellationToken cancellationToken = default);
    Task<bool> ArchiveAsync(string fileId, string archiveId, CancellationToken cancellationToken = default);
}
