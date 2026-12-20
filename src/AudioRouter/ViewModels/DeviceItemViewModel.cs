using System.Windows;

namespace AudioRouter.ViewModels;

public sealed class DeviceItemViewModel
{
    public string Name { get; init; } = string.Empty;
    public string Id { get; init; } = string.Empty;
    public string Glyph { get; init; } = string.Empty;
    public bool IsDefault { get; init; }
    public string DefaultBadge { get; init; } = string.Empty;
    public Visibility DefaultVisibility => IsDefault ? Visibility.Visible : Visibility.Collapsed;
    public string UsedByText { get; init; } = string.Empty;
    public Visibility UsedByVisibility => string.IsNullOrEmpty(UsedByText) ? Visibility.Collapsed : Visibility.Visible;
}
