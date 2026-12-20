# Plan: AudioRouter — định tuyến âm thanh theo từng app trên Windows

## Mục tiêu

App tray + WPF cho phép gán từng ứng dụng → thiết bị âm thanh (output + input), kèm volume/mute/peak meter, rule chọn app + thiết bị, UI song ngữ Việt/Anh, tự áp dụng lại khi app mở lại / cắm rút thiết bị. Không driver, không admin, không inject (an toàn anti-cheat).

## Quyết định đã chốt

- UI song ngữ Việt/Anh (mặc định theo Windows).
- Phạm vi: output routing + input routing + volume/mute/peak (Mixer).
- Stack: WPF .NET 8 + WinForms NotifyIcon, NAudio 2.2.1 cho Core Audio, tự viết COM interop cho API routing.
- Rule = chọn app (1 hoặc nhiều exe) + thiết bị; rule đầu tiên khớp thắng; rule mới chèn lên đầu.
- Đóng cửa sổ = ẩn tray; thoát qua tray; `ResetRoutesOnExit` mặc định tắt (Windows giữ policy theo app).

## Kết quả M0 — kiểm chứng API trên máy dev (Windows 11 build 26300)

- `Windows.Media.Internal.AudioPolicyConfig` với layout Win11 (IID `ab3d4648-...`) hoạt động; `Get`/`Set`/`Set(null)` đều đúng.
- `Set` cần process đã có audio session; nếu chưa có → `E_INVALIDARG` (0x80070057) → không thể pre-apply trước khi app tạo stream.
- Policy được Windows lưu **theo đường dẫn exe**: process mới của cùng exe tự vào thiết bị đã gán ngay từ stream đầu; `Set(null)` trả về mặc định cho lần mở sau.
- Live move: Chrome chuyển stream đang phát sang thiết bị mới trong ~0.23s; Chrome mở lại cũng vào đúng thiết bị từ đầu. ToneGen WASAPI thuần / waveOut không move stream đang chạy (chỉ lần phát sau).
- Máy có 5 render endpoint, không có capture endpoint → input routing triển khai theo API nhưng chưa E2E.
- Registry `HKCU\...\LowRegistry\Audio\PolicyConfig\PropertyStore` tích luỹ entry theo (thiết bị, app), không phản ánh policy hiện hành → không can thiệp trực tiếp.

## Các mốc

| Mốc | Nội dung | Trạng thái |
|---|---|---|
| M0 | Spike: ToneGen + probe API, xác nhận hành vi live move/persisted/reset | Xong |
| M1 | `AudioRouter.Core`: interop, device/session/policy services, routing engine (thread MTA), storage, SelfTest (unit + integration) | Xong — 9/9 test pass |
| M2 | WPF UI: Rules (+ editor), Mixer, Devices, Settings, tray, song ngữ, autostart, single instance, dark title bar, icon | Xong — đã test UI thật (tạo rule, route ToneGen, đổi ngôn ngữ, pause/resume, ẩn tray, single instance) |
| M3 | Hoàn thiện: publish self-contained, installer Inno Setup, README/AGENTS.md/plan.md, git commit | Xong |

## Kiểm thử

- Unit: RuleMatcher, build/parse persisted id, JsonStore (roundtrip + corrupt backup), ConfigService (CRUD/order/persist).
- Integration (`--integration`): engine route ToneGen → target, volume/mute, restart giữ route, xoá rule reset, pause/reset + resume, rule volume áp cho session mới.
- Manual UI: tạo rule qua dialog, route ToneGen → Headphones, Mixer đổi thiết bị, đổi ngôn ngữ Việt/Anh, pause/resume, đóng cửa sổ ẩn tray, mở instance 2 đưa cửa sổ lên.

## Rủi ro / giới hạn còn lại

- API undocumented có thể đổi theo build Windows → engine có safety sweep + verify; nếu factory không khả dụng UI báo rõ.
- App không hỗ trợ stream routing: lần đầu cần mở lại app / stream mới.
- Exclusive mode / ASIO bỏ qua policy; System Sounds không route được; xoá rule lúc app không chạy sẽ dọn ở lần chạy sau.
