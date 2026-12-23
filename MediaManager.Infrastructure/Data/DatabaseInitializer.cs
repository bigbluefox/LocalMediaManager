using MediaManager.Core.Configuration;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Infrastructure.Data;

public static class DatabaseInitializer
{
    public static void Initialize(AppOptions options)
    {
        using var db = new MediaDbContext(options);
        db.Database.EnsureCreated();

        // WAL：写入期间读操作不再被阻塞（扫描时界面仍可检索），该设置持久保存在数据库文件中
        db.Database.ExecuteSqlRaw("PRAGMA journal_mode = WAL;");

        // 为升级前已存在的数据库补建复合索引（新库由模型直接创建）
        db.Database.ExecuteSqlRaw(
            "CREATE INDEX IF NOT EXISTS \"IX_Files_Category_ModifiedAt\" ON \"Files\" (\"Category\", \"ModifiedAt\")");

        FullTextIndex.Initialize(db);
    }
}
