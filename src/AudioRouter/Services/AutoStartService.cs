using AudioRouter.Core.Audio;
using Microsoft.Win32;

namespace AudioRouter.Services;

public static class AutoStartService
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AudioRouter";

    public static void Apply(bool enabled, bool startInTray)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true) ?? Registry.CurrentUser.CreateSubKey(RunKey);
            if (key is null)
            {
                return;
            }

            if (enabled)
            {
                var exe = Environment.ProcessPath;
                if (string.IsNullOrEmpty(exe))
                {
                    return;
                }

                var command = $"\"{exe}\"" + (startInTray ? " --tray" : string.Empty);
                key.SetValue(ValueName, command);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
        }
        catch (Exception ex)
        {
            FileLog.Warn($"Autostart update failed: {ex.Message}");
        }
    }
}
