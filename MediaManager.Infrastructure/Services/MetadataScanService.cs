using System.Text.Json;
using MediaManager.Core.Configuration;
using MediaManager.Core.Services;
using MediaManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Infrastructure.Services;

public sealed class MetadataScanService
{
    private readonly AppOptions _options;
    private readonly IMetadataExtractor _extractor;
    private readonly IAppLogger _logger;

    public MetadataScanService(AppOptions options, IMetadataExtractor extractor, IAppLogger logger)
    {
        _options = options;
        _extractor = extractor;
        _logger = logger;
    }

    public async Task<int> ScanAsync(IProgress<ScanProgress>? progress = null, CancellationToken cancellationToken = default)
    {
        using var db = new MediaDbContext(_options);
        var files = await db.Files
            .Where(f => f.Status == "Normal" || f.Status == "MetaError")
            .ToListAsync(cancellationToken);

        var ffprobePath = ExecutableLocator.Resolve(_options.FfprobePath, "ffprobe");
        if (ffprobePath == null)
        {
            _logger.Warning("未找到 ffprobe，音视频文件将尝试通过 Windows 属性读取基础元数据。可在 appsettings.json 中配置 FfprobePath 以获取更完整的元数据。");
        }
        else
        {
            _logger.Info($"使用 ffprobe：{ffprobePath}");
        }

        _logger.Info($"开始深度元数据扫描，待处理文件数：{files.Count}");
        var processed = 0;
        var current = 0;

        foreach (var file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            current++;
            progress?.Report(new ScanProgress(files.Count, current, file.Path));

            var rule = _options.FindRule(file.Extension);
            if (rule == null || string.Equals(rule.Provider, "None", StringComparison.OrdinalIgnoreCase))
            {
                _logger.Debug($"跳过元数据提取（无可用 Provider）：{file.Path}");
                continue;
            }

            _logger.Debug($"提取元数据：{file.Path}，Provider：{rule.Provider}");
            var result = await _extractor.ExtractAsync(file.Path, rule, cancellationToken).ConfigureAwait(false);
            MetadataApplier.Apply(file, result);

            if (!File.Exists(file.Path))
            {
                file.Status = "Missing";
                _logger.Warning($"文件已不存在，标记为缺失：{file.Path}");
            }
            else if (TryReadError(result.MetadataJson, out var error))
            {
                file.Status = "MetaError";
                file.ErrorMessage = error;
                _logger.Warning($"元数据提取失败：{file.Path}，{error}");
            }
            else
            {
                file.Status = "Normal";
                file.ErrorMessage = null;
                if (TryReadError(file.MetadataJson, out _)) file.MetadataJson = null;
                _logger.Debug($"元数据提取成功：{file.Path}");
            }

            processed++;
            if (processed % 25 == 0 || processed == files.Count)
            {
                _logger.Info($"元数据进度 {processed}/{files.Count}：{file.Path}");
            }
            if (processed % 50 == 0)
            {
                await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
        }

        await db.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        _logger.Info($"深度元数据扫描完成，已处理 {processed} 个文件");
        return processed;
    }

    private static bool TryReadError(string? metadataJson, out string error)
    {
        error = "";
        if (string.IsNullOrWhiteSpace(metadataJson)) return false;

        try
        {
            using var document = JsonDocument.Parse(metadataJson);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;

            if (document.RootElement.TryGetProperty("error", out var value) &&
                value.ValueKind == JsonValueKind.String)
            {
                error = value.GetString() ?? metadataJson;
                return true;
            }

            return false;
        }
        catch (JsonException)
        {
            error = metadataJson;
            return true;
        }
    }
}
