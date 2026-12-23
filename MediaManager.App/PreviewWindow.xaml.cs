using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using MediaManager.Core.Models;
using MediaManager.Metadata;

namespace MediaManager.App;

public partial class PreviewWindow : Window
{
    private enum PreviewKind
    {
        Media,
        Image,
        Document,
        Unsupported
    }

    private static readonly HashSet<string> VideoExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp4", ".mkv", ".avi", ".mov", ".wmv", ".flv", ".m4v", ".webm"
    };

    private static readonly HashSet<string> AudioExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".aac", ".m4a", ".ogg", ".wma"
    };

    private static readonly HashSet<string> ImageExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic"
    };

    private static readonly HashSet<string> DocumentExtensions = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf", ".docx", ".xlsx", ".pptx", ".doc", ".xls", ".ppt", ".wps", ".et", ".dps",
        ".epub", ".mobi", ".azw3"
    };

    private readonly IReadOnlyList<MediaFile> _files;
    private readonly DispatcherTimer _timer;
    private MediaFile _file;
    private int _index;
    private PreviewKind _kind;
    private bool _isPlaying;
    private bool _seeking;
    private bool _navigating;

    public PreviewWindow(MediaFile file, IReadOnlyList<MediaFile>? files = null, int index = 0)
    {
        InitializeComponent();

        _files = files is { Count: > 0 } ? files : new List<MediaFile> { file };
        _index = Math.Clamp(index, 0, _files.Count - 1);
        _file = _files[_index];
        Title = $"预览 - {_file.FileName}";
        Player.Volume = VolumeSlider.Value;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += Timer_Tick;
    }

    private async void PreviewWindow_Loaded(object sender, RoutedEventArgs e)
        => await LoadPreviewAsync();

    private void PreviewWindow_Closed(object sender, EventArgs e)
    {
        _timer.Tick -= Timer_Tick;
        StopCurrent();
    }

    private async Task LoadPreviewAsync()
    {
        UpdateNavigation();
        MessageTextBlock.Visibility = Visibility.Collapsed;

        if (!File.Exists(_file.Path))
        {
            _kind = PreviewKind.Unsupported;
            ShowUnsupported("文件不存在或已被移动，无法预览。");
            return;
        }

        _kind = GetPreviewKind(_file);
        switch (_kind)
        {
            case PreviewKind.Media:
                LoadMedia();
                break;
            case PreviewKind.Image:
                LoadImage();
                break;
            case PreviewKind.Document:
                await LoadDocumentAsync();
                break;
            default:
                ShowUnsupported("该文件类型暂不支持预览。");
                break;
        }
    }

    private void LoadMedia()
    {
        MediaStage.Visibility = Visibility.Visible;
        ImageStage.Visibility = Visibility.Collapsed;
        DocumentStage.Visibility = Visibility.Collapsed;

        var audio = IsAudio(_file);
        MusicStage.Visibility = audio ? Visibility.Visible : Visibility.Collapsed;
        MediaControlsPanel.Visibility = Visibility.Visible;
        NowPlayingTextBlock.Text = _file.FileName;

        Player.Source = new Uri(_file.Path, UriKind.Absolute);
        Player.Play();
        _isPlaying = true;
        PlayPauseButton.Content = "暂停";
        _timer.Start();

        if (audio) StartMusicAnimation();
        App.State.Logger.Info($"打开媒体预览：{_file.Path}");
    }

    private void LoadImage()
    {
        MediaStage.Visibility = Visibility.Collapsed;
        ImageStage.Visibility = Visibility.Visible;
        DocumentStage.Visibility = Visibility.Collapsed;
        MusicStage.Visibility = Visibility.Collapsed;
        MediaControlsPanel.Visibility = Visibility.Collapsed;
        _timer.Stop();

        try
        {
            using var stream = new FileStream(_file.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = stream;
            image.EndInit();
            image.Freeze();

            PreviewImage.Source = image;
            MessageTextBlock.Visibility = Visibility.Collapsed;
            App.State.Logger.Info($"打开图片预览：{_file.Path}");
        }
        catch (Exception ex)
        {
            PreviewImage.Source = null;
            MessageTextBlock.Visibility = Visibility.Visible;
            MessageTextBlock.Text = $"无法查看该图片。当前 Windows 可能未安装对应解码器。\r\n{ex.Message}";
            App.State.Logger.Warning($"图片预览失败：{_file.Path}，{ex.Message}");
        }
    }

    private async Task LoadDocumentAsync()
    {
        MediaStage.Visibility = Visibility.Collapsed;
        ImageStage.Visibility = Visibility.Collapsed;
        DocumentStage.Visibility = Visibility.Visible;
        MusicStage.Visibility = Visibility.Collapsed;
        MediaControlsPanel.Visibility = Visibility.Collapsed;
        _timer.Stop();

        DocumentTextBox.Text = "正在读取文档...";
        MessageTextBlock.Visibility = Visibility.Collapsed;

        try
        {
            var result = await DocumentReader.ReadAsync(_file.Path);
            if (!string.IsNullOrWhiteSpace(result.Error))
            {
                DocumentTextBox.Text = "";
                MessageTextBlock.Visibility = Visibility.Visible;
                MessageTextBlock.Text = result.Error + "\r\n可点击“用默认程序打开”查看完整内容。";
                App.State.Logger.Warning($"文档预览失败：{_file.Path}，{result.Error}");
                return;
            }

            DocumentTextBox.Text = string.IsNullOrWhiteSpace(result.Text)
                ? "该文档没有可提取的文本内容。可点击“用默认程序打开”查看原始文件。"
                : result.Text;

            var suffix = result.PageCount.HasValue ? $"，共 {result.PageCount} 页/工作表/章节" : "";
            App.State.Logger.Info($"打开文档预览：{_file.Path}{suffix}");
        }
        catch (Exception ex)
        {
            DocumentTextBox.Text = "";
            MessageTextBlock.Visibility = Visibility.Visible;
            MessageTextBlock.Text = $"读取文档失败：{ex.Message}";
            App.State.Logger.Error($"文档预览失败：{_file.Path}", ex);
        }
    }

    private void ShowUnsupported(string message)
    {
        MediaStage.Visibility = Visibility.Collapsed;
        ImageStage.Visibility = Visibility.Collapsed;
        DocumentStage.Visibility = Visibility.Collapsed;
        MusicStage.Visibility = Visibility.Collapsed;
        MediaControlsPanel.Visibility = Visibility.Collapsed;
        _timer.Stop();

        MessageTextBlock.Visibility = Visibility.Visible;
        MessageTextBlock.Text = message;
    }

    private async void PreviousButton_Click(object sender, RoutedEventArgs e) => await NavigateAsync(-1);

    private async void NextButton_Click(object sender, RoutedEventArgs e) => await NavigateAsync(1);

    private async Task NavigateAsync(int delta)
        => await NavigateToIndexAsync(_index + delta);

    private async Task NavigateToIndexAsync(int target)
    {
        if (_navigating || target < 0 || target >= _files.Count || target == _index) return;

        _navigating = true;
        try
        {
            StopCurrent();
            _index = target;
            _file = _files[_index];
            Title = $"预览 - {_file.FileName}";
            await LoadPreviewAsync();
            App.State.Logger.Debug($"预览切换：{_file.Path}（{_index + 1}/{_files.Count}）");
        }
        finally
        {
            _navigating = false;
            UpdateNavigation();
        }
    }

    private void StopCurrent()
    {
        _timer.Stop();
        StopMusicAnimation();
        Player.Stop();
        Player.Source = null;
        _isPlaying = false;
        PlayPauseButton.Content = "播放";
        PreviewImage.Source = null;
        DocumentTextBox.Text = string.Empty;

        _seeking = true;
        PositionSlider.Value = 0;
        PositionSlider.Maximum = 0;
        _seeking = false;
        UpdateTimeText();
    }

    private void StartMusicAnimation(bool reset = true)
    {
        if (reset) VinylRotateTransform.Angle = 0;

        var from = VinylRotateTransform.Angle;
        VinylRotateTransform.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(from, from + 360, TimeSpan.FromSeconds(5))
            {
                RepeatBehavior = RepeatBehavior.Forever
            });

        ToneArmTransform.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(ToneArmTransform.Angle, 0, TimeSpan.FromSeconds(0.8))
            {
                FillBehavior = FillBehavior.HoldEnd
            });

        GlowEllipse.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0.35, 0.75, TimeSpan.FromSeconds(1.2))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever
            });
    }

    private void PauseMusicAnimation()
    {
        var angle = VinylRotateTransform.Angle;
        VinylRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        VinylRotateTransform.Angle = angle;

        ToneArmTransform.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(-24, TimeSpan.FromSeconds(0.4))
            {
                FillBehavior = FillBehavior.HoldEnd
            });

        GlowEllipse.BeginAnimation(UIElement.OpacityProperty, null);
        GlowEllipse.Opacity = 0.35;
    }

    private void StopMusicAnimation()
    {
        VinylRotateTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        VinylRotateTransform.Angle = 0;
        ToneArmTransform.BeginAnimation(RotateTransform.AngleProperty, null);
        ToneArmTransform.Angle = -24;
        GlowEllipse.BeginAnimation(UIElement.OpacityProperty, null);
        GlowEllipse.Opacity = 0.35;
    }

    private void UpdateNavigation()
    {
        PreviousButton.IsEnabled = _index > 0;
        NextButton.IsEnabled = _index < _files.Count - 1;
        NavigationTextBlock.Text = $"{_index + 1}/{_files.Count}";
    }

    private void OpenExternallyButton_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(_file.Path) { UseShellExecute = true });
            App.State.Logger.Info($"已用默认程序打开：{_file.Path}");
        }
        catch (Exception ex)
        {
            App.State.Logger.Error($"用默认程序打开失败：{_file.Path}", ex);
            MessageBox.Show(this, $"无法用默认程序打开文件：\r\n{ex.Message}", "打开失败",
                MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
    {
        if (_kind != PreviewKind.Media || Player.Source == null) return;

        if (_isPlaying)
        {
            Player.Pause();
            if (IsAudio(_file)) PauseMusicAnimation();
            _isPlaying = false;
            PlayPauseButton.Content = "播放";
        }
        else
        {
            Player.Play();
            if (IsAudio(_file)) StartMusicAnimation(reset: false);
            _isPlaying = true;
            PlayPauseButton.Content = "暂停";
            _timer.Start();
        }
    }

    private void StopButton_Click(object sender, RoutedEventArgs e)
    {
        if (_kind != PreviewKind.Media) return;

        Player.Stop();
        StopMusicAnimation();
        _isPlaying = false;
        PlayPauseButton.Content = "播放";
        _timer.Stop();

        _seeking = true;
        PositionSlider.Value = 0;
        _seeking = false;
        UpdateTimeText();
    }

    private void Player_MediaOpened(object sender, RoutedEventArgs e)
    {
        PositionSlider.Maximum = Player.NaturalDuration.HasTimeSpan
            ? Player.NaturalDuration.TimeSpan.TotalSeconds
            : 0;
        UpdateTimeText();
    }

    private void Player_MediaFailed(object sender, ExceptionRoutedEventArgs e)
    {
        StopMusicAnimation();
        _isPlaying = false;
        PlayPauseButton.Content = "播放";
        _timer.Stop();
        MessageTextBlock.Visibility = Visibility.Visible;
        MessageTextBlock.Text = "无法播放该媒体文件。可能是文件已损坏、编码不受支持，或系统缺少对应解码器。";
        App.State.Logger.Error($"媒体预览失败：{_file.Path}", e.ErrorException);
    }

    private async void Player_MediaEnded(object sender, RoutedEventArgs e)
    {
        _isPlaying = false;
        PlayPauseButton.Content = "播放";
        _timer.Stop();
        StopMusicAnimation();

        if (_kind == PreviewKind.Media && IsAudio(_file))
        {
            var next = FindNextAudioIndex(_index);
            if (next >= 0)
            {
                App.State.Logger.Info($"当前曲目播放完成，自动播放下一首：{_files[next].FileName}");
                await NavigateToIndexAsync(next);
                return;
            }
        }

        _seeking = true;
        PositionSlider.Value = PositionSlider.Maximum;
        _seeking = false;
        UpdateTimeText();
    }

    private void PositionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_seeking || _kind != PreviewKind.Media || !Player.NaturalDuration.HasTimeSpan) return;

        Player.Position = TimeSpan.FromSeconds(PositionSlider.Value);
        UpdateTimeText();
    }

    private void VolumeSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        Player.Volume = VolumeSlider.Value;
    }

    private void Timer_Tick(object? sender, EventArgs e)
    {
        if (_kind != PreviewKind.Media || !_isPlaying || !Player.NaturalDuration.HasTimeSpan) return;

        _seeking = true;
        PositionSlider.Value = Math.Min(Player.Position.TotalSeconds, PositionSlider.Maximum);
        _seeking = false;
        UpdateTimeText();
    }

    private void UpdateTimeText()
    {
        var position = TimeSpan.FromSeconds(PositionSlider.Value);
        var total = Player.NaturalDuration.HasTimeSpan
            ? Player.NaturalDuration.TimeSpan
            : TimeSpan.Zero;
        TimeTextBlock.Text = $"{FormatTime(position)} / {FormatTime(total)}";
    }

    private static string FormatTime(TimeSpan value)
        => value.TotalHours >= 1
            ? $"{(int)value.TotalHours}:{value.Minutes:00}:{value.Seconds:00}"
            : $"{(int)value.TotalMinutes:00}:{value.Seconds:00}";

    private static bool IsAudio(MediaFile file)
        => file.Category == FileCategory.Audio || AudioExtensions.Contains(Path.GetExtension(file.Path));

    private int FindNextAudioIndex(int from)
    {
        for (var i = from + 1; i < _files.Count; i++)
        {
            if (IsAudio(_files[i])) return i;
        }

        return -1;
    }

    private static PreviewKind GetPreviewKind(MediaFile file)
    {
        var extension = Path.GetExtension(file.Path);

        if (file.Category == FileCategory.Video || VideoExtensions.Contains(extension))
            return PreviewKind.Media;

        if (file.Category == FileCategory.Audio || AudioExtensions.Contains(extension))
            return PreviewKind.Media;

        if (file.Category == FileCategory.Image || ImageExtensions.Contains(extension))
            return PreviewKind.Image;

        if (file.Category == FileCategory.Document ||
            file.Category == FileCategory.EBook ||
            DocumentExtensions.Contains(extension))
        {
            return PreviewKind.Document;
        }

        return PreviewKind.Unsupported;
    }

    public static bool IsPreviewable(MediaFile file)
        => GetPreviewKind(file) != PreviewKind.Unsupported;
}
