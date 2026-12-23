using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using MediaManager.Core.Models;

namespace MediaManager.Infrastructure.Data;

/// <summary>
/// 文件全文索引（SQLite FTS5，trigram 分词）。
/// 覆盖 FileName / Path / Title / Author 四列的子串检索，通过触发器与 Files 表保持同步。
/// trigram 分词只对 ≥3 个字符的搜索词生效，更短的搜索词由 <see cref="FileQuery"/> 回退到 LIKE。
/// 若运行时 SQLite 不支持 FTS5，<see cref="IsAvailable"/> 为 false，搜索自动回退到 LIKE。
/// </summary>
public static class FullTextIndex
{
    public const string TableName = "Files_fts";

    /// <summary>trigram 分词可命中的最小字符数（按 Unicode 码点计）。</summary>
    public const int MinMatchLength = 3;

    private static bool? _isAvailable;

    public static bool IsAvailable => _isAvailable ?? false;

    /// <summary>
    /// 创建（或确认）全文索引、同步触发器，并补齐历史数据。
    /// 需在 Files 表建好之后调用。
    /// </summary>
    public static void Initialize(MediaDbContext db)
    {
        try
        {
            db.Database.ExecuteSqlRaw(
                $"CREATE VIRTUAL TABLE IF NOT EXISTS \"{TableName}\" USING fts5(" +
                "\"FileName\", \"Path\", \"Title\", \"Author\", tokenize='trigram')");

            // INSERT：直接写入索引
            db.Database.ExecuteSqlRaw(
                $"CREATE TRIGGER IF NOT EXISTS \"{TableName}_ai\" AFTER INSERT ON \"Files\" BEGIN " +
                $"INSERT INTO \"{TableName}\"(rowid, \"FileName\", \"Path\", \"Title\", \"Author\") " +
                "VALUES (new.rowid, new.\"FileName\", new.\"Path\", new.\"Title\", new.\"Author\"); END");

            // DELETE：按 rowid 移除索引项
            db.Database.ExecuteSqlRaw(
                $"CREATE TRIGGER IF NOT EXISTS \"{TableName}_ad\" AFTER DELETE ON \"Files\" BEGIN " +
                $"DELETE FROM \"{TableName}\" WHERE rowid = old.rowid; END");

            // UPDATE：只在这四列实际出现在 SET 子句时触发，避免仅刷新 LastScannedAt 时重建索引
            db.Database.ExecuteSqlRaw(
                $"CREATE TRIGGER IF NOT EXISTS \"{TableName}_au\" AFTER UPDATE OF \"FileName\", \"Path\", \"Title\", \"Author\" ON \"Files\" BEGIN " +
                $"DELETE FROM \"{TableName}\" WHERE rowid = old.rowid; " +
                $"INSERT INTO \"{TableName}\"(rowid, \"FileName\", \"Path\", \"Title\", \"Author\") " +
                "VALUES (new.rowid, new.\"FileName\", new.\"Path\", new.\"Title\", new.\"Author\"); END");

            _isAvailable = true;
            SyncFromFiles(db);
        }
        catch (SqliteException)
        {
            _isAvailable = false;
        }
    }

    /// <summary>
    /// 为升级前已存在的 Files 行补建索引。只在行数不一致时执行。
    /// </summary>
    private static void SyncFromFiles(MediaDbContext db)
    {
        var fileCount = db.Files.Count();
        var indexCount = db.Database
            .SqlQueryRaw<long>($"SELECT COUNT(*) AS \"Value\" FROM \"{TableName}\"")
            .Single();

        if (fileCount == indexCount) return;

        db.Database.ExecuteSqlRaw(
            $"INSERT INTO \"{TableName}\"(rowid, \"FileName\", \"Path\", \"Title\", \"Author\") " +
            $"SELECT f.rowid, f.\"FileName\", f.\"Path\", f.\"Title\", f.\"Author\" FROM \"Files\" f " +
            $"WHERE NOT EXISTS (SELECT 1 FROM \"{TableName}\" t WHERE t.rowid = f.rowid)");
    }

    /// <summary>
    /// 将用户输入转为 FTS5 短语查询（加引号，内部引号加倍）。
    /// 不可用全文索引或搜索词不足 3 个字符时返回 false，由调用方回退到 LIKE。
    /// </summary>
    public static bool TryGetMatch(string search, out string match)
    {
        match = "";
        if (_isAvailable != true) return false;

        // 按 Unicode 码点计数，与 trigram 分词的字符定义一致
        var codePoints = 0;
        foreach (var _ in search.EnumerateRunes())
        {
            codePoints++;
            if (codePoints >= MinMatchLength) break;
        }

        if (codePoints < MinMatchLength) return false;

        match = "\"" + search.Replace("\"", "\"\"") + "\"";
        return true;
    }
}
