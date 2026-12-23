using System.Collections.Concurrent;
using MediaManager.Core.Configuration;
using MediaManager.Core.Models;
using MediaManager.Core.Services;
using MediaManager.Infrastructure.Data;
using MediaManager.Infrastructure.Services;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Tests;

/// <summary>
/// 检索语义守卫：全文索引（FTS5）的命中集合必须与原 LIKE 子串查询完全一致。
/// 这组测试共用进程级静态 FullTextIndex 状态，放在同一个类中按顺序执行。
/// </summary>
public class FileSearchTests : IDisposable
{
    private readonly string _directory;

    public FileSearchTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"mm-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        SqliteConnectionHelper.ClearPools();
        try { Directory.Delete(_directory, true); } catch { }
    }

    private AppOptions CreateOptions() => new()
    {
        DatabasePath = Path.Combine(_directory, "media.db"),
        ArchiveRoot = Path.Combine(_directory, "archive"),
        LogDirectory = Path.Combine(_directory, "logs")
    };

    private static void Seed(MediaDbContext db)
    {
        db.Files.AddRange(
            new MediaFile { FileName = "年度报告2026.pdf", Path = @"D:\Lib\年度报告2026.pdf", Title = "年度报告", Author = "张三", Category = FileCategory.Document, MetadataJson = "{\"pages\":3}" },
            new MediaFile { FileName = "report-en.docx", Path = @"D:\Lib\report-en.docx", Title = null, Author = "John", Category = FileCategory.Document },
            new MediaFile { FileName = "视频.mp4", Path = @"D:\Media\视频.mp4", Title = "旅行日记", Author = "李四", Category = FileCategory.Video, DurationMs = 5000 },
            new MediaFile { FileName = "照片.jpg", Path = @"D:\Pictures\照片.jpg", Category = FileCategory.Image, Width = 10, Height = 20 },
            new MediaFile { FileName = "年度总结.pdf", Path = @"D:\Lib\年度总结.pdf", Title = "年度报告 第三版", Category = FileCategory.Document });
        db.SaveChanges();
    }

    /// <summary>优化前的原始查询，作为等价性参照。</summary>
    private static List<string> LikeSearch(MediaDbContext db, string search, FileCategory? category)
    {
        var query = db.Files.AsQueryable().Where(f =>
            f.FileName.Contains(search) || f.Path.Contains(search) ||
            (f.Title != null && f.Title.Contains(search)) ||
            (f.Author != null && f.Author.Contains(search)));
        if (category.HasValue) query = query.Where(f => f.Category == category.Value);
        return query.OrderBy(f => f.Id).Select(f => f.Id).ToList();
    }

    private static List<string> IndexedSearch(MediaDbContext db, string search, FileCategory? category)
        => FileQuery.Apply(db, search, category).OrderBy(f => f.Id).Select(f => f.Id).ToList();

    [Fact]
    public void FullTextSearch_ReturnsSameRowsAsLike()
    {
        var options = CreateOptions();
        DatabaseInitializer.Initialize(options);
        Assert.True(FullTextIndex.IsAvailable, "当前 SQLite 运行时应支持 FTS5");
        using (var db = new MediaDbContext(options)) Seed(db);

        using var search = new MediaDbContext(options);
        foreach (var term in new[] { "年度报告", "report", "张三", "旅行日记", ".pdf", "不存在的内容", "年度报告 第三版" })
        {
            Assert.Equal(LikeSearch(search, term, null), IndexedSearch(search, term, null));
        }
    }

    [Fact]
    public void FullTextSearch_RespectsCategoryFilter()
    {
        var options = CreateOptions();
        DatabaseInitializer.Initialize(options);
        using (var db = new MediaDbContext(options)) Seed(db);

        using var search = new MediaDbContext(options);
        Assert.Equal(LikeSearch(search, "年度报告", FileCategory.Video), IndexedSearch(search, "年度报告", FileCategory.Video));
        Assert.Equal(LikeSearch(search, "年度报告", FileCategory.Document), IndexedSearch(search, "年度报告", FileCategory.Document));
    }

    [Fact]
    public void ShortSearchTerm_FallsBackToLike()
    {
        var options = CreateOptions();
        DatabaseInitializer.Initialize(options);
        using (var db = new MediaDbContext(options)) Seed(db);

        // trigram 无法命中不足 3 个字符的词，必须回退到 LIKE 才能保持结果一致
        Assert.False(FullTextIndex.TryGetMatch("报告", out _));
        Assert.False(FullTextIndex.TryGetMatch("季", out _));
        Assert.True(FullTextIndex.TryGetMatch("年度报告", out _));

        using var search = new MediaDbContext(options);
        foreach (var term in new[] { "报告", "张三", "mp4" })
        {
            Assert.Equal(LikeSearch(search, term, null), IndexedSearch(search, term, null));
        }

        Assert.Equal(2, IndexedSearch(search, "报告", null).Count);
    }

    [Fact]
    public void SearchTerm_WithQuotes_IsTreatedLiterally()
    {
        var options = CreateOptions();
        DatabaseInitializer.Initialize(options);
        using (var db = new MediaDbContext(options))
        {
            db.Files.Add(new MediaFile { FileName = "said \"hello\".pdf", Path = @"D:\Lib\said ""hello"".pdf", Category = FileCategory.Document });
            db.SaveChanges();
        }

        using var search = new MediaDbContext(options);
        Assert.Equal(LikeSearch(search, "\"hello\"", null), IndexedSearch(search, "\"hello\"", null));
    }

    [Fact]
    public void Index_UpdatesThroughTriggers()
    {
        var options = CreateOptions();
        DatabaseInitializer.Initialize(options);
        using (var db = new MediaDbContext(options))
        {
            db.Files.Add(new MediaFile { Id = "a1", FileName = "年度报告.pdf", Path = @"D:\Lib\年度报告.pdf", Category = FileCategory.Document, MetadataJson = "{}" });
            db.SaveChanges();
        }

        using (var search = new MediaDbContext(options))
            Assert.Equal(["a1"], IndexedSearch(search, "年度报告", null));

        // 仅更新非索引列：不影响索引
        using (var db = new MediaDbContext(options))
        {
            var file = db.Files.Single();
            file.LastScannedAt = DateTime.Now;
            db.SaveChanges();
        }

        using (var search = new MediaDbContext(options))
            Assert.Equal(["a1"], IndexedSearch(search, "年度报告", null));

        // 改名：旧名不再命中，新名命中
        using (var db = new MediaDbContext(options))
        {
            var file = db.Files.Single();
            file.FileName = "季度总结.pdf";
            file.Path = @"D:\Lib\季度总结.pdf";
            db.SaveChanges();
        }

        using (var search = new MediaDbContext(options))
        {
            Assert.Empty(IndexedSearch(search, "年度报告", null));
            Assert.Equal(["a1"], IndexedSearch(search, "季度总结", null));
        }

        // 删除：不再命中
        using (var db = new MediaDbContext(options))
        {
            db.Files.RemoveRange(db.Files);
            db.SaveChanges();
        }

        using (var search = new MediaDbContext(options))
        {
            Assert.Empty(IndexedSearch(search, "季度总结", null));
            Assert.Empty(IndexedSearch(search, "年度", null));
        }
    }

    [Fact]
    public void Index_BuildsForRowsThatExistedBeforeUpgrade()
    {
        var options = CreateOptions();
        // 模拟旧版本：只有 Files 表，没有全文索引
        using (var db = new MediaDbContext(options))
        {
            db.Database.EnsureCreated();
            Seed(db);
        }

        using (var db = new MediaDbContext(options))
            FullTextIndex.Initialize(db);

        using var search = new MediaDbContext(options);
        Assert.Equal(LikeSearch(search, "年度报告", null), IndexedSearch(search, "年度报告", null));
        Assert.Equal(LikeSearch(search, "John", null), IndexedSearch(search, "John", null));
    }

    [Fact]
    public void Index_IsNotRebuiltWhenAlreadyInSync()
    {
        var options = CreateOptions();
        DatabaseInitializer.Initialize(options);
        using (var db = new MediaDbContext(options)) Seed(db);

        using var search = new MediaDbContext(options);
        var before = IndexedSearch(search, "张三", null);
        Assert.Single(before);

        // 重复初始化不应产生重复行：命中集合保持不变
        FullTextIndex.Initialize(search);
        Assert.Equal(before, IndexedSearch(search, "张三", null));
    }
}

/// <summary>测试结束后释放连接池，避免临时目录被占用。</summary>
internal static class SqliteConnectionHelper
{
    public static void ClearPools() => Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
}

/// <summary>同步回调的进度实现（Progress&lt;T&gt; 会异步投递，测试中不可靠）。</summary>
internal sealed class SyncProgress<T>(Action<T> action) : IProgress<T>
{
    public void Report(T value) => action(value);
}

public class FileScannerTests : IDisposable
{
    private readonly string _directory;

    public FileScannerTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"mm-scan-{Guid.NewGuid():N}");
        Directory.CreateDirectory(Path.Combine(_directory, "scan", "sub", "node_modules"));
        Directory.CreateDirectory(Path.Combine(_directory, "data"));
    }

    public void Dispose()
    {
        SqliteConnectionHelper.ClearPools();
        try { Directory.Delete(_directory, true); } catch { }
    }

    private sealed class CollectingLogger : IAppLogger
    {
        public ConcurrentQueue<LogEntry> Entries { get; } = new();
#pragma warning disable CS0067
        public event Action<LogEntry>? EntryAdded;
#pragma warning restore CS0067
        public IReadOnlyList<LogEntry> RecentEntries => Entries.ToArray();
        public void Debug(string message) => Entries.Enqueue(new LogEntry(DateTime.Now, LogEventLevel.Debug, message));
        public void Info(string message) => Entries.Enqueue(new LogEntry(DateTime.Now, LogEventLevel.Info, message));
        public void Warning(string message) => Entries.Enqueue(new LogEntry(DateTime.Now, LogEventLevel.Warning, message));
        public void Error(string message, Exception? exception = null) => Entries.Enqueue(new LogEntry(DateTime.Now, LogEventLevel.Error, message));
    }

    [Fact]
    public async Task Scan_ReportsSinglePassTotalAndSkipsUnlistedFiles()
    {
        var scanDirectory = Path.Combine(_directory, "scan");
        await File.WriteAllTextAsync(Path.Combine(scanDirectory, "a.pdf"), "a");
        await File.WriteAllTextAsync(Path.Combine(scanDirectory, "sub", "b.mp4"), "b");
        await File.WriteAllTextAsync(Path.Combine(scanDirectory, "sub", "x.xyz"), "x");
        await File.WriteAllTextAsync(Path.Combine(scanDirectory, "sub", "node_modules", "ignored.pdf"), "i");

        var options = AppOptions.CreateDefault();
        options.DatabasePath = Path.Combine(_directory, "data", "media.db");
        options.ArchiveRoot = Path.Combine(_directory, "data", "archive");
        options.LogDirectory = Path.Combine(_directory, "data", "logs");
        options.CalculateHash = false;

        DatabaseInitializer.Initialize(options);
        using (var db = new MediaDbContext(options))
        {
            db.ScanRoots.Add(new ScanRoot { Path = scanDirectory });
            db.SaveChanges();
        }

        var logger = new CollectingLogger();
        var totals = new List<int>();
        IProgress<ScanProgress> progress = new SyncProgress<ScanProgress>(p => totals.Add(p.Total));

        var summary = await new FileScanner(options, logger).ScanAsync(progress);

        // 目录树只遍历一次：总数 = 根目录 1 个 + sub 2 个（不含 node_modules）
        Assert.Equal(3, summary.Added + summary.Skipped);
        Assert.Equal(2, summary.Added);
        Assert.Equal(1, summary.Skipped);
        Assert.Equal(0, summary.Errors);
        Assert.All(totals, total => Assert.Equal(3, total));
        Assert.Contains(logger.Entries, e => e.Message.Contains("预计扫描文件数：3"));
    }
}
