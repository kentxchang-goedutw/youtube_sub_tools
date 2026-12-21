using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using YouTubeSubtitleTool.Services;

namespace YouTubeSubtitleTool;

/// <summary>字幕清單的一列。</summary>
public sealed class CaptionItem(CaptionTrack track, bool isChecked) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public CaptionTrack Track { get; } = track;
    public string Language => $"{Track.Name} ({Track.LanguageCode})";
    public string Formats => string.Join(", ", Track.Formats);

    public bool IsChecked
    {
        get;
        set { field = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked))); }
    } = isChecked;
}

public partial class MainWindow : Window
{
    private const string AuthorUrl = "https://kentxchang.blogspot.tw";
    private const string IdleStatus = "請貼上 YouTube 連結後按下「讀取字幕」。";

    private VideoInfo? video;
    private List<CaptionItem> captions = [];
    private CancellationTokenSource? loading;
    private bool recognitionOpen, recognitionBusy;

    public MainWindow()
    {
        InitializeComponent();
        Height = Math.Min(780, SystemParameters.WorkArea.Height);
        FormatBox.ItemsSource = new[] { "mp4", "mp3" };
        FormatBox.SelectedItem = "mp4";
        QualityBox.ItemsSource = new[] { "最佳", "1080p", "720p", "480p", "360p", "240p", "144p" };
        QualityBox.SelectedItem = "720p";
        BitrateBox.ItemsSource = new[] { "320 kbps", "256 kbps", "192 kbps", "128 kbps", "96 kbps" };
        BitrateBox.SelectedItem = "192 kbps";
        OutputDirBox.Text = App.DefaultDownloadDir;
        StatusText.Text = IdleStatus;
        ShowEmpty("尚未讀取字幕。");
        Recognition.GetOutputDir = () => OutputDir;
        Recognition.BackRequested += () => SlideRecognition(false);
        Recognition.BusyChanged += busy =>
        {
            recognitionBusy = busy;
            RecognitionButton.Content = busy ? "辨識進行中…" : recognitionOpen ? "語音辨識" : "查看辨識結果";
        };
        Loaded += async (_, _) => { if (await PrepareToolsAsync()) await UpdateYtDlpAsync(); };
    }

    /// <summary>資料夾欄位留空時使用預設位置。</summary>
    private string OutputDir => OutputDirBox.Text.Trim() is { Length: > 0 } dir ? dir : App.DefaultDownloadDir;

    private async Task<bool> PrepareToolsAsync()
    {
        const string preparing = "正在準備內建的 FFmpeg 等工具（僅首次執行需要）……";
        StatusText.Text = preparing;
        try
        {
            await Tools.EnsureReadyAsync();
            if (StatusText.Text == preparing) StatusText.Text = IdleStatus;
            return true;
        }
        catch (Exception ex)
        {
            StatusText.Text = $"內建工具準備失敗：{ex.Message}";
            MessageDialog.Error(this, $"內建工具準備失敗，請確認磁碟空間或防毒軟體設定後重新開啟程式。\n\n{ex.Message}");
            return false;
        }
    }

    /// <summary>背景更新 yt-dlp；只在狀態列閒置時顯示訊息，不蓋掉使用者正在進行的工作。</summary>
    private async Task UpdateYtDlpAsync()
    {
        var shown = IdleStatus;
        void Show(string message)
        {
            if (StatusText.Text == shown) StatusText.Text = shown = message;
        }
        IProgress<string> progress = new Progress<string>(Show);
        try
        {
            if (await YtDlpUpdater.UpdateAsync(progress.Report) is { } version)
                Show($"yt-dlp 已自動更新至 {version}。\n{IdleStatus}");
        }
        catch (Exception ex)
        {
            Show($"yt-dlp 自動更新未完成，繼續使用現有版本（{ex.Message}）。\n{IdleStatus}");
        }
    }

    private bool TryGetUrl(out string url)
    {
        url = UrlBox.Text.Trim();
        if (url.Length > 0) return true;
        MessageDialog.Warn(this, "請先貼上 YouTube 影片連結。");
        return false;
    }

    // ---------- 讀取字幕 ----------

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && LoadButton.IsEnabled) Load_Click(sender, e);
    }

    private async void Load_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetUrl(out var url)) return;

        var current = loading = new CancellationTokenSource();
        video = null;
        LoadButton.IsEnabled = false;
        DownloadButton.IsEnabled = false;
        ShowEmpty("正在讀取字幕清單……");
        VideoInfoText.Text = "正在讀取影片資訊……";
        StatusText.Text = "正在讀取字幕清單，請稍候……";
        try
        {
            var result = await YouTubeService.GetVideoInfoAsync(url, current.Token);
            if (current != loading) return; // 等待期間已按「清除」
            ShowVideo(result);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) when (current == loading)
        {
            VideoInfoText.Text = "讀取失敗。";
            ShowEmpty("讀取失敗。");
            StatusText.Text = $"讀取失敗：{ex.Message}";
            LoadButton.IsEnabled = true;
            MessageDialog.Error(this, $"讀取失敗：\n{ex.Message}");
        }
        catch (Exception) { } // 已按「清除」，不再回報
    }

    private void ShowVideo(VideoInfo result)
    {
        video = result;
        LoadButton.IsEnabled = true;
        VideoInfoText.Text = $"影片：{result.Title}\n頻道：{result.Uploader}｜ID：{result.Id}";

        if (result.Tracks.Count > 0)
        {
            captions = result.Tracks.Select((t, i) => new CaptionItem(t, i == 0)).ToList();
            CaptionList.ItemsSource = captions;
            EmptyText.Text = "";
            DownloadButton.IsEnabled = true;
            StatusText.Text = $"找到 {captions.Count} 個原生 SRT 字幕語系，已進入字幕下載介面。";
            return;
        }

        ShowEmpty("沒有找到原生 SRT 字幕，可改用語音辨識產生。");
        StatusText.Text = "這部影片沒有可直接下載的 SRT 字幕，已開啟語音辨識，可下載音訊後產生 SRT。";
        OpenRecognition(result.Url, result.Title);
    }

    private void ShowEmpty(string message)
    {
        captions = [];
        CaptionList.ItemsSource = null;
        EmptyText.Text = message;
    }

    private void Clear_Click(object sender, RoutedEventArgs e)
    {
        loading?.Cancel();
        loading = null;
        video = null;
        UrlBox.Text = "";
        VideoInfoText.Text = "尚未讀取影片。";
        ShowEmpty("尚未讀取字幕。");
        LoadButton.IsEnabled = true;
        DownloadButton.IsEnabled = false;
        // 影片仍在下載時保留其進度。
        if (!MediaButton.IsEnabled) return;
        MediaProgress.Value = 0;
        StatusText.Text = IdleStatus;
    }

    // ---------- 字幕清單 ----------

    private void CaptionItem_Click(object sender, MouseButtonEventArgs e)
    {
        if (((ListBoxItem)sender).DataContext is CaptionItem item) item.IsChecked = !item.IsChecked;
    }

    private void CaptionList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space || CaptionList.SelectedItem is not CaptionItem item) return;
        item.IsChecked = !item.IsChecked;
        e.Handled = true;
    }

    private void SelectAll_Click(object sender, RoutedEventArgs e) => captions.ForEach(c => c.IsChecked = true);

    private void SelectNone_Click(object sender, RoutedEventArgs e) => captions.ForEach(c => c.IsChecked = false);

    // ---------- 下載 ----------

    private void ChooseDir_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "選擇字幕儲存資料夾" };
        if (Directory.Exists(OutputDir)) dialog.InitialDirectory = Path.GetFullPath(OutputDir);
        if (dialog.ShowDialog(this) == true) OutputDirBox.Text = dialog.FolderName;
    }

    private async void Download_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetUrl(out var url)) return;
        if (video is not { } target) return;
        if (url != target.Url)
        {
            // 清單屬於先前分析的影片，直接下載會得到錯的字幕。
            MessageDialog.Warn(this, "影片連結已變更，請先按「開始分析 / 讀取字幕」更新字幕清單。");
            return;
        }
        var selected = captions.Where(c => c.IsChecked).Select(c => c.Track).ToList();
        if (selected.Count == 0)
        {
            MessageDialog.Warn(this, "請至少選擇一個字幕。");
            return;
        }

        var outputDir = OutputDir;
        var files = new List<string>();
        DownloadButton.IsEnabled = false;
        try
        {
            foreach (var track in selected)
            {
                StatusText.Text = $"正在下載字幕（{files.Count + 1}/{selected.Count}），請稍候……";
                files.Add(await YouTubeService.DownloadCaptionAsync(target, track, outputDir, CancellationToken.None));
                await Task.Delay(200);
            }
            var list = string.Join("\n", files);
            StatusText.Text = $"下載完成：\n{list}";
            if (MessageDialog.Ask(this, $"字幕下載完成！\n\n{list}\n\n是否開啟字幕所在資料夾？")) App.OpenFolder(this, outputDir);
        }
        catch (Exception ex)
        {
            var saved = files.Count > 0 ? $"\n\n已完成 {files.Count} 個：\n{string.Join("\n", files)}" : "";
            StatusText.Text = $"下載失敗：{ex.Message}{saved}";
            MessageDialog.Error(this, $"字幕下載失敗：\n{ex.Message}{saved}");
        }
        finally { DownloadButton.IsEnabled = video is not null && captions.Count > 0; }
    }

    /// <summary>mp4 選畫質，mp3 選音質。</summary>
    private void Format_Changed(object sender, SelectionChangedEventArgs e)
    {
        var audio = (string)FormatBox.SelectedItem == "mp3";
        QualityLabel.Text = audio ? "音質" : "畫質";
        QualityBox.Visibility = audio ? Visibility.Collapsed : Visibility.Visible;
        BitrateBox.Visibility = audio ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Media_Click(object sender, RoutedEventArgs e)
    {
        if (!TryGetUrl(out var url)) return;
        var format = (string)FormatBox.SelectedItem;
        var quality = (string)(format == "mp3" ? BitrateBox : QualityBox).SelectedItem;
        MediaButton.IsEnabled = false;
        MediaProgress.Value = 0;
        StatusText.Text = $"正在下載 {format.ToUpperInvariant()}，請稍候……";

        IProgress<(string Message, double? Value)> progress = new Progress<(string Message, double? Value)>(p =>
        {
            StatusText.Text = p.Message;
            if (p.Value is { } value) MediaProgress.Value = value;
        });
        try
        {
            var path = await YouTubeService.DownloadMediaAsync(url, OutputDir, format, quality,
                (message, value) => progress.Report((message, value)), CancellationToken.None);
            MediaProgress.Value = 1;
            StatusText.Text = $"影片/音訊下載完成：\n{path}";
            MessageDialog.Info(this, $"影片/音訊下載完成！\n\n{path}");
        }
        catch (Exception ex)
        {
            MediaProgress.Value = 0;
            StatusText.Text = $"影片/音訊下載失敗：{ex.Message}";
            MessageDialog.Error(this, $"影片/音訊下載失敗：\n{ex.Message}");
        }
        finally { MediaButton.IsEnabled = true; }
    }

    // ---------- 其他 ----------

    private void Recognition_Click(object sender, RoutedEventArgs e) => OpenRecognition("", "");

    private void OpenRecognition(string url, string title)
    {
        if (url.Length > 0) Recognition.SetYouTubeSource(url, title);
        SlideRecognition(true);
    }

    /// <summary>辨識頁滑入或滑出；被蓋住的頁面會隱藏，避免 Tab 鍵跳到看不見的按鈕。</summary>
    private void SlideRecognition(bool open)
    {
        if (recognitionOpen == open) return;
        recognitionOpen = open;
        var width = ((FrameworkElement)Recognition.Parent).ActualWidth;
        var slide = (TranslateTransform)Recognition.RenderTransform;
        if (open)
        {
            if (!recognitionBusy) RecognitionButton.Content = "語音辨識";
            if (Recognition.Visibility != Visibility.Visible) slide.X = width;
            Recognition.Visibility = Visibility.Visible;
        }
        else UsagePanel.Visibility = DownloadPage.Visibility = Visibility.Visible;

        void Finish()
        {
            if (recognitionOpen != open) return; // 動畫途中又切換方向
            if (open)
            {
                UsagePanel.Visibility = DownloadPage.Visibility = Visibility.Hidden;
                Recognition.BackButton.Focus();
            }
            else
            {
                Recognition.Visibility = Visibility.Collapsed;
                RecognitionButton.Focus();
            }
        }

        // 使用者在 Windows 關閉動畫效果時直接切換。
        var duration = TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? 320 : 0);
        var animation = new DoubleAnimation(open ? 0 : width, duration) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        animation.Completed += (_, _) => Finish();
        slide.BeginAnimation(TranslateTransform.XProperty, animation);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.Escape && recognitionOpen)
        {
            SlideRecognition(false);
            e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        Recognition.Cancel();
        base.OnClosing(e);
    }

    private void Author_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(AuthorUrl) { UseShellExecute = true });
}
