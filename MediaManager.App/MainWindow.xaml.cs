using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using MediaManager.Core.Models;
using MediaManager.Core.Services;
using MediaManager.Infrastructure.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Win32;

namespace MediaManager.App;

public partial class MainWindow : Window
{
    private const int MaxLogBatchPerTick = 200;

    private readonly ObservableCollection<string> _logs = [];
    private readonly ObservableCollection<MediaFile> _files = [];
    private readonly ConcurrentQueue<LogEntry> _pendingLogs = new();
    private readonly DispatcherTimer _logTimer;

    private int _pageIndex = 1;
    private int _pageSize = 100;
    private int _totalCount;
    private int _totalPages = 1;
    private bool _initializing = true;

    public MainWindow()
    {
        InitializeComponent();

        _pageSize = App.State.Options.PageSize > 0 ? App.State.Options.PageSize : 100;
        PageSizeComboBox.SelectedItem = PageSizeComboBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(item => item.Content?.ToString() == _pageSize.ToString());
        _initializing = false;

        // 扫描时每秒可能产生数千条日志，按批刷新到界面，避免每条日志都同步切换到 UI 线程
        _logTimer = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, FlushPendingLogs, Dispatcher);
        _logs.CollectionChanged += (_, args) =>
        {
            if (args.Action == NotifyCollectionChangedAction.Reset) _pendingLogs.Clear();
        };
        LogListBox.ItemsSource = _logs;
        Loaded += MainWindow_Loaded;
        Unloaded += MainWindow_Unloaded;
    }

    private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
    {
        App.State.Logger.EntryAdded += Logger_EntryAdded;
        foreach (var entry in App.State.Logger.RecentEntries) AppendLog(entry);
        ScrollLogToEnd();
        _logTimer.Start();

        LoadRoots();
        LoadArchives();
        await LoadFilesAsync(true);
        if (!FullTextIndex.IsAvailable)
            App.State.Logger.Warning("当前 SQLite 运行时不支持 FTS5 全文索引，关键词搜索已回退为逐行匹配。");
        StatusTextBlock.Text = "就绪，日志已启用";
    }

    private void MainWindow_Unloaded(object sender, RoutedEventArgs e)
    {
        _logTimer.Stop();
        App.State.Logger.EntryAdded -= Logger_EntryAdded;
    }

    private void Logger_EntryAdded(LogEntry entry) => _pendingLogs.Enqueue(entry);

    private void FlushPendingLogs(object? sender, EventArgs e)
    {
        var appended = 0;
        while (appended < MaxLogBatchPerTick && _pendingLogs.TryDequeue(out var entry))
        {
            AppendLog(entry);
            appended++;
        }

        if (appended > 0) ScrollLogToEnd();
    }

    private void ScrollLogToEnd()
    {
        if (LogListBox.Items.Count > 0) LogListBox.ScrollIntoView(LogListBox.Items[^1]);
    }

    private void AppendLog(LogEntry entry)
    {
        _logs.Add($"[{entry.Time:HH:mm:ss.fff}] [{entry.Level.ToString().ToUpperInvariant()}] {entry.Message}");
        if (_logs.Count > 500) _logs.RemoveAt(0);
    }

    private void LoadRoots()
    {
        using var db = new MediaDbContext(App.State.Options);
        RootsListBox.ItemsSource = db.ScanRoots.OrderBy(r => r.Path).ToList();
    }

    private void LoadArchives()
    {
        using var db = new MediaDbContext(App.State.Options);
        var archives = db.ArchiveFolders.OrderBy(a => a.Name).ToList();
        if (archives.Count == 0)
        {
            var defaultArchive = new ArchiveFolder
            {
                Name = "默认归档",
                Path = App.State.Options.ArchiveRoot
            };
            Directory.CreateDirectory(defaultArchive.Path);
            db.ArchiveFolders.Add(defaultArchive);
            db.SaveChanges();
            archives.Add(defaultArchive);
            App.State.Logger.Info($"已创建默认归档目录：{defaultArchive.Path}");
        }

        ArchiveComboBox.ItemsSource = archives;
        ArchiveComboBox.SelectedIndex = 0;
    }

    private FileCategory? GetSelectedCategory()
    {
        var tag = (CategoryComboBox.SelectedItem as ComboBoxItem)?.Tag?.ToString();
        if (string.IsNullOrWhiteSpace(tag)) return null;
        return Enum.TryParse<FileCategory>(tag, true, out var category) ? category : null;
    }

    private static string GetCategoryLabel(FileCategory category) => category switch
    {
        FileCategory.Video => "视频",
        FileCategory.Audio => "音频",
        FileCategory.Image => "图片",
        FileCategory.Document => "文档",
        FileCategory.Archive => "压缩包",
        FileCategory.EBook => "电子书",
        FileCategory.Other => "其它",
        _ => category.ToString()
    };

    private async Task LoadFilesAsync(bool resetPage = false)
    {
        if (resetPage) _pageIndex = 1;

        var search = SearchTextBox.Text.Trim();
        var category = GetSelectedCategory();
        var pageIndex = _pageIndex;
        var pageSize = _pageSize;
        var result = await Task.Run(() =>
        {
            using var db = new MediaDbContext(App.State.Options);
            var query = FileQuery.Apply(db, search, category);

            var total = query.Count();
            // 列表只展示基本信息，不读取 MetadataJson/Hash 等大字段，也不做变更跟踪
            var items = query
                .OrderByDescending(f => f.ModifiedAt)
                .Skip((pageIndex - 1) * pageSize)
                .Take(pageSize)
                .Select(f => new MediaFile
                {
                    Id = f.Id,
                    Path = f.Path,
                    FileName = f.FileName,
                    Extension = f.Extension,
                    Category = f.Category,
                    SizeBytes = f.SizeBytes,
                    CreatedAt = f.CreatedAt,
                    ModifiedAt = f.ModifiedAt,
                    DurationMs = f.DurationMs,
                    Width = f.Width,
                    Height = f.Height,
                    FrameRate = f.FrameRate,
                    Codec = f.Codec,
                    Bitrate = f.Bitrate,
                    SampleRate = f.SampleRate,
                    Channels = f.Channels,
                    PageCount = f.PageCount,
                    Title = f.Title,
                    Author = f.Author,
                    ArchiveId = f.ArchiveId,
                    IsArchived = f.IsArchived,
                    Status = f.Status,
                    ErrorMessage = f.ErrorMessage
                })
                .AsNoTracking()
                .ToList();

            return (items, total);
        });

        _totalCount = result.total;
        _totalPages = Math.Max(1, (int)Math.Ceiling(_totalCount / (double)_pageSize));
        _pageIndex = Math.Clamp(_pageIndex, 1, _totalPages);

        _files.Clear();
        foreach (var item in result.items) _files.Add(item);
        FilesGrid.ItemsSource = _files;

        PageInfoTextBlock.Text = $"第 {_pageIndex}/{_totalPages} 页，共 {_totalCount} 条";
        UpdatePageButtons();

        var filters = new List<string>();
        if (category.HasValue) filters.Add($"类型：{GetCategoryLabel(category.Value)}");
        if (!string.IsNullOrWhiteSpace(search)) filters.Add($"搜索“{search}”");
        var prefix = filters.Count == 0 ? "列表" : string.Join("，", filters);

        StatusTextBlock.Text = $"{prefix}：共 {_totalCount} 条，当前页 {result.items.Count} 条";
        App.State.Logger.Debug($"加载文件列表：{prefix}，{PageInfoTextBlock.Text}，每页 {_pageSize} 条");
    }

    private void UpdatePageButtons()
    {
        FirstPageButton.IsEnabled = _pageIndex > 1;
        PreviousPageButton.IsEnabled = _pageIndex > 1;
        NextPageButton.IsEnabled = _pageIndex < _totalPages;
        LastPageButton.IsEnabled = _pageIndex < _totalPages;
    }

    private async void FirstPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pageIndex == 1) return;
        _pageIndex = 1;
        await LoadFilesAsync();
    }

    private async void PreviousPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pageIndex <= 1) return;
        _pageIndex--;
        await LoadFilesAsync();
    }

    private async void NextPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pageIndex >= _totalPages) return;
        _pageIndex++;
        await LoadFilesAsync();
    }

    private async void LastPageButton_Click(object sender, RoutedEventArgs e)
    {
        if (_pageIndex == _totalPages) return;
        _pageIndex = _totalPages;
        await LoadFilesAsync();
    }

    private async void PageSizeComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing || PageSizeComboBox.SelectedItem is not ComboBoxItem item) return;
        if (!int.TryParse(item.Content?.ToString(), out var size) || size <= 0) return;
        if (size == _pageSize) return;

        _pageSize = size;
        App.State.Logger.Info($"每页显示条数调整为 {_pageSize}");
        await LoadFilesAsync(true);
    }

    private async void CategoryComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_initializing) return;

        var category = GetSelectedCategory();
        App.State.Logger.Info(category.HasValue
            ? $"按文件大类筛选：{GetCategoryLabel(category.Value)}"
            : "文件大类筛选已清除");
        await LoadFilesAsync(true);
    }

    private void AddRootButton_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "选择要索引的目录" };
        if (dialog.ShowDialog() != true) return;

        using var db = new MediaDbContext(App.State.Options);
        if (db.ScanRoots.Any(r => r.Path == dialog.FolderName))
        {
            App.State.Logger.Warning($"扫描目录已存在：{dialog.FolderName}");
            StatusTextBlock.Text = "该目录已存在";
            return;
        }

        db.ScanRoots.Add(new ScanRoot { Path = dialog.FolderName });
        db.SaveChanges();
        App.State.Logger.Info($"已添加扫描目录：{dialog.FolderName}");
        LoadRoots();
        StatusTextBlock.Text = $"已添加目录：{dialog.FolderName}";
    }

    private void ClearRootsButton_Click(object sender, RoutedEventArgs e)
    {
        if (RootsListBox.Items.Count == 0)
        {
            App.State.Logger.Warning("当前没有可清空的扫描目录");
            StatusTextBlock.Text = "当前没有可清空的扫描目录";
            return;
        }

        var result = MessageBox.Show("确定清空所有扫描目录？已有文件索引会保留。", "清空目录", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (result != MessageBoxResult.Yes) return;

        using var db = new MediaDbContext(App.State.Options);
        var count = db.ScanRoots.Count();
        db.ScanRoots.RemoveRange(db.ScanRoots);
        db.SaveChanges();
        App.State.Logger.Warning($"已清空 {count} 个扫描目录配置");
        LoadRoots();
        StatusTextBlock.Text = $"已清空 {count} 个扫描目录";
    }

    private async void ScanButton_Click(object sender, RoutedEventArgs e)
    {
        if (RootsListBox.Items.Count == 0)
        {
            App.State.Logger.Warning("未配置扫描目录，无法开始扫描");
            StatusTextBlock.Text = "请先添加扫描目录";
            return;
        }

        try
        {
            SetBusy(true);
            ResetProgress("开始快速扫描");
            var progress = new Progress<ScanProgress>(p => ReportProgress(p, "扫描"));
            var result = await App.State.Scanner.ScanAsync(progress);
            await LoadFilesAsync(true);
            StatusTextBlock.Text = $"扫描完成：新增 {result.Added}，更新 {result.Updated}，缺失 {result.Missing}，跳过 {result.Skipped}，错误 {result.Errors}，耗时 {result.Elapsed.TotalSeconds:N1}s";
            ProgressTextBlock.Text = "扫描完成";
            OperationProgressBar.Value = OperationProgressBar.Maximum;
        }
        catch (Exception ex)
        {
            App.State.Logger.Error("快速扫描失败", ex);
            StatusTextBlock.Text = $"扫描失败：{ex.Message}";
            ProgressTextBlock.Text = "扫描失败";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private async void DeepScanButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            SetBusy(true);
            ResetProgress("开始深度元数据扫描");
            var progress = new Progress<ScanProgress>(p => ReportProgress(p, "元数据"));
            var count = await App.State.MetadataScanner.ScanAsync(progress);
            await LoadFilesAsync();
            StatusTextBlock.Text = $"元数据提取完成：{count} 个文件";
            ProgressTextBlock.Text = "元数据提取完成";
            OperationProgressBar.Value = OperationProgressBar.Maximum;
        }
        catch (Exception ex)
        {
            App.State.Logger.Error("深度元数据扫描失败", ex);
            StatusTextBlock.Text = $"元数据提取失败：{ex.Message}";
            ProgressTextBlock.Text = "元数据提取失败";
        }
        finally
        {
            SetBusy(false);
        }
    }

    private void PreviewButton_Click(object sender, RoutedEventArgs e)
        => OpenPreview(FilesGrid.SelectedItem as MediaFile);

    private void FilesGrid_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
        => OpenPreview(FilesGrid.SelectedItem as MediaFile);

    private async Task<List<MediaFile>> LoadPreviewFilesAsync()
    {
        var search = SearchTextBox.Text.Trim();
        var category = GetSelectedCategory();

        return await Task.Run(() =>
        {
            using var db = new MediaDbContext(App.State.Options);
            var rows = FileQuery.Apply(db, search, category)
                .OrderByDescending(f => f.ModifiedAt)
                .Select(f => new
                {
                    f.Id,
                    f.Path,
                    f.FileName,
                    f.Extension,
                    f.Category
                })
                .ToList();

            return rows
                .Select(x => new MediaFile
                {
                    Id = x.Id,
                    Path = x.Path,
                    FileName = x.FileName,
                    Extension = x.Extension,
                    Category = x.Category
                })
                .Where(PreviewWindow.IsPreviewable)
                .ToList();
        });
    }

    private async void OpenPreview(MediaFile? file)
    {
        if (file == null)
        {
            App.State.Logger.Warning("未选择文件，无法预览");
            StatusTextBlock.Text = "请先选择一个文件";
            return;
        }

        if (!File.Exists(file.Path))
        {
            App.State.Logger.Warning($"文件不存在，无法预览：{file.Path}");
            StatusTextBlock.Text = "文件不存在或已被移动";
            return;
        }

        List<MediaFile> files;
        var index = 0;
        try
        {
            files = await LoadPreviewFilesAsync();
            index = files.FindIndex(f => string.Equals(f.Path, file.Path, StringComparison.OrdinalIgnoreCase));
            if (index < 0)
            {
                files = new List<MediaFile> { file };
                index = 0;
            }
        }
        catch (Exception ex)
        {
            App.State.Logger.Warning($"加载预览列表失败，仅预览当前文件：{ex.Message}");
            files = new List<MediaFile> { file };
        }

        var window = new PreviewWindow(file, files, index) { Owner = this };
        window.Show();
    }

    private async void RenameButton_Click(object sender, RoutedEventArgs e)
    {
        if (FilesGrid.SelectedItem is not MediaFile file)
        {
            App.State.Logger.Warning("未选择文件，无法改名");
            StatusTextBlock.Text = "请先选择一个文件";
            return;
        }

        var dialog = new InputDialog("重命名文件", "请输入新文件名（含扩展名）：", file.FileName)
        {
            Owner = this
        };
        if (dialog.ShowDialog() != true) return;

        App.State.Logger.Info($"用户请求改名：{file.FileName} -> {dialog.InputText}");
        var ok = await App.State.FileManager.RenameAsync(file.Id, dialog.InputText);
        await LoadFilesAsync();
        StatusTextBlock.Text = ok ? "重命名成功" : "重命名失败，请查看日志";
    }

    private async void MoveButton_Click(object sender, RoutedEventArgs e)
    {
        if (FilesGrid.SelectedItem is not MediaFile file)
        {
            App.State.Logger.Warning("未选择文件，无法迁移");
            StatusTextBlock.Text = "请先选择一个文件";
            return;
        }

        var dialog = new OpenFolderDialog { Title = "选择目标目录" };
        if (dialog.ShowDialog() != true) return;

        App.State.Logger.Info($"用户请求迁移：{file.Path} -> {dialog.FolderName}");
        var ok = await App.State.FileManager.MoveAsync(file.Id, dialog.FolderName);
        await LoadFilesAsync();
        StatusTextBlock.Text = ok ? "迁移成功" : "迁移失败，请查看日志";
    }

    private async void ArchiveButton_Click(object sender, RoutedEventArgs e)
    {
        if (FilesGrid.SelectedItem is not MediaFile file)
        {
            App.State.Logger.Warning("未选择文件，无法归档");
            StatusTextBlock.Text = "请先选择一个文件";
            return;
        }
        if (ArchiveComboBox.SelectedItem is not ArchiveFolder archive)
        {
            App.State.Logger.Warning("未选择归档目录");
            StatusTextBlock.Text = "请先选择归档目录";
            return;
        }

        App.State.Logger.Info($"用户请求归档：{file.Path} -> {archive.Name}");
        var ok = await App.State.FileManager.ArchiveAsync(file.Id, archive.Id);
        await LoadFilesAsync();
        StatusTextBlock.Text = ok ? "归档成功" : "归档失败，请查看日志";
    }

    private async void SearchButton_Click(object sender, RoutedEventArgs e)
    {
        App.State.Logger.Debug($"搜索：{SearchTextBox.Text.Trim()}");
        await LoadFilesAsync(true);
    }

    private async void SearchTextBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key != System.Windows.Input.Key.Enter) return;
        await LoadFilesAsync(true);
    }

    private async void RefreshButton_Click(object sender, RoutedEventArgs e)
    {
        App.State.Logger.Debug("刷新界面数据");
        LoadRoots();
        LoadArchives();
        await LoadFilesAsync(true);
    }

    private void ClearLogButton_Click(object sender, RoutedEventArgs e)
    {
        _logs.Clear();
        App.State.Logger.Info("已清空界面日志（磁盘日志文件仍保留）");
    }

    private void FilesGrid_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
    }

    private void ResetProgress(string text)
    {
        OperationProgressBar.Value = 0;
        OperationProgressBar.Maximum = 100;
        ProgressTextBlock.Text = text;
    }

    private void ReportProgress(ScanProgress progress, string prefix)
    {
        if (progress.Total > 0)
        {
            OperationProgressBar.Maximum = progress.Total;
            OperationProgressBar.Value = Math.Min(progress.Processed, progress.Total);
            ProgressTextBlock.Text = $"{prefix} {progress.Processed}/{progress.Total}：{Path.GetFileName(progress.CurrentPath)}";
        }
        else
        {
            ProgressTextBlock.Text = $"{prefix} {progress.Processed}：{Path.GetFileName(progress.CurrentPath)}";
        }
        StatusTextBlock.Text = ProgressTextBlock.Text;
    }

    private void SetBusy(bool busy)
    {
        AddRootButton.IsEnabled = !busy;
        ClearRootsButton.IsEnabled = !busy;
        ScanButton.IsEnabled = !busy;
        DeepScanButton.IsEnabled = !busy;
        PreviewButton.IsEnabled = !busy;
        RenameButton.IsEnabled = !busy;
        MoveButton.IsEnabled = !busy;
        ArchiveButton.IsEnabled = !busy;
        SearchButton.IsEnabled = !busy;
        RefreshButton.IsEnabled = !busy;
        FirstPageButton.IsEnabled = !busy && _pageIndex > 1;
        PreviousPageButton.IsEnabled = !busy && _pageIndex > 1;
        NextPageButton.IsEnabled = !busy && _pageIndex < _totalPages;
        LastPageButton.IsEnabled = !busy && _pageIndex < _totalPages;
        PageSizeComboBox.IsEnabled = !busy;
        CategoryComboBox.IsEnabled = !busy;
    }
}
