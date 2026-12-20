# 第三方元件授權

`YouTubeSubtitleTool.exe` 與 `tools.zip` 內含下列第三方元件。FFmpeg、yt-dlp、QuickJS-ng 都是獨立的執行檔，由本工具以外部程式方式呼叫，未經修改。

| 元件 | 版本 | 授權 | 原始碼 |
|---|---|---|---|
| FFmpeg（gyan.dev essentials build） | 9.1 | [GPL v3](https://www.gnu.org/licenses/gpl-3.0.html) | https://github.com/FFmpeg/FFmpeg 、建置版本 https://github.com/GyanD/codexffmpeg/releases/tag/9.1 |
| yt-dlp | 2026.12.12 | [Unlicense](https://github.com/yt-dlp/yt-dlp/blob/master/LICENSE)；官方執行檔另含 GPL v3 等元件 | https://github.com/yt-dlp/yt-dlp |
| QuickJS-ng | 0.18.0 | MIT | https://github.com/quickjs-ng/quickjs |
| Whisper.net | 1.9.1 | MIT | https://github.com/sandrohanea/whisper.net |
| whisper.cpp / ggml | 隨 Whisper.net 1.9.1 | MIT | https://github.com/ggml-org/whisper.cpp |
| Silero VAD | 6.2.0 | MIT | https://github.com/snakers4/silero-vad |
| jf open 粉圓 | 2.1 | SIL OFL 1.1（見 `Fonts/LICENSE-jf-openhuninn.txt`） | https://github.com/justfont/open-huninn-font |
| .NET Runtime / WPF | 10 | MIT | https://github.com/dotnet |
| Microsoft Visual C++ Runtime | 14 | Microsoft 可轉散發元件條款 | https://learn.microsoft.com/cpp/windows/latest-supported-vc-redist |

語音辨識模型（OpenAI Whisper，MIT 授權）不包含在程式內，於首次使用時從 https://huggingface.co/sandrohanea/whisper.net 下載。
