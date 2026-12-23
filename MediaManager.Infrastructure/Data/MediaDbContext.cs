using MediaManager.Core.Configuration;
using MediaManager.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace MediaManager.Infrastructure.Data;

public sealed class MediaDbContext : DbContext
{
    private readonly AppOptions _options;

    public MediaDbContext(AppOptions options)
    {
        _options = options;
    }

    public DbSet<MediaFile> Files => Set<MediaFile>();
    public DbSet<ScanRoot> ScanRoots => Set<ScanRoot>();
    public DbSet<ArchiveFolder> ArchiveFolders => Set<ArchiveFolder>();
    public DbSet<FileOperation> FileOperations => Set<FileOperation>();

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        var path = Path.GetFullPath(_options.DatabasePath);
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        optionsBuilder.UseSqlite($"Data Source={path}");
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<MediaFile>(entity =>
        {
            entity.HasKey(f => f.Id);
            entity.HasIndex(f => f.Path).IsUnique();
            entity.HasIndex(f => f.Category);
            entity.HasIndex(f => f.ModifiedAt);
            // 按大类筛选 + 修改时间排序的分页列表可直接按索引顺序读取，免去排序
            entity.HasIndex(f => new { f.Category, f.ModifiedAt });
            entity.HasIndex(f => f.Hash);
        });

        modelBuilder.Entity<ScanRoot>().HasKey(r => r.Id);
        modelBuilder.Entity<ArchiveFolder>().HasKey(a => a.Id);
        modelBuilder.Entity<FileOperation>().HasKey(o => o.Id);
    }
}
