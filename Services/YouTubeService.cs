using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace YouTubeSubtitleTool.Services;

public sealed record CaptionTrack(string LanguageCode, string Name, string Kind, string KindLabel, IReadOnlyList<string> Formats, string SrtUrl);

public sealed record VideoInfo(string Url, string Title, string Uploader, string Id, IReadOnlyList<CaptionTrack> Tracks);

/// <summary>透過內嵌 yt-dlp 讀取與下載 YouTube 內容。</summary>
public static class YouTubeService
{
    private static readonly string[] formatOrder = ["srt", "vtt", "json3", "srv1", "srv2", "srv3", "ttml"];

    private static readonly Dictionary<string, string> languageNames = new()
    {
        ["zh"] = "中文", ["zh-Hant"] = "繁體中文", ["zh-Hans"] = "簡體中文", ["zh-TW"] = "繁體中文", ["zh-CN"] = "簡體中文",
        ["en"] = "英文", ["ja"] = "日文", ["ko"] = "韓文", ["fr"] = "法文", ["de"] = "德文", ["es"] = "西班牙文",
        ["it"] = "義大利文", ["pt"] = "葡萄牙文", ["ru"] = "俄文", ["vi"] = "越南文", ["th"] = "泰文", ["id"] = "印尼文", ["ms"] = "馬來文",
    };

    private static readonly HttpClient http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/122.0.0.0 Safari/537.36");
        return client;
    }

    private static async Task RunYtDlpAsync(IEnumerable<string> args, string url, Action<string> onLine, CancellationToken ct)
    {
        await Tools.EnsureReadyAsync().ConfigureAwait(false);
        string[] common =
        [
            "--ignore-config", "--encoding", "utf-8", "--color", "never", "--no-playlist", "--no-warnings",
            "--js-runtimes", "quickjs:" + Tools.QuickJs, "--ffmpeg-location", Tools.Ffmpeg,
        ];
        // "--" 之後只會被當成網址，避免以 - 開頭的輸入被解讀成參數。
        await Tools.RunAsync(Tools.YtDlp, [.. common, .. args, "--", url], onLine, ct).ConfigureAwait(false);
    }

    public static async Task<VideoInfo> GetVideoInfoAsync(string url, CancellationToken ct)
    {
        var json = "";
        try
        {
            // --playlist-items 1：誤貼播放清單或頻道時，不必等整份清單解析完。
            await RunYtDlpAsync(["--skip-download", "--dump-single-json", "--playlist-items", "1"], url,
                line => { if (line.StartsWith('{')) json = line; }, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException("無法讀取影片資訊：" + TextUtil.YouTubeError(ex.Message), ex);
        }
        if (json.Length == 0) throw new InvalidOperationException("無法取得影片資訊。");
        return ParseVideoInfo(url, json);
    }

    public static VideoInfo ParseVideoInfo(string url, string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;
        if (GetString(root, "_type") == "playlist")
            throw new InvalidOperationException("這是播放清單或頻道網址，請貼上單一影片的連結。");

        var tracks = new List<CaptionTrack>();
        AddTracks(root, "subtitles", "manual", "手動字幕", tracks);
        AddTracks(root, "automatic_captions", "auto", "自動產生字幕", tracks);
        return new VideoInfo(url, GetString(root, "title") ?? "YouTube 影片",
            GetString(root, "uploader") ?? GetString(root, "channel") ?? "未知", GetString(root, "id") ?? "未知", tracks);
    }

    private static void AddTracks(JsonElement root, string property, string kind, string kindLabel, List<CaptionTrack> tracks)
    {
        if (!root.TryGetProperty(property, out var languages) || languages.ValueKind != JsonValueKind.Object) return;
        foreach (var language in languages.EnumerateObject().Where(l => l.Value.ValueKind == JsonValueKind.Array))
        {
            var items = language.Value.EnumerateArray().Select(f => (Ext: GetString(f, "ext") ?? "", Url: GetString(f, "url") ?? "")).ToList();
            var srtUrl = items.FirstOrDefault(i => i.Ext == "srt" && i.Url.Length > 0).Url;
            if (string.IsNullOrEmpty(srtUrl)) continue;

            var formats = items.Select(i => i.Ext).Where(e => e.Length > 0).Distinct()
                .OrderBy(e => Array.IndexOf(formatOrder, e) is >= 0 and var i ? i : formatOrder.Length).ToList();
            tracks.Add(new CaptionTrack(language.Name, languageNames.GetValueOrDefault(language.Name, language.Name), kind, kindLabel, formats, srtUrl));
        }
    }

    private static string? GetString(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    public static async Task<string> DownloadCaptionAsync(VideoInfo video, CaptionTrack track, string outputDir, CancellationToken ct)
    {
        Directory.CreateDirectory(outputDir);
        var name = $"{TextUtil.SanitizeFilename(video.Title)}_{TextUtil.SanitizeFilename(track.LanguageCode)}_{track.Kind}.srt";
        var path = Path.Combine(outputDir, name);

        byte[] content;
        try
        {
            content = await http.GetByteArrayAsync(track.SrtUrl, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (ex.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new InvalidOperationException($"{track.Name}：YouTube 暫時限制下載次數，請稍後再試，或減少一次勾選的語系。", ex);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException($"{track.Name}：{ex.Message}", ex);
        }
        // YouTube 偶爾回傳 200 但內容是空的，不能當成下載成功。
        if (content.Length == 0) throw new InvalidOperationException($"{track.Name}：YouTube 回傳空白內容，請重新分析後再試。");

        await File.WriteAllBytesAsync(path, content, ct).ConfigureAwait(false);
        return path;
    }

    /// <summary>下載音訊供 Whisper 辨識。</summary>
    public static Task<string> DownloadAudioForTranscriptionAsync(string url, Action<string> notify, CancellationToken ct)
    {
        notify("正在下載沒有 CC 字幕的 YouTube 影片音訊。");
        return DownloadAsync(["-f", "bestaudio/best"], Path.Combine(Tools.TempDir, "media"), "", url, "YouTube 音訊", "YouTube 音訊下載失敗",
            (message, _) => notify(message), ct);
    }

    public static Task<string> DownloadMediaAsync(string url, string outputDir, string format, string quality, Action<string, double?> notify, CancellationToken ct)
    {
        // 檔名帶畫質或音質，否則換選項重新下載時 yt-dlp 會誤認檔案已存在而略過。
        var match = Regex.Match(quality, @"\d+");
        if (format == "mp3")
        {
            notify($"正在下載 YouTube 音訊並轉成 MP3，音質：{quality}。", null);
            return DownloadAsync(["-f", "bestaudio/best", "-x", "--audio-format", "mp3", "--audio-quality", match.Value + "K"],
                outputDir, $"-{match.Value}kbps", url, "MP3", "YouTube 音訊下載失敗", notify, ct);
        }

        var limit = match.Success ? $"[height<={match.Value}]" : "";
        var selector = $"bv*{limit}[ext=mp4]+ba[ext=m4a]/b{limit}[ext=mp4]/bv*{limit}+ba/b{limit}/b";
        notify($"正在下載 YouTube 影片，畫質：{quality}。", null);
        return DownloadAsync(["-f", selector, "--merge-output-format", "mp4", "--remux-video", "mp4"],
            outputDir, "-%(height)sp", url, "MP4", "YouTube 影片下載失敗", notify, ct);
    }

    private static async Task<string> DownloadAsync(string[] formatArgs, string outputDir, string suffix, string url, string label, string failure,
        Action<string, double?> notify, CancellationToken ct)
    {
        var output = "";
        try
        {
            Directory.CreateDirectory(outputDir);
            // 輸出範本中的 % 有特殊意義，資料夾名稱若含 % 需跳脫。
            var template = Path.Combine(Path.GetFullPath(outputDir).Replace("%", "%%"), "%(title).160B-%(id)s" + suffix + ".%(ext)s");
            string[] args =
            [
                .. formatArgs, "-o", template, "--windows-filenames", "--playlist-items", "1",
                "--quiet", "--progress", "--newline", "--no-simulate", "--print", "after_move:FILE|%(filepath)s",
                "--progress-template", "download:PROG|%(progress.status)s|%(progress.downloaded_bytes)s|%(progress.total_bytes)s|%(progress.total_bytes_estimate)s",
            ];
            await RunYtDlpAsync(args, url, line =>
            {
                if (line.StartsWith("FILE|")) output = line[5..];
                else if (line.StartsWith("PROG|")) ReportProgress(line.Split('|'), label, notify);
            }, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException($"{failure}：{TextUtil.YouTubeError(ex.Message)}", ex);
        }
        return File.Exists(output) ? output : throw new InvalidOperationException("下載完成，但找不到產出的檔案。");
    }

    private static void ReportProgress(string[] fields, string label, Action<string, double?> notify)
    {
        if (fields.Length < 5) return;
        if (fields[1] == "finished") { notify("下載完成，正在整理輸出檔案……", 1); return; }

        static double Number(string text) => double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) ? value : 0;
        var exact = Number(fields[3]);
        var total = exact > 0 ? exact : Number(fields[4]);
        if (total <= 0) { notify($"正在下載 {label}……", null); return; }
        var progress = Math.Clamp(Number(fields[2]) / total, 0, 1);
        notify($"正在下載 {label}：{(progress * 100).ToString("F1", CultureInfo.InvariantCulture)}%", progress);
    }
}
