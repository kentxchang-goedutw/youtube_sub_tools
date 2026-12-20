using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using Whisper.net;
using Whisper.net.LibraryLoader;

namespace YouTubeSubtitleTool.Services;

public sealed record TranscribeOptions(string FilePath, string Model, string Language, string Device, string Precision, string SegmentMode, string OutputDir);

public sealed record TranscribeResult(string Transcript, string Srt, int Segments, string Device, double Elapsed, string OutputPath);

/// <summary>一段語音在「去靜音後音訊」與「原始音訊」中的位置（秒）。</summary>
public readonly record struct SpeechSpan(double PackedStart, double OriginalStart, double Length);

/// <summary>本機 Whisper 辨識（whisper.cpp），支援 GPU（Vulkan）與 CPU。</summary>
public static class WhisperService
{
    private const int SampleRate = 16000;
    private const string ModelBaseUrl = "https://huggingface.co/sandrohanea/whisper.net/resolve/v4";
    private static readonly string modelDir = Path.Combine(Tools.DataDir, "models");
    private static readonly HttpClient http = new() { Timeout = Timeout.InfiniteTimeSpan };

    private static bool IsGpuRuntime => RuntimeOptions.LoadedLibrary == RuntimeLibrary.Vulkan;

    private static void ConfigureRuntime()
    {
        // Whisper.net 會取此路徑的上層資料夾，再尋找其中的 runtimes\。
        RuntimeOptions.LibraryPath = Path.Combine(Tools.ToolsDir, "whisper.dll");
        // 沒有 Vulkan 驅動的電腦會自動載入純 CPU 版。
        RuntimeOptions.RuntimeLibraryOrder = [RuntimeLibrary.Vulkan, RuntimeLibrary.Cpu];
    }

    public static async Task<TranscribeResult> TranscribeAsync(TranscribeOptions options, Action<string> notify, CancellationToken ct)
    {
        var timer = Stopwatch.StartNew();
        await Tools.EnsureReadyAsync().ConfigureAwait(false);
        Directory.CreateDirectory(options.OutputDir);
        ConfigureRuntime();

        notify("正在用 FFmpeg 解碼音訊。");
        var samples = await DecodeAudioAsync(options.FilePath, ct).ConfigureAwait(false);

        notify("正在過濾靜音片段。");
        var (speech, map) = ExtractSpeech(samples);
        samples = [];
        if (speech.Length == 0) throw new InvalidOperationException("沒有辨識到可輸出的字幕內容。");

        var useGpu = options.Device == "gpu" || options.Device == "auto" && (await QueryNvidiaAsync(ct).ConfigureAwait(false)).Available;
        List<Segment> segments;
        try
        {
            // 與原版相同：CPU 一律使用 int8。
            segments = await RunModelAsync(options, useGpu ? options.Precision : "int8", useGpu, speech, map, notify, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (useGpu && ex is not (OperationCanceledException or IOException))
        {
            notify("GPU 無法使用，已自動改用 CPU / int8。");
            useGpu = false;
            segments = await RunModelAsync(options, "int8", false, speech, map, notify, ct).ConfigureAwait(false);
        }
        if (segments.Count == 0) throw new InvalidOperationException("沒有辨識到可輸出的字幕內容。");

        var subtitles = TextUtil.RebuildSegments(segments, options.SegmentMode);
        var srt = TextUtil.ToSrt(subtitles);
        var outputPath = Path.Combine(options.OutputDir,
            $"{TextUtil.SanitizeStem(Path.GetFileNameWithoutExtension(options.FilePath))}-{DateTimeOffset.UtcNow.ToUnixTimeSeconds()}.srt");
        TextUtil.WriteTextFile(outputPath, srt);

        return new TranscribeResult(string.Join("\n", subtitles.Select(s => s.Text)), srt, subtitles.Count,
            useGpu && IsGpuRuntime ? "gpu" : "cpu", Math.Round(timer.Elapsed.TotalSeconds, 2), outputPath);
    }

    private static async Task<List<Segment>> RunModelAsync(TranscribeOptions options, string precision, bool useGpu, float[] speech,
        List<SpeechSpan> map, Action<string> notify, CancellationToken ct)
    {
        var modelPath = await EnsureModelAsync(options.Model, precision, notify, ct).ConfigureAwait(false);
        notify($"使用 {(useGpu ? "gpu" : "cpu")} / {precision} 載入 {options.Model} 模型。");

        using var factory = WhisperFactory.FromPath(modelPath, new WhisperFactoryOptions { UseGpu = useGpu });
        var builder = factory.CreateBuilder()
            .WithThreads(Math.Clamp(Environment.ProcessorCount / 2, 1, 16))
            .WithBeamSearchSamplingStrategy(beam => beam.WithBeamSize(5));
        builder = options.Language.Length == 0 ? builder.WithLanguageDetection() : builder.WithLanguage(options.Language);
        await using var processor = builder.Build();

        notify("模型已載入，開始辨識。");
        var segments = new List<Segment>();
        await foreach (var item in processor.ProcessAsync(speech, ct).ConfigureAwait(false))
        {
            var text = TextUtil.CleanText(item.Text);
            if (text.Length == 0) continue;
            var (start, end) = RestoreTime(map, item.Start.TotalSeconds, item.End.TotalSeconds);
            segments.Add(new Segment(start, end, text));
            notify($"已處理到 {TextUtil.ShortTime(end)}。");
        }
        return segments;
    }

    private static async Task<string> EnsureModelAsync(string model, string precision, Action<string> notify, CancellationToken ct)
    {
        var folder = precision switch { "float16" => "classic", "int8" => "q8_0", _ => "q5_0" };
        var path = Path.Combine(modelDir, $"ggml-{model}-{folder}.bin");
        if (File.Exists(path)) return path;

        Directory.CreateDirectory(modelDir);
        // 先寫暫存檔，完整後才改名，避免中斷後留下損壞模型。
        var partial = $"{path}.{Environment.ProcessId}.part";
        try
        {
            using var response = await http.GetAsync($"{ModelBaseUrl}/{folder}/ggml-{model}.bin", HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? 0;
            await using (var input = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var output = File.Create(partial))
            {
                var buffer = new byte[1 << 20];
                long downloaded = 0, lastPercent = -1;
                int read;
                while ((read = await input.ReadAsync(buffer, ct).AsTask().WaitAsync(TimeSpan.FromSeconds(60), ct).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
                    downloaded += read;
                    if (total <= 0 || downloaded * 100 / total == lastPercent) continue;
                    lastPercent = downloaded * 100 / total;
                    notify($"首次使用，正在下載 {model} 模型（{TextUtil.ReadableBytes(total)}）：{lastPercent}%");
                }
                if (total > 0 && downloaded != total) throw new IOException("下載未完成");
            }
            File.Move(partial, path, overwrite: true);
            return path;
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or TimeoutException)
        {
            throw new IOException($"模型下載失敗，請檢查網路與磁碟空間後再試：{ex.Message}", ex);
        }
        finally { File.Delete(partial); }
    }

    private static async Task<float[]> DecodeAudioAsync(string path, CancellationToken ct)
    {
        Directory.CreateDirectory(Tools.TempDir);
        var raw = Path.Combine(Tools.TempDir, Guid.NewGuid().ToString("N") + ".f32");
        try
        {
            await Tools.RunAsync(Tools.Ffmpeg,
                ["-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-i", path, "-map", "0:a:0", "-ac", "1", "-ar", SampleRate.ToString(), "-f", "f32le", raw],
                _ => { }, ct).ConfigureAwait(false);

            using var stream = File.OpenRead(raw);
            var samples = new float[stream.Length / sizeof(float)];
            // Span 的位元組數上限約 2GB，長音檔需分段讀取。
            const int block = 1 << 24;
            for (var offset = 0; offset < samples.Length; offset += block)
                stream.ReadExactly(MemoryMarshal.AsBytes(samples.AsSpan(offset, Math.Min(block, samples.Length - offset))));
            return samples;
        }
        catch (InvalidOperationException ex)
        {
            throw new InvalidOperationException("無法讀取音訊，檔案可能沒有聲音或已損壞：\n" + ex.Message, ex);
        }
        finally { File.Delete(raw); }
    }

    private static (float[] Speech, List<SpeechSpan> Map) ExtractSpeech(float[] samples)
    {
        using var factory = WhisperVadFactory.FromPath(Tools.VadModel, new WhisperFactoryOptions { UseGpu = false });
        using var vad = factory.CreateBuilder()
            .WithMinSilenceDuration(TimeSpan.FromSeconds(2))
            .WithSpeechPadding(TimeSpan.FromMilliseconds(400))
            .Build();

        var ranges = new List<(int Start, int End)>();
        foreach (var item in vad.DetectSpeech(samples))
        {
            var start = (int)Math.Clamp(item.Start.TotalSeconds * SampleRate, 0, samples.Length);
            var end = (int)Math.Clamp(item.End.TotalSeconds * SampleRate, 0, samples.Length);
            if (ranges.Count > 0) start = Math.Max(start, ranges[^1].End); // 前後緩衝可能重疊
            if (end > start) ranges.Add((start, end));
        }

        var speech = new float[ranges.Sum(r => r.End - r.Start)];
        var map = new List<SpeechSpan>();
        var position = 0;
        foreach (var (start, end) in ranges)
        {
            samples.AsSpan(start, end - start).CopyTo(speech.AsSpan(position));
            map.Add(new SpeechSpan((double)position / SampleRate, (double)start / SampleRate, (double)(end - start) / SampleRate));
            position += end - start;
        }
        return (speech, map);
    }

    /// <summary>把去靜音後的時間換算回原始影片時間；跨越靜音時以字幕中點所在的語音段為準。</summary>
    public static (double Start, double End) RestoreTime(List<SpeechSpan> map, double start, double end)
    {
        var middle = (start + end) / 2;
        var span = map[Math.Max(0, map.FindLastIndex(s => s.PackedStart <= middle))];
        double Convert(double time) => span.OriginalStart + Math.Clamp(time - span.PackedStart, 0, span.Length);
        return (Convert(start), Convert(end));
    }

    public static async Task<(bool Available, string Text)> QueryNvidiaAsync(CancellationToken ct)
    {
        var exe = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
        if (!File.Exists(exe)) return (false, "找不到 nvidia-smi");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            var lines = new List<string>();
            await Tools.RunAsync(exe, ["--query-gpu=name,driver_version,memory.total", "--format=csv,noheader"], lines.Add, timeout.Token).ConfigureAwait(false);
            return (lines.Count > 0, string.Join("；", lines));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return (false, "nvidia-smi 逾時"); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { return (false, ex.Message); }
    }

    /// <summary>回傳環境報告，以及是否建議使用 GPU。</summary>
    public static async Task<(string Report, bool GpuRecommended)> CheckEnvironmentAsync()
    {
        await Tools.EnsureReadyAsync().ConfigureAwait(false);
        ConfigureRuntime();
        var nvidia = await QueryNvidiaAsync(CancellationToken.None).ConfigureAwait(false);

        var ytDlp = "";
        try { await Tools.RunAsync(Tools.YtDlp, ["--version"], line => ytDlp = line, CancellationToken.None).ConfigureAwait(false); }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception) { ytDlp = "無法執行：" + ex.Message; }

        string whisper;
        try
        {
            var info = WhisperFactory.GetRuntimeInfo();
            whisper = $"OK（{(IsGpuRuntime ? "Vulkan GPU + CPU" : "僅 CPU")}）\n  {info?.Trim()}";
        }
        catch (Exception ex) { whisper = "無法載入：" + ex.Message; }
        var gpus = IsGpuRuntime ? VulkanDevices() : [];
        var recommended = nvidia.Available && gpus.Count > 0;

        static string State(string path) => File.Exists(path) ? "OK" : "缺少";
        string[] lines =
        [
            $".NET：{Environment.Version}",
            $"執行位置：{AppContext.BaseDirectory}",
            $"ffmpeg：{(File.Exists(Tools.Ffmpeg) ? "可用（已內建）" : "未偵測到")}",
            $"ffmpeg 位置：{Tools.Ffmpeg}",
            $"nvidia-smi：{nvidia.Text}",
            $"GPU 裝置數（Vulkan）：{gpus.Count}",
            .. gpus.Select(g => "  " + g),
            $"建議裝置：{(recommended ? "gpu" : "cpu")}",
            "",
            "內建元件：",
            $"- yt-dlp: {ytDlp}",
            $"- QuickJS: {State(Tools.QuickJs)}",
            $"- Silero VAD 靜音過濾: {State(Tools.VadModel)}",
            $"- Whisper: {whisper}",
            "",
            $"模型資料夾：{modelDir}",
        ];
        return (string.Join("\n", lines), recommended);
    }

    private static List<string> VulkanDevices()
    {
        var library = NativeLibrary.Load(Path.Combine(Tools.ToolsDir, @"runtimes\vulkan\win-x64\ggml-vulkan-whisper.dll"));
        var count = Marshal.GetDelegateForFunctionPointer<DeviceCount>(NativeLibrary.GetExport(library, "ggml_backend_vk_get_device_count"))();
        var describe = Marshal.GetDelegateForFunctionPointer<DeviceDescription>(NativeLibrary.GetExport(library, "ggml_backend_vk_get_device_description"));
        var buffer = Marshal.AllocHGlobal(256);
        try
        {
            var names = new List<string>();
            for (var i = 0; i < count; i++)
            {
                describe(i, buffer, 256);
                names.Add(Marshal.PtrToStringUTF8(buffer) ?? "");
            }
            return names;
        }
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int DeviceCount();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate void DeviceDescription(int device, IntPtr text, nuint size);
}
