using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace YouTubeSubtitleTool.Services;

public sealed record Segment(double Start, double End, string Text);

/// <summary>檔名、錯誤訊息與字幕切割／SRT 格式化。</summary>
public static partial class TextUtil
{
    private sealed record SegmentRule(int MaxChars, double MaxDuration, string Punctuation);

    private static readonly Dictionary<string, SegmentRule> rules = new()
    {
        ["fine"] = new(24, 4.2, "，。！？；,.!?;"),
        ["standard"] = new(36, 6.5, "。！？；.!?;"),
        ["loose"] = new(58, 9.5, "。！？.!?"),
    };

    [GeneratedRegex(@"[\\/:*?""<>|\x00-\x1f\s_]+")] private static partial Regex UnsafeFileChars();
    [GeneratedRegex(@"\x1b\[[0-9;]*[A-Za-z]|\[0;?\d*m")] private static partial Regex AnsiCodes();
    [GeneratedRegex(@"^ERROR:\s*", RegexOptions.IgnoreCase)] private static partial Regex ErrorPrefix();

    public static string SanitizeFilename(string name)
    {
        var cleaned = UnsafeFileChars().Replace(name, "_").Trim('.', '_', ' ');
        return cleaned.Length == 0 ? "youtube_subtitle" : Truncate(cleaned, 120);
    }

    public static string SanitizeStem(string value)
    {
        var safe = string.Concat(value.EnumerateRunes().Select(r => Rune.IsLetterOrDigit(r) || r.Value is '-' or '_' ? r.ToString() : "-")).Trim('-');
        return safe.Length == 0 ? "subtitle" : Truncate(safe, 120);
    }

    /// <summary>截短字串，且不切斷 emoji 等代理對字元。</summary>
    private static string Truncate(string text, int length) =>
        text.Length <= length ? text : text[..(char.IsHighSurrogate(text[length - 1]) ? length - 1 : length)];

    public static string CleanError(string? error)
    {
        var text = AnsiCodes().Replace(error ?? "", "").Trim();
        // stderr 可能夾雜其他訊息，真正原因在 ERROR 行。
        var errors = text.Split('\n').Select(l => l.Trim()).Where(l => ErrorPrefix().IsMatch(l)).ToList();
        if (errors.Count > 0) text = string.Join("\n", errors.Select(l => ErrorPrefix().Replace(l, "")));
        return text.Length == 0 ? "未知錯誤" : text;
    }

    public static string YouTubeError(string error)
    {
        var message = CleanError(error);
        return message.Contains("video unavailable", StringComparison.OrdinalIgnoreCase)
            || message.Contains("this video is not available", StringComparison.OrdinalIgnoreCase)
            ? "這支影片目前無法由 YouTube 讀取。可能原因：影片已刪除、設為私人、限定地區/年齡，或貼上的網址 ID 有誤。\n\n原始訊息：" + message
            : message;
    }

    public static string ReadableBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return value.ToString(unit == 0 ? "F0" : "F1", CultureInfo.InvariantCulture) + " " + units[unit];
    }

    public static string ShortTime(double seconds)
    {
        var total = (int)Math.Max(0, seconds);
        return $"{total / 60:00}:{total % 60:00}";
    }

    public static string SrtTime(double seconds)
    {
        var ms = (long)Math.Round(Math.Max(0, seconds) * 1000);
        return $"{ms / 3600000:00}:{ms / 60000 % 60:00}:{ms / 1000 % 60:00},{ms % 1000:000}";
    }

    public static string CleanText(string text) =>
        string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    public static string ToSrt(IReadOnlyList<Segment> segments) =>
        string.Join("\n\n", segments.Select((s, i) => $"{i + 1}\n{SrtTime(s.Start)} --> {SrtTime(s.End)}\n{s.Text}")) + "\n";

    /// <summary>以 UTF-8 BOM、CRLF 寫出，讓記事本與剪輯軟體都能正確讀取。</summary>
    public static void WriteTextFile(string path, string text) =>
        File.WriteAllText(path, text.ReplaceLineEndings("\r\n"), new UTF8Encoding(true));

    public static List<Segment> RebuildSegments(IEnumerable<Segment> chunks, string mode)
    {
        var rule = rules.GetValueOrDefault(mode, rules["standard"]);
        var segments = new List<Segment>();
        Segment? current = null;

        foreach (var chunk in chunks)
        {
            var parts = SplitText(chunk.Text, rule);
            var duration = Math.Max(0.2, chunk.End - chunk.Start);
            var totalLength = Math.Max(1, parts.Sum(p => p.Length));
            var cursor = chunk.Start;

            foreach (var part in parts)
            {
                // 按字數比例分配時間，各段相加恰為原長，不會產生零長度字幕。
                var next = new Segment(cursor, cursor + duration * part.Length / totalLength, part);
                cursor = next.End;

                if (current is null) { current = next; continue; }

                var text = current.Text + (NeedsSpace(current.Text, part) ? " " : "") + part;
                if (text.Length <= rule.MaxChars && next.End - current.Start <= rule.MaxDuration
                    && !rule.Punctuation.Contains(current.Text[^1]))
                {
                    current = new Segment(current.Start, next.End, text);
                }
                else
                {
                    segments.Add(current);
                    current = next;
                }
            }
        }
        if (current is not null) segments.Add(current);

        // 至少顯示 0.5 秒，但不可與下一段重疊。
        for (var i = 0; i < segments.Count; i++)
        {
            var end = Math.Max(segments[i].End, segments[i].Start + 0.5);
            if (i + 1 < segments.Count && segments[i + 1].Start > segments[i].Start) end = Math.Min(end, segments[i + 1].Start);
            segments[i] = segments[i] with { End = end };
        }
        return segments;
    }

    private static List<string> SplitText(string raw, SegmentRule rule)
    {
        var text = CleanText(raw);
        var parts = new List<string>();
        while (text.Length > rule.MaxChars)
        {
            var cut = FindCut(text, rule);
            parts.Add(text[..cut].Trim());
            text = text[cut..].Trim();
        }
        if (text.Length > 0) parts.Add(text);
        return parts;
    }

    /// <summary>優先在標點後切，其次退到單字開頭（不切斷英文單字），最後才硬切。</summary>
    private static int FindCut(string text, SegmentRule rule)
    {
        for (var i = (int)Math.Ceiling(rule.MaxChars * 0.65) - 1; i < rule.MaxChars; i++)
        {
            // 3.14、example.com 內的符號不是句尾。
            var insideWord = char.IsAscii(text[i]) && text[i + 1] != ' ';
            if (rule.Punctuation.Contains(text[i]) && !insideWord) return i + 1;
        }

        var cut = rule.MaxChars;
        if (char.IsAscii(text[cut]) && text[cut] != ' ')
        {
            var start = cut;
            while (start > 0 && char.IsAscii(text[start - 1]) && text[start - 1] != ' ') start--;
            if (start > 0) return start;
        }
        return char.IsLowSurrogate(text[cut]) ? cut - 1 : cut;
    }

    private static bool NeedsSpace(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0) return false;
        // 英文逗號後接英文也需要空白（"Hello," + "world"）。
        return (char.IsAsciiLetterOrDigit(left[^1]) || ",.!?;:".Contains(left[^1])) && char.IsAsciiLetterOrDigit(right[0]);
    }
}
