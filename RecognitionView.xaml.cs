using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using YouTubeSubtitleTool.Services;

namespace YouTubeSubtitleTool;

/// <summary>YouTube 無字幕影片與本機媒體共用的 Whisper 辨識頁，於主視窗內滑入顯示。</summary>
public partial class RecognitionView : UserControl
{
    private static readonly HashSet<string> mediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".mp4", ".wav", ".m4a", ".ogg", ".webm", ".mkv", ".mov", ".aac", ".flac",
    };

    private static readonly Dictionary<string, string> languages = new()
    {
        ["自動判斷"] = "", ["中文"] = "zh", ["英文"] = "en", ["日文"] = "ja", ["韓文"] = "ko", ["西班牙文"] = "es",
    };

    /// <summary>使用者要求返回下載頁。</summary>
    public event Action? BackRequested;

    /// <summary>辨識開始（true）或結束（false）。</summary>
    public event Action<bool>? BusyChanged;

    /// <summary>輸出資料夾由主畫面提供。</summary>
    public Func<string> GetOutputDir { get; set; } = () => App.DefaultDownloadDir;

    private string youtubeUrl = "";
    private string? filePath;
    private (string Url, string Path)? downloaded; // 同一影片換設定重新辨識時，不必重新下載
    private string? lastOutputPath;
    private CancellationTokenSource? working;

    public RecognitionView()
    {
        InitializeComponent();
        ModelBox.ItemsSource = new[] { "tiny", "base", "small", "medium", "large-v3" };
        ModelBox.SelectedItem = "medium";
        LanguageBox.ItemsSource = languages.Keys;
        LanguageBox.SelectedItem = "自動判斷";
        DeviceBox.ItemsSource = new[] { "auto", "gpu", "cpu" };
        DeviceBox.SelectedItem = "auto";
        PrecisionBox.ItemsSource = new[] { "float16", "int8", "int5" };
        PrecisionBox.SelectedItem = "float16";
        StatusText.Text = "請選擇媒體檔或貼回主畫面讀取 YouTube。";
        SourceTitleText.Text = "可選擇音訊或影片檔進行辨識";
        FileText.Text = "尚未選擇媒體檔";
    }

    private Window Host => Window.GetWindow(this)!;

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke();

    /// <summary>停止進行中的辨識。</summary>
    public void Cancel() => working?.Cancel();

    private void SetBusy(bool busy) => SettingsPanel.IsEnabled = CheckButton.IsEnabled = !busy;

    // ---------- 媒體來源 ----------

    /// <summary>由主畫面帶入沒有字幕的影片；辨識進行中不更換來源。</summary>
    public void SetYouTubeSource(string url, string title)
    {
        if (working is not null) return;
        UrlBox.Text = url;
        youtubeUrl = url;
        filePath = null;
        SourceTitleText.Text = title.Length > 0 ? title : url;
        FileText.Text = "來源：YouTube 影片";
        StatusText.Text = "YouTube 無 CC 字幕，按「開始辨識」會先下載音訊再產生 SRT。";
    }

    private void ChooseFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "選擇音訊或影片",
            Filter = $"媒體檔|{string.Join(";", mediaExtensions.Select(x => "*" + x))}|所有檔案|*.*",
        };
        if (dialog.ShowDialog(Host) != true) return;
        if (!mediaExtensions.Contains(Path.GetExtension(dialog.FileName))
            && !MessageDialog.Ask(Host, "這個副檔名不在常見清單內，仍要嘗試辨識嗎？")) return;

        filePath = dialog.FileName;
        youtubeUrl = "";
        UrlBox.Text = "";
        SourceTitleText.Text = "本機媒體檔";
        ShowFile(filePath);
        StatusText.Text = "本機檔案已就緒，可以開始辨識。";
    }

    private void ShowFile(string path) =>
        FileText.Text = $"{Path.GetFileName(path)}\n{TextUtil.ReadableBytes(new FileInfo(path).Length)}";

    private void UrlBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) UseUrl_Click(sender, e);
    }

    private void UseUrl_Click(object sender, RoutedEventArgs e)
    {
        var url = UrlBox.Text.Trim();
        if (url.Length == 0)
        {
            MessageDialog.Warn(Host, "請先貼上 YouTube 網址。");
            return;
        }
        SetYouTubeSource(url, "");
        StatusText.Text = "YouTube 網址已設定，按「開始辨識」會先下載音訊再產生 SRT。";
    }

    // ---------- 環境檢查與辨識 ----------

    private async void Check_Click(object sender, RoutedEventArgs e)
    {
        SetBusy(true);
        StartButton.IsEnabled = false;
        StatusText.Text = "正在檢查環境……";
        try
        {
            var (report, gpu) = await Task.Run(WhisperService.CheckEnvironmentAsync);
            EnvironmentBox.Text = report;
            EnvironmentTab.Visibility = Visibility.Visible;
            OutputTabs.SelectedItem = EnvironmentTab;
            DeviceBox.SelectedItem = gpu ? "auto" : "cpu";
            StatusText.Text = "環境檢查完成，詳細資訊已放到「環境資訊」頁。";
        }
        catch (Exception ex) { StatusText.Text = $"環境檢查失敗：{ex.Message}"; }
        finally
        {
            SetBusy(false);
            StartButton.IsEnabled = true;
        }
    }

    private async void Start_Click(object sender, RoutedEventArgs e)
    {
        if (working is not null)
        {
            StartButton.IsEnabled = false;
            StatusText.Text = "正在停止辨識……";
            Cancel();
            return;
        }
        // 已貼網址但忘了按「使用網址」時直接採用。
        var typed = UrlBox.Text.Trim();
        if (typed.Length > 0 && typed != youtubeUrl) SetYouTubeSource(typed, "");
        if (filePath is null && youtubeUrl.Length == 0)
        {
            MessageDialog.Warn(Host, "請先選擇媒體檔，或從主畫面貼 YouTube 連結讀取。");
            return;
        }

        var options = new TranscribeOptions("", (string)ModelBox.SelectedItem, languages[(string)LanguageBox.SelectedItem],
            (string)DeviceBox.SelectedItem, (string)PrecisionBox.SelectedItem,
            FineRadio.IsChecked == true ? "fine" : LooseRadio.IsChecked == true ? "loose" : "standard", GetOutputDir());

        ClearOutputs();
        OutputTabs.SelectedIndex = 0;
        SetBusy(true);
        StartButton.Content = "停止辨識";
        StatusText.Text = "正在準備辨識工作。第一次使用該模型會下載模型檔。";
        var ct = (working = new CancellationTokenSource()).Token;
        BusyChanged?.Invoke(true);
        IProgress<string> progress = new Progress<string>(message => { if (!ct.IsCancellationRequested) StatusText.Text = message; });
        try
        {
            var media = filePath ?? await GetYouTubeAudioAsync(youtubeUrl, progress.Report, ct);
            var result = await Task.Run(() => WhisperService.TranscribeAsync(options with { FilePath = media }, progress.Report, ct), ct);

            lastOutputPath = result.OutputPath;
            TranscriptBox.Text = result.Transcript;
            SrtBox.Text = result.Srt;
            MetaText.Text = $"{result.Segments} 段 · {result.Device} · {result.Elapsed} 秒";
            SaveSrtButton.IsEnabled = SaveTranscriptButton.IsEnabled = true;
            StatusText.Text = $"辨識完成，已輸出：{result.OutputPath}";
        }
        catch (Exception) when (ct.IsCancellationRequested) { StatusText.Text = "已停止辨識。"; }
        catch (Exception ex)
        {
            StatusText.Text = $"辨識失敗：{ex.Message}";
            MessageDialog.Error(Host, $"辨識失敗：\n{ex.Message}");
        }
        finally
        {
            working = null;
            SetBusy(false);
            StartButton.Content = "開始辨識";
            StartButton.IsEnabled = true;
            BusyChanged?.Invoke(false);
        }
    }

    private async Task<string> GetYouTubeAudioAsync(string url, Action<string> notify, CancellationToken ct)
    {
        if (downloaded is not { } cached || cached.Url != url || !File.Exists(cached.Path))
        {
            cached = (url, await YouTubeService.DownloadAudioForTranscriptionAsync(url, notify, ct));
            downloaded = cached;
        }
        ShowFile(cached.Path);
        return cached.Path;
    }

    // ---------- 輸出 ----------

    private void OpenFolder_Click(object sender, RoutedEventArgs e) => App.OpenFolder(Host, GetOutputDir());

    private void SaveSrt_Click(object sender, RoutedEventArgs e) =>
        SaveAs("另存 SRT", ".srt", "SRT 字幕|*.srt|所有檔案|*.*", SrtBox.Text, "已另存");

    private void SaveTranscript_Click(object sender, RoutedEventArgs e) =>
        SaveAs("下載逐字稿", ".txt", "文字檔|*.txt|所有檔案|*.*", TranscriptBox.Text, "逐字稿已儲存");

    private void SaveAs(string title, string extension, string filter, string text, string doneMessage)
    {
        var dialog = new SaveFileDialog
        {
            Title = title,
            DefaultExt = extension,
            Filter = filter,
            FileName = Path.GetFileNameWithoutExtension(lastOutputPath) + extension,
        };
        if (Directory.Exists(GetOutputDir())) dialog.InitialDirectory = Path.GetFullPath(GetOutputDir());
        if (dialog.ShowDialog(Host) != true) return;
        try
        {
            TextUtil.WriteTextFile(dialog.FileName, text);
            StatusText.Text = $"{doneMessage}：{dialog.FileName}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageDialog.Error(Host, $"無法儲存檔案：\n{ex.Message}");
        }
    }

    private void ClearOutput_Click(object sender, RoutedEventArgs e) => ClearOutputs();

    private void ClearOutputs()
    {
        lastOutputPath = null;
        MetaText.Text = "";
        SaveSrtButton.IsEnabled = SaveTranscriptButton.IsEnabled = false;
        TranscriptBox.Text = "";
        SrtBox.Text = "";
        EnvironmentBox.Text = "";
        EnvironmentTab.Visibility = Visibility.Collapsed;
        if (OutputTabs.SelectedItem == EnvironmentTab) OutputTabs.SelectedIndex = 0;
    }
}
