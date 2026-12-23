using MediaManager.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Infrastructure.Data;

/// <summary>
/// 文件列表的统一检索入口：≥3 个字符的搜索词走 FTS5 全文索引，否则回退到 LIKE 子串匹配。
/// 两种方式返回的命中集合一致（LIKE 原本就是子串语义）。
/// </summary>
public static class FileQuery
{
    public static IQueryable<MediaFile> Apply(MediaDbContext db, string? search, FileCategory? category)
    {
        var term = string.IsNullOrWhiteSpace(search) ? null : search;
        IQueryable<MediaFile> query;

        if (term != null && FullTextIndex.TryGetMatch(term, out var match))
        {
            query = db.Files.FromSql($"""
                SELECT f.* FROM "Files" f
                JOIN "Files_fts" ON "Files_fts".rowid = f.rowid
                WHERE "Files_fts" MATCH {match}
                """);
        }
        else
        {
            query = db.Files.AsQueryable();
            if (term != null)
            {
                query = query.Where(f =>
                    f.FileName.Contains(term) ||
                    f.Path.Contains(term) ||
                    (f.Title != null && f.Title.Contains(term)) ||
                    (f.Author != null && f.Author.Contains(term)));
            }
        }

        if (category.HasValue)
        {
            query = query.Where(f => f.Category == category.Value);
        }

        return query;
    }
}
