using System.Windows;
using Microsoft.Win32;

namespace AudioRouter.Services;

public static class ThemeService
{
    public static string Current { get; private set; } = "dark";

    public static bool IsSystemLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int value && value != 0;
        }
        catch
        {
            return false;
        }
    }

    public static void Apply(string theme)
    {
        Current = theme;
        var app = System.Windows.Application.Current;
        if (app is null)
        {
            return;
        }

        var uri = new Uri(theme == "light" ? "Themes/Light.xaml" : "Themes/Dark.xaml", UriKind.Relative);
        var dictionary = new ResourceDictionary { Source = uri };
        var merged = app.Resources.MergedDictionaries;
        if (merged.Count > 0)
        {
            merged[0] = dictionary;
        }
        else
        {
            merged.Add(dictionary);
        }
    }

    public static void ApplySystemTheme() => Apply(IsSystemLight() ? "light" : "dark");
}
