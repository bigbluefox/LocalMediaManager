using MediaManager.Core.Models;
using MediaManager.Core.Services;
using MediaManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Infrastructure.Services;

public sealed class FileManager : IFileManager
{
    private readonly AppOptionsHolder _holder;
    private readonly IAppLogger _logger;

    public FileManager(AppOptionsHolder holder, IAppLogger logger)
    {
        _holder = holder;
        _logger = logger;
    }

    public Task<bool> RenameAsync(string fileId, string newFileName, CancellationToken cancellationToken = default)
    {
        using var db = new MediaDbContext(_holder.Options);
        var file = db.Files.FirstOrDefault(f => f.Id == fileId);
        if (file == null || string.IsNullOrWhiteSpace(newFileName)) return Task.FromResult(false);

        var directory = Path.GetDirectoryName(file.Path);
        if (string.IsNullOrEmpty(directory)) return Task.FromResult(false);

        var target = NextAvailablePath(Path.Combine(directory, newFileName));
        _logger.Info($"准备重命名：{file.Path} -> {target}");
        return ExecuteAsync(db, file, "Rename", file.Path, target, () => File.Move(file.Path, target), _logger);
    }

    public Task<bool> MoveAsync(string fileId, string targetDirectory, CancellationToken cancellationToken = default)
    {
        using var db = new MediaDbContext(_holder.Options);
        var file = db.Files.FirstOrDefault(f => f.Id == fileId);
        if (file == null || string.IsNullOrWhiteSpace(targetDirectory)) return Task.FromResult(false);

        Directory.CreateDirectory(targetDirectory);
        var target = NextAvailablePath(Path.Combine(targetDirectory, file.FileName));
        _logger.Info($"准备迁移：{file.Path} -> {target}");
        return ExecuteAsync(db, file, "Move", file.Path, target, () => File.Move(file.Path, target), _logger);
    }

    public Task<bool> ArchiveAsync(string fileId, string archiveId, CancellationToken cancellationToken = default)
    {
        using var db = new MediaDbContext(_holder.Options);
        var file = db.Files.FirstOrDefault(f => f.Id == fileId);
        var archive = db.ArchiveFolders.FirstOrDefault(a => a.Id == archiveId);
        if (file == null || archive == null) return Task.FromResult(false);

        Directory.CreateDirectory(archive.Path);
        var target = NextAvailablePath(Path.Combine(archive.Path, file.FileName));
        _logger.Info($"准备归档到“{archive.Name}”：{file.Path} -> {target}");

        return ExecuteAsync(db, file, "Archive", file.Path, target, () =>
        {
            File.Move(file.Path, target);
            file.ArchiveId = archive.Id;
            file.IsArchived = true;
        }, _logger);
    }

    private static async Task<bool> ExecuteAsync(
        MediaDbContext db,
        MediaFile file,
        string operation,
        string oldPath,
        string newPath,
        Action action,
        IAppLogger logger)
    {
        var log = new FileOperation
        {
            FileId = file.Id,
            Operation = operation,
            OldPath = oldPath,
            NewPath = newPath
        };

        try
        {
            action();
            file.Path = newPath;
            file.FileName = Path.GetFileName(newPath);
            file.ModifiedAt = File.GetLastWriteTime(newPath);
            log.Success = true;
            await db.SaveChangesAsync();
            logger.Info($"{operation}成功：{oldPath} -> {newPath}");
            return true;
        }
        catch (Exception ex)
        {
            log.Success = false;
            log.ErrorMessage = ex.Message;
            db.FileOperations.Add(log);
            await db.SaveChangesAsync();
            logger.Error($"{operation}失败：{oldPath} -> {newPath}", ex);
            return false;
        }
    }

    private static string NextAvailablePath(string path)
    {
        if (!File.Exists(path)) return path;

        var directory = Path.GetDirectoryName(path) ?? "";
        var name = Path.GetFileNameWithoutExtension(path);
        var extension = Path.GetExtension(path);

        for (var i = 1; ; i++)
        {
            var candidate = Path.Combine(directory, $"{name}_{i}{extension}");
            if (!File.Exists(candidate)) return candidate;
        }
    }
}
