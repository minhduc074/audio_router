using System.ComponentModel;
using System.Globalization;

namespace AudioRouter.Localization;

public sealed class Loc : INotifyPropertyChanged
{
    private static readonly Dictionary<string, (string En, string Vi)> Strings = new(StringComparer.Ordinal)
    {
        ["AppName"] = ("AudioRouter", "AudioRouter"),
        ["Nav_Rules"] = ("Rules", "Quy tắc"),
        ["Nav_Mixer"] = ("Mixer", "Trộn âm"),
        ["Nav_Devices"] = ("Devices", "Thiết bị"),
        ["Nav_Settings"] = ("Settings", "Cài đặt"),
        ["Status_Running"] = ("Routing active", "Đang định tuyến"),
        ["Status_Paused"] = ("Routing paused", "Đã tạm dừng"),
        ["Status_Unavailable"] = ("Audio policy API unavailable", "API định tuyến không khả dụng"),
        ["Status_Pause"] = ("Pause", "Tạm dừng"),
        ["Status_Resume"] = ("Resume", "Tiếp tục"),
        ["Rules_Title"] = ("Routing rules", "Quy tắc định tuyến"),
        ["Rules_Subtitle"] = ("Send each app to the device you choose. Rules are applied as soon as the app plays audio.", "Gán mỗi ứng dụng tới thiết bị bạn chọn. Rule được áp dụng ngay khi app phát âm thanh."),
        ["Rules_Add"] = ("Add rule", "Thêm rule"),
        ["Rules_Empty_Title"] = ("No rules yet", "Chưa có rule nào"),
        ["Rules_Empty_Text"] = ("Create a rule to send a game or browser to a specific speaker, headphones or microphone.", "Tạo rule để đưa game hoặc trình duyệt ra loa, tai nghe hoặc mic cụ thể."),
        ["Rules_SystemDefault"] = ("System default", "Mặc định hệ thống"),
        ["Rules_Mic"] = ("Mic", "Mic"),
        ["Rules_Volume"] = ("Volume", "Âm lượng"),
        ["Rules_Muted"] = ("Muted", "Đã tắt tiếng"),
        ["Rules_DeviceMissing"] = ("Device not connected", "Thiết bị chưa kết nối"),
        ["Rules_ActiveApps"] = ("{0} running", "{0} đang chạy"),
        ["Rules_Edit"] = ("Edit", "Sửa"),
        ["Rules_Delete"] = ("Delete", "Xoá"),
        ["Rules_MoveUp"] = ("Move up", "Lên"),
        ["Rules_MoveDown"] = ("Move down", "Xuống"),
        ["Rules_DeleteConfirmTitle"] = ("Delete rule", "Xoá rule"),
        ["Rules_DeleteConfirm"] = ("Delete rule \"{0}\"?", "Xoá rule \"{0}\"?"),
        ["Editor_Title_New"] = ("New rule", "Rule mới"),
        ["Editor_Title_Edit"] = ("Edit rule", "Sửa rule"),
        ["Editor_Name"] = ("Rule name", "Tên rule"),
        ["Editor_NameHint"] = ("Optional, defaults to the app name", "Tuỳ chọn, mặc định theo tên app"),
        ["Editor_Apps"] = ("Applications", "Ứng dụng"),
        ["Editor_AddApp"] = ("Add app...", "Thêm app..."),
        ["Editor_Browse"] = ("Browse .exe...", "Chọn file .exe..."),
        ["Editor_NoApps"] = ("Add at least one application.", "Thêm ít nhất một ứng dụng."),
        ["Editor_Output"] = ("Output device", "Thiết bị phát"),
        ["Editor_Input"] = ("Input device", "Thiết bị thu"),
        ["Editor_VolumeOverride"] = ("Set default volume for this app", "Đặt âm lượng mặc định cho app này"),
        ["Editor_MuteOverride"] = ("Mute this app", "Tắt tiếng app này"),
        ["Editor_Save"] = ("Save", "Lưu"),
        ["Editor_Cancel"] = ("Cancel", "Huỷ"),
        ["Editor_AddAppButton"] = ("Add", "Thêm"),
        ["Mixer_Title"] = ("Volume mixer", "Trộn âm lượng"),
        ["Mixer_Subtitle"] = ("Live volume, mute and device for every app with an audio session.", "Chỉnh âm lượng, tắt tiếng và thiết bị trực tiếp cho từng app đang có phiên âm thanh."),
        ["Mixer_Output"] = ("Output apps", "Ứng dụng phát"),
        ["Mixer_Input"] = ("Input apps", "Ứng dụng thu"),
        ["Mixer_Empty"] = ("No app is playing audio right now.", "Hiện không có ứng dụng nào phát âm thanh."),
        ["Mixer_EmptyInput"] = ("No app is recording audio right now.", "Hiện không có ứng dụng nào thu âm thanh."),
        ["Mixer_SystemSounds"] = ("System sounds", "Âm thanh hệ thống"),
        ["Mixer_Actual"] = ("Playing on: {0}", "Đang phát trên: {0}"),
        ["Mixer_ActualInput"] = ("Recording from: {0}", "Đang thu từ: {0}"),
        ["Mixer_Mute"] = ("Mute", "Tắt tiếng"),
        ["Mixer_Unmute"] = ("Unmute", "Bật tiếng"),
        ["Mixer_Active"] = ("Active", "Đang phát"),
        ["Mixer_Idle"] = ("Idle", "Chờ"),
        ["Devices_Title"] = ("Audio devices", "Thiết bị âm thanh"),
        ["Devices_Subtitle"] = ("Active playback and recording endpoints, with per-device master volume (Windows volume keys only control the default device). A route stays inactive while its device is unplugged and resumes when it returns.", "Các thiết bị phát và thu đang hoạt động, kèm âm lượng tổng từng thiết bị (phím volume của Windows chỉ chỉnh thiết bị mặc định). Rule sẽ tạm ngưng khi thiết bị rút ra và tự áp dụng lại khi cắm vào."),
        ["Devices_Output"] = ("Playback devices", "Thiết bị phát"),
        ["Devices_Input"] = ("Recording devices", "Thiết bị thu"),
        ["Devices_Default"] = ("Default", "Mặc định"),
        ["Devices_UsedBy"] = ("Used by: {0}", "Đang dùng cho: {0}"),
        ["Devices_NoneOutput"] = ("No active playback devices.", "Không có thiết bị phát nào."),
        ["Devices_NoneInput"] = ("No active recording devices.", "Không có thiết bị thu nào."),
        ["Settings_Title"] = ("Settings", "Cài đặt"),
        ["Settings_Subtitle"] = ("General behavior and startup options.", "Tuỳ chọn chung và khởi động."),
        ["Settings_General"] = ("General", "Chung"),
        ["Settings_Language"] = ("Language", "Ngôn ngữ"),
        ["Settings_LanguageSystem"] = ("Follow Windows", "Theo hệ thống"),
        ["Settings_LanguageVi"] = ("Tiếng Việt", "Tiếng Việt"),
        ["Settings_LanguageEn"] = ("English", "English"),
        ["Settings_StartWithWindows"] = ("Start with Windows", "Khởi động cùng Windows"),
        ["Settings_StartMinimized"] = ("Start in tray when launched by Windows", "Thu nhỏ vào khay khi khởi động cùng Windows"),
        ["Settings_ResetOnExit"] = ("Reset routes when AudioRouter exits", "Trả app về mặc định khi thoát AudioRouter"),
        ["Settings_ResetOnExitNote"] = ("When off, Windows keeps each app's device choice after exit.", "Khi tắt, Windows vẫn giữ lựa chọn thiết bị theo app sau khi thoát."),
        ["Settings_ShowPeaks"] = ("Show peak meters in the mixer", "Hiện thanh mức âm thanh trong Mixer"),
        ["Settings_Sweep"] = ("Re-check routes every", "Kiểm tra lại route mỗi"),
        ["Settings_Minutes"] = ("{0} minutes", "{0} phút"),
        ["Settings_Data"] = ("Data & logs", "Dữ liệu & log"),
        ["Settings_OpenConfig"] = ("Open config folder", "Mở thư mục cấu hình"),
        ["Settings_OpenLogs"] = ("Open logs folder", "Mở thư mục log"),
        ["Settings_About"] = ("About", "Giới thiệu"),
        ["Settings_AboutText"] = ("AudioRouter {0} — per-app audio routing for Windows using the system audio policy API (no driver, no admin).", "AudioRouter {0} — định tuyến âm thanh theo từng app trên Windows bằng API chính sách âm thanh của hệ thống (không cần driver, không cần admin)."),
        ["Settings_PolicyOk"] = ("Audio policy API: available", "API định tuyến: khả dụng"),
        ["Settings_PolicyFail"] = ("Audio policy API: unavailable", "API định tuyến: không khả dụng"),
        ["Tray_Open"] = ("Open AudioRouter", "Mở AudioRouter"),
        ["Tray_Pause"] = ("Pause routing", "Tạm dừng định tuyến"),
        ["Tray_Resume"] = ("Resume routing", "Tiếp tục định tuyến"),
        ["Tray_Exit"] = ("Exit", "Thoát"),
        ["Tray_Apps"] = ("Route app", "Gán thiết bị cho app"),
        ["Tray_NoApps"] = ("No apps playing", "Không có app đang phát"),
        ["Tray_DeviceDefault"] = ("System default", "Mặc định hệ thống"),
        ["Common_OK"] = ("OK", "OK"),
        ["Common_Cancel"] = ("Cancel", "Huỷ"),
        ["Common_Error"] = ("Error", "Lỗi"),
        ["Common_Save"] = ("Save", "Lưu"),
        ["Common_Delete"] = ("Delete", "Xoá"),
    };

    private string _lang = "en";

    public static Loc Instance { get; } = new();

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Lang => _lang;

    public string this[string key]
    {
        get
        {
            if (Strings.TryGetValue(key, out var value))
            {
                return _lang == "vi" ? value.Vi : value.En;
            }

            return key;
        }
    }

    public void SetPreference(string preference)
    {
        var lang = preference switch
        {
            "vi" => "vi",
            "en" => "en",
            _ => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName.Equals("vi", StringComparison.OrdinalIgnoreCase) ? "vi" : "en",
        };

        if (lang == _lang)
        {
            return;
        }

        _lang = lang;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Lang)));
    }

    public string Format(string key, params object[] args) => string.Format(this[key], args);
}
