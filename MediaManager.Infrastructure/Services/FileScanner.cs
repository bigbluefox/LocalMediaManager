using System.Diagnostics;
using System.Security.Cryptography;
using MediaManager.Core.Configuration;
using MediaManager.Core.Models;
using MediaManager.Core.Services;
using MediaManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Infrastructure.Services;

public sealed class FileScanner : IFileScanner
{
    private readonly AppOptions _options;
    private readonly IAppLogger _logger;

    public FileScanner(AppOptions options, IAppLogger logger)
    {
        _options = options;
        _logger = logger;
    }

    public Task<ScanSummary> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default)
        => Task.Run(() => ScanCore(progress, cancellationToken), cancellationToken);

    private ScanSummary ScanCore(IProgress<ScanProgress>? progress, CancellationToken cancellationToken)
    {
        var stopwatch = Stopwatch.StartNew();
        var added = 0;
        var updated = 0;
        var errors = 0;
        var skipped = 0;

        using var db = new MediaDbContext(_options);
        var roots = db.ScanRoots.Where(r => r.Enabled).ToList();
        if (roots.Count == 0)
        {
            _logger.Warning("未配置扫描目录，已取消本次扫描。请先点击“添加目录”。");
            return new ScanSummary(0, 0, 0, 1, stopwatch.Elapsed);
        }

        _logger.Info($"开始快速扫描，扫描目录数：{roots.Count}");
        foreach (var root in roots)
        {
            if (Directory.Exists(root.Path))
            {
                _logger.Info($"准备扫描目录：{root.Path}");
            }
            else
            {
                _logger.Warning($"扫描目录不存在，已跳过：{root.Path}");
                errors++;
            }
        }

        var validRoots = roots.Where(r => Directory.Exists(r.Path)).ToList();

        // 只遍历一次目录树：先收集全部路径，再用其数量作为进度总数（原先为统计数量会完整遍历两遍）
        var paths = new List<string>();
        foreach (var root in validRoots)
        {
            paths.AddRange(SafeEnumerateFiles(root.Path, cancellationToken));
        }

        var total = paths.Count;
        _logger.Info($"预计扫描文件数：{total}");

        var ruleLookup = BuildRuleLookup();
        var existing = db.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var processed = 0;

        foreach (var path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            processed++;
            progress?.Report(new ScanProgress(total, processed, path));

            if (processed == 1 || processed % 25 == 0 || processed == total)
            {
                _logger.Info($"扫描进度 {processed}/{total}：{path}");
            }

            try
            {
                var info = new FileInfo(path);
                ruleLookup.TryGetValue(info.Extension, out var rule);

                if (_options.SkipUnlistedFiles && rule == null)
                {
                    skipped++;
                    if (skipped == 1 || skipped % 100 == 0)
                    {
                        _logger.Debug($"跳过未配置类别的文件（累计 {skipped} 个）：{path}");
                    }
                    continue;
                }

                seen.Add(path);
                var hash = ShouldHash(info.Length) ? ComputeHashSafely(path) : null;

                if (existing.TryGetValue(path, out var file))
                {
                    UpdateFile(file, info, rule, hash);
                    updated++;
                    _logger.Debug($"更新文件：{path}");
                }
                else
                {
                    file = CreateFile(info, rule, hash);
                    db.Files.Add(file);
                    existing[path] = file;
                    added++;
                    _logger.Debug($"新增文件：{path}，分类：{file.Category}，大小：{file.SizeBytes} 字节");
                }
            }
            catch (Exception ex)
            {
                errors++;
                _logger.Error($"处理文件失败：{path}", ex);
            }
        }

        foreach (var root in validRoots)
        {
            root.LastScanAt = DateTime.Now;
        }

        var missing = 0;
        foreach (var file in db.Files)
        {
            if (seen.Contains(file.Path)) continue;
            file.Status = "Missing";
            missing++;
        }

        if (missing > 0) _logger.Warning($"标记为缺失的文件数：{missing}");
        if (skipped > 0) _logger.Info($"跳过未配置类别的文件数：{skipped}");

        db.SaveChanges();
        stopwatch.Stop();
        var summary = new ScanSummary(added, updated, missing, errors, stopwatch.Elapsed, skipped);
        _logger.Info($"快速扫描完成：新增 {added}，更新 {updated}，缺失 {missing}，跳过 {skipped}，错误 {errors}，耗时 {summary.Elapsed.TotalSeconds:N1}s");
        return summary;
    }

    /// <summary>
    /// 扩展名到规则的字典，替代对每个文件线性遍历全部规则；首个启用的规则优先，与 FindRule 语义一致。
    /// </summary>
    private Dictionary<string, FileTypeRule?> BuildRuleLookup()
    {
        var lookup = new Dictionary<string, FileTypeRule?>(StringComparer.OrdinalIgnoreCase);
        foreach (var rule in _options.FileTypes.Where(r => r.Enabled))
        {
            foreach (var extension in rule.Extensions)
            {
                if (!string.IsNullOrWhiteSpace(extension)) lookup.TryAdd(extension, rule);
            }
        }

        return lookup;
    }

    private IEnumerable<string> SafeEnumerateFiles(string root, CancellationToken cancellationToken)
    {
        var stack = new Stack<string>();
        stack.Push(root);

        while (stack.Count > 0)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var current = stack.Pop();

            string[] directories;
            try
            {
                directories = Directory.GetDirectories(current);
            }
            catch (Exception ex)
            {
                _logger.Warning($"读取子目录失败：{current}，{ex.Message}");
                continue;
            }

            foreach (var directory in directories)
            {
                var name = Path.GetFileName(directory);
                if (_options.ExcludedDirectories.Any(x => string.Equals(x, name, StringComparison.OrdinalIgnoreCase)))
                {
                    continue;
                }
                stack.Push(directory);
            }

            string[] files;
            try
            {
                files = Directory.GetFiles(current);
            }
            catch (Exception ex)
            {
                _logger.Warning($"读取文件列表失败：{current}，{ex.Message}");
                continue;
            }

            foreach (var file in files)
            {
                yield return file;
            }
        }
    }

    private bool ShouldHash(long length)
        => _options.CalculateHash && length > 0 && length <= _options.HashMaxBytes;

    private string? ComputeHashSafely(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return Convert.ToHexString(SHA256.HashData(stream));
        }
        catch (Exception ex)
        {
            _logger.Warning($"计算哈希失败：{path}，{ex.Message}");
            return null;
        }
    }

    private static MediaFile CreateFile(FileInfo info, FileTypeRule? rule, string? hash)
    {
        return new MediaFile
        {
            Path = info.FullName,
            FileName = info.Name,
            Extension = info.Extension.ToLowerInvariant(),
            Category = rule?.Category ?? FileCategory.Other,
            SizeBytes = info.Length,
            CreatedAt = info.CreationTime,
            ModifiedAt = info.LastWriteTime,
            LastScannedAt = DateTime.Now,
            Hash = hash
        };
    }

    private static void UpdateFile(MediaFile file, FileInfo info, FileTypeRule? rule, string? hash)
    {
        file.FileName = info.Name;
        file.Extension = info.Extension.ToLowerInvariant();
        file.Category = rule?.Category ?? FileCategory.Other;
        file.SizeBytes = info.Length;
        file.CreatedAt = info.CreationTime;
        file.ModifiedAt = info.LastWriteTime;
        file.LastScannedAt = DateTime.Now;
        file.Status = "Normal";
        file.ErrorMessage = null;
        if (hash != null) file.Hash = hash;
    }
}
