using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using MediaManager.Core.Services;

namespace MediaManager.Metadata.Providers;

internal static class ShellMetadataReader
{
    public static MetadataResult Read(string path)
    {
        var result = new MetadataResult();
        if (!OperatingSystem.IsWindows()) return result;

        var fullPath = Path.GetFullPath(path);
        var folderPath = Path.GetDirectoryName(fullPath);
        var fileName = Path.GetFileName(fullPath);
        if (string.IsNullOrWhiteSpace(folderPath) || string.IsNullOrWhiteSpace(fileName)) return result;

        object? shell = null;
        object? folder = null;
        object? item = null;

        try
        {
            var shellType = Type.GetTypeFromProgID("Shell.Application");
            if (shellType == null) return result;

            shell = Activator.CreateInstance(shellType);
            if (shell == null) return result;

            folder = Invoke(shell, "NameSpace", folderPath);
            if (folder == null) return result;

            item = Invoke(folder, "ParseName", fileName);
            if (item == null) return result;

            var durationTicks = GetLong(item, "System.Media.Duration");
            if (durationTicks.HasValue && durationTicks.Value > 0)
                result.DurationMs = durationTicks.Value / 10_000;

            result.Width = GetInt(item, "System.Video.FrameWidth");
            result.Height = GetInt(item, "System.Video.FrameHeight");
            result.FrameRate = GetDouble(item, "System.Video.FrameRate");

            result.Bitrate = GetLong(item, "System.Video.EncodingBitrate")
                ?? GetLong(item, "System.Audio.EncodingBitrate")
                ?? GetLong(item, "System.Media.EncodingBitrate");

            result.SampleRate = GetInt(item, "System.Audio.SampleRate");
            result.Channels = GetInt(item, "System.Audio.ChannelCount");

            result.Codec = GetString(item, "System.Video.Compression")
                ?? GetString(item, "System.Audio.Compression")
                ?? GetString(item, "System.Media.Compression");

            result.Title = GetString(item, "System.Title")
                ?? GetString(item, "System.Media.Title");

            result.Author = GetString(item, "System.Author")
                ?? GetString(item, "System.Music.Artist")
                ?? GetString(item, "System.Music.AlbumArtist");
        }
        catch (Exception)
        {
            // Windows Shell 属性不可用时返回已读取到的部分结果。
        }
        finally
        {
            if (OperatingSystem.IsWindows())
            {
                Release(item);
                Release(folder);
                Release(shell);
            }
        }

        return result;
    }

    private static object? Invoke(object target, string name, params object?[] args)
        => target.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, target, args);

    private static object? GetProperty(object item, string name)
    {
        try
        {
            return Invoke(item, "ExtendedProperty", name);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static long? GetLong(object item, string name)
    {
        var value = GetProperty(item, name);
        if (value == null) return null;

        try
        {
            return Convert.ToInt64(value, CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static int? GetInt(object item, string name)
    {
        var value = GetLong(item, name);
        return value is >= int.MinValue and <= int.MaxValue ? (int)value.Value : null;
    }

    private static double? GetDouble(object item, string name)
    {
        var value = GetProperty(item, name);
        if (value == null) return null;
        if (value is double number) return number;

        var text = value.ToString()?.Trim();
        if (string.IsNullOrWhiteSpace(text)) return null;

        if (double.TryParse(text, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        var parts = text.Split('/');
        if (parts.Length == 2 &&
            double.TryParse(parts[0], NumberStyles.Any, CultureInfo.InvariantCulture, out var numerator) &&
            double.TryParse(parts[1], NumberStyles.Any, CultureInfo.InvariantCulture, out var denominator) &&
            denominator != 0)
        {
            return numerator / denominator;
        }

        return null;
    }

    private static string? GetString(object item, string name)
    {
        var text = GetProperty(item, name)?.ToString()?.Trim();
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    [SupportedOSPlatform("windows")]
    private static void Release(object? comObject)
    {
        if (comObject == null || !Marshal.IsComObject(comObject)) return;

        try
        {
            Marshal.ReleaseComObject(comObject);
        }
        catch (Exception)
        {
            // 忽略释放失败。
        }
    }
}
