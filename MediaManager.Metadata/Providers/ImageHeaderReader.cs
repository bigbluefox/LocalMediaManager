using System.Buffers.Binary;

namespace MediaManager.Metadata.Providers;

internal static class ImageHeaderReader
{
    private const int MaxHeaderBytes = 1024 * 1024;

    public static (int? Width, int? Height, string? Error) Read(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists) return (null, null, "文件不存在");
        if (info.Length < 4) return (null, null, "文件过小，不是有效图片");

        var length = (int)Math.Min(info.Length, MaxHeaderBytes);
        var buffer = new byte[length];
        using (var stream = File.OpenRead(path))
        {
            var read = stream.Read(buffer, 0, length);
            if (read < 4) return (null, null, "无法读取文件头");
            if (read < length) Array.Resize(ref buffer, read);
        }

        var data = buffer.AsSpan();
        if (TryReadJpeg(data, out var width, out var height))
        {
            return (width, height, null);
        }

        if (TryReadPng(data, out width, out height))
        {
            return (width, height, null);
        }

        if (TryReadGif(data, out width, out height))
        {
            return (width, height, null);
        }

        if (TryReadBmp(data, out width, out height))
        {
            return (width, height, null);
        }

        return (null, null, "无法识别图片格式或图片已损坏");
    }

    private static bool TryReadJpeg(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data.Length < 4 || data[0] != 0xFF || data[1] != 0xD8) return false;

        var position = 2;
        while (position < data.Length)
        {
            while (position < data.Length && data[position] != 0xFF) position++;
            if (position >= data.Length) return false;

            while (position < data.Length && data[position] == 0xFF) position++;
            if (position >= data.Length) return false;

            var marker = data[position++];
            if (marker == 0x00 || marker == 0x01 || marker is >= 0xD0 and <= 0xD7) continue;
            if (marker == 0xD9 || marker == 0xDA) return false;

            if (position + 2 > data.Length) return false;
            var segmentLength = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position, 2));
            if (segmentLength < 2 || position + segmentLength > data.Length) return false;

            if (IsStartOfFrame(marker))
            {
                if (segmentLength < 8) return false;
                height = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position + 3, 2));
                width = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(position + 5, 2));
                return width > 0 && height > 0;
            }

            position += segmentLength;
        }

        return false;
    }

    private static bool IsStartOfFrame(byte marker)
        => marker is >= 0xC0 and <= 0xCF && marker is not (0xC4 or 0xC8 or 0xCC);

    private static bool TryReadPng(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data.Length < 24) return false;
        if (data[0] != 0x89 || data[1] != 0x50 || data[2] != 0x4E || data[3] != 0x47) return false;
        if (data[12] != 0x49 || data[13] != 0x48 || data[14] != 0x44 || data[15] != 0x52) return false;

        width = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(16, 4)));
        height = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(20, 4)));
        return width > 0 && height > 0;
    }

    private static bool TryReadGif(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data.Length < 10) return false;
        if (data[0] != 0x47 || data[1] != 0x49 || data[2] != 0x46 || data[5] != 0x61) return false;

        width = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(6, 2));
        height = BinaryPrimitives.ReadUInt16LittleEndian(data.Slice(8, 2));
        return width > 0 && height > 0;
    }

    private static bool TryReadBmp(ReadOnlySpan<byte> data, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (data.Length < 26) return false;
        if (data[0] != 0x42 || data[1] != 0x4D) return false;

        width = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(18, 4));
        var rawHeight = BinaryPrimitives.ReadInt32LittleEndian(data.Slice(22, 4));
        height = rawHeight == int.MinValue ? 0 : Math.Abs(rawHeight);
        return width > 0 && height > 0;
    }
}
