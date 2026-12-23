using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using MediaManager.Core.Configuration;
using MediaManager.Core.Services;

namespace MediaManager.Metadata.Providers;

public sealed class FfprobeMetadataProvider : IMetadataProvider
{
    private readonly AppOptions _options;

    public FfprobeMetadataProvider(AppOptions options)
    {
        _options = options;
    }

    public string Name => "Ffprobe";

    public async Task<MetadataResult> ExtractAsync(string path, CancellationToken cancellationToken = default)
    {
        var executable = ExecutableLocator.Resolve(_options.FfprobePath, "ffprobe");
        if (executable == null)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var fallback = ShellMetadataReader.Read(path);
            return HasAnyValue(fallback)
                ? fallback
                : new MetadataResult
                {
                    MetadataJson = JsonSerializer.Serialize(new
                    {
                        provider = Name,
                        error = "未找到 ffprobe，且 Windows 属性未提供可用元数据。请在 appsettings.json 中配置 FfprobePath，或将 ffprobe 加入 PATH。"
                    })
                };
        }

        var startInfo = new ProcessStartInfo(executable)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true
        };
        startInfo.ArgumentList.Add("-v");
        startInfo.ArgumentList.Add("error");
        startInfo.ArgumentList.Add("-show_format");
        startInfo.ArgumentList.Add("-show_streams");
        startInfo.ArgumentList.Add("-of");
        startInfo.ArgumentList.Add("json");
        startInfo.ArgumentList.Add(path);

        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("无法启动 ffprobe");
        var json = await process.StandardOutput.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        var errorText = await process.StandardError.ReadToEndAsync(cancellationToken).ConfigureAwait(false);
        await process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        if (process.ExitCode != 0)
        {
            return new MetadataResult
            {
                MetadataJson = JsonSerializer.Serialize(new
                {
                    provider = Name,
                    error = string.IsNullOrWhiteSpace(errorText) ? $"ffprobe 退出码 {process.ExitCode}" : errorText.Trim()
                })
            };
        }

        var result = new MetadataResult { MetadataJson = json };
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.TryGetProperty("format", out var format))
        {
            if (format.TryGetProperty("duration", out var duration) &&
                double.TryParse(duration.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var seconds))
            {
                result.DurationMs = (long)(seconds * 1000);
            }

            if (format.TryGetProperty("bit_rate", out var bitrate) &&
                long.TryParse(bitrate.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var rate))
            {
                result.Bitrate = rate;
            }

            if (format.TryGetProperty("tags", out var tags))
            {
                result.Title = GetString(tags, "title");
                result.Author = GetString(tags, "artist") ?? GetString(tags, "author");
            }
        }

        if (!root.TryGetProperty("streams", out var streams)) return result;

        foreach (var stream in streams.EnumerateArray())
        {
            var codecType = GetString(stream, "codec_type");
            if (string.Equals(codecType, "video", StringComparison.OrdinalIgnoreCase))
            {
                result.Width = GetInt(stream, "width") ?? result.Width;
                result.Height = GetInt(stream, "height") ?? result.Height;
                result.Codec = GetString(stream, "codec_name") ?? result.Codec;
                result.FrameRate = ParseFrameRate(GetString(stream, "avg_frame_rate") ?? "") ?? result.FrameRate;
            }
            else if (string.Equals(codecType, "audio", StringComparison.OrdinalIgnoreCase))
            {
                result.Codec ??= GetString(stream, "codec_name");
                result.SampleRate = GetInt(stream, "sample_rate") ?? result.SampleRate;
                result.Channels = GetInt(stream, "channels") ?? result.Channels;
            }
        }

        return result;
    }

    private static string? GetString(JsonElement element, string name)
        => element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? GetInt(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return null;

        if (value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var number))
            return number;

        if (value.ValueKind == JsonValueKind.String &&
            int.TryParse(value.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out number))
            return number;

        return null;
    }

    private static bool HasAnyValue(MetadataResult result)
        => result.DurationMs.HasValue ||
           result.Width.HasValue ||
           result.Height.HasValue ||
           result.FrameRate.HasValue ||
           result.Bitrate.HasValue ||
           result.SampleRate.HasValue ||
           result.Channels.HasValue ||
           result.PageCount.HasValue ||
           result.Codec != null ||
           result.Title != null ||
           result.Author != null;

    private static double? ParseFrameRate(string value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;

        var parts = value.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out var denominator) &&
            denominator != 0)
        {
            return numerator / denominator;
        }

        return double.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var result) ? result : null;
    }
}
