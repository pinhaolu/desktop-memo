# 桌面常駐備忘錄 Desktop Memo

一直顯示在 Windows 桌面上的待辦清單掛件。它貼在桌布上方（包括 Wallpaper Engine 這類動態桌布），會被其他程式視窗蓋住，就像桌布的一部分。

![掛件截圖](docs/screenshot.png)

<sub>截圖為了清楚把背景調得比較深，實際預設是半透明，可以在設定裡調整。</sub>

## 功能

- **待辦清單**：新增時直接跳出小日曆選截止日和月曆點點顏色。清單依截止日期自動排序，重要項目（☆）排最前面
- **右側月曆**：每項到期待辦都會顯示一個彩色點點，點日期可以只看那天的事
- **進度規劃**：替考試或專案安排每天的進度，和待辦分開顯示，沒完成的會提醒你
- **提醒通知**：開機時，以及截止前一天晚上，在右下角跳出 Windows 通知（可在設定關閉）
- **不怕刪錯**：刪除後 8 秒內可以復原（Ctrl+Z）；每天自動備份，保留最近 7 天
- **外觀**：無框半透明，可以調整大小、透明度、字體大小
- **常駐**：開機自動啟動；按 Win+D 顯示桌面也不會消失；不會被 Alt+F4 誤關

完整操作請看 [使用說明.md](使用說明.md)。

## 安裝

需要 Windows 10 或 11。不需要另外安裝 .NET，Windows 內建的 .NET Framework 4.x 就能執行。

1. 到 [Releases](../../releases) 下載 `DesktopMemo.exe`
2. 放到一個固定的資料夾，例如 `文件\桌面常駐備忘錄\`。待辦資料會存在同一個資料夾
3. 在那個資料夾打開 PowerShell，執行下面這行，建立桌面捷徑和開機自動啟動：

   ```powershell
   .\DesktopMemo.exe --install
   ```

要移除捷徑時執行 `.\DesktopMemo.exe --uninstall`，再刪除資料夾即可。

> 從網路下載的 exe 沒有數位簽章，第一次執行時 Windows SmartScreen 可能會警告，按「其他資訊」→「仍要執行」。介意的話可以用下面的方式自己從原始碼編譯。

## 自己編譯

不需要安裝 Visual Studio，用 Windows 內建的 C# 編譯器即可：

```powershell
git clone https://github.com/pinhaolu/desktop-memo.git
cd desktop-memo
powershell -ExecutionPolicy Bypass -File build.ps1 -Install
```

`-Install` 會在編譯後順便建立捷徑並啟動掛件；只想編譯的話拿掉它。

## 檔案說明

| 檔案 | 說明 |
| --- | --- |
| `src/DesktopMemo.cs` | 全部的原始碼（WPF，不使用 XAML，C# 5 語法） |
| `src/app.ico` | 程式圖示 |
| `build.ps1` | 編譯腳本 |
| `data.json`、`settings.json`、`backups/` | 執行後產生的個人資料，不會上傳到 Git |

## 授權

[MIT](LICENSE)
