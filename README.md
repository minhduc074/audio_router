# AudioRouter

Ứng dụng Windows (tray + WPF) để **định tuyến âm thanh theo từng ứng dụng**: game A → tai nghe, trình duyệt → loa, app họp → tai nghe + mic riêng, kèm trộn âm lượng/mute/peak meter cho từng app.

Không cần driver ảo, không cần chạy Administrator, không inject vào process (an toàn với game có anti-cheat). App dùng đúng cơ chế "per-app output device" của Windows 11 (Volume Mixer → chọn thiết bị cho từng app), qua API `IAudioPolicyConfigFactory` (không tài liệu, đã kiểm chứng trên Windows 11 build 26300).

## Tính năng

- **Quy tắc (Rules)**: gán 1 hoặc nhiều app (exe) → thiết bị phát (loa/tai nghe/HDMI) và/hoặc thiết bị thu (mic). Rule có bật/tắt, sắp xếp thứ tự ưu tiên, tên tuỳ chọn, âm lượng mặc định và mute mặc định cho app.
- **Trộn âm (Mixer)**: danh sách app đang có phiên âm thanh (output + input) với thanh mức âm thanh, slider volume, nút mute và dropdown đổi thiết bị ngay lập tức (tự tạo/cập nhật rule).
- **Thiết bị (Devices)**: xem các thiết bị phát/thu đang hoạt động, thiết bị mặc định, rule nào đang dùng thiết bị nào.
- **Cài đặt (Settings)**: ngôn ngữ Việt/Anh (hoặc theo Windows), khởi động cùng Windows (tuỳ chọn thu nhỏ vào tray), trả app về mặc định khi thoát, bật/tắt peak meter, chu kỳ kiểm tra lại route, mở thư mục cấu hình/log.
- **Tray icon**: mở cửa sổ, tạm dừng/tiếp tục định tuyến, gán nhanh thiết bị cho app đang phát, thoát. Đóng cửa sổ (X) sẽ ẩn xuống tray.
- **Chỉ chạy 1 instance**: mở lần 2 sẽ đưa cửa sổ cũ lên.
- **Tự xử lý cắm/rút thiết bị**: thiết bị đích rút ra → rule tạm ngưng (app về mặc định); cắm lại → tự áp dụng lại.
- **Tự áp dụng lại**: khi app mở lại, khi có phiên âm thanh mới, khi rule thay đổi, và định kỳ (safety sweep).

## Yêu cầu

- Windows 11 (đã test trên Windows 11 Pro build 26300). Windows 10 1803+ có layout API riêng (Win10) đã tích hợp sẵn trong code nhưng chưa test thực tế trên máy Win10.
- Bản portable/installer (`publish/`) là self-contained, không cần cài .NET.
- Chạy từ source cần .NET 8 SDK.

## Cài đặt / chạy

- **Installer**: `installer/AudioRouter-Setup-1.0.0.exe` (cài vào Program Files, tạo shortcut Start Menu/Desktop).
- **Portable**: chạy `publish/AudioRouter.exe`. Thêm `--tray` để khởi động ẩn trong tray.
- **Từ source**:
  ```powershell
  dotnet build AudioRouter.sln -c Debug
  dotnet run --project src/AudioRouter/AudioRouter.csproj
  ```
- **Publish self-contained**:
  ```powershell
  dotnet publish src/AudioRouter/AudioRouter.csproj -c Release -r win-x64 --self-contained -o publish
  ```
- **Build installer** (cần Inno Setup 6):
  ```powershell
  & "C:\Users\minhd\AppData\Local\Programs\Inno Setup 6\ISCC.exe" installer\AudioRouter.iss
  ```

## Cách dùng nhanh

1. Mở tab **Quy tắc** → **Thêm rule** → chọn app (từ app đang chạy/đang phát âm thanh hoặc Browse `.exe`) → chọn **Thiết bị phát** (vd: Headphones) → **Lưu**.
2. Mở game/trình duyệt. Nếu app đang chạy sẵn, mở tab **Trộn âm** để đổi thiết bị trực tiếp.
3. Với trình duyệt/ứng dụng hỗ trợ stream routing (Chrome, Edge…), âm thanh chuyển ngay sang thiết bị mới (~0.2 giây). Với app dùng WASAPI thuần không hỗ trợ stream routing, lựa chọn được Windows lưu theo đường dẫn exe và có hiệu lực từ lần phát/lần mở app tiếp theo.

## Giới hạn đã biết

- **Lần đầu gán rule cho app chưa từng được định tuyến**: Windows chỉ nhận policy khi app đã có phiên âm thanh (`SetPersistedDefaultAudioEndpoint` trả `E_INVALIDARG` nếu process chưa có session). AudioRouter bắt session ngay khi nó xuất hiện:
  - App có stream routing (browser…) → chuyển ngay.
  - App không có stream routing (một số game dùng WASAPI trực tiếp) → stream đang phát vẫn ở thiết bị cũ; lần mở app tiếp theo (hoặc stream mới) sẽ vào đúng thiết bị vì Windows đã lưu policy theo exe.
- App dùng **exclusive mode** hoặc **ASIO** có thể bỏ qua policy của Windows.
- **System Sounds** không định tuyến được (chỉ chỉnh volume/mute được trong Mixer).
- Đổi thiết bị cho một app nằm trong rule nhiều app sẽ đổi cho cả rule đó (Mixer hiển thị theo rule).
- **Input routing (mic)**: đã triển khai đầy đủ theo flow Capture nhưng máy test không có thiết bị thu đang hoạt động nên chưa test E2E; khi có mic, chọn "Thiết bị thu" trong rule hoặc ở Mixer mục "Ứng dụng thu".
- Xoá/disable rule khi app **không chạy**: không thể xoá policy đã lưu của app đó ngay lập tức (API cần process có session); AudioRouter ghi nhớ và tự xoá ở lần app chạy kế tiếp. Nếu app chạy trong lúc xoá rule thì policy được trả về mặc định ngay.
- Nếu tắt "Trả app về mặc định khi thoát AudioRouter" (mặc định tắt), Windows vẫn giữ lựa chọn thiết bị theo app sau khi thoát — giống hành vi của Volume Mixer.

## Dữ liệu & log

- Cấu hình: `%APPDATA%\AudioRouter\rules.json`, `%APPDATA%\AudioRouter\settings.json` (ghi atomic, file hỏng được backup `*.corrupt-<timestamp>.json`).
- Log: `%LOCALAPPDATA%\AudioRouter\logs\audiorouter-YYYYMMDD.log`.

## Cấu trúc source

```
AudioRouter.sln
src/
  AudioRouter.Core/        # interop + Core Audio + routing engine + storage (net8.0-windows)
    Interop/               # IAudioPolicyConfigFactory (Win11/Win10), HString, WinRT factory, process path
    Audio/                 # AudioPolicyService, AudioDeviceService, AudioSessionService, ProcessLookup, FileLog
    Routing/               # RoutingEngine (thread MTA riêng), RuleMatcher, QuickRoute
    Models/                # RoutingRule, AppSettings, snapshot models
    Storage/               # JsonStore, ConfigService
  AudioRouter/             # WPF app (net8.0-windows, UseWPF + WinForms NotifyIcon)
    Views/                 # RulesPage, RuleEditorDialog, MixerPage, DevicesPage, SettingsPage
    ViewModels/            # RuleItemViewModel, MixerItemViewModel, DeviceItemViewModel, ...
    Localization/          # Loc (song ngữ runtime)
    Services/              # TrayService, ThemeService, IconService, AutoStartService, SingleInstance, WindowTheme
    Themes/                # Dark.xaml, Light.xaml
    Assets/app.ico
tests/
  AudioRouter.ToneGen/     # app giả phát sine (wasapi/waveout) để test routing/volume
  AudioRouter.SelfTest/    # unit + integration tests + probe chẩn đoán
tools/
  make_icons.py            # sinh app.ico (Pillow)
installer/
  AudioRouter.iss          # Inno Setup
```

## Kiểm thử

```powershell
# Unit tests (nhanh, không phát âm thanh)
tests\AudioRouter.SelfTest\bin\Debug\net8.0-windows\AudioRouter.SelfTest.exe

# Unit + integration (phát tone qua ToneGen, kiểm tra route/volume/mute/restart/pause)
tests\AudioRouter.SelfTest\bin\Debug\net8.0-windows\AudioRouter.SelfTest.exe --integration

# Chẩn đoán API routing trên máy hiện tại (endpoint, factory, live move, reset)
tests\AudioRouter.SelfTest\bin\Debug\net8.0-windows\AudioRouter.SelfTest.exe --probe

# Chẩn đoán với Chrome (live move + persisted route khi mở lại)
tests\AudioRouter.SelfTest\bin\Debug\net8.0-windows\AudioRouter.SelfTest.exe --probe-chrome
```

## Ghi chú kỹ thuật

- API: `RoGetActivationFactory("Windows.Media.Internal.AudioPolicyConfig")`; IID Win11 (build ≥ 22000) `ab3d4648-e242-459f-b02f-541c70306324` (3 slot IInspectable + 19 reserved + Set/Get/ClearAll), IID Win10 `2a59116d-6c4f-45e0-a74f-707e3fef9258` (3 + 13 reserved + Set/Get/ClearAll).
- Device ID truyền cho policy: `\\?\SWD#MMDEVAPI#<endpointId>#e6327cad-dcec-4949-ae8a-991e976a79d2` (render) hoặc `#2eef81be-33fa-4800-9670-1cd474972c3f` (capture).
- `SetPersistedDefaultAudioEndpoint` được gọi cho cả 3 role (Console, Multimedia, Communications), có Get trước để bỏ qua nếu đã đúng, và ghi nhớ `pid → endpoint` để dedupe.
- Toàn bộ COM Core Audio chạy trên một thread MTA riêng của `RoutingEngine`; UI chỉ đọc snapshot bất biến và gửi lệnh qua queue.

## Giấy phép (License)

**Chỉ được sử dụng phi thương mại.** Phát hành theo [CC BY-NC 4.0](https://creativecommons.org/licenses/by-nc/4.0/) — xem file [LICENSE](LICENSE). Sử dụng cho mục đích thương mại cần sự cho phép bằng văn bản của tác giả.
