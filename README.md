<p align="center">
  <img src="Assets/app_icon.png" width="120" alt="軟體圖示">
</p>

<h1 align="center">YouTube字幕下載整合工具</h1>

<p align="center">
  下載 YouTube 字幕、影片與音訊；沒有字幕的影片，就用語音辨識產生字幕。<br>
  Windows 單一執行檔，免安裝。
</p>

<p align="center">
  <a href="../../releases/latest"><b>⬇ 下載最新版</b></a>
</p>

![主畫面](docs/images/main.png)

## 目錄

- [功能特色](#功能特色)
- [系統需求](#系統需求)
- [下載與第一次執行](#下載與第一次執行)
- [使用教學](#使用教學)
  - [一、下載 YouTube 字幕](#一下載-youtube-字幕)
  - [二、下載影片或音訊](#二下載影片或音訊)
  - [三、用語音辨識產生字幕](#三用語音辨識產生字幕)
- [語音辨識設定怎麼選](#語音辨識設定怎麼選)
- [檔案存在哪裡](#檔案存在哪裡)
- [常見問題](#常見問題)
- [從原始碼建置](#從原始碼建置)
- [舊版（Python）](#舊版python)
- [授權](#授權)

## 功能特色

- **下載字幕**：列出影片所有可下載的 SRT 字幕（手動字幕與自動產生字幕），可一次勾選多種語言。
- **下載影片／音訊**：存成 MP4（可選畫質）或 MP3（可選音質）。
- **語音辨識**：影片沒有字幕時自動切換，用 Whisper 產生 SRT 與逐字稿；也能辨識電腦裡的影音檔。
- **在自己的電腦上辨識**：聲音不會上傳到任何伺服器，可使用顯示卡加速。
- **免安裝**：FFmpeg、yt-dlp 與介面字形都已內建。
- **自動更新 yt-dlp**：YouTube 改版時，不必重新下載整個程式。

## 系統需求

| 項目 | 需求 |
|---|---|
| 作業系統 | Windows 10 / 11（64 位元） |
| 處理器 | 支援 AVX2（語音辨識需要） |
| 硬碟空間 | 約 400 MB；語音辨識模型另計（見[模型大小](#模型)） |
| 顯示卡 | 非必要。支援 Vulkan 的顯示卡可加速語音辨識 |
| 網路 | 下載 YouTube 內容、首次下載模型時需要 |

## 下載與第一次執行

1. 到 [Releases](../../releases/latest) 下載 `YouTubeSubtitleTool.exe`。
2. 把檔案放在任何資料夾，雙擊執行。
3. 若出現「Windows 已保護您的電腦」，按「**其他資訊**」→「**仍要執行**」。這是因為程式沒有數位簽章。

第一次執行會花幾秒準備內建工具，看到「請貼上 YouTube 連結」就可以開始使用。

## 使用教學

### 一、下載 YouTube 字幕

1. 把影片網址貼到「**YouTube 影片連結**」。
2. 按「**開始分析 / 讀取字幕**」（或按 Enter）。
3. 右側會列出可下載的字幕，**點一下**就能勾選或取消，也可以按「全選」「取消全選」。
   - **手動字幕**：影片作者提供，通常最準確。
   - **自動產生字幕**：YouTube 自動辨識或翻譯。
4. 需要換存檔位置時，按「字幕儲存資料夾」旁的「**選擇**」。
5. 按「**下載選取 SRT 字幕**」，完成後可直接開啟資料夾。

![字幕清單](docs/images/captions.png)

> 如果影片沒有 SRT 字幕，程式會自動滑出語音辨識頁，請接著看[第三部分](#三用語音辨識產生字幕)。

### 二、下載影片或音訊

1. 貼上影片網址（不必先分析字幕）。
2. 切換到「**影片/音訊**」分頁。
3. 選擇格式：
   - **mp4**：影片，可選畫質（最佳、1080p、720p、480p、360p、240p、144p）。
   - **mp3**：只要聲音，可選音質（320、256、192、128、96 kbps），預設 192 kbps。
4. 按「**下載影片/音訊**」，下方會顯示進度。

![影片音訊下載](docs/images/media.png)

> 影片沒有你選的畫質時，會下載不超過該畫質的最佳版本。
>
> MP3 音質數字越大，檔案越大；但不會比 YouTube 原本的音質更好，一般用 192 kbps 就夠了。

### 三、用語音辨識產生字幕

影片沒有字幕時會自動開啟這一頁，也可以按主畫面的「**語音辨識**」。

![語音辨識頁](docs/images/recognition.png)

1. **選擇來源**（擇一）
   - YouTube 影片：貼上網址，按「**使用網址**」。
   - 電腦裡的檔案：按「**選擇本機檔**」，支援 mp3、mp4、wav、m4a、ogg、webm、mkv、mov、aac、flac。
2. **確認設定**：第一次使用可以全部保持預設值。想調整請看[語音辨識設定怎麼選](#語音辨識設定怎麼選)。
3. 按「**開始辨識**」。第一次使用某個模型時會先下載，請耐心等候。
   - 途中可按「**停止辨識**」。
   - 按「**← 返回**」或 Esc 鍵可回到下載頁，辨識會在背景繼續；完成後主畫面的按鈕會變成「查看辨識結果」。
4. 完成後，SRT 會**自動存到**輸出資料夾。你也可以：
   - 在「**逐字稿**」「**SRT**」分頁直接修改文字。
   - 按「**另存 SRT**」或「**下載逐字稿**」存檔，會存入修改後的內容。

![辨識結果](docs/images/result.png)

## 語音辨識設定怎麼選

### 模型

模型越大越準確，但越慢、也越占空間。首次使用時自動下載，之後不必重新下載。

| 模型 | float16 | int8 | int5 | 適合 |
|---|---:|---:|---:|---|
| tiny | 78 MB | 44 MB | 30 MB | 快速測試 |
| base | 148 MB | 82 MB | 55 MB | 發音清晰的短片 |
| small | 488 MB | 264 MB | 175 MB | 沒有顯示卡的電腦 |
| **medium**（預設） | 1.5 GB | 823 MB | 539 MB | 一般用途 |
| large-v3 | 3.1 GB | 1.7 GB | 1.1 GB | 最準確，建議使用顯示卡 |

### 其他設定

| 設定 | 說明 |
|---|---|
| **語言** | 已知語言時直接指定，會比「自動判斷」穩定 |
| **裝置** | `auto`：有 NVIDIA 顯示卡就用顯示卡，否則用處理器<br>`gpu`：使用支援 Vulkan 的顯示卡（AMD、Intel 請選這個）<br>`cpu`：只用處理器 |
| **精度** | `float16` 最準；`int8`、`int5` 較省記憶體。使用處理器時一律採用 `int8` |
| **字幕切割粒度** | 每段字幕的長度。細緻：最多 24 字；標準：36 字；寬鬆：58 字 |

不確定電腦適合哪種裝置時，按「**檢查環境**」，程式會列出偵測結果並選好建議的裝置。

## 檔案存在哪裡

| 內容 | 位置 |
|---|---|
| 字幕、影片、音訊、辨識結果 | 「下載」資料夾裡的 `YouTube字幕下載`（可自行變更） |
| 內建工具 | `%LOCALAPPDATA%\YouTubeSubtitleTool\tools` |
| yt-dlp 更新檔 | `%LOCALAPPDATA%\YouTubeSubtitleTool\yt-dlp` |
| 語音辨識模型 | `%LOCALAPPDATA%\YouTubeSubtitleTool\models` |

**移除程式**：刪除 `YouTubeSubtitleTool.exe` 和 `%LOCALAPPDATA%\YouTubeSubtitleTool` 資料夾即可。

## 常見問題

<details>
<summary><b>顯示「這支影片目前無法由 YouTube 讀取」</b></summary>

影片可能已刪除、設為私人、有地區或年齡限制，或是網址有誤。請先用瀏覽器確認影片能正常播放。
</details>

<details>
<summary><b>以前能下載，突然不行了</b></summary>

多半是 YouTube 改版。請關閉並重新開啟程式，它會自動檢查並更新 yt-dlp。若更新後仍不行，可能要等 yt-dlp 官方推出修正版。
</details>

<details>
<summary><b>下載字幕時顯示「YouTube 暫時限制下載次數」</b></summary>

短時間內下載太多字幕會被限制。請稍後再試，並減少一次勾選的語言。
</details>

<details>
<summary><b>可以貼播放清單或頻道網址嗎？</b></summary>

不行，請貼單一影片的網址。
</details>

<details>
<summary><b>語音辨識很慢</b></summary>

- 第一次使用模型需要先下載。
- 沒有顯示卡時，建議改用 `small` 或 `base` 模型。
- 有 AMD 或 Intel 顯示卡時，把「裝置」改成 `gpu` 試試。
</details>

<details>
<summary><b>中文辨識結果是簡體字</b></summary>

Whisper 模型可能輸出簡體中文，程式不會自動轉換，需要時請用其他工具轉成繁體。
</details>

<details>
<summary><b>防毒軟體跳出警告</b></summary>

程式沒有數位簽章，又會解壓內建工具，部分防毒軟體可能因此警告。請只從本專案的 Releases 下載；有疑慮時，也可以[自行從原始碼建置](#從原始碼建置)。
</details>

## 從原始碼建置

需要 [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)。

1. 下載本專案原始碼。
2. 到 [Releases](../../releases/latest) 下載 `tools.zip`，放進 `Payload` 資料夾（沒有的話請自行建立；不要解壓縮）。檔案太大，所以沒有放在儲存庫裡。
3. 在專案資料夾執行：

   ```powershell
   dotnet publish YouTubeSubtitleTool.csproj -c Release -o dist
   ```

完成後，執行檔在 `dist\YouTubeSubtitleTool.exe`。

| 路徑 | 內容 |
|---|---|
| `MainWindow.xaml` | 主畫面（下載頁） |
| `RecognitionView.xaml` | 語音辨識頁 |
| `Theme.xaml` | 馬卡龍配色與控制項樣式 |
| `Services/YouTubeService.cs` | 讀取影片、下載字幕與影音 |
| `Services/WhisperService.cs` | 語音辨識 |
| `Services/YtDlpUpdater.cs` | yt-dlp 自動更新 |
| `Services/Tools.cs` | 內建工具的解壓與執行 |
| `Services/TextUtil.cs` | 字幕切割與 SRT 格式 |
| `Assets/make_icon.py` | 產生軟體圖示（需要 Python 與 Pillow） |

## 舊版（Python）

V2.0 以前的 Python 版原始碼保留在 [`python版`](python版) 資料夾，舊版執行檔可在 [Releases](../../releases) 找到。

## 授權

Made by [阿剛老師](https://kentxchang.blogspot.tw)

本工具採用 [CC BY-NC-SA 4.0](https://creativecommons.org/licenses/by-nc-sa/4.0/deed.zh-hant) 授權分享：歡迎教學與非商業使用，請保留作者姓名，修改後請以相同方式分享。

內建的第三方元件各有自己的授權，不受上述條款限制，詳見 [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md)。

請尊重著作權，只下載你有權使用的內容，並遵守 YouTube 的服務條款。
