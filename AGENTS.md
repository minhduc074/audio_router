# AudioRouter - ghi chú cho agent

App Windows định tuyến âm thanh theo từng ứng dụng (app → thiết bị phát/thu) + trộn âm lượng/mute/peak, chạy tray, song ngữ Việt/Anh. WPF .NET 8 + WinForms NotifyIcon, không driver, không admin, không inject.

## Lệnh

- Build: `dotnet build AudioRouter.sln -c Debug` (nhớ taskkill `AudioRouter.exe` trước khi build/publish, file bị khoá).
- Publish self-contained: `dotnet publish src/AudioRouter/AudioRouter.csproj -c Release -r win-x64 --self-contained -o publish` (~162MB).
- Installer (Inno Setup 6 tại `C:\Users\minhd\AppData\Local\Programs\Inno Setup 6\ISCC.exe`): publish trước rồi `ISCC.exe installer\AudioRouter.iss` → `installer\AudioRouter-Setup-1.0.0.exe`.
- Unit tests: `tests\AudioRouter.SelfTest\bin\Debug\net8.0-windows\AudioRouter.SelfTest.exe` (9 test nếu thêm `--integration`, cần ít nhất 2 render endpoint; test integration phát tone ~1.5 phút).
- Probe chẩn đoán: `AudioRouter.SelfTest.exe --probe` (API + live move + reset), `--probe-chrome` (Chrome live move + persisted route), `--diag-engine` (snapshot engine). Các probe tự dọn policy của ToneGen/Chrome sau khi chạy.
- Icons: `python tools\make_icons.py` → `src\AudioRouter\Assets\app.ico`.

## Kiến trúc

- `src/AudioRouter.Core/` (net8.0-windows, NAudio 2.2.1):
  - `Interop/IAudioPolicyConfigFactory.cs`: khai báo IUnknown-based cho `IAudioPolicyConfigFactoryWin11` (IID `ab3d4648-...`, 3 slot IInspectable + 19 reserved + Set/Get/ClearAll) và `Win10` (IID `2a59116d-...`, 3 + 13 reserved + Set/Get/ClearAll). `HString.cs` (combase), `WinRtFactory.cs` + `ComThread.EnsureMta()` (`RoInitialize(1)`), `ProcessPath.cs` (`QueryFullProcessImageNameW` với `PROCESS_QUERY_LIMITED_INFORMATION`).
  - `Audio/AudioPolicyService.cs`: activate `Windows.Media.Internal.AudioPolicyConfig` (fallback `Windows.Media.AudioPolicyConfig`) theo build ≥ 22000; cache factory; `SetEndpoint(pid, flow, endpointId|null)` set cả 3 role, Get-before-Set; `GetEndpoint`, `ParseEndpointId`, `BuildPersistedId` (`\\?\SWD#MMDEVAPI#<id>#<render|capture suffix>`).
  - `Audio/AudioDeviceService.cs`: enumerate endpoint active + `IMMNotificationClient` (chỉ bật cờ dirty), default device theo role Multimedia.
  - `Audio/AudioSessionService.cs`: giữ `AudioSessionControl` handle theo instance id qua các lần scan, đọc state/volume/mute/peak, set volume/mute; `ProcessLookup` lấy exe path + FileDescription (không dùng `Process.MainModule`).
  - `Routing/RoutingEngine.cs`: thread MTA riêng (`AudioRouter.Engine`) sở hữu toàn bộ COM; tick 250ms khi UI active / 800ms khi ẩn; scan session → match rule (`RuleMatcher`: exe name hoặc path, rule đầu tiên enabled thắng) → `SetEndpoint` (dedupe `_applied[(pid, flow)]`); volume/mute rule áp 1 lần theo session instance (`_volumeApplied`); `_pendingResets` dọn policy cũ khi rule bị xoá/disable lúc app không chạy; safety sweep mỗi `SafetySweepMinutes`; snapshot bất biến cho UI (`GetSnapshot()`). `QuickRoute` tạo/cập nhật rule từ Mixer/tray.
  - `Storage/`: `JsonStore` (atomic tmp→replace, backup `*.corrupt-*.json`), `ConfigService` (rules.json/settings.json trong `%APPDATA%\AudioRouter`, snapshot lock-free, event `RulesChanged`/`SettingsChanged`).
- `src/AudioRouter/` (WPF, `UseWPF` + `UseWindowsForms`, `Using Remove` WinForms/Drawing để tránh đụng tên, thêm `Using Include="System.IO"`):
  - `App.xaml.cs`: single instance (mutex + event đánh thức), `ConfigService`, `RoutingEngine`, `MainWindow`, `TrayService`; `--tray` = ẩn vào tray.
  - `MainWindow`: sidebar 4 trang (`RulesPage`, `MixerPage`, `DevicesPage`, `SettingsPage` đều implement `IPage`), nút Pause/Resume + chấm trạng thái; đóng cửa sổ = ẩn xuống tray (chỉ thoát qua tray → `ExitApp`). `WindowTheme` bật dark title bar (DwmSetWindowAttribute 20).
  - `Views/RulesPage`: card rule (switch bật/tắt, badge "N running", thiết bị, cảnh báo thiết bị mất kết nối, nút lên/xuống/sửa/xoá). `RuleEditorDialog`: chọn app từ session/windowed process (lọc process shell, app đang phát xếp trước) hoặc Browse .exe, chọn output/input device, volume/mute mặc định.
  - `Views/MixerPage`: row theo `(pid, flow)`, timer 120ms đọc snapshot; slider → `engine.SetVolume` (VM chặn ghi đè volume trong 1.5s sau khi user kéo); mute → `engine.SetMute`; đổi device → `QuickRoute.SetDevice` (tạo/cập nhật rule). Peak bar chỉ có dữ liệu khi UI active + `ShowPeaks`.
  - `Localization/Loc.cs`: dictionary Vi/En + indexer `[Key]` binding trong XAML (`{Binding [Key], Source={x:Static loc:Loc.Instance}}`), đổi ngôn ngữ runtime qua `PropertyChanged("Item[]")`.
  - `Services/`: `TrayService` (NotifyIcon + menu mở/pause/resume/gán nhanh app/exit), `AutoStartService` (HKCU Run `AudioRouter`, thêm `--tray` nếu StartMinimizedToTray), `ThemeService` (Dark/Light.xaml theo `AppsUseLightTheme`), `IconService` (icon exe → ImageSource, cache), `SingleInstance`.
- `tests/AudioRouter.ToneGen`: app phát sine (`--api wasapi|waveout`, `--device`, `--seconds`, `--delay-ms`, `--start-delay-ms`, `--gain`, `--freq`).
- `tests/AudioRouter.SelfTest`: `TestRunner` (unit + `--integration`), `Program`/`Probe` (`--probe`), `ChromeProbe` (`--probe-chrome`), `--diag-engine`.

## Gotchas quan trọng

- **API cần session**: `SetPersistedDefaultAudioEndpoint(pid, ...)` trả `E_INVALIDARG` (0x80070057) nếu PID chưa có audio session. Engine bỏ qua lỗi này và thử lại tick sau; không có cách "pre-apply" trước khi app tạo stream.
- **Policy lưu theo đường dẫn exe**: sau khi Set thành công, Windows tự áp cho mọi process mới của exe đó (kể cả stream đầu tiên). `SetEndpoint(pid, null)` (HSTRING rỗng) reset về mặc định. Không xoá trực tiếp registry `HKCU\Software\Microsoft\Internet Explorer\LowRegistry\Audio\PolicyConfig\PropertyStore` (entry tích luỹ, không phản ánh policy hiện hành).
- **Live move phụ thuộc app**: Chrome/Edge (và app dùng DirectSound/WinMM/MediaFoundation) chuyển stream đang phát sang thiết bị mới trong ~0.2s. App WASAPI thuần (ToneGen `--api wasapi`, waveOut NAudio) không move stream đang chạy — chỉ lần phát/mở app sau mới vào thiết bị mới.
- **Không gọi `FinalReleaseComObject` lên activation factory** trong `AudioPolicyService.Dispose`: factory là singleton process-wide, release từ instance này sẽ làm RCW của instance khác trong cùng process bị `InvalidComObjectException`.
- **Pause**: reset các app khớp rule (kể cả khi policy còn sót theo exe path → `HasPersistedEndpoint` kiểm tra Get) để app mới mở khi pause vẫn về mặc định; resume áp lại.
- **Exit**: mặc định `ResetRoutesOnExit=false` → giữ policy của Windows sau khi thoát. Nếu bật, engine reset các pid đang track trước khi dừng thread.
- **Xoá rule lúc app không chạy**: không xoá được policy ngay (API cần session); `_pendingResets` theo exe name/path sẽ reset ở lần app chạy tới.
- **Snapshot threading**: UI chỉ đọc `engine.GetSnapshot()` và gọi `SetVolume/SetMute/SetPaused/SetUiActive/RequestRefresh`; không gọi COM Core Audio từ UI thread.
- **Rule order**: rule đầu tiên (enabled) trong `rules.json` khớp exe thắng; rule mới được chèn lên đầu; UI có nút lên/xuống.
- **UI automation trên máy dev**: cửa sổ 1060x720 mở tại (430,156)-(1490,876); sidebar nav cách ~40px mỗi mục (Rules y≈279, Mixer y≈320, Devices y≈360, Settings y≈403); nút Pause/Resume ở (557,796). Đóng cửa sổ sẽ ẩn xuống tray — muốn thoát hẳn phải taskkill hoặc dùng menu tray.
- Test trên máy dev: Windows 11 Pro build 26300, 5 render endpoint (Speakers mặc định, Headphones, S/PDIF, 2 NVIDIA HDMI), **không có capture endpoint** nên input routing chưa được test E2E.
